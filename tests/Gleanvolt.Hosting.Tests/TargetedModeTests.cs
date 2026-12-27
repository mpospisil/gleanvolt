using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Forecasting;
using Gleanvolt.Hosting.Targeting;
using Gleanvolt.Devices;
using Gleanvolt.Tests;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The targeted mode end to end through the poll loop. Its headline behaviour — plan backwards, put
/// the import under the sun (or start it at once when there is none), arm the hold only while
/// importing, then end itself — is spread across the planner, the controller, the provider and the
/// polling service, and only the assembly of the four is worth trusting.
///
/// <para>Most of these run with no forecast at all, which is the mode's grid-only degradation and also
/// the only way to make the arithmetic exact: the charger's 11.04 kW ceiling and the clock, nothing
/// else. The one that needs a forecast says so.</para>
/// </summary>
public class TargetedModeTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 8, 22, 0, 0, TimeSpan.Zero);

    // 16A x 230V x 3 phases: every energy figure below is this against a stretch of clock.
    private const double MaxPowerWatts = 11_040;

    private readonly FakeEvChargerControl _charger = new();
    private readonly FakeBatteryDischargeControl _inverter = new();
    private readonly ChargeControlModeSelector _mode =
        new(ChargeControlMode.Targeted, NullLogger<ChargeControlModeSelector>.Instance);
    private readonly BatteryHoldSelector _manualHold =
        new(initialHold: false, NullLogger<BatteryHoldSelector>.Instance);
    private readonly TargetedChargeSelector _target = new(NullLogger<TargetedChargeSelector>.Instance);
    private readonly ChargeControlStatusHolder _status = new();

    private List<(int Active, int Target, string Reason)> _writes = [];

    private int? LastTarget => _writes.Count == 0 ? null : _writes[^1].Target;

    [Fact]
    public async Task WithNoTimeToSpare_ItChargesAtTheMaximumAndArmsTheHold()
    {
        // 25kWh in two hours is more than the charger can deliver however the plan is arranged.
        Request(25_000, Now.AddHours(2));

        await RunAsync(Drawing(Now, 0), Drawing(Now.AddMinutes(1), MaxPowerWatts));

        Assert.All(_writes, w => Assert.Equal(16, w.Target));
        Assert.All(_inverter.Applied, hold => Assert.True(hold));
        Assert.Equal(ChargeControlMode.Targeted, _mode.Mode);
    }

    [Fact]
    public async Task WithNoSunInTheWindowToWaitFor_TheImportStartsAtOnce()
    {
        // 2kWh needs about eleven minutes of the six hours available. There is no forecast, so nothing
        // in those six hours could ever make the import unnecessary: holding it back until 03:00 would
        // buy exactly the same 2kWh, eight hours later, with no slack left behind it.
        Request(2_000, Now.AddHours(6));

        await RunAsync(Drawing(Now, 0), Drawing(Now.AddMinutes(1), MaxPowerWatts));

        // Not 16A any more: the pace is 2kWh over six hours, far under the charger's floor, so it runs
        // at the 6A floor instead of emptying the request in eleven minutes at full power.
        Assert.All(_writes, w => Assert.Equal(6, w.Target));
        Assert.All(_inverter.Applied, hold => Assert.True(hold));
        Assert.Contains("hold the 6A floor", _writes[0].Reason);
    }

    [Fact]
    public async Task WithWeakSunComingLater_ItWaitsInTheDarkInsteadOfImporting()
    {
        // The requirement, stated by the owner: activate at 02:00 for 15kWh by 17:00 and charging must
        // start when there is sun, not before. Here the whole target is 1.5kWh and the window holds a
        // weak 4kW half-hour an hour out -- under the charger's floor, but carrying enough energy to
        // cover the target once the grid tops it up to the floor.
        //
        // So nothing is owed to the grid, and nothing should be bought in the dark. The regression this
        // guards is a look-ahead that only counted sun able to run the charger unaided: it scored this
        // window at zero, and imported from the first poll.
        var sunFrom = Now.AddHours(1);
        Request(1_500, Now.AddHours(2));

        await RunAsync(
            new WeakSunForecastService(sunFrom, watts: 4_000),
            Drawing(Now, 0, socPercent: 100),
            Drawing(Now.AddMinutes(20), 0, socPercent: 100));

        // Waiting an hour for that sun stands the charger down rather than holding it at 0A, which this
        // wallbox abandons after about seven minutes (#280).
        Assert.All(_writes, w => Assert.Equal(0, w.Target));
        Assert.All(_inverter.Applied, hold => Assert.False(hold));
        Assert.Equal(SolaxMode.Stop, _charger.ModeWrites[^1].Mode);
        Assert.Contains("Waiting for sun", _charger.ModeWrites[^1].Reason);
    }

    [Fact]
    public async Task ASurplusUnderTheChargersFloor_IsBridgedFromTheGrid_WithTheHoldArmed()
    {
        // The live half of the same problem. 3.5kW of real surplus charges nothing on its own -- the
        // 6A floor is 4.14kW -- so without a bridge it is exported and the plan buys the whole 4.14kW
        // back later. Bridging pays only the 640W gap.
        //
        // The hold is the half that is easy to miss: we have just commanded 6A against a surplus that
        // cannot carry it, so unless the pack is locked out it, not the grid, quietly funds the bridge.
        var sunFrom = Now.AddHours(1);
        Request(1_500, Now.AddHours(2));

        await RunAsync(
            new WeakSunForecastService(sunFrom, watts: 3_000),
            Exporting(Now, surplusWatts: 3_500),                        // dwell unexpired: still waiting
            Exporting(Now.AddMinutes(20), surplusWatts: 3_500));        // bridged

        // 3.5kW of surplus under a 4.14kW floor: the charger is held at the floor and the grid funds the
        // ~640W difference, from the first poll. The restart dwell does not defer it -- a pace is the
        // deadline asking, not us choosing to start.
        Assert.All(_writes, w => Assert.Equal(6, w.Target));

        // And the pack is held out of what the grid is paying for, throughout.
        Assert.All(_inverter.Applied, hold => Assert.True(hold));
    }

    [Fact]
    public async Task ACloudTheAverageHasNotCaughtUp_ArmsTheHoldOutsideTheGridBlock()
    {
        // #197, the targeted half. Charging on real sun outside any grid block -- the forecast covers the
        // whole 0.5kWh, so the plan imports nothing -- a cloud leaves the car drawing more than the roof
        // gives while the 3-minute average still covers it. The pack must not fund that gap any more
        // than it funds a bridge.
        var sunFrom = Now.AddHours(1);
        Request(500, Now.AddHours(2));

        await RunAsync(
            new WeakSunForecastService(sunFrom, watts: 3_000),
            Exporting(Now, surplusWatts: 6_000),
            OnTheSun(Now.AddMinutes(20), surplusWatts: 6_000, evWatts: 5_520),
            OnTheSun(Now.AddMinutes(20).AddSeconds(30), surplusWatts: 6_000, evWatts: 5_520),
            OnTheSun(Now.AddMinutes(21), surplusWatts: 6_000, evWatts: 5_520),
            OnTheSun(Now.AddMinutes(21).AddSeconds(8), surplusWatts: 1_000, evWatts: 5_520));

        // No planned import to arm it, and nothing armed until the cloud: the average (4.75kW) still
        // charges without a bridge, so the live shortfall is the only thing that can.
        Assert.False(_status.Current!.TargetedPlan!.IsInGridBlock(Now.AddMinutes(21).AddSeconds(8)));
        Assert.Equal([false, false, false, false, true], _inverter.Applied);
    }

    // A car drawing evWatts while the roof exports the stated surplus over a 300W house, on a full pack.
    private static EnergyState OnTheSun(DateTimeOffset at, double surplusWatts, double evWatts) =>
        new(at, BatterySocPercent: 100, BatteryPowerWatts: 0, SolarPowerWatts: surplusWatts + 300,
            GridPowerWatts: evWatts - surplusWatts, EvChargerStatus.Charging, EvChargerPowerWatts: evWatts);

    [Fact]
    public async Task WhenTheTargetIsMetTheModeReturnsItselfToOffAndTheHoldIsReleased()
    {
        // A car already drawing when the request is made. There is no forecast, so the import starts
        // at once and simply runs until the measured delivery crosses the target.
        Request(1_500, Now.AddMinutes(10));

        await RunAsync(
            Drawing(Now, MaxPowerWatts),
            Drawing(Now.AddMinutes(4), MaxPowerWatts),
            Drawing(Now.AddMinutes(8), MaxPowerWatts),
            Drawing(Now.AddMinutes(8.5), MaxPowerWatts));

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.Equal(0, LastTarget);
        Assert.Contains("Target reached", _writes[^1].Reason);
        Assert.False(_inverter.Applied[^1]);

        // #89: the same end state the Off button leaves -- stopped, not idling in Fast at the pause
        // current, which the car would happily start drawing from again.
        Assert.Equal(SolaxMode.Stop, Assert.Single(_charger.ModeWrites).Mode);
    }

    [Fact]
    public async Task TheModeIsHarmlessUntilSomethingIsAskedOfIt()
    {
        await RunAsync(Drawing(Now, 0), Drawing(Now.AddMinutes(1), 0));

        // Nothing charges and nothing ends: the charger is stood down until a target is set, since nobody
        // knows how long that will take.
        Assert.Null(LastTarget);
        Assert.Equal(SolaxMode.Stop, _charger.ModeWrites[^1].Mode);
        Assert.Contains("No target set", _charger.ModeWrites[^1].Reason);
        Assert.Equal(ChargeControlMode.Targeted, _mode.Mode);
        Assert.Null(_status.Current?.TargetedPlan);
    }

    [Fact]
    public async Task ThePlanIsPublishedInTheStatusOnlyWhileThisModeIsDriving()
    {
        Request(3_000, Now.AddHours(2));

        await RunAsync(Drawing(Now, 0));
        Assert.NotNull(_status.Current?.TargetedPlan);

        _mode.Set(ChargeControlMode.Solar, "test");
        await RunAsync(Drawing(Now.AddMinutes(1), 0));

        // The request is still there and still being metered; it just isn't what is driving the
        // charger, so nothing downstream may read it as the current target.
        Assert.Null(_status.Current?.TargetedPlan);
        Assert.NotNull(_target.Request);
    }

    [Fact]
    public async Task PastTheDeparture_TheModeEndsItselfInsteadOfTakingTheCycleDown()
    {
        // Regression (2026-08-21, live): past the departure the provider asked the forecast for a
        // window running backwards, ForPeriod rejected it, and the exception escaped the poll cycle
        // before charge control ran. The mode could not notice its own deadline, so a met target went
        // on charging at 16A for 23 minutes until it was stopped by hand.
        //
        // A real forecast, unlike the rest of this class: the throw was in ForPeriod, so a service
        // that answers null cannot reproduce it.
        Request(1_500, Now.AddMinutes(10));

        await RunAsync(
            forecast: new StubForecastService(Now),
            Drawing(Now.AddMinutes(11), 0),
            Drawing(Now.AddMinutes(12), 0));

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.Equal(0, LastTarget);
        Assert.Contains("has passed", _writes[^1].Reason);
    }

    private void Request(double energyWh, DateTimeOffset departBy) =>
        _target.Set(new TargetedChargeRequest(energyWh, departBy, Now), "test");

    // Drives the real poll loop over a scripted telemetry sequence, then stops it. The service parks on
    // the reader once the script runs out, so exactly these polls happen -- no timing assumptions.
    [Fact]
    public async Task ARunningChargeThatLosesItsLowPriceWaitsInsteadOfBuying()
    {
        // #583: a request on at the tariff's low price, and import changed to spot while it runs. There is nothing left
        // to compare with, which read as no limit at all, so the car went on charging at any price.
        _editor = new GridPriceTimelineSourceTests.Editor
        {
            Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m },
        };
        var now = Now;
        _prices = new CheapUntilSpot(_editor, now.AddMinutes(10));
        _target.Set(
            new TargetedChargeRequest(60_000, now.AddHours(6), now) { Constraints = TargetedChargeConstraints.Of(false, new ChargePriceLimit(true, null)) },
            "test");

        await RunAsync(Drawing(now, MaxPowerWatts), Drawing(now.AddMinutes(1), MaxPowerWatts));
        Assert.Empty(_charger.ModeWrites);
        Assert.False(_status.Current!.PriceLimit!.Waiting);

        await RunAsync(Drawing(now.AddMinutes(11), MaxPowerWatts), Drawing(now.AddMinutes(12), MaxPowerWatts));

        Assert.Equal(SolaxMode.Stop, _charger.ModeWrites[^1].Mode);
        Assert.Contains("No price limit is set", _charger.ModeWrites[^1].Reason);
        Assert.Equal((true, PriceGateReason.NoLimit, null), (_status.Current!.PriceLimit!.Waiting, _status.Current.PriceLimit.Reason, _status.Current.PriceLimit.LimitPerKwh));
        Assert.Equal(ChargeControlMode.Targeted, _mode.Mode);
    }

    // Low-price electricity at every hour, and import priced by a plugin from the given instant.
    private sealed class CheapUntilSpot(GridPriceTimelineSourceTests.Editor editor, DateTimeOffset spotFrom) : IGridPriceTimelineSource
    {
        public Task<GridPriceTimeline> GetAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
        {
            if (from >= spotFrom)
            {
                editor.Settings = editor.Settings with { ImportPricing = GridPricing.Spot };
            }

            return Task.FromResult(new GridPriceTimeline([new ResolvedGridPrice(from.AddHours(-1), to, "CZK", 2.10m, null, null, null)]));
        }
    }

    private GridPriceTimelineSourceTests.Editor? _editor;
    private IGridPriceTimelineSource? _prices;

    private Task RunAsync(params EnergyState[] states) => RunAsync(new NoForecastService(), states);

    private async Task RunAsync(ISolarForecastService forecast, params EnergyState[] states)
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
        var forecastOptions = Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 });

        var coordinator = new ChargingControlCoordinator(
            new Dictionary<ChargeControlMode, IChargingController>
            {
                [ChargeControlMode.Targeted] = new TargetedChargingController(
                    power,
                    new TargetedChargingOptions(
                        MinChargingCurrentAmps: chargeControl.MinChargingCurrentAmps,
                        MaxChargingCurrentAmps: chargeControl.MaxChargingCurrentAmps,
                        CurrentStepAmps: chargeControl.CurrentStepAmps,
                        ResumeHysteresisWatts: chargeControl.ResumeHysteresisWatts,
                        MinRunTime: TimeSpan.FromMinutes(10),
                        MinPauseTime: TimeSpan.FromMinutes(15),
                        CompletionDwell: chargeControl.CompletionDwell)),
                [ChargeControlMode.Solar] = new LiveSolarChargingController(power, 6, 16, 1, 200, 95, 90, TimeSpan.FromMinutes(2)),
            },
            _charger,
            new SurplusMovingAverage(TimeSpan.FromMinutes(3)),
            pauseCurrentAmps: chargeControl.PauseCurrentAmps,
            idlePowerThresholdWatts: chargeControl.CompletionPowerThresholdWatts,
            NullLogger<ChargingControlCoordinator>.Instance);

        var dayPlan = new DayPlanProvider(
            forecast,
            forecastOptions,
            Options.Create(chargeControl),
            power,
            NullLogger<DayPlanProvider>.Instance);

        var reader = new ScriptedEnergyStateReader(states);
        var service = new PollingService(
            reader,
            forecast,
            coordinator,
            dayPlan,
            TargetedCharge.Provider(
                forecast, dayPlan, power, chargeControl, forecastOptions, _target,
                // No margin, so the arithmetic in these tests is the clock and the ceiling alone.
                new TargetedChargeOptions { SafetyMargin = TimeSpan.Zero },
                tariffEditor: _editor),
            FastCharge.Provider(),
            _mode,
            // The real actions over the fake charger: a mode that ends itself has to stop the charger
            // exactly as the Off button does, and that is the code path it goes through.
            new ChargeActions(_charger, _mode, new FastChargingController(16, TimeSpan.FromMinutes(2)), NullLogger<ChargeActions>.Instance),
            _manualHold,
            _inverter,
            _status,
            power,
            Options.Create(new ControllerOptions { PollIntervalSeconds = 0 }),
            Options.Create(chargeControl),
            Options.Create(new BatteryHoldOptions { Enabled = true, DryRun = true }),
            forecastOptions,
            NullLogger<PollingService>.Instance,
            prices: _prices);

        await service.StartAsync(CancellationToken.None);
        await reader.Exhausted.WaitAsync(TimeSpan.FromSeconds(10));
        _writes = [.. _charger.CurrentWrites];
        await service.StopAsync(CancellationToken.None);
    }

    // A plugged-in car taking the stated power. SOC is high enough that the home battery's booking
    // never enters into it — these tests are about the clock, not the pack — and the forecast-driven
    // one pins it at 100% so the pack books nothing at all out of the surplus being placed under.
    private static EnergyState Drawing(DateTimeOffset at, double evWatts, double socPercent = 90) =>
        new(at, socPercent, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: evWatts + 300,
            EvChargerStatus.Charging, EvChargerPowerWatts: evWatts);

    // A plugged-in car taking nothing while the roof exports. Surplus is Solar - OtherLoads, and
    // OtherLoads is PV + Grid - EV - Battery, so exporting exactly the stated figure over a 300W house
    // is what makes the surplus that figure. A full pack, so none of it is booked by the battery.
    private static EnergyState Exporting(DateTimeOffset at, double surplusWatts) =>
        new(at, BatterySocPercent: 100, BatteryPowerWatts: 0, SolarPowerWatts: surplusWatts + 300,
            GridPowerWatts: -surplusWatts, EvChargerStatus.Charging, EvChargerPowerWatts: 0);
}

