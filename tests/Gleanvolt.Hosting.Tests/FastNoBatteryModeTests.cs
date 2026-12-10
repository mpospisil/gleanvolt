using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Fast;
using Gleanvolt.Hosting.Forecasting;
using Gleanvolt.Hosting.Targeting;
using Gleanvolt.Devices;
using Gleanvolt.Tests;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The fast-without-battery mode end to end through the poll loop, because its headline behaviour —
/// arm the hold, pin the current, then end itself — is spread across the controller, the coordinator
/// and the polling service, and only the assembly of the three is worth trusting.
/// </summary>
public class FastNoBatteryModeTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 8, 18, 0, 0, TimeSpan.Zero);

    private readonly FakeEvChargerControl _charger = new();
    private readonly FakeBatteryDischargeControl _inverter = new();
    private readonly ChargeControlModeSelector _mode =
        new(ChargeControlMode.FastNoBattery, NullLogger<ChargeControlModeSelector>.Instance);
    private readonly BatteryHoldSelector _manualHold =
        new(initialHold: false, NullLogger<BatteryHoldSelector>.Instance);
    private readonly FastChargeSelector _fastLimit = new(NullLogger<FastChargeSelector>.Instance);
    private readonly ChargeControlStatusHolder _status = new();

    // The setpoint writes made while the loop was running. Snapshotted before the service is stopped,
    // because stopping legitimately writes a pause of its own -- which would otherwise mask what the
    // mode itself did. (The fake charger writes on every cycle: suppressing repeats is the real
    // EvChargerControl's job, tested there.)
    private List<(int Active, int Target, string Reason)> _writes = [];

    private int? LastTarget => _writes.Count == 0 ? null : _writes[^1].Target;

    // -- The price limit at the low tariff's price (once low tariff only, #274)

    // High tariff (4.80) until half an hour from now, low (2.10) for five hours after that.
    private static FixedTariffSchedule LowFromHalfPast() => new(new TariffTimeline(
        [
            new TariffWindow(new TimeWindow(Now.AddHours(-1), Now.AddMinutes(30)), TariffRate.High),
            new TariffWindow(new TimeWindow(Now.AddMinutes(30), Now.AddHours(5)), TariffRate.Low),
        ],
        TariffPriceSource.LowHigh));

    [Fact]
    public async Task AHighTariffPauseThenTheLowEdgeThenTheCarDrawing_IsStillFast()
    {
        // The issue's own test, and the thing to get right: the car is held back through high tariff,
        // drawing nothing for far longer than the two-minute dwell, and that is our doing -- not a car
        // at its limit. Then low tariff starts, the car takes a minute to spin up, and draws.
        await RunAsync(
            [
                Charging(Now),                       // the charger started it at plug-in; high tariff stops it
                Idle(Now.AddMinutes(5)),
                Idle(Now.AddMinutes(25)),            // twenty minutes idle, all of it waiting for low tariff
                Idle(Now.AddMinutes(31)),            // low tariff: armed again, not yet drawing
                Idle(Now.AddMinutes(32)),            // a minute in, still inside the fresh dwell
                Charging(Now.AddMinutes(33)),
                Charging(Now.AddMinutes(34)),
            ],
            tariff: LowFromHalfPast(),
            lowTariffOnly: true);

        Assert.Equal(ChargeControlMode.FastNoBattery, _mode.Mode);
        Assert.Equal([SolaxMode.Stop, SolaxMode.Fast], _charger.ModeWrites.Select(write => write.Mode));
        Assert.Contains("Import price 4.80 above 2.10", _charger.ModeWrites[0].Reason);
        Assert.Contains("waiting (Fast, price limit)", _charger.ModeWrites[0].Reason);
        Assert.Equal(16, LastTarget);
    }

    [Fact]
    public async Task ACarThatStopsAtItsOwnLimitInLowTariffStillEndsTheMode()
    {
        await RunAsync(
            [Charging(Now.AddMinutes(40)), Idle(Now.AddMinutes(41)), Idle(Now.AddMinutes(44))],
            tariff: LowFromHalfPast(),
            lowTariffOnly: true);

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
    }

    [Fact]
    public async Task TheHoldIsReleasedThroughTheWaitAndArmedAgainAtTheLowEdge()
    {
        // Not the issue's guess ("keep it armed, nothing is drawing"): the hold keeps the pack out of the
        // house as well as the car, so armed through a high tariff it would put the house on the grid
        // at the expensive rate for as long as the wait lasts.
        await RunAsync(
            [Idle(Now.AddMinutes(5)), Idle(Now.AddMinutes(20)), Charging(Now.AddMinutes(31)), Charging(Now.AddMinutes(32))],
            tariff: LowFromHalfPast(),
            lowTariffOnly: true);

        Assert.False(_inverter.Applied[0]);
        Assert.True(_inverter.Applied[^1]);
    }

    [Fact]
    public async Task WithTheOptionOffTheTariffChangesNothing()
    {
        await RunAsync([Charging(Now), Charging(Now.AddMinutes(1))], tariff: LowFromHalfPast(), lowTariffOnly: false);

        Assert.Empty(_charger.ModeWrites);
        Assert.All(_writes, write => Assert.Equal(16, write.Target));
        Assert.Null(_status.Current!.LowTariff);
        Assert.Null(_status.Current.PriceLimit);
    }

    [Fact]
    public async Task WithNoPriceKnownTheCarWaitsAndTheStatusSaysSo()
    {
        // Was "ignored, charges whatever the hour" under low tariff only: a limit with no price to compare waits.
        await RunAsync([Charging(Now), Charging(Now.AddMinutes(1))], tariff: new FixedTariffSchedule(null), lowTariffOnly: true);

        Assert.Equal(SolaxMode.Stop, Assert.Single(_charger.ModeWrites).Mode);
        Assert.Contains("No import price known", _charger.ModeWrites[0].Reason);
        Assert.Equal(PriceGateReason.NoPrice, _status.Current!.PriceLimit!.Reason);
        Assert.True(_status.Current.LowTariff!.Waiting);
    }

    [Fact]
    public async Task WhileWaitingTheStatusSaysUntilWhen()
    {
        await RunAsync([Idle(Now.AddMinutes(5))], tariff: LowFromHalfPast(), lowTariffOnly: true);

        Assert.Equal(new LowTariffStatus(Waiting: true, Until: Now.AddMinutes(30), Ignored: false), _status.Current!.LowTariff);
        var price = _status.Current.PriceLimit!;
        Assert.Equal((true, Now.AddMinutes(30), PriceGateReason.AboveLimit, 4.80m, 2.10m), (price.Waiting, price.Until, price.Reason, price.PricePerKwh, price.LimitPerKwh));
    }

    [Fact]
    public async Task TheHoldIsArmedForAsLongAsTheModeIsSelected()
    {
        // No forecast, no plan, mid-evening: none of the forecast mode's conditions are met, and the
        // hold is armed anyway -- that is the whole point of this mode.
        await RunAsync(Charging(Now), Charging(Now.AddMinutes(1)));

        Assert.All(_inverter.Applied, hold => Assert.True(hold));
        Assert.Equal(ChargeControlMode.FastNoBattery, _mode.Mode);
    }

    [Fact]
    public async Task AChargeWaitingForItsStartTimeDoesNotLockThePackOut()
    {
        // Observed on 2026-08-28. The opening poll measures the charge rate before the car has spun up,
        // so the first plan reads "not enough time" -- not waiting -- and arms the hold. The corrected
        // plan arrives moments later with a deferred start, and the hold has to come back off: for as
        // long as the mode is only waiting, nothing is being charged and the pack should be free to
        // serve the house. On the day it stayed armed for 41 minutes.
        // The day's figures: 5kWh wanted, leaving in 84 minutes, so ready-by is 69 minutes out. At the
        // trickle the first poll sees the charge cannot fit and the plan says start now; at the real
        // rate it needs 27 minutes and defers.
        var limit = new FastChargeLimit(5000, Now, DepartBy: Now.AddMinutes(84));

        await RunAsync(
            [Trickling(Now), Charging(Now.AddMinutes(1)), Idle(Now.AddMinutes(2))],
            limit: limit);

        Assert.Contains(true, _inverter.Applied);
        Assert.False(_inverter.Applied[^1]);
        Assert.False(_manualHold.Hold);
    }

    // 2026-09-16, mid-ratchet: the pack at 99% and trickling, PV already capped to 1.6 kW under a 6 kW
    // sun, and the car drawing 11 kW.
    private static EnergyState FullPackCappedSun(DateTimeOffset at) =>
        new(at, BatterySocPercent: 99, BatteryPowerWatts: -326, SolarPowerWatts: 1618, GridPowerWatts: 9556,
            EvChargerStatus.Charging, EvChargerPowerWatts: 11_000);

    [Fact]
    public async Task AFullPackUnderASunnyForecast_TheHoldReachesPastPv()
    {
        // A target of exactly the PV reading is what capped it; the loop has to hand the strategy the
        // forecast and the options for the target to leave room above it.
        await RunAsync([FullPackCappedSun(Now)], forecast: new WeakSunForecastService(Now.AddMinutes(-5), 6000));

        Assert.Equal(-2618, _status.Current!.BatteryHoldTargetWatts);
    }

    [Fact]
    public async Task AFullPackWithNoForecast_TheHoldPushesOnlyThePv()
    {
        await RunAsync([FullPackCappedSun(Now)]);

        Assert.Equal(-1618, _status.Current!.BatteryHoldTargetWatts);
    }

    [Fact]
    public async Task TheChargerIsPinnedAtTheConfiguredMaximum()
    {
        await RunAsync(Charging(Now), Charging(Now.AddMinutes(1)));

        Assert.NotEmpty(_writes);
        Assert.All(_writes, w => Assert.Equal(16, w.Target));
    }

    [Fact]
    public async Task AFinishedCarPausesTheCharger_ReturnsToOff_AndReleasesTheHold()
    {
        await RunAsync(
            Charging(Now),                      // the car draws -> we are committed
            Idle(Now.AddMinutes(1)),            // it stops; the idle clock starts
            Idle(Now.AddMinutes(4)));           // three minutes idle, past the two-minute dwell

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.Equal(0, LastTarget);            // paused, not left armed at 16A
        Assert.Contains("returning to Off", _writes[^1].Reason);
        Assert.False(_inverter.Applied[^1]);    // released in the same cycle, not a poll later
    }

    [Fact]
    public async Task AWallboxClosingTheSessionStraightAfterADrawEndsTheModeAtOnce()
    {
        // 2026-10-24 21:18: Charging at 10.6 kW, then Finishing / 0 W one poll later, with no taper and no
        // dwell to wait out. Before #280 this sat until the takeover check filed it as ChargerTakenOver.
        await RunAsync(Charging(Now), Finished(Now.AddSeconds(8)));

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.Equal(ChargingSessionEndReason.SessionComplete, _status.Current!.SessionEndReason);
    }

    [Fact]
    public async Task AFinishedCarStopsTheChargerTheWayTheOffButtonWould()
    {
        // #89: a mode that switches itself off must leave the charger exactly where Off leaves it --
        // stopped, not sitting in Fast at the pause current, which is a different end state.
        await RunAsync(Charging(Now), Idle(Now.AddMinutes(1)), Idle(Now.AddMinutes(4)));

        Assert.Equal(SolaxMode.Stop, Assert.Single(_charger.ModeWrites).Mode);
        Assert.Contains("the car finished charging", Assert.Single(_charger.ModeWrites).Reason);
    }

    [Fact]
    public async Task TheChargerIsStoppedBeforeTheHoldIsReleased_InTheOneCycle()
    {
        var modeWritesWhenTheHoldWasReleased = new List<int>();
        _inverter.OnApply = hold =>
        {
            if (!hold)
            {
                modeWritesWhenTheHoldWasReleased.Add(_charger.ModeWrites.Count);
            }
        };

        await RunAsync(Charging(Now), Idle(Now.AddMinutes(1)), Idle(Now.AddMinutes(4)));

        // The release that matters is the last one: by then the charger has been stopped.
        Assert.Equal(1, modeWritesWhenTheHoldWasReleased[^1]);
    }

    [Fact]
    public async Task EveryEndingReleasesTheHold_EvenOneTheOwnerAskedForFirst()
    {
        // This asserted the opposite until #119, when it was decided that a fast charge ending must
        // leave nothing armed. The old rule -- "a manually requested hold is never released by a mode"
        // -- reads well until the mode is the one holding the switch: it left the pack locked out of
        // serving the house with nothing charging, and no line in the log saying why.
        _manualHold.Set(true, "test");

        await RunAsync(Charging(Now), Idle(Now.AddMinutes(1)), Idle(Now.AddMinutes(4)));

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.False(_inverter.Applied[^1]);
        Assert.False(_manualHold.Hold);
    }

    [Fact]
    public async Task InDryRunTheModeNeverHoldsThePack_BecauseTheCarDrawsNothing()
    {
        // Seen on the Pi on 2026-11-24: in dry run the charger is never started, and a hold put the house
        // on 3.2 kW of grid for half an hour with nothing charging.
        await RunAsync([Charging(Now), Charging(Now.AddMinutes(1))], dryRun: true);

        Assert.All(_inverter.Applied, hold => Assert.False(hold));
        Assert.False(_manualHold.Hold);
        Assert.Equal(ChargeControlMode.FastNoBattery, _mode.Mode);
    }

    [Fact]
    public async Task InDryRunTheOwnersOwnHoldSwitchStillWorks()
    {
        _manualHold.Set(true, "owner");

        await RunAsync([Charging(Now), Charging(Now.AddMinutes(1))], dryRun: true);

        Assert.All(_inverter.Applied, hold => Assert.True(hold));
    }

    [Fact]
    public async Task TheModeArmsTheHoldThroughTheSwitch_SoItsLevelMatchesWhatIsOnScreen()
    {
        // Home Assistant publishes what is *armed*, not what was asked for. A hold armed beside the
        // switch shows ON there while the switch itself still reads false, and the owner's OFF is then
        // a Set(false) that changes nothing and raises no event.
        await RunAsync(Charging(Now), Charging(Now.AddMinutes(1)));

        Assert.True(_manualHold.Hold);
        Assert.True(_inverter.Applied[^1]);
    }

    [Fact]
    public async Task TheOwnerCanReleaseTheHoldWhileTheChargeRuns_AndItStaysReleased()
    {
        // The §7 requirement of #119: armed by default, but the switch means something. Turning it off
        // mid-charge used to move the switch in HA and change nothing at all.
        var released = false;
        _inverter.OnApply = _ =>
        {
            if (!released && _manualHold.Hold)
            {
                released = true;
                _manualHold.Set(false, "owner");
            }
        };

        await RunAsync(Charging(Now), Charging(Now.AddMinutes(1)), Charging(Now.AddMinutes(2)));

        Assert.True(released);
        Assert.False(_inverter.Applied[^1]);

        // ...and the car is still charging flat out. Releasing the hold is not stopping the charge.
        Assert.Equal(ChargeControlMode.FastNoBattery, _mode.Mode);
        Assert.Equal(16, LastTarget);
    }

    // -- The amount (#119). A stopping condition and nothing more: the current stays pinned at the
    // maximum throughout, and the only thing the limit changes is when the mode ends itself.

    [Fact]
    public async Task TheModeEndsItselfWhenTheAmountAskedForHasBeenDelivered()
    {
        // 11040W for two five-minute polls is 1.84kWh, past the 1.5kWh asked for.
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(5)), Charging(Now.AddMinutes(10))],
            limit: new FastChargeLimit(1_500, Now));

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.Equal(0, LastTarget);
        Assert.Contains("Fast target reached", _writes[^1].Reason);
        Assert.Equal(SolaxMode.Stop, Assert.Single(_charger.ModeWrites).Mode);
        Assert.False(_inverter.Applied[^1]);
        Assert.False(_manualHold.Hold);
    }

    [Fact]
    public async Task TheCurrentStaysAtTheMaximumUntilTheAmountIsMet()
    {
        // The amount does not modulate anything -- that is what the targeted mode is for.
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(5))],
            limit: new FastChargeLimit(50_000, Now));

        Assert.All(_writes, w => Assert.Equal(16, w.Target));
        Assert.Equal(ChargeControlMode.FastNoBattery, _mode.Mode);
    }

    [Fact]
    public async Task ACarThatStopsFirstEndsTheModeAndSaysHowFarShortItGot()
    {
        // The car reached *its* limit before ours. Both are endings; only one of them met the number,
        // and the log has to be able to tell them apart.
        await RunAsync(
            [Charging(Now), Idle(Now.AddMinutes(1)), Idle(Now.AddMinutes(4))],
            limit: new FastChargeLimit(50_000, Now));

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.Contains("charge limit reached", _writes[^1].Reason);
        Assert.Contains("of the 50.0kWh asked for", _writes[^1].Reason);
        Assert.False(_inverter.Applied[^1]);
    }

    [Fact]
    public async Task AnUnplugEndsTheModeAndReleasesTheHold()
    {
        await RunAsync(
            [Charging(Now), Unplugged(Now.AddMinutes(1))],
            limit: new FastChargeLimit(50_000, Now));

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.Contains("unplugged", _writes[^1].Reason);
        Assert.False(_inverter.Applied[^1]);
        Assert.False(_manualHold.Hold);
    }

    [Fact]
    public async Task PressingOffReleasesTheHold()
    {
        // The ending the release must not be hooked to individually -- and the one most likely to be
        // forgotten, because nothing in the fast mode's own code runs when somebody presses Off.
        var pressed = false;
        _inverter.OnApply = _ =>
        {
            if (!pressed)
            {
                pressed = true;
                _mode.Set(ChargeControlMode.Off, "owner");
            }
        };

        await RunAsync(Charging(Now), Charging(Now.AddMinutes(1)), Charging(Now.AddMinutes(2)));

        Assert.True(pressed);
        Assert.False(_inverter.Applied[^1]);
        Assert.False(_manualHold.Hold);
    }

    [Fact]
    public async Task SwitchingStraightToAnotherModeReleasesTheHold()
    {
        // Targeted returns early from AutoHold, so a release written only into its catch-all branch
        // would miss this transition entirely.
        var switched = false;
        _inverter.OnApply = _ =>
        {
            if (!switched)
            {
                switched = true;
                _mode.Set(ChargeControlMode.Targeted, "owner");
            }
        };

        await RunAsync(Charging(Now), Charging(Now.AddMinutes(1)), Charging(Now.AddMinutes(2)));

        Assert.True(switched);
        Assert.False(_inverter.Applied[^1]);
        Assert.False(_manualHold.Hold);
    }

    // -- The departure (#122). It changes when the charge runs, not how.

    [Fact]
    public async Task ADeferredChargeWaitsInsteadOfCharging()
    {
        // 30kWh at 11kW needs under three hours; the departure is nine hours out.
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(1))],
            limit: new FastChargeLimit(30_000, Now, DepartBy: Now.AddHours(9)));

        Assert.Equal(ChargeControlMode.FastNoBattery, _mode.Mode);

        // Stood down, not held at 0A: the wait is expressed as the charger's own Stop use-mode, which is
        // the state it will actually sit in for hours. The mode stays selected throughout.
        Assert.Equal((SolaxMode.Stop, true), (_charger.ModeWrites[^1].Mode, _charger.ModeWrites[^1].Reason.Contains("Waiting until")));
    }

    [Fact]
    public async Task TheStandDownIsWrittenOnceForTheWholeWait()
    {
        // SetChargingAllowedAsync has no read-back and no hysteresis, so a mode rewritten every cycle is steady
        // traffic on a link this installation already loses about 45 times a day.
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(1)), Charging(Now.AddMinutes(2)), Charging(Now.AddMinutes(3))],
            limit: new FastChargeLimit(30_000, Now, DepartBy: Now.AddHours(9)));

        Assert.Equal(1, _charger.ModeWrites.Count(w => w.Mode == SolaxMode.Stop));
    }

    [Fact]
    public async Task TheChargerIsArmedBackIntoFastWhenTheWaitEnds()
    {
        // End to end, through the real poll loop, over the shape that failed on 2026-08-28: the wait
        // stands the charger down, and the appointment has to bring it back. The polls straddle the
        // start time, so the last one is past it.
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(1)), Charging(Now.AddHours(8)), Charging(Now.AddHours(8).AddMinutes(1))],
            limit: new FastChargeLimit(30_000, Now, DepartBy: Now.AddHours(9)));

        // Stop for the wait, then Fast again -- and Fast is the last word, not a charger left standing
        // down through its own appointment.
        var useModes = _charger.ModeWrites.Select(w => w.Mode).ToList();
        Assert.Contains(SolaxMode.Stop, useModes);
        Assert.Equal(SolaxMode.Fast, useModes[^1]);

        // And a real current behind it: arming the use-mode without a setpoint charges nothing.
        Assert.Equal(16, LastTarget);
    }

    [Fact]
    public async Task AStoodDownChargerIsNotMistakenForAnUnpluggedCar()
    {
        // A charger in Stop reports Available with a car plugged into it exactly as it does with none --
        // seen on 2026-08-28 at 22:19:04, EvCharger=Available EvMode=Stop, eight seconds before the same
        // car drew 10966W. Believing that during a wait files the session as CarUnplugged and resets the
        // session energy when the appointment re-arms.
        await RunAsync(
            [Charging(Now), Unplugged(Now.AddMinutes(1)), Unplugged(Now.AddMinutes(2))],
            limit: new FastChargeLimit(30_000, Now, DepartBy: Now.AddHours(9)));

        // The published status still says a car is connected, which is what keeps the charging-session
        // store from closing the waiting session and filing it as CarUnplugged.
        Assert.True(_status.Current!.CarConnected);

        // And the mode is still selected and still standing down.
        Assert.Equal(ChargeControlMode.FastNoBattery, _mode.Mode);
        Assert.Equal(SolaxMode.Stop, _charger.ModeWrites[^1].Mode);
    }

    [Fact]
    public async Task AnArmedChargerIsNotStoodDownAgainWhenTheRateImproves()
    {
        // The 2026-08-31 flap, end to end. The rate comes from the car's actual draw and rises once it is
        // properly charging -- 10.5kW became 10.9kW on the night. Faster means less time needed, which
        // moves the latest safe start *forward*, back past the clock, so the plan says "wait" again and
        // stands down the charger it armed seconds earlier. 30kWh needs 2h51m at 10.5kW and 2h43m at
        // 11.04kW, so the start jumps about eight minutes the moment the faster reading lands.
        await RunAsync(
            [
                ChargingSlowly(Now),                             // the activation burst: rate measured at 10.5kW
                Idle(Now.AddSeconds(10)),                        // stood down for the wait: drawing nothing
                Idle(Now.AddHours(5).AddMinutes(50)),
                Idle(Now.AddHours(5).AddMinutes(54)),            // past the 10.5kW start: arm
                Charging(Now.AddHours(5).AddMinutes(55)),        // faster reading pushes the start ahead
                Charging(Now.AddHours(5).AddMinutes(56)),
            ],
            limit: new FastChargeLimit(30_000, Now, DepartBy: Now.AddHours(9)));

        var useModes = _charger.ModeWrites.Select(w => w.Mode).ToList();

        // One Stop for the wait and no second one: the appointment is a gate, not a condition rechecked
        // on every poll.
        Assert.Equal(1, useModes.Count(m => m == SolaxMode.Stop));
        Assert.Equal(SolaxMode.Fast, useModes[^1]);
    }

    [Fact]
    public async Task ADeferredChargeDoesNotArmTheHoldWhileItWaits()
    {
        // The failure that costs a night of house load and shows up as nothing but a flat battery: the
        // mode is selected at 22:00 for a charge that starts at 04:00, and #119 armed the hold on mode
        // entry.
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(1))],
            limit: new FastChargeLimit(30_000, Now, DepartBy: Now.AddHours(9)));

        Assert.All(_inverter.Applied, hold => Assert.False(hold));
        Assert.False(_manualHold.Hold);
    }

    [Fact]
    public async Task TheHoldIsArmedOnceTheDeferredChargeActuallyStarts()
    {
        // Departure close enough that there is no time to wait: the charge runs from the first cycle,
        // and the hold goes on with it.
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(1))],
            limit: new FastChargeLimit(30_000, Now, DepartBy: Now.AddHours(1)));

        Assert.Equal(16, LastTarget);
        Assert.True(_inverter.Applied[^1]);
        Assert.True(_manualHold.Hold);
    }

    [Fact]
    public async Task ADepartureAlreadyPassedEndsTheModeRatherThanChargingOn()
    {
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(1))],
            limit: new FastChargeLimit(30_000, Now, DepartBy: Now.AddSeconds(-1)));

        Assert.Equal(ChargeControlMode.Off, _mode.Mode);
        Assert.Contains("has passed", _writes[^1].Reason);
        Assert.False(_inverter.Applied[^1]);
    }

    [Fact]
    public async Task AChargeWithNoDepartureIsUnchanged()
    {
        // The whole "nothing moves for anyone who does not ask" promise, at the poll-loop level.
        await RunAsync(
            [Charging(Now), Charging(Now.AddMinutes(1))],
            limit: new FastChargeLimit(30_000, Now));

        Assert.Equal(16, LastTarget);
        Assert.True(_inverter.Applied[^1]);
    }

    [Fact]
    public async Task AnIdleCarThatNeverChargedDoesNotEndTheMode()
    {
        // Plugged in and waiting (its own schedule, or still negotiating) for well past the dwell.
        await RunAsync(Idle(Now), Idle(Now.AddMinutes(5)), Idle(Now.AddMinutes(10)));

        Assert.Equal(ChargeControlMode.FastNoBattery, _mode.Mode);
        Assert.Equal(16, LastTarget);
    }

    [Fact]
    public async Task WithoutTheHoldFeatureItStillChargesAtTheMaximum()
    {
        // BatteryHold:Enabled false -- the mode can't keep its promise about the battery (it warns), but
        // a select option that silently did nothing would be worse.
        await RunAsync([Charging(Now), Charging(Now.AddMinutes(1))], batteryHoldEnabled: false);

        Assert.Equal(16, LastTarget);
        Assert.Empty(_inverter.Applied);
    }

    [Fact]
    public async Task InOffTheChargerAndTheInverterAreLeftAlone()
    {
        _mode.Set(ChargeControlMode.Off, "test");

        await RunAsync(Charging(Now), Charging(Now.AddMinutes(1)));

        Assert.Empty(_writes);
        Assert.All(_inverter.Applied, hold => Assert.False(hold));
    }

    private Task RunAsync(params EnergyState[] states) => RunAsync(states, batteryHoldEnabled: true);

    // Drives the real poll loop over a scripted telemetry sequence, then stops it. The service parks on
    // the reader once the script runs out, so exactly these polls happen -- no timing assumptions.
    private async Task RunAsync(
        EnergyState[] states,
        bool batteryHoldEnabled = true,
        FastChargeLimit? limit = null,
        ISolarForecastService? forecast = null,
        ITariffSchedule? tariff = null,
        bool lowTariffOnly = false,
        bool dryRun = false)
    {
        if (limit is not null)
        {
            _fastLimit.Set(limit, "test");
        }

        var chargeControl = new ChargeControlOptions
        {
            Phases = 3,
            MaxChargingCurrentAmps = 16,
            PauseCurrentAmps = 0,
            CompletionDwell = TimeSpan.FromMinutes(2),
            CompletionPowerThresholdWatts = 200,
            DryRun = dryRun,
        };

        var power = new ChargePowerConverter(chargeControl.NominalVoltage, chargeControl.Phases);
        forecast ??= new NoForecastService();

        // One instance, shared by the coordinator and the action -- the arrangement DI produces, and the
        // whole point of the action reading its current off the controller.
        var fastController = new FastChargingController(
            chargeControl.MaxChargingCurrentAmps, chargeControl.CompletionDwell);

        var coordinator = new ChargingControlCoordinator(
            new Dictionary<ChargeControlMode, IChargingController>
            {
                [ChargeControlMode.FastNoBattery] = fastController,
            },
            _charger,
            new SurplusMovingAverage(TimeSpan.FromMinutes(3)),
            pauseCurrentAmps: chargeControl.PauseCurrentAmps,
            idlePowerThresholdWatts: chargeControl.CompletionPowerThresholdWatts,
            NullLogger<ChargingControlCoordinator>.Instance);

        var forecastOptions = Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 });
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
            TargetedCharge.Provider(forecast, dayPlan, power, chargeControl, forecastOptions),
            FastCharge.Provider(_fastLimit, chargeControl),
            _mode,
            // The real actions over the fake charger: a mode that ends itself has to stop the charger
            // exactly as the Off button does, and that is the code path it goes through.
            new ChargeActions(_charger, _mode, fastController, NullLogger<ChargeActions>.Instance),
            _manualHold,
            _inverter,
            _status,
            power,
            Options.Create(new ControllerOptions { PollIntervalSeconds = 0 }),
            Options.Create(chargeControl),
            Options.Create(new BatteryHoldOptions { Enabled = batteryHoldEnabled, DryRun = true }),
            forecastOptions,
            NullLogger<PollingService>.Instance,
            tariff: tariff,
            priceLimits: TariffPriceSource.Limits(fast: lowTariffOnly),
            prices: tariff is null ? null : new TariffPriceSource(tariff));

        await service.StartAsync(CancellationToken.None);
        await reader.Exhausted.WaitAsync(TimeSpan.FromSeconds(10));
        _writes = [.. _charger.CurrentWrites];
        await service.StopAsync(CancellationToken.None);
    }

    private static EnergyState Finished(DateTimeOffset at) =>
        new(at, BatterySocPercent: 60, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 0,
            EvChargerStatus.Finishing, EvChargerPowerWatts: 0);

    private static EnergyState Charging(DateTimeOffset at) =>
        new(at, BatterySocPercent: 60, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 11040,
            EvChargerStatus.Charging, EvChargerPowerWatts: 11040);

    // Positively reported as having no car, which is an ending -- unlike Unknown, which is a dropped
    // read and must not be.
    private static EnergyState Unplugged(DateTimeOffset at) =>
        new(at, BatterySocPercent: 60, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 300,
            EvChargerStatus.Available, EvChargerPowerWatts: 0);

    // Drawing only a trickle, as a car does in the seconds after the charger is told to start: enough
    // for the planner to measure a rate, far too little for that rate to be the real one.
    private static EnergyState Trickling(DateTimeOffset at) =>
        new(at, BatterySocPercent: 60, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 400,
            EvChargerStatus.Charging, EvChargerPowerWatts: 400);

    // Drawing, but under the installation's maximum -- what the car reports in the first seconds before
    // it settles at its real rate.
    private static EnergyState ChargingSlowly(DateTimeOffset at) =>
        new(at, BatterySocPercent: 60, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 10_500,
            EvChargerStatus.Charging, EvChargerPowerWatts: 10_500);

    // Plugged in, drawing nothing.
    private static EnergyState Idle(DateTimeOffset at) =>
        new(at, BatterySocPercent: 60, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 300,
            EvChargerStatus.SuspendedEv, EvChargerPowerWatts: 0);
}

