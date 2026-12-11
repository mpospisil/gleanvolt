using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Hosting.Chargers;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Fast;
using Gleanvolt.Hosting.Forecasting;
using Gleanvolt.Hosting.GridExport;
using Gleanvolt.Hosting.Resume;
using Gleanvolt.Hosting.SolarGrid;
using Gleanvolt.Hosting.Targeting;
using static System.FormattableString;
using Gleanvolt.Devices;

namespace Gleanvolt.Hosting;

public sealed class PollingService : BackgroundService
{
    // How much battery discharge to tolerate before treating an armed hold as ineffective. See the
    // use site: a working hold still leaves a small standby trickle, so 0 is not the right line.
    /// <summary>
    /// How far the battery may sit below zero, with the hold armed, before it counts as a breach.
    ///
    /// <para>Raised from 150W on 2026-08-24. Measured on this inverter while a 10 kW EV charge ran on a
    /// working hold, the pack trickled at <b>165–460W</b> — inverter standby and control overhead, not
    /// load being served — and the grid carried the rest, exactly as intended. At 150W that fired on
    /// every poll, roughly a hundred times an hour, saying the command "may not be taking effect" about
    /// a hold that was doing its job. Over four such hours the pack gave up 0.40kWh in total.</para>
    ///
    /// <para>The cost of a false alarm here is not noise, it is misdirection: this warning sent three
    /// separate investigations after inverter firmware, register 0x7C and the power-target formula,
    /// none of which was at fault.</para>
    /// </summary>
    private const double ResidualDischargeWatts = 500;

    /// <summary>
    /// How long a breach must persist before it is worth saying out loud. A hold takes a moment to bite
    /// after arming, and a sudden PV collapse under load can pull the pack for a few seconds before the
    /// setpoint catches up; neither is the failure this warning is for.
    /// </summary>
    private static readonly TimeSpan HoldBreachDwell = TimeSpan.FromMinutes(2);

    /// <summary>When the current run of over-threshold discharge began, or null when the pack is behaving.</summary>
    private DateTimeOffset? _holdBreachSince;

    private readonly IEnergyStateReader _energyStateReader;
    private readonly ISolarForecastService _solarForecast;
    private readonly ChargingControlCoordinator _chargingControl;
    private readonly DayPlanProvider _dayPlan;
    private readonly TargetedChargeProvider _targetedCharge;
    private readonly FastChargeProvider _fastCharge;
    private readonly IChargeControlModeSelector _mode;
    private readonly IChargeActions _chargeActions;
    private readonly IBatteryHoldSelector _batteryHold;
    private readonly IBatteryDischargeControl _batteryDischargeControl;
    private readonly ChargeControlStatusHolder _statusHolder;
    private readonly ChargePowerConverter _power;
    private readonly bool _chargeControlDryRun;
    private bool _noHoldInDryRunNoted;
    private readonly BatteryHoldOptions _batteryHoldOptions;
    private readonly GridExportCoordinator? _gridExport;
    private readonly ForecastChargeOptions _forecastOptions;
    private readonly SolarGridProvider? _solarGrid;

    // Low tariff only (#274): the schedule, the owner's flags, and whether Fast is holding the car back
    // for low tariff this cycle -- which the hold reads, because a pack locked out of the house through a
    // high tariff puts the house on the grid at the expensive rate for nothing.
    private readonly ITariffSchedule? _tariff;
    private readonly IChargePriceLimitSettings? _priceLimits;
    private readonly IGridPriceTimelineSource? _prices;
    private bool _fastWaitingForPrice;

    // Forecasted until full (#279): the owner's flag, and the session kept on disk to count its days.
    private readonly IUntilFullSettings? _untilFull;
    private readonly UntilFullSessionFile? _untilFullSession;

    // The running mode kept on disk, and taken up again after a restart (#413). A resume the charger
    // refuses (its link is flaky, and a reboot is when it is likeliest to be down) is tried again every
    // poll for ResumeWindow, the file left as it was meanwhile.
    private readonly ChargeModeFile? _modeFile;
    private readonly TimeSpan _resumeWithin;
    private ChargeControlMode? _resuming;
    private DateTimeOffset? _resumeUntil;
    private static readonly TimeSpan ResumeWindow = TimeSpan.FromMinutes(10);
    private DateTimeOffset _resumeStartedAt;

    // The mode a restart took up, and when, for the Overview to say so until the mode changes.
    private (ChargeControlMode Mode, DateTimeOffset At)? _resumed;

    // Whether the charger can be controlled (#441), and the mode suspended while it can't, since when. A suspended
    // mode stays selected: nothing is commanded and the hold is let go, and it is started again, the way a restart
    // takes a mode up, once the charger is back. Null for a host without the monitor: always available.
    private readonly ChargerAvailabilityMonitor? _charger;
    private (ChargeControlMode Mode, DateTimeOffset At)? _suspended;

    // Whether the inverter, not the charger, is what suspended the mode: said when it resumes.
    private bool _suspendedByInverter;

    // The inverter behind a plugin can be missing, where a built-in one can only fail a read. Null with the
    // built-in driver: a failed read is then only logged, as it always was.
    private readonly Inverters.InverterAvailabilityMonitor? _inverter;

    private readonly ILogger<PollingService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _pollInterval;

    // Whether a mode has armed the hold itself, as opposed to the owner's switch. Kept here rather
    // than in the selector so the manual switch stays exactly what the owner set.
    private bool _autoHold;

    // When SolarGrid or Targeted last needed the grid-bridge hold -- a bridge or a live shortfall -- so
    // it is let go only after BatteryHold:BridgeReleaseDwell without one (#197).
    private DateTimeOffset? _bridgeHoldNeededAt;

    // Whether the last cycle's held target reached past PV for a full pack, so the change is logged once.
    private bool _fullPackHeadroom;

    // The fast mode's hold is the exception, and deliberately so (#119). It is armed *through* the
    // selector rather than beside it, because the HA switch publishes what is actually armed
    // (BatteryHoldActive) rather than what was asked for: a hold armed only in _autoHold shows ON in
    // Home Assistant while the selector still reads false, so the owner's OFF is a Set(false) that
    // changes nothing, fires no event, and is silently discarded. Arming through the selector keeps
    // its level matching what the owner is looking at, which is the whole of what makes the switch
    // work during a fast charge. This flag only records that the release is ours to perform.
    private bool _fastHold;

    // The mode the previous cycle ran under, so a selection can be noticed once instead of per poll.
    private ChargeControlMode _lastMode = ChargeControlMode.Off;

    // How long the shutdown waits for the cycle in progress, and for the battery hold's release.
    private static readonly TimeSpan LoopStopTimeout = TimeSpan.FromSeconds(10);

    // Stops the control loop at shutdown before the charger is paused (#540).
    private readonly CancellationTokenSource _loopStop = new();

    // Set once the shutdown work has run, so the early run and StopAsync do it once between them.
    private int _shutDown;

