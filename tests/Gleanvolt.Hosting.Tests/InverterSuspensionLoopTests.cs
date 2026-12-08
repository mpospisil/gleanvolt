using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Hosting.Chargers;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Fast;
using Gleanvolt.Hosting.Forecasting;
using Gleanvolt.Hosting.Inverters;
using Gleanvolt.Hosting.Resume;
using Gleanvolt.Hosting.Targeting;
using Gleanvolt.Devices;
using Gleanvolt.Tests;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// An inverter Gleanvolt can't read, through the real poll loop: no reading at all, so no cycle. A short outage
/// changes nothing, a long one suspends the mode and releases the battery hold, and readings coming back resume it.
/// </summary>
public sealed class InverterSuspensionLoopTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"inverter-suspension-{Guid.NewGuid():N}");

    private string ModePath => Path.Combine(_directory, "charge-mode.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task An_outage_shorter_than_the_grace_period_changes_nothing()
    {
        var run = new Run(ModePath);
        run.Mode.Set(ChargeControlMode.FastNoBattery, "test");

        await run.RunAsync(
            Charging(Now), NoInverter(Now.AddSeconds(30)), NoInverter(Now.AddSeconds(90)), Charging(Now.AddMinutes(2)));

        Assert.Equal(ChargeControlMode.FastNoBattery, run.Mode.Mode);
        Assert.DoesNotContain(run.Statuses, status => status.State == ChargeControlState.Suspended || status.SuspendedSince is not null);
        Assert.DoesNotContain(false, run.Hold.Applied);
        Assert.Empty(run.Charger.ModeWrites);
    }

    [Fact]
    public async Task A_long_outage_suspends_the_mode_releases_the_hold_and_the_inverter_coming_back_resumes_it()
    {
        var run = new Run(ModePath);
        run.Mode.Set(ChargeControlMode.FastNoBattery, "test");

        await run.RunAsync(
            Charging(Now),
            NoInverter(Now.AddMinutes(1)),
            NoInverter(Now.AddMinutes(2)),
            NoInverter(Now.AddMinutes(3)),
            Charging(Now.AddMinutes(4)),
            Charging(Now.AddMinutes(5)));

        var suspended = Assert.Single(run.Statuses, status => status.State == ChargeControlState.Suspended);
        Assert.Equal(ChargeControlMode.FastNoBattery, suspended.Mode);
        Assert.Equal(Now.AddMinutes(3), suspended.SuspendedSince);
        Assert.Equal(InverterAvailabilityState.Error, suspended.Inverter!.State);
        Assert.Equal(Now.AddMinutes(1), suspended.Inverter.Since);
        Assert.Contains("did not answer", suspended.Inverter.Reason);

        // The hold was released on the inverter when the mode was suspended.
        Assert.Contains(false, run.Hold.Applied);

        var resumed = Assert.Single(run.Charger.ModeWrites);
        Assert.Contains("inverter being available again", resumed.Reason);
        Assert.Equal(ChargeControlMode.FastNoBattery, run.Mode.Mode);
        Assert.Null(run.Statuses[^1].SuspendedSince);
        Assert.True(run.Statuses[^1].Inverter!.Available);
        Assert.Equal(ChargeControlState.Charging, run.Statuses[^1].State);
    }

    [Fact]
    public async Task A_hold_release_that_fails_during_the_outage_does_not_stop_the_loop()
    {
        var run = new Run(ModePath);
        run.Mode.Set(ChargeControlMode.FastNoBattery, "test");
        run.Hold.FailReleases = true;

        await run.RunAsync(
            Charging(Now), NoInverter(Now.AddMinutes(1)), NoInverter(Now.AddMinutes(3)), Charging(Now.AddMinutes(4)), Charging(Now.AddMinutes(5)));

        Assert.Contains(run.Statuses, status => status.State == ChargeControlState.Suspended);
        Assert.Equal(ChargeControlState.Charging, run.Statuses[^1].State);
    }

    [Fact]
    public async Task A_restart_resume_waits_for_the_plugin_and_lands_when_readings_arrive()
    {
        var file = new ChargeModeFile(ModePath, NullLogger<ChargeModeFile>.Instance);
        file.Track(new SavedChargeMode(ChargeControlMode.FastNoBattery, Now.AddMinutes(-1)));
        var run = new Run(ModePath) { ModeFile = new ChargeModeFile(ModePath, NullLogger<ChargeModeFile>.Instance) };

        // The plugin attaches a few seconds after Gleanvolt starts.
        await run.RunAsync(NoInverter(Now), NoInverter(Now.AddSeconds(5)), Charging(Now.AddSeconds(10)), Charging(Now.AddSeconds(15)));

        Assert.DoesNotContain(run.Statuses, status => status.SuspendedSince is not null);
        Assert.Equal(ChargeControlMode.FastNoBattery, run.Mode.Mode);
        Assert.Single(run.Charger.ModeWrites);
    }

    [Fact]
    public async Task While_the_inverter_is_unavailable_no_mode_starts()
    {
        var run = new Run(ModePath);
        await run.RunAsync(NoInverter(Now), NoInverter(Now.AddMinutes(3)));

        var result = await run.Actions!.StartAsync(ChargeControlMode.Solar, "test");

        Assert.False(result.Succeeded);
        Assert.Contains("inverter", result.Message);
        Assert.Equal("Action.InverterUnavailable", result.MessagePhrase!.Key);
        Assert.Equal(ChargeControlMode.Off, run.Mode.Mode);
        Assert.Empty(run.Charger.ModeWrites);
    }

    [Fact]
    public async Task A_suspended_mode_switched_off_does_not_resume()
    {
        var run = new Run(ModePath);
        run.Mode.Set(ChargeControlMode.FastNoBattery, "test");
        run.AfterPoll = status =>
        {
            if (status.SuspendedSince is not null)
            {
                run.Mode.Set(ChargeControlMode.Off, "test");
            }
        };

        await run.RunAsync(Charging(Now), NoInverter(Now.AddMinutes(1)), NoInverter(Now.AddMinutes(3)), Charging(Now.AddMinutes(4)));

        Assert.Equal(ChargeControlMode.Off, run.Mode.Mode);
        Assert.Empty(run.Charger.ModeWrites);
    }

    [Fact]
    public async Task Without_any_reading_since_the_start_no_status_is_published_but_the_inverter_is_unavailable()
    {
        // A status carries readings: one made up of zeros would reach Home Assistant and the history as a real sample.
        var run = new Run(ModePath);

        await run.RunAsync(NoInverter(Now), NoInverter(Now.AddMinutes(3)));

        Assert.Empty(run.Statuses);
        Assert.Equal(InverterAvailabilityState.Error, run.Inverter!.Current.State);
    }

    [Fact]
    public async Task A_restart_resume_waits_for_an_inverter_that_is_back_only_after_the_resume_window()
    {
        var file = new ChargeModeFile(ModePath, NullLogger<ChargeModeFile>.Instance);
        file.Track(new SavedChargeMode(ChargeControlMode.FastNoBattery, Now.AddMinutes(-1)));
        var run = new Run(ModePath) { ModeFile = new ChargeModeFile(ModePath, NullLogger<ChargeModeFile>.Instance) };

        await run.RunAsync(
            NoInverter(Now),
            NoInverter(Now.AddMinutes(5)),
            NoInverter(Now.AddMinutes(11)),
            NoInverter(Now.AddMinutes(20)),
            Charging(Now.AddMinutes(25)),
            Charging(Now.AddMinutes(26)));

        Assert.Equal(ChargeControlMode.FastNoBattery, run.Mode.Mode);
        Assert.Single(run.Charger.ModeWrites);
    }

    private static Poll Charging(DateTimeOffset at) =>
        new(at, new EnergyState(at, BatterySocPercent: 60, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 11_040,
            EvChargerStatus.Charging, EvChargerPowerWatts: 11_040));

    // A poll whose inverter read failed: no state at all.
    private static Poll NoInverter(DateTimeOffset at) => new(at, null);

    internal sealed record Poll(DateTimeOffset At, EnergyState? State);

    internal sealed class FailingHold : IBatteryDischargeControl
    {
        public List<bool> Applied { get; } = [];

        public bool FailReleases { get; set; }

        public Task<BatteryHoldState> ApplyAsync(
            bool hold, double activePowerTargetWatts, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            Applied.Add(hold);
            if (!hold && FailReleases)
            {
                throw new InverterNotConnectedException("Could not release the battery: no inverter plugin is connected to Gleanvolt.");
            }

            return Task.FromResult(new BatteryHoldState(hold, hold ? activePowerTargetWatts : null, hold ? now : null, Wrote: true));
        }
    }

    /// <summary>One process lifetime, with the inverter's availability.</summary>
    private sealed class Run(string modePath)
    {
        public FakeEvChargerControl Charger { get; } = new();

        public ChargeControlModeSelector Mode { get; } = new(ChargeControlMode.Off, NullLogger<ChargeControlModeSelector>.Instance);

        public FastChargeSelector FastSelector { get; } = new(NullLogger<FastChargeSelector>.Instance);

        public TargetedChargeSelector TargetedSelector { get; } = new(NullLogger<TargetedChargeSelector>.Instance);

        public FailingHold Hold { get; } = new();

        public InverterAvailabilityMonitor? Inverter { get; private set; }

        public ChargeModeFile? ModeFile { get; init; }

        public ChargeActions? Actions { get; private set; }

        public List<ChargeControlStatus> Statuses { get; } = [];

        public Action<ChargeControlStatus>? AfterPoll { get; set; }

        public async Task RunAsync(params Poll[] polls)
        {
            var chargeControl = new ChargeControlOptions
            {
                Phases = 3,
                MaxChargingCurrentAmps = 16,
                PauseCurrentAmps = 0,
                CompletionDwell = TimeSpan.FromMinutes(2),
                CompletionPowerThresholdWatts = 200,
            };

            var power = new ChargePowerConverter(chargeControl.NominalVoltage, chargeControl.Phases);
            var forecast = new NoForecastService();
            var clock = new Clock { Now = polls[0].At };
            var reader = new PollReader(clock, polls);
            var monitor = new ChargerAvailabilityMonitor(
                clock, TimeSpan.FromMinutes(2), () => null, NullLogger<ChargerAvailabilityMonitor>.Instance);
            var inverter = new InverterAvailabilityMonitor(
                clock, TimeSpan.FromMinutes(2), () => null, NullLogger<InverterAvailabilityMonitor>.Instance);
            Inverter = inverter;
            var fastController = new FastChargingController(chargeControl.MaxChargingCurrentAmps, chargeControl.CompletionDwell);
            var forecastOptions = Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 });

            var coordinator = new ChargingControlCoordinator(
                new Dictionary<ChargeControlMode, IChargingController>
                {
                    [ChargeControlMode.FastNoBattery] = fastController,
                    [ChargeControlMode.Solar] = fastController,
                    [ChargeControlMode.Targeted] = new TargetedChargingController(
                        power,
                        new TargetedChargingOptions(
                            MinChargingCurrentAmps: chargeControl.MinChargingCurrentAmps,
                            MaxChargingCurrentAmps: chargeControl.MaxChargingCurrentAmps,
                            CurrentStepAmps: chargeControl.CurrentStepAmps,
                            ResumeHysteresisWatts: chargeControl.ResumeHysteresisWatts,
                            MinRunTime: TimeSpan.FromMinutes(10),
                            MinPauseTime: TimeSpan.FromMinutes(15),
                            CompletionDwell: chargeControl.CompletionDwell,
                            GridBridge: new TargetedChargeOptions().GridBridge,
                            MinBridgeSurplusWatts: 0)),
                },
                Charger,
                new SurplusMovingAverage(TimeSpan.FromMinutes(3)),
                pauseCurrentAmps: chargeControl.PauseCurrentAmps,
                idlePowerThresholdWatts: chargeControl.CompletionPowerThresholdWatts,
                NullLogger<ChargingControlCoordinator>.Instance,
                clock);

            var dayPlan = new DayPlanProvider(
                forecast, forecastOptions, Options.Create(chargeControl), power, NullLogger<DayPlanProvider>.Instance, timeProvider: clock);

            var status = new ChargeControlStatusHolder();
            status.Updated += snapshot =>
            {
                Statuses.Add(snapshot);
                AfterPoll?.Invoke(snapshot);
            };

            var service = new PollingService(
                reader,
                forecast,
                coordinator,
                dayPlan,
                TargetedCharge.Provider(forecast, dayPlan, power, chargeControl, forecastOptions, TargetedSelector),
                FastCharge.Provider(FastSelector, chargeControl, timeProvider: clock),
                Mode,
                Actions = new ChargeActions(Charger, Mode, fastController, NullLogger<ChargeActions>.Instance, monitor, inverter),
                new BatteryHoldSelector(initialHold: false, NullLogger<BatteryHoldSelector>.Instance),
                Hold,
                status,
                power,
                Options.Create(new ControllerOptions { PollIntervalSeconds = 0 }),
                Options.Create(chargeControl),
                Options.Create(new BatteryHoldOptions { Enabled = true, DryRun = true }),
                forecastOptions,
                NullLogger<PollingService>.Instance,
                clock,
                modeFile: ModeFile ?? new ChargeModeFile(modePath, NullLogger<ChargeModeFile>.Instance),
                charger: monitor,
                inverter: inverter);

            await service.StartAsync(CancellationToken.None);
            await reader.Exhausted.WaitAsync(TimeSpan.FromSeconds(10));
            await service.StopAsync(CancellationToken.None);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    // The scripted polls, moving the clock to each; a poll without a state is an inverter that didn't answer.
    private sealed class PollReader(Clock clock, params Poll[] polls) : IEnergyStateReader
    {
        private readonly Queue<Poll> _polls = new(polls);
        private readonly TaskCompletionSource _exhausted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Exhausted => _exhausted.Task;

        public async Task<EnergyState> ReadAsync(CancellationToken cancellationToken = default)
        {
            if (_polls.TryDequeue(out var poll))
            {
                clock.Now = poll.At;
                return poll.State ?? throw new TimeoutException("The inverter plugin did not answer a read within 5 s.");
            }

            _exhausted.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("unreachable");
        }
    }
}