/// <summary>Replays a fixed telemetry sequence, then parks until the service is stopped.</summary>
internal sealed class ScriptedEnergyStateReader(params EnergyState[] states) : IEnergyStateReader
{
    private readonly Queue<EnergyState> _states = new(states);
    private readonly TaskCompletionSource _exhausted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once every scripted reading has been polled.</summary>
    public Task Exhausted => _exhausted.Task;

    public async Task<EnergyState> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (_states.TryDequeue(out var state))
        {
            return state;
        }

        _exhausted.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        throw new InvalidOperationException("unreachable");
    }
}

/// <summary>Records every hold reconciliation and reports back what it was asked for.</summary>
internal sealed class FakeBatteryDischargeControl : IBatteryDischargeControl
{
    /// <summary>The <c>hold</c> argument of every ApplyAsync call, in order.</summary>
    public List<bool> Applied { get; } = [];

    /// <summary>
    /// Run before each call is recorded, so a test can see what had already happened by the time the
    /// inverter was written to. Ordering within a cycle is behaviour here, not an implementation
    /// detail: the release has to reach the inverter after the charger has been stopped, in the one
    /// cycle rather than a poll later.
    /// </summary>
    public Action<bool>? OnApply { get; set; }

    public Task<BatteryHoldState> ApplyAsync(
        bool hold, double activePowerTargetWatts, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        OnApply?.Invoke(hold);
        Applied.Add(hold);
        return Task.FromResult(new BatteryHoldState(hold, hold ? activePowerTargetWatts : null, hold ? now : null, Wrote: true));
    }

    /// <summary>How many times the host asked the hold to release on a normal stop (#323).</summary>
    public int ShutdownReleases { get; private set; }

    public Task ReleaseOnShutdownAsync(CancellationToken cancellationToken = default)
    {
        ShutdownReleases++;
        return Task.CompletedTask;
    }
}

/// <summary>No forecast at all: the day plan is unusable, as it is on a cold start or a Solcast outage.</summary>
internal sealed class NoForecastService : ISolarForecastService
{
    public SolarForecast? GetForecastForToday() => null;

    public SolarForecast? GetForecast(DateTimeOffset from, DateTimeOffset to) => null;

    public SolarForecast? GetDayForecast(DateOnly localDate) => null;
}