    public PollingService(
        IEnergyStateReader energyStateReader,
        ISolarForecastService solarForecast,
        ChargingControlCoordinator chargingControl,
        DayPlanProvider dayPlan,
        TargetedChargeProvider targetedCharge,
        FastChargeProvider fastCharge,
        IChargeControlModeSelector mode,
        IChargeActions chargeActions,
        IBatteryHoldSelector batteryHold,
        IBatteryDischargeControl batteryDischargeControl,
        ChargeControlStatusHolder statusHolder,
        ChargePowerConverter power,
        IOptions<ControllerOptions> controllerOptions,
        IOptions<ChargeControlOptions> chargeControlOptions,
        IOptions<BatteryHoldOptions> batteryHoldOptions,
        IOptions<ForecastChargeOptions> forecastOptions,
        ILogger<PollingService> logger,
        TimeProvider? timeProvider = null,
        SolarGridProvider? solarGrid = null,
        ITariffSchedule? tariff = null,
        IChargePriceLimitSettings? priceLimits = null,
        IUntilFullSettings? untilFull = null,
        UntilFullSessionFile? untilFullSession = null,
        ChargeModeFile? modeFile = null,
        ChargerAvailabilityMonitor? charger = null,
        GridExportCoordinator? gridExport = null,
        Inverters.InverterAvailabilityMonitor? inverter = null,
        IGridPriceTimelineSource? prices = null,
        IHostApplicationLifetime? lifetime = null)
    {
        _inverter = inverter;
        _gridExport = gridExport;
        _charger = charger;
        _untilFull = untilFull;
        _untilFullSession = untilFullSession;
        _modeFile = modeFile;
        _resumeWithin = chargeControlOptions.Value.ResumeWithin;
        _solarGrid = solarGrid;
        _tariff = tariff;
        _priceLimits = priceLimits;
        _prices = prices;
        _energyStateReader = energyStateReader;
        _solarForecast = solarForecast;
        _chargingControl = chargingControl;
        _dayPlan = dayPlan;
        _targetedCharge = targetedCharge;
        _fastCharge = fastCharge;
        _mode = mode;
        _chargeActions = chargeActions;
        _batteryHold = batteryHold;
        _batteryDischargeControl = batteryDischargeControl;
        _statusHolder = statusHolder;
        _power = power;
        _chargeControlDryRun = chargeControlOptions.Value.DryRun;
        _batteryHoldOptions = batteryHoldOptions.Value;
        _forecastOptions = forecastOptions.Value;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pollInterval = TimeSpan.FromSeconds(controllerOptions.Value.PollIntervalSeconds);

        if (lifetime is not null)
        {
            BeforeConnectionsClose.Register(lifetime, ShutDownAsync);
        }
    }