/// <summary>
/// A forecast that answers from real <see cref="SolarForecast"/> periods, so <c>ForPeriod</c>'s own
/// argument checking is in play — which is where the poll loop was thrown from.
/// </summary>
internal sealed class StubForecastService(DateTimeOffset from) : ISolarForecastService
{
    private readonly SolarForecast _forecast = new(
        from,
        [new SolarForecastPeriod(from.AddMinutes(30), TimeSpan.FromMinutes(30), EstimatedPowerWatts: 0)]);

    public SolarForecast? GetForecastForToday() => _forecast;

    public SolarForecast? GetForecast(DateTimeOffset from, DateTimeOffset to) => _forecast.ForPeriod(from, to);

    public SolarForecast? GetDayForecast(DateOnly localDate) => _forecast;
}

/// <summary>
/// A window with one weak sunny half-hour an hour into it: enough surplus to be worth importing under,
/// not enough to clear the charger's 6 A minimum on its own.
/// </summary>
internal sealed class WeakSunForecastService(DateTimeOffset sunFrom, double watts) : ISolarForecastService
{
    private readonly SolarForecast _forecast = new(
        sunFrom,
        [new SolarForecastPeriod(sunFrom.AddMinutes(30), TimeSpan.FromMinutes(30), watts)]);

    public SolarForecast? GetForecastForToday() => _forecast;

    public SolarForecast? GetForecast(DateTimeOffset from, DateTimeOffset to) => _forecast.ForPeriod(from, to);

    public SolarForecast? GetDayForecast(DateOnly localDate) => _forecast;
}


/// <summary>The forecast band the pace is planned on — see <see cref="TargetedChargeOptions.PaceConfidence"/>.</summary>
public class TargetedPaceConfidenceTests
{
    [Fact]
    public void ThePaceIsPlannedOnTheLikelyDayNotThePessimisticOne()
    {
        // Measured on 2026-08-27: planning the pace on P10 called 3.4kWh of solar for a window that went
        // on to deliver 11.98kWh. The pace is (need - sun ahead) / time left, so under-calling the sun
        // overstates the deficit, and the car imported hard from the first minute against a day that was
        // about to cover it.
        Assert.Equal(ForecastConfidence.P50, new TargetedChargeOptions().PaceConfidence);
    }

    [Fact]
    public void TheForecastDrivenModeKeepsItsOwnPessimism()
    {
        // Deliberately untouched: that mode rations the car to whatever the day offers and promises
        // nothing, so erring low costs it nothing.
        Assert.Equal(ForecastConfidence.P10, new ForecastChargeOptions().ForecastConfidence);
    }
}