    // Shutdown runs with fresh deadlines (ExecuteAsync's token is already cancelled), so the pause write can
    // still reach the charger. Without this we'd leave the charger drawing at our last setpoint.
    // The battery hold too: a family whose hold is a lasting setting (Huawei, #323) would otherwise leave
    // the battery blocked while nothing runs to release it. SolaX's command lapses on its own and does nothing.
    // The pause stays although the mode is resumed on the next start (#413): it is what protects a car
    // whose Gleanvolt does not come back. The mode file is written once more first, so the next start
    // measures the absence from this moment and carries the energy of the last poll.
    //
    // It runs when the host starts to stop, before SignalR closes the plugins' connections (#540): in
    // StopAsync the charger plugin was already gone and the pause always failed. The control loop is stopped
    // first, so no cycle sets a current again after the pause. StopAsync still runs it for a host that was
    // never started through a lifetime; it runs once either way.
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await ShutDownAsync();
        await base.StopAsync(cancellationToken);
    }

    private async Task ShutDownAsync()
    {
        if (Interlocked.Exchange(ref _shutDown, 1) == 1)
        {
            return;
        }

        await StopLoopAsync();

        _modeFile?.Flush(_timeProvider.GetUtcNow());
        await _chargingControl.PauseOnShutdownAsync();

        if (_batteryHoldOptions.Enabled)
        {
            using var deadline = new CancellationTokenSource(LoopStopTimeout, _timeProvider);

            try
            {
                await _batteryDischargeControl.ReleaseOnShutdownAsync(deadline.Token);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not release the battery hold on shutdown; the next start will try again.");
            }
        }
    }

    // Lets the cycle in progress finish, within a bound: a device that stopped answering must not hold up
    // the pause behind it.
    private async Task StopLoopAsync()
    {
        await _loopStop.CancelAsync();

        if (ExecuteTask is not { } loop)
        {
            return;
        }

        try
        {
            await loop.WaitAsync(LoopStopTimeout, _timeProvider);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("The control loop did not stop within {Timeout}; pausing the charger anyway.", LoopStopTimeout);
        }
        catch (Exception)
        {
            // The loop's own failure is logged where it happens; the shutdown goes on.
        }
    }

    public override void Dispose()
    {
        _loopStop.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, _loopStop.Token);
        await RunAsync(linked.Token);
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Charge control at startup: mode {Mode} ({Writes}) — the charger is left as its owner set it "
            + "until a mode is selected or the one running before the restart is resumed. It can be changed at runtime.",
            _mode.Mode,
            _chargeControlDryRun ? "dry run — no writes" : "live — writing to the charger");

        _logger.LogInformation(
            "Battery discharge hold at startup: {Enabled}{Detail}",
            _batteryHoldOptions.Enabled ? "enabled" : "disabled",
            _batteryHoldOptions.Enabled
                ? $", hold off — the battery charges and discharges normally until asked otherwise ({(_batteryHoldOptions.DryRun ? "dry run — no writes" : "live — writing to the inverter")})"
                : string.Empty);

        if (_gridExport is not null)
        {
            _logger.LogInformation("Grid export control at startup: {Summary}", _gridExport.StartupSummary());
        }

        PrepareResume();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Without a reading there is no cycle: what that means for a running mode is decided there.
                if (await ReadOrMissAsync(stoppingToken) is not { } state)
                {
                    if (!await WaitForNextPollAsync(stoppingToken))
                    {
                        break;
                    }

                    continue;
                }

                var charger = _charger?.Observe(state) ?? ChargerAvailability.Ready;

                _logger.LogInformation(
                    "SOC={BatterySocPercent}% BatteryPower={BatteryPowerWatts}W Solar={SolarPowerWatts}W Grid={GridPowerWatts}W{GridMeterDetail} EvCharger={EvChargerStatus} EvMode={EvChargeMode} EvCurrent={EvChargeCurrentAmps} EvPower={EvChargerPowerWatts}W",
                    state.BatterySocPercent,
                    state.BatteryPowerWatts,
                    state.SolarPowerWatts,
                    state.GridPowerWatts,
                    // While a blind meter phase is being estimated, the meter's own figure beside it: the
                    // correction is only as trustworthy as it is easy to read against what it replaced.
                    state.MeteredGridPowerWatts is { } metered ? Invariant($" (meter {metered:F0}W)") : string.Empty,
                    state.EvChargerStatus,
                    (object?)state.ChargeMode ?? "n/a",
                    state.ChargeCurrentAmps is null ? "n/a" : $"{state.ChargeCurrentAmps}A",
                    state.EvChargerPowerWatts);

                LogSolarActualVsForecast(state);

                // Built in every mode: the forecast accuracy tracking and today's energy totals are
                // worth having even when the plan isn't the thing driving the charger.
                //
                // Both are wrapped because planning is not control: a plan that cannot be built is a
                // reason to fall back, never a reason to stop driving the charger. Unwrapped, one
                // arithmetic slip in a planner aborts the cycle before a single decision is made --
                // which is how a finished target went on charging for 23 minutes on 2026-08-21.
                var plan = Planned("day plan", () => _dayPlan.Update(state, _chargingControl.LoanedTodayWh))
                    ?? SolarDayPlan.Unavailable(state.Timestamp, "the day plan could not be built this cycle");

                // Built whenever a request exists, in every mode, for the same reason the day plan is:
                // the delivered-energy meter has to keep running across a mode switch, or re-selecting
                // Targeted would restart the count and re-promise energy the car already has.
                // The prices the price limits judge by, read every poll so a Targeted preview has them too.
                var prices = await PricesAsync(state.Timestamp, stoppingToken);
                var targetedPlan = Planned("targeted plan", () => _targetedCharge.Update(state, prices));

                // Metered in every mode too, and for the same reason as the two above: the count has to
                // survive a mode switch, or leaving Fast and coming back would restart it and re-promise
                // energy the car already has.
                var fastCharge = Planned("fast charge progress", () => _fastCharge.Update(state));

                await ResumeAsync(state, charger, stoppingToken);

                var mode = _mode.Mode;
                OnModeEntry(mode);
                var suspended = await SuspendOrResumeAsync(mode, charger, state.Timestamp, stoppingToken);

                // Only for the three modes that wait for sun, each against its own minimum: unlike the
                // three above there is no meter here that has to keep running across a mode switch, and
                // building it elsewhere would only log an outlook nothing is acting on. After
                // DayPlanProvider.Update, whose house-load profile it takes out of the forecast.
                var outlook = Planned("sun outlook", () => _solarGrid?.Update(state, mode));

                var (priceGate, priceStatus) = PriceLimit(mode, state.Timestamp, prices);
                var untilFull = mode == ChargeControlMode.Forecasted && _untilFull?.UntilFull == true;

                ChargeControlCycleResult result;
                if (suspended)
                {
                    // Nothing is commanded to a charger Gleanvolt can't control; the plug is still watched.
                    _chargingControl.TrackWhileReleased(state);
                    result = new ChargeControlCycleResult(ChargeControlState.Suspended, null, null, HoldingControl: false);
                }
                else if (mode is ChargeControlMode.Solar or ChargeControlMode.Forecasted or ChargeControlMode.FastNoBattery
                    or ChargeControlMode.Targeted or ChargeControlMode.SolarGrid)
                {
                    result = await _chargingControl.RunCycleAsync(
                        state, mode, plan, stoppingToken, targetedPlan, fastCharge, outlook, priceGate, untilFull);
                }
                else
                {
                    // Off: stop controlling and leave the charger's current setpoint exactly as it is --
                    // but keep watching the plug, so an unplug in Off still ends the session's energy.
                    // Tracked before the release, so a mode selected next still starts without the
                    // "car has drawn power" verdict the release exists to clear.
                    _chargingControl.TrackWhileReleased(state);
                    _chargingControl.ReleaseControl();
                    result = new ChargeControlCycleResult(ChargeControlState.Disabled, null, null, HoldingControl: false);
                }

                if (result.EndsSession is { } endReason)
                {
                    // A mode that switches itself off has to leave the charger where the Off button
                    // would: stopped, not sitting in Fast at the pause current. That is one code path,
                    // and this is the other caller of it.
                    //
                    // The controller has already had the pause current written. Ending the mode here --
                    // before the hold is reconciled below -- means the release reaches the inverter in
                    // this same cycle rather than a poll later.
                    //
                    // Named by its reason, not "charging finished": the sun running out at 17:00 with the car
                    // at 75% is not the car finishing (#198).
                    await _chargeActions.StopAsync($"{mode} ({endReason.Describe()})", stoppingToken);
                    mode = ChargeControlMode.Off;
                    result = result with { State = ChargeControlState.Disabled, HoldingControl = false };
                }

                _fastWaitingForPrice = mode == ChargeControlMode.FastNoBattery && priceStatus is { Waiting: true };

                // After the end-of-session block, so a session that has just ended removes its file in
                // this cycle. Not while a resume is still being tried: the mode reads Off until it lands.
                untilFull &= mode == ChargeControlMode.Forecasted;
                if (_resumeUntil is null)
                {
                    _untilFullSession?.Track(untilFull, state.Timestamp);
                    _modeFile?.Track(Saved(mode, untilFull, state.Timestamp));
                }

                // Said on the Overview for as long as the resumed mode runs; any change of mode ends it.
                if (_resumed is { } resumed && resumed.Mode != mode)
                {
                    _resumed = null;
                }

                // Charging as it stands after the block above, so a mode that has just ended itself lets
                // go of a bridge hold in this cycle instead of holding it through the release dwell.
                // A suspended mode holds nothing (#441): the house battery isn't held for a car Gleanvolt can't
                // control. Off releases every hold a mode armed; the mode's own first cycle re-arms it on resume.
                var hold = await ApplyBatteryHoldAsync(
                    state, suspended ? ChargeControlMode.Off : mode, targetedPlan, fastCharge,
                    charging: result.State == ChargeControlState.Charging,
                    gridBridging: result.GridBridgeWatts > 0,
                    stoppingToken);

                await ApplyGridExportAsync(state.Timestamp, stoppingToken);

                _statusHolder.Set(new ChargeControlStatus(
                    Mode: mode,
                    DryRun: _chargeControlDryRun,
                    HoldingControl: result.HoldingControl,
                    State: result.State,
                    SurplusWatts: result.SurplusWatts,
                    TargetCurrentAmps: result.TargetCurrentAmps,
                    ActiveCurrentAmps: state.ChargeCurrentAmps,
                    BatterySocPercent: state.BatterySocPercent,
                    ChargerStatus: state.EvChargerStatus,
                    // Held true through a stand-down: the charger is in Stop because a deferred charge
                    // put it there, and its status then reads Available or Finishing regardless of the
                    // plug. Reporting "not connected" would file the waiting session as CarUnplugged.
                    // The same trade the session store already makes for a charger answering Unknown --
                    // a car genuinely unplugged mid-wait is noticed at the appointment instead of
                    // immediately, which is the cheaper of the two errors by a wide margin.
                    CarConnected: state.EvChargerStatus.IsCarConnected() || result.ChargerStoodDown,
                    SolarPowerWatts: state.SolarPowerWatts,
                    ForecastSolarPowerWatts: ForecastSolarPowerWatts(state.Timestamp),
                    EvChargerPowerWatts: state.EvChargerPowerWatts,
                    EvChargingCurrentAmps: (int)Math.Round(_power.WattsToAmps(state.EvChargerPowerWatts)),
                    BatteryPowerWatts: state.BatteryPowerWatts,
                    GridPowerWatts: state.GridPowerWatts,
                    BatteryHoldEnabled: _batteryHoldOptions.Enabled,
                    BatteryHoldRequested: _batteryHold.Hold,
                    BatteryHoldActive: hold.Held,
                    BatteryHoldTargetWatts: hold.ActivePowerTargetWatts,
                    Plan: mode == ChargeControlMode.Forecasted ? plan : null,
                    TargetedPlan: mode == ChargeControlMode.Targeted ? targetedPlan : null,
                    // The same rule the two plans above follow, so a mode that is no longer driving
                    // cannot leave a stale amount on display. Note `mode`, not the mode at the top of
                    // the cycle: a fast charge that has just met its limit reads Off by here, and the
                    // amount it was working to belongs to the session that has just ended.
                    FastCharge: mode == ChargeControlMode.FastNoBattery ? fastCharge : null,
                    SolarGrid: mode == ChargeControlMode.SolarGrid ? outlook : null,
                    // The same rule again: a mode that has just ended itself reads Off by here.
                    LowTariff: HasPriceLimit(mode) ? priceStatus?.AsLowTariff() : null,
                    PriceLimit: HasPriceLimit(mode) ? priceStatus : null,
                    LoanPowerWatts: result.LoanPowerWatts,
                    SessionEnergyWh: _chargingControl.SessionEnergyWh,
                    LoanedTodayWh: _chargingControl.LoanedTodayWh,
                    TomorrowForecastWh: TomorrowForecastWattHours(state.Timestamp),
                    Timestamp: state.Timestamp,
                    // Carried out of the loop because it is unrecoverable afterwards: the mode has
                    // already been returned to Off above, so nothing downstream could otherwise tell
                    // why it ended from "somebody switched it off".
                    SessionEndReason: result.EndsSession,
                    // Off by here for a mode that has just ended itself, and an ended mode waits for nothing.
                    ChargerStoodDown: mode != ChargeControlMode.Off && result.ChargerStoodDown,
                    WaitUntil: mode != ChargeControlMode.Off ? result.WaitUntil : null,
                    UntilFull: untilFull && _untilFullSession?.Since is { } since
                        ? new UntilFullStatus(since, _untilFullSession.Day(state.Timestamp) ?? 1)
                        : null,
                    ResumedAt: _resumed?.At,
                    Charger: charger,
                    SuspendedSince: _suspended?.At,
                    Inverter: _inverter?.Current));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A single failed poll (e.g. dropped connection, Modbus timeout) must not
                // take the service down — log and retry on the next tick.
                _logger.LogWarning(ex, "Failed to poll SolaX devices; will retry on next interval.");
            }

            if (!await WaitForNextPollAsync(stoppingToken))
            {
                break;
            }
        }
    }

    // False when the service is stopping.
    private async Task<bool> WaitForNextPollAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(_pollInterval, stoppingToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// The poll's reading, or null when the inverter behind a plugin could not be read: then its availability is
    /// observed, a running mode is suspended once the grace period has passed, and the status says why. With the
    /// built-in driver a failed read throws, as it always has.
    /// </summary>
    private async Task<EnergyState?> ReadOrMissAsync(CancellationToken cancellationToken)
    {
        if (_inverter is null)
        {
            return await _energyStateReader.ReadAsync(cancellationToken);
        }

        try
        {
            var state = await _energyStateReader.ReadAsync(cancellationToken);
            _inverter.Observe(null);
            return state;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One line per change of availability, from the monitor; each failed poll only at debug.
            _logger.LogDebug("The inverter could not be read this poll: {Reason}", ex.Message);
            var availability = _inverter.Observe(ex.Message);
            await InverterMissingAsync(availability, cancellationToken);
            return null;
        }
    }

    private async Task InverterMissingAsync(InverterAvailability availability, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var mode = _mode.Mode;

        if (mode == ChargeControlMode.Off && _suspended is { } ended)
        {
            _logger.LogInformation("The suspended {Mode} was switched off; it will not resume.", ended.Mode);
            _suspended = null;
            _suspendedByInverter = false;
        }

        var released = false;
        if (!availability.Available && mode != ChargeControlMode.Off && _suspended is null)
        {
            _logger.LogWarning(
                "{Mode} is suspended: {Reason} Nothing is commanded and the battery hold is released until the inverter is "
                + "back; meanwhile the charger follows its own settings.",
                mode, availability.Reason);
            _suspended = (mode, now);
            _suspendedByInverter = true;
            _chargingControl.ReleaseControl();
            released = await ReleaseHoldAsync(now, cancellationToken);
        }

        // A restart's resume waits for the inverter as it waits for the charger (#441): a plugin that is back only after
        // the resume window is an outage, not a refusal. Bounded by ResumeWithin.
        if (_resumeUntil is not null && mode == ChargeControlMode.Off)
        {
            _resumeUntil = Min(now + ResumeWindow, _resumeStartedAt + _resumeWithin + ResumeWindow);
        }

        // No status without readings: one made up of zeros would reach Home Assistant and the energy history as a real
        // sample. Before the first reading the Overview reads the inverter's availability itself.
        if (_statusHolder.Current is not { } last)
        {
            return;
        }

        var suspendedAt = _suspended?.At;
        var status = last with
        {
            Mode = mode,
            Inverter = availability,
            SuspendedSince = suspendedAt,
            State = suspendedAt is not null ? ChargeControlState.Suspended : last.State,
            HoldingControl = suspendedAt is null && last.HoldingControl,
            BatteryHoldActive = !released && last.BatteryHoldActive,
        };

        if (last.Inverter != status.Inverter || last.SuspendedSince != status.SuspendedSince
            || last.Mode != status.Mode || last.State != status.State)
        {
            _statusHolder.Set(status);
        }
    }

    // The hold is released on the inverter itself when it can be reached; otherwise the plugin's failsafe ends it.
    private async Task<bool> ReleaseHoldAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!_batteryHoldOptions.Enabled)
        {
            return true;
        }

        try
        {
            await _batteryDischargeControl.ApplyAsync(false, 0, now, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Could not release the battery hold while the inverter is unavailable ({Reason}); the plugin's failsafe will.", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Runs a plan build, turning a failure into null and a warning rather than an aborted cycle. The
    /// controllers all have a defined answer for "no plan" — falling back, or pausing — and any of
    /// those beats leaving the charger at its last setpoint with nothing watching it.
    /// </summary>
    private T? Planned<T>(string what, Func<T?> build) where T : class
    {
        try
        {
            return build();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to build the {What} this cycle; charge control continues without it.", what);
            return null;
        }
    }

    /// <summary>
    /// Decides, once at startup, whether to take up the mode that was running before the restart
    /// (#413), and if so puts back what it needs — the target, the fast limit and what each had
    /// delivered, the until-full flag — before the first poll meters anything. Starting the mode itself
    /// is left to <see cref="ResumeAsync"/>, which can retry it.
    ///
    /// <para>A file from before #413 is not there, and an until-full session kept by
    /// <see cref="UntilFullSessionFile"/> stands in for it, so an upgrade does not lose that session.</para>
    /// </summary>
    private void PrepareResume()
    {
        var now = _timeProvider.GetUtcNow();
        var saved = _modeFile?.Saved;

        if (saved is null && _untilFull is not null && _untilFullSession is { Restorable: true, Since: { } since })
        {
            saved = new SavedChargeMode(ChargeControlMode.Forecasted, now, UntilFull: true);
            _logger.LogInformation("Forecasted until full was running at shutdown (since {Since:yyyy-MM-dd HH:mm}).", since);
        }

        if (ChargeModeResume.Decide(saved, now, _resumeWithin) is not { } decision)
        {
            return;
        }

        if (!decision.Resume)
        {
            _logger.LogInformation("Not resuming after the restart: {Reason}. Charge control stays Off.", decision.Reason);
            return;
        }

        _logger.LogInformation("Resuming after the restart, as if selected again: {Reason}.", decision.Reason);

        switch (saved!.Mode)
        {
            case ChargeControlMode.Targeted:
                _targetedCharge.Restore(saved.TargetedRequest!, saved.TargetedDeliveredWh, "restart");
                break;

            case ChargeControlMode.FastNoBattery when saved.FastLimit is { } limit:
                _fastCharge.Restore(limit, saved.FastDeliveredWh, "restart");
                break;

            case ChargeControlMode.Forecasted:
                _untilFull?.SetUntilFull(saved.UntilFull, "restart");
                break;
        }

        _resuming = saved.Mode;
        _resumeStartedAt = now;
        _resumeUntil = now + ResumeWindow;
    }

    /// <summary>
    /// Starts the mode <see cref="PrepareResume"/> chose, through the same start a button press uses, so
    /// the charger is armed in Fast, the restart-wait rule (#192) applies to a paused car, and the mode's
    /// own first cycle decides the rest — stand down for the night, wait for the tariff, re-arm the
    /// hold. Tried every poll until it lands, the owner picks a mode, or <see cref="ResumeWindow"/> runs
    /// out; until then the mode file is left as it was.
    /// </summary>
    private async Task ResumeAsync(EnergyState state, ChargerAvailability charger, CancellationToken cancellationToken)
    {
        if (_resumeUntil is not { } until || _resuming is not { } mode)
        {
            return;
        }

        if ((!charger.Available || state.EvChargerReadError is not null) && _mode.Mode == ChargeControlMode.Off)
        {
            // Not tried, and the window waits (#441): a charger that is not back yet after the restart is the
            // charger's outage, not a refusal, and the mode is taken up once it is back. Bounded by ResumeWithin.
            //
            // A charger this poll could not read counts too, though it is still within its grace: the first poll
            // after a start usually runs before the charger plugin attaches, and a start sent then only fails,
            // with a warning, to be sent again a poll later.
            _resumeUntil = Min(_timeProvider.GetUtcNow() + ResumeWindow, _resumeStartedAt + _resumeWithin + ResumeWindow);
            return;
        }

        if (_mode.Mode != ChargeControlMode.Off)
        {
            // The owner chose for themselves in the meantime.
            _logger.LogInformation("Not resuming {Mode}: {Chosen} was selected first.", mode, _mode.Mode);
            StopResuming();
            return;
        }

        if (_timeProvider.GetUtcNow() > until)
        {
            _logger.LogWarning(
                "Could not resume {Mode} within {Minutes:F0} min of starting; it stays Off.", mode, ResumeWindow.TotalMinutes);
            StopResuming();
            return;
        }

        var started = await _chargeActions.StartAsync(mode, "restart", cancellationToken);

        if (started.Succeeded)
        {
            _logger.LogInformation("Resumed {Mode} after the restart.", mode);
            _resumed = (mode, _timeProvider.GetUtcNow());
            StopResuming();
        }
        else
        {
            _logger.LogWarning("Could not resume {Mode} yet ({Reason}); trying again next poll.", mode, started.Message);
        }
    }

    /// <summary>
    /// Suspends the running mode while the charger is unavailable, and starts it again once it is back (#441).
    /// True while it is suspended. Suspending releases the coordinator's claim, as switching Off does, so the
    /// resumed mode starts fresh, through the same start a button press and a restart use: the charger allowed
    /// again, the restart-wait rule for a paused car, the hold re-armed by the mode's own first cycle.
    /// </summary>
    private async Task<bool> SuspendOrResumeAsync(
        ChargeControlMode mode, ChargerAvailability charger, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (mode == ChargeControlMode.Off)
        {
            if (_suspended is { } ended)
            {
                _logger.LogInformation("The suspended {Mode} was switched off; it will not resume.", ended.Mode);
                _suspended = null;
                _suspendedByInverter = false;
            }

            return false;
        }

        if (!charger.Available)
        {
            if (_suspended is null)
            {
                _logger.LogWarning(
                    "{Mode} is suspended: {Reason} Nothing is commanded and the battery hold is released until the charger is "
                    + "back; meanwhile the charger follows its own settings.",
                    mode, charger.Reason);
                _suspended = (mode, now);
                _chargingControl.ReleaseControl();
            }

            return true;
        }

        if (_suspended is not { } suspended)
        {
            return false;
        }

        var what = _suspendedByInverter ? "inverter" : "charger";
        var started = await _chargeActions.StartAsync(mode, $"the {what} being available again", cancellationToken);

        if (!started.Succeeded)
        {
            _logger.LogWarning("Could not resume the suspended {Mode} yet ({Reason}); trying again next poll.", mode, started.Message);
            return true;
        }

        _logger.LogInformation(
            "Resumed {Mode} after the {What} was unavailable for {Minutes:F0} min.", mode, what, (now - suspended.At).TotalMinutes);
        _suspended = null;
        _suspendedByInverter = false;
        return false;
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private void StopResuming()
    {
        _resuming = null;
        _resumeUntil = null;
    }

    /// <summary>The mode as it stands after this cycle, with what a restart would need to take it up.</summary>
    private SavedChargeMode Saved(ChargeControlMode mode, bool untilFull, DateTimeOffset now) => mode switch
    {
        ChargeControlMode.Targeted => new(mode, now, TargetedRequest: _targetedCharge.Request, TargetedDeliveredWh: _targetedCharge.DeliveredWh),
        ChargeControlMode.FastNoBattery => _fastCharge.Limit is { } limit
            ? new(mode, now, FastLimit: limit, FastDeliveredWh: _fastCharge.DeliveredWh)
            : new(mode, now),
        ChargeControlMode.Forecasted => new(mode, now, UntilFull: untilFull),
        _ => new(mode, now),
    };

    /// <summary>
    /// What happens once, at the moment a mode is selected, rather than on every poll: the warning
    /// below, and arming the fast mode's discharge hold.
    ///
    /// <para>The warning is the one thing worth saying at entry — the fast mode's promise is that the
    /// pack stays out of the charge, and with the hold feature switched off it cannot keep it. It still
    /// charges (a button that silently did nothing would be worse), but the inverter will serve the car
    /// from the battery, which is the opposite of the intent.</para>
    /// </summary>
    private void OnModeEntry(ChargeControlMode mode)
    {
        if (mode == _lastMode)
        {
            return;
        }

        _lastMode = mode;

        if (mode is ChargeControlMode.FastNoBattery or ChargeControlMode.Targeted && !_batteryHoldOptions.Enabled)
        {
            _logger.LogWarning(
                "{Mode} selected but BatteryHold:Enabled is false: charging at the maximum current anyway, "
                + "with no way to stop the inverter discharging the home battery into the car.",
                mode);
        }

        if (mode == ChargeControlMode.SolarGrid && !_batteryHoldOptions.Enabled)
        {
            _logger.LogWarning(
                "{Mode} selected but BatteryHold:Enabled is false: a surplus under the charger's floor is still "
                + "bridged, but the gap will come out of the home battery rather than from the grid.",
                mode);
        }
    }

    private static bool HasPriceLimit(ChargeControlMode mode) => PriceLimitModes.Has(mode) || mode == ChargeControlMode.Targeted;

    // The price limit of the mode driving: Targeted's comes from its request (#382), the others' from their setting.
    private ChargePriceLimit LimitFor(ChargeControlMode mode) => mode == ChargeControlMode.Targeted
        ? _targetedCharge.PriceLimit ?? ChargePriceLimit.Off
        : _priceLimits?.LimitFor(mode) ?? ChargePriceLimit.Off;

    /// <summary>
    /// The resolved prices for the next two days, or null without a price source. A failure reads as no prices, so a
    /// limit that is on waits rather than buying at an unknown price.
    /// </summary>
    private async Task<GridPriceTimeline?> PricesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_prices is null)
        {
            return null;
        }

        try
        {
            return await _prices.GetAsync(now, now.AddHours(48), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "The grid prices could not be resolved; a price limit treats every price as unknown this cycle.");
            return GridPriceTimeline.Empty;
        }
    }

    /// <summary>
    /// What the <b>price limit</b> means for <paramref name="mode"/> this cycle: the gate the controller reads, and the
    /// status the surfaces show. Both null while the mode has the limit off, or has none.
    /// </summary>
    private (PriceGate? Gate, PriceLimitStatus? Status) PriceLimit(ChargeControlMode mode, DateTimeOffset now, GridPriceTimeline? prices) =>
        PriceGate.For(LimitFor(mode), prices ?? GridPriceTimeline.Empty, now) is { } gate
            ? (gate, PriceLimitStatus.From(gate))
            : (null, null);

    /// <summary>
    /// Arms the discharge hold for a fast charge that is actually charging — keeping the pack out of
    /// the fastest charge the site can deliver is the mode's entire reason for existing, so it is armed
    /// by default and the owner never has to remember to.
    ///
    /// <para>Through <see cref="IBatteryHoldSelector"/> rather than beside it, which is the whole point:
    /// the Home Assistant switch publishes what is actually armed, so a hold armed only inside this
    /// service shows ON there while the selector still reads false — and the owner's OFF is then a
    /// <c>Set(false)</c> that changes nothing and raises no event. Arming through the switch keeps its
    /// level matching what is on screen, so turning it off is a real transition that really releases
    /// the hold. That is the §7 requirement of #119: armed by default, and the switch means something.</para>
    ///
    /// <para><b>On charging, not on mode entry</b> — the change #122 made, and it is not a nicety. A
    /// charge deferred to 04:12 is selected at 22:00, so arming at entry would lock the pack out of
    /// serving the house for six hours in which nothing is being charged at all. The owner would find a
    /// battery that sat full while the grid carried the evening, and nothing in the log saying why.</para>
    ///
    /// <para><b>And released again when the plan goes back to waiting</b>, which is the half that was
    /// missing. Refusing to arm while waiting is not enough, because the wait is not always the first
    /// thing that happens: the opening poll measures the charge rate before the car has spun up, so the
    /// first plan can read "0.4kW, 14 hours, not enough time" — not waiting — and arm, and the plan that
    /// corrects it to a deferred start arrives seconds later with the hold already on. Observed on
    /// 2026-08-28: armed 07:06:24, start deferred to 07:47 at 07:06:30, pack locked out of serving the
    /// house for 41 minutes with nothing charging. The hold has to track the charging state in both
    /// directions or it is a one-way latch that only the mode ending can clear.</para>
    ///
    /// <para>Idempotent in both directions, and that matters just as much: each fires on its transition
    /// only, so this can run every cycle without re-arming a hold the owner has deliberately switched
    /// off mid-charge. The release is guarded on <c>_fastHold</c> for the same reason
    /// <see cref="ReleaseFastHoldIfEnded"/> is — a hold this mode did not arm is not this mode's to
    /// release.</para>
    /// </summary>
    private void SetFastHoldForCharging(ChargeControlMode mode, bool waiting)
    {
        if (mode != ChargeControlMode.FastNoBattery || !_batteryHoldOptions.Enabled)
        {
            return;
        }

        if (waiting)
        {
            if (_fastHold)
            {
                _fastHold = false;
                _batteryHold.Set(false, "the FastNoBattery mode waiting for its start time");
            }

            return;
        }

        if (_fastHold)
        {
            return;
        }

        if (_chargeControlDryRun)
        {
            NoteNoHoldInDryRun(mode);
            return;
        }

        _fastHold = true;
        _batteryHold.Set(true, "the FastNoBattery mode charging");
    }

    /// <summary>
    /// Releases a fast charge's hold once that mode is no longer driving — <b>whatever</b> took it
    /// there: the owner pressed Off on any of the three surfaces, the car reached its own charge limit,
    /// the requested amount was delivered, or the car was unplugged.
    ///
    /// <para><b>Keyed on the mode, not on the ending.</b> There are half a dozen ways a fast charge
    /// stops and every one of them ends with this mode no longer selected — the session-complete path
    /// in the loop above sets it to Off itself, and the stop actions go through the mode selector. One
    /// condition covers all of them; a list of endings is how the seventh one gets missed, and the
    /// missed one leaves an armed hold on an inverter with nothing charging. It is the arrangement
    /// <see cref="ChargeControlMode.Targeted"/>'s hold already uses, one branch down.</para>
    ///
    /// <para>A hold the owner had switched on <em>before</em> the fast charge is released along with it.
    /// That is deliberate: the alternative is restoring a remembered prior value, which a restart loses
    /// anyway, and which leaves the pack locked out of serving the house with nothing charging. It is
    /// said out loud in docs/MODE_FAST_NO_BATTERY.md.</para>
    /// </summary>
    private void ReleaseFastHoldIfEnded(ChargeControlMode mode)
    {
        if (!_fastHold || mode == ChargeControlMode.FastNoBattery)
        {
            return;
        }

        _fastHold = false;
        _batteryHold.Set(false, "the FastNoBattery mode ending");
    }

    // Its own failure is logged and the poll goes on: the charge cycle has already run and must not be retried
    // or skipped over an export write.
    private async Task ApplyGridExportAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_gridExport is null)
        {
            return;
        }

        try
        {
            await _gridExport.ApplyAsync(now, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Grid export control failed; will retry on next interval.");
        }
    }

    /// <summary>
    /// Reconciles the inverter with the battery-hold switch. The command is not a stored setting and
    /// cannot be read back, so there is nothing to compare against the device — the control writes on
    /// each transition, when the target has moved enough to matter, and to renew before the armed
    /// command lapses. A failure here must not take the poll down: the hold is a preservation feature,
    /// and losing it costs battery charge, not safety.
    /// </summary>
    private async Task<BatteryHoldState> ApplyBatteryHoldAsync(
        EnergyState state,
        ChargeControlMode mode,
        TargetedChargePlan? targetedPlan,
        FastChargeProgress? fastCharge,
        bool charging,
        bool gridBridging,
        CancellationToken cancellationToken)
    {
        if (!_batteryHoldOptions.Enabled)
        {
            return default;
        }

        // Evaluated first, and not inlined into the `||` below: that would short-circuit whenever the
        // switch is on, and the fast mode's release runs *inside* AutoHold -- through the switch. A
        // mode ending while its own hold was armed would then never release it, which is the one
        // outcome this whole arrangement exists to prevent.
        var auto = AutoHold(state, mode, targetedPlan, fastCharge, charging, gridBridging);
        var hold = _batteryHold.Hold || auto;
        var expectedPvWatts = _solarForecast.GetForecastForToday()?.ExpectedPowerWattsAt(state.Timestamp);
        var target = BatteryDischargeHoldStrategy.Target(
            state, expectedPvWatts, _batteryHoldOptions.FullPackSocPercent, _batteryHoldOptions.FullPackHeadroomWatts);
        LogFullPackHeadroom(hold, target, state, expectedPvWatts);

        BatteryHoldState result;
        try
        {
            result = await _batteryDischargeControl.ApplyAsync(hold, target.ActivePowerWatts, state.Timestamp, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to apply the battery discharge hold; will retry on next interval.");
            return new BatteryHoldState(Held: false, null, null, Wrote: false);
        }

        // The one observable check available: the command register can't be read back, but the battery
        // itself can. If it is discharging while we believe the hold is armed, the hold isn't working
        // on this firmware — which is exactly what the verification phase needs to surface. Skipped in
        // dry-run, where nothing was written and a discharging battery is the expected outcome.
        //
        // Both a deadband and a dwell, and it took a bad diagnosis to learn why: see
        // ResidualDischargeWatts and HoldBreachDwell. A working hold trickles, and it takes a moment to
        // bite; only a sustained, substantial discharge is evidence of anything. The full-pack headroom
        // is discharge the target asked for, so it widens the allowance rather than counting as a breach.
        var breaching = result.Held
            && !_batteryHoldOptions.DryRun
            && state.BatteryPowerWatts < -(ResidualDischargeWatts + target.HeadroomWatts);
        if (!breaching)
        {
            _holdBreachSince = null;
        }
        else
        {
            _holdBreachSince ??= state.Timestamp;

            if (state.Timestamp - _holdBreachSince >= HoldBreachDwell)
            {
                _logger.LogWarning(
                    "Battery discharge hold is armed (target {TargetWatts}W) but the battery has been discharging at "
                    + "{BatteryPowerWatts}W for {BreachMinutes:F0} min. The power-control command may not be taking "
                    + "effect on this firmware.",
                    result.ActivePowerTargetWatts,
                    state.BatteryPowerWatts,
                    (state.Timestamp - _holdBreachSince.Value).TotalMinutes);
            }
        }

        return result;
    }

    /// <summary>
    /// Says once when the hold's target starts reaching past the PV reading because the pack is full, and
    /// once when it stops — the line a check on the Pi looks for, since the target itself moves every poll.
    /// </summary>
    private void LogFullPackHeadroom(bool hold, BatteryHoldTarget target, EnergyState state, double? expectedPvWatts)
    {
        var applied = hold && target.HeadroomWatts > 0;
        if (applied == _fullPackHeadroom)
        {
            return;
        }

        _fullPackHeadroom = applied;
        if (applied)
        {
            _logger.LogInformation(
                "Battery discharge hold reaches {HeadroomWatts:F0}W past PV: the pack is full ({SocPercent:F0}%) and PV reads "
                + "{SolarWatts:F0}W against a {HouseLoadWatts:F0}W load with {ExpectedWatts:F0}W forecast, so the target "
                + "could otherwise be what caps it.",
                target.HeadroomWatts,
                state.BatterySocPercent,
                state.SolarPowerWatts,
                state.HouseLoadPowerWatts,
                expectedPvWatts ?? 0);
        }
        else
        {
            _logger.LogInformation("Battery discharge hold no longer reaches past PV.");
        }
    }

    /// <summary>
    /// Whether the car is drawing more than the sun gives, for the two modes that promise the grid — not
    /// the pack — pays for that (#197): a grid bridge, or a live shortfall the averaged surplus has not
    /// caught up with, and then a dwell before letting go.
    ///
    /// <para><b>The live shortfall, not only the bridge.</b> The bridge is decided on the 3-minute
    /// average, so when a cloud cuts the roof from 5 kW to 1.3 kW the average stays over the charger's
    /// floor for tens of seconds and the bridge reads zero, while the inverter covers the car from the
    /// pack. On 2026-09-15 that was 25 episodes and 0.49kWh, down to -4.1 kW. The car's draw against the
    /// instantaneous surplus is known in the same cycle, before the battery reacts; arming on the battery
    /// actually discharging would always be a poll late.</para>
    ///
    /// <para><b>A dwell before release, but only while charging.</b> Released on the first poll without a
    /// bridge, the hold followed an average hovering on the floor: 22 arms and releases that day, five
    /// re-armed within 12 s, each a write to the inverter. Once the car is no longer being charged --
    /// paused, stood down, or the mode ended -- there is nothing left to keep the pack out of, and holding
    /// it would only put the house on the grid, so that releases at once.</para>
    /// </summary>
    private (bool Armed, string Why) BridgeHold(
        EnergyState state, ChargeControlMode mode, bool charging, bool gridBridging)
    {
        if (!charging)
        {
            _bridgeHoldNeededAt = null;
            return (false, $"{mode} is not charging the car");
        }

        if (gridBridging)
        {
            _bridgeHoldNeededAt = state.Timestamp;
            return (true, $"the {mode} grid bridge has started");
        }

        var shortfall = state.EvChargerPowerWatts - state.SolarSurplusPowerWatts;
        if (shortfall > _batteryHoldOptions.BridgeShortfallWatts)
        {
            _bridgeHoldNeededAt = state.Timestamp;
            return (true, Invariant($"the car is drawing {shortfall:F0}W more than the sun gives in {mode}"));
        }

        if (_bridgeHoldNeededAt is { } neededAt && state.Timestamp - neededAt < _batteryHoldOptions.BridgeReleaseDwell)
        {
            return (true, Invariant($"{mode} needed it {(state.Timestamp - neededAt).TotalSeconds:F0}s ago"));
        }

        _bridgeHoldNeededAt = null;
        return (false,
            Invariant($"{mode} has had no grid bridge and no shortfall for {_batteryHoldOptions.BridgeReleaseDwell.TotalMinutes:F0} min"));
    }

    /// <summary>
    /// Whether the selected mode wants the discharge hold armed right now, independently of the owner's
    /// manual switch — which is OR-ed with this, so a hold the owner asked for is never released by one
    /// of the modes answered here.
    ///
    /// <para><see cref="ChargeControlMode.FastNoBattery"/> is <b>not</b> here, and that is the change
    /// #119 made. It used to return true unconditionally, which made the mode's hold a floor: flipping
    /// the switch off during a fast charge moved the switch in Home Assistant, logged nothing, and left
    /// the hold armed. Its hold is now armed through the selector on mode entry and released by
    /// <see cref="ReleaseFastHoldIfEnded"/> when the mode stops driving, so for as long as it runs the
    /// owner's switch is the only input — off means off.</para>
    ///
    /// <para><see cref="ChargeControlMode.Forecasted"/> never wants it. The mode's job is to store as much
    /// of the sun as it can and import as little as it can; it pauses the car at the plan's floor by
    /// itself, so a hold could only put the house or the car on the grid in place of the pack.</para>
    ///
    /// <para><see cref="ChargeControlMode.SolarGrid"/> and <see cref="ChargeControlMode.Targeted"/> want it
    /// while the car draws more than the sun gives — see <see cref="BridgeHold"/>.</para>
    /// </summary>
    /// <summary>
    /// Says once, the first time a mode would hold the battery for its charge, that dry run does not: the
    /// line an owner looks for when the pack keeps serving the house while a mode "charges".
    /// </summary>
    private void NoteNoHoldInDryRun(ChargeControlMode mode)
    {
        if (_noHoldInDryRunNoted)
        {
            return;
        }

        _noHoldInDryRunNoted = true;
        _logger.LogInformation(
            "Battery discharge hold: the {Mode} mode does not hold the battery while charge control is in dry run, "
            + "because the car draws nothing. The hold switch still works.",
            mode);
    }

    private bool AutoHold(
        EnergyState state,
        ChargeControlMode mode,
        TargetedChargePlan? targetedPlan,
        FastChargeProgress? fastCharge,
        bool charging,
        bool gridBridging)
    {
        ReleaseFastHoldIfEnded(mode);

        // The bridge dwell belongs to the two modes that run a bridge; one left over from either must not
        // keep the hold armed when that mode is selected again later.
        if (mode is not (ChargeControlMode.SolarGrid or ChargeControlMode.Targeted))
        {
            _bridgeHoldNeededAt = null;
        }

        if (mode == ChargeControlMode.FastNoBattery)
        {
            // A deferred charge (#122) is selected hours before it runs, and holding the pack out of a
            // charge that has not started is six hours of the house on the grid for nothing. A wait for
            // low tariff (#274) is the same wait: nothing draws, and the pack locked out of serving the
            // house through a high tariff would put the house on the grid at the expensive rate. Two
            // inverter writes per tariff edge are the cheaper side of that trade by far.
            SetFastHoldForCharging(
                mode,
                waiting: fastCharge?.Plan?.IsWaitingAt(state.Timestamp) == true || _fastWaitingForPrice);

            // Nothing to add beyond that: the mode's own hold is on the switch, so returning true here
            // would put it back to being a floor and take the switch's authority away again.
            //
            // An auto-hold from whatever ran before this is dropped, though. It is not this mode's, and
            // leaving the flag set would tell the forecast mode's hysteresis it was already armed if
            // that mode came back later.
            if (_autoHold)
            {
                _logger.LogInformation(
                    "The previous mode's automatic battery discharge hold is superseded by the {Mode} mode's own.",
                    mode);
                _autoHold = false;
            }

            return false;
        }

        // In dry run nothing reaches the charger, so the car draws nothing: a hold for its charge would only
        // keep the pack from serving the house, and put the house on the grid for no charge at all. Seen on
        // the Pi on 2026-11-24: FastNoBattery in dry run held the pack for half an hour at 3.2 kW of import.
        // The owner's own switch is not a mode's hold, and still works.
        if (_chargeControlDryRun && mode is ChargeControlMode.Targeted or ChargeControlMode.SolarGrid)
        {
            NoteNoHoldInDryRun(mode);

            if (_autoHold)
            {
                _logger.LogInformation("Battery discharge hold released automatically: charge control is in dry run.");
            }

            _autoHold = false;
            return false;
        }

        if (mode == ChargeControlMode.Targeted)
        {
            // Scoped to the parts of the cycle that import, unlike the fast mode's blanket hold: the
            // rest of the time the car is running on surplus, and holding the pack there would only
            // push the house onto the grid for nothing.
            //
            // Two of them, not one. The planned grid block is the obvious case. The other is the car
            // drawing more than the sun gives outside a block -- the grid bridge, or a cloud the averaged
            // surplus has not caught up with (#197) -- which is easy to miss and expensive to get wrong:
            // without the hold the shortfall comes out of the pack and the "grid" is quietly a battery
            // loan -- the one thing this mode promises never to do.
            var inGridBlock = targetedPlan?.IsInGridBlock(state.Timestamp) == true;
            var bridge = BridgeHold(state, mode, charging, gridBridging);
            var importing = inGridBlock || bridge.Armed;

            if (importing != _autoHold)
            {
                _logger.LogInformation(
                    "Battery discharge hold {Action} automatically: {Why}.",
                    importing ? "armed" : "released",
                    inGridBlock ? $"the {mode} plan's grid top-up has started" : bridge.Why);
            }

            _autoHold = importing;
            return importing;
        }

        if (mode == ChargeControlMode.SolarGrid)
        {
            // The targeted mode's rule without the planned block: this mode plans no import, so the car
            // drawing more than the sun gives is the only time the pack would otherwise fund it.
            // Everywhere else the car is on surplus, and holding the pack there would only push the
            // house onto the grid.
            var bridge = BridgeHold(state, mode, charging, gridBridging);

            if (bridge.Armed != _autoHold)
            {
                _logger.LogInformation(
                    "Battery discharge hold {Action} automatically: {Why}.",
                    bridge.Armed ? "armed" : "released",
                    bridge.Why);
            }

            _autoHold = bridge.Armed;
            return bridge.Armed;
        }

        // Everything else, Forecasted included, never holds the pack. Forecasted is there to put the sun
        // into the batteries and keep the grid out; it already stops the car at its own floor, so a hold
        // there could only ever swap pack for grid. On 2026-10-17 it kept the pack out of the house all
        // day: paused car, pack at 84%, an oven on, and 2 kW from the grid.
        if (_autoHold)
        {
            _logger.LogInformation("Battery discharge hold released automatically: mode is now {Mode}.", mode);
        }

        _autoHold = false;
        return false;
    }

    /// <summary>
    /// What the forecast expected the roof to be making right now, to sit beside the measured figure.
    /// Zero rather than null when nothing covers this instant — no forecast fetched, the provider
    /// down, or past the horizon — so the pair always charts. The session store keeps its own
    /// nullable copy of the same lookup, because there "no forecast" and "forecast said zero" are
    /// different facts worth telling apart after the event.
    /// </summary>
    private double ForecastSolarPowerWatts(DateTimeOffset at) =>
        Math.Max(0, _solarForecast.GetForecastForToday()?.ExpectedPowerWattsAt(at) ?? 0);

    /// <summary>
    /// Tomorrow's forecast production, purely so a shortfall today can be read with the context of
    /// whether waiting a day is worth it. Free: it is in the same Solcast response as today's.
    /// </summary>
    private double? TomorrowForecastWattHours(DateTimeOffset now)
    {
        var zone = _timeProvider.LocalTimeZone;
        var localMidnight = TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(1);
        var start = new DateTimeOffset(localMidnight, zone.GetUtcOffset(localMidnight));

        var forecast = _solarForecast.GetForecast(start, start.AddDays(1));
        return forecast?.Periods.Count > 0 ? forecast.ExpectedEnergyWattHours : null;
    }

    // Logs actual solar generation against what Solcast forecast for this moment, plus their
    // delta (actual minus forecast: positive = producing more than predicted). The forecast comes
    // from the locally cached forecast and is null until the first successful fetch completes;
    // the day's overall shape is logged once per refresh inside the forecast service, not here.
    private void LogSolarActualVsForecast(EnergyState state)
    {
        var forecastNow = _solarForecast.GetForecastForToday()?.ExpectedPowerWattsAt(state.Timestamp);

        if (forecastNow is null)
        {
            _logger.LogInformation(
                "Solar: Actual={SolarPowerWatts:F0}W Forecast=n/a Delta=n/a",
                state.SolarPowerWatts);
            return;
        }

        _logger.LogInformation(
            "Solar: Actual={SolarPowerWatts:F0}W Forecast={ForecastPowerWatts:F0}W Delta={SolarDeltaWatts:F0}W",
            state.SolarPowerWatts,
            forecastNow.Value,
            state.SolarPowerWatts - forecastNow.Value);
    }
}
