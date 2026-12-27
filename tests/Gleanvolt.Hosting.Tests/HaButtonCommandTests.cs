using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Fast;
using Gleanvolt.Hosting.Forecasting;
using Gleanvolt.Hosting.HomeAssistant;
using Gleanvolt.Hosting.SolarGrid;
using Gleanvolt.Hosting.Targeting;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// Issue #89 from Home Assistant's side: which topic does what, and what a payload that is not a press
/// does. Driven through the worker's own command routing with no broker anywhere — the MQTT client is
/// never created, so every publish the handlers make is a no-op and only the seam calls are visible,
/// which is exactly the part worth asserting.
/// </summary>
public class HaButtonCommandTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 10, 20, 0, 0, TimeSpan.Zero); // 22:00 Prague

    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private static readonly HomeAssistantOptions HaOptions = new()
    {
        BaseTopic = "solax",
        DeviceId = "solax_controller",
        DiscoveryPrefix = "homeassistant",
    };

    private static readonly HaDiscovery Discovery = new(HaOptions, Sites.Home);

    private readonly RecordingChargeActions _actions = new();
    private readonly TargetedChargeSelector _target = new(NullLogger<TargetedChargeSelector>.Instance);
    private readonly FastChargeSelector _fast = new(NullLogger<FastChargeSelector>.Instance);
    private readonly FakeVehicleTelemetry _vehicle = new();
    private readonly SolarGridSettings _solarGrid =
        new(Options.Create(new SolarGridChargeOptions()), NullLogger<SolarGridSettings>.Instance);
    private static readonly GridPriceTimelineSourceTests.Editor PricedTariff = new()
    {
        Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m },
    };
    private readonly GridPriceTimelineSourceTests.Editor _editor = new()
    {
        Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m },
    };
    private readonly FixedTariffSchedule _tariff = new(new TariffTimeline([], new TariffPrices(2.10m, 4.80m, "CZK")));
    private readonly Gleanvolt.Hosting.Tariff.ChargePriceLimitSettings _priceLimits = new(
        Options.Create(new FastChargeOptions()),
        Options.Create(new SolarGridChargeOptions()),
        PricedTariff,
        NullLogger<Gleanvolt.Hosting.Tariff.ChargePriceLimitSettings>.Instance);
    private readonly ForecastRuntimeSettings _forecastSettings = new(
        Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 }), NullLogger<ForecastRuntimeSettings>.Instance);
    private readonly UntilFullSettings _untilFull =
        new(Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 }), NullLogger<UntilFullSettings>.Instance);

    [Theory]
    [InlineData("start_solar", ChargeControlMode.Solar)]
    [InlineData("start_forecasted", ChargeControlMode.Forecasted)]
    [InlineData("start_fast_no_battery", ChargeControlMode.FastNoBattery)]
    [InlineData("start_solar_grid", ChargeControlMode.SolarGrid)]
    public async Task EachButtonStartsItsOwnStrategy(string objectId, ChargeControlMode expected)
    {
        await Worker().HandleCommandAsync(Discovery.ButtonCommandTopic(objectId), HaDiscovery.PayloadPress);

        Assert.Equal((expected, "Home Assistant"), Assert.Single(_actions.Starts));
    }

    [Fact]
    public async Task TheMinimumSolarSurplusIsAppliedAtOnce()
    {
        // No button turns it into anything: it steers a running mode, like the forecast numbers.
        await Worker().HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.MinSolarSurplusNumber), "3500");

        Assert.Equal(3500, _solarGrid.MinSurplusWatts);
        Assert.Empty(_actions.Starts);
    }

    [Fact]
    public void ANumberChangedElsewhereIsWhatTheWorkerPublishes()
    {
        // The API (#392) and the web UI write the same singletons the numbers read, so a change made
        // there reaches Home Assistant with the next status publish, no MQTT command involved.
        var worker = Worker();

        _forecastSettings.SetMinBatterySocFloorPercent(45, "API (ha)");
        _forecastSettings.SetFloorResumeMarginPercent(12, "API (ha)");
        _solarGrid.SetMinSurplusWatts(2700, "API (ha)");

        var published = worker.CurrentNumberValues().ToDictionary(n => n.ObjectId, n => n.Value);
        Assert.Equal(45, published[HaDiscovery.MinBatterySocNumber]);
        Assert.Equal(12, published[HaDiscovery.ResumeMarginNumber]);
        Assert.Equal(2700, published[HaDiscovery.MinSolarSurplusNumber]);
    }

    [Theory]
    [InlineData("fast_price_limit", ChargeControlMode.FastNoBattery)]
    [InlineData("solar_grid_price_limit", ChargeControlMode.SolarGrid)]
    public async Task EachPriceLimitSwitchSetsItsOwnMode_AtTheLowPrice_AndStartsNothing(string objectId, ChargeControlMode mode)
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(objectId), HaDiscovery.PayloadOn);

        Assert.Equal(new ChargePriceLimit(true, 2.10m), _priceLimits.LimitFor(mode));
        Assert.Single(PriceLimitModes.All, other => _priceLimits.LimitFor(other).Enabled);
        Assert.Empty(_actions.Starts);

        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(objectId), HaDiscovery.PayloadOff);

        Assert.False(_priceLimits.LimitFor(mode).Enabled);
    }

    [Fact]
    public async Task APriceLimitNumberSetsTheLimit_AndTurningItOnKeepsIt()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.NumberCommandTopic("solar_grid_price_limit_max"), "3.25");
        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic("solar_grid_price_limit"), HaDiscovery.PayloadOn);

        Assert.Equal(new ChargePriceLimit(true, 3.25m), _priceLimits.LimitFor(ChargeControlMode.SolarGrid));
        Assert.Equal(3.25, worker.CurrentNumberValues().Single(n => n.ObjectId == "solar_grid_price_limit_max").Value, 3);
    }

    [Fact]
    public async Task APriceLimitSwitchWithNoLimitAndNoLowPriceIsRefusedAndStaysOff()
    {
        // Nothing typed and no low tariff price to take: on has no limit, so it is refused.
        _editor.Settings = _editor.Settings with { LowPricePerKwh = null, HighPricePerKwh = null };

        await Worker().HandleCommandAsync(Discovery.SwitchCommandTopic("fast_price_limit"), HaDiscovery.PayloadOn);

        Assert.False(_priceLimits.LimitFor(ChargeControlMode.FastNoBattery).Enabled);
    }

    [Fact]
    public async Task UnderSpotImportASwitchWithNothingTypedIsRefused()
    {
        // The tariff's prices are distribution only then: on at them would never charge.
        _editor.Settings = _editor.Settings with { ImportPricing = GridPricing.Spot };

        await Worker().HandleCommandAsync(Discovery.SwitchCommandTopic("fast_low_tariff_only"), HaDiscovery.PayloadOn);
        await Worker().HandleCommandAsync(Discovery.SwitchCommandTopic("solar_grid_price_limit"), HaDiscovery.PayloadOn);

        Assert.False(_priceLimits.LimitFor(ChargeControlMode.FastNoBattery).Enabled);
        Assert.False(_priceLimits.LimitFor(ChargeControlMode.SolarGrid).Enabled);
    }

    [Fact]
    public async Task TheOldLowTariffSwitchTurnsTheLimitOnAtTheSharedValue()
    {
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic("fast_price_limit_max"), "3.25");

        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic("fast_low_tariff_only"), HaDiscovery.PayloadOn);

        Assert.Equal(new ChargePriceLimit(true, 3.25m), _priceLimits.LimitFor(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public async Task TheOldLowTariffSwitchSeedsTheLowPriceWhenNoValueIsSet()
    {
        await Worker().HandleCommandAsync(Discovery.SwitchCommandTopic("fast_low_tariff_only"), HaDiscovery.PayloadOn);

        Assert.Equal(new ChargePriceLimit(true, 2.10m), _priceLimits.LimitFor(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public async Task ThePriceLimitNumberSetsTheOneValue_AndEveryNumberShowsIt()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.PriceLimitNumber), "3.574");

        Assert.Equal(3.574m, _priceLimits.MaxPerKwh);
        var published = worker.CurrentNumberValues().ToDictionary(n => n.ObjectId, n => n.Value);
        foreach (var id in new[] { HaDiscovery.PriceLimitNumber, "fast_price_limit_max", "solar_grid_price_limit_max", HaDiscovery.TargetPriceLimitNumber })
        {
            Assert.Equal(3.574, published[id], 6);
        }
    }

    [Fact]
    public async Task AnOldPerModeNumberSetsTheOneValue()
    {
        await Worker().HandleCommandAsync(Discovery.NumberCommandTopic("solar_grid_price_limit_max"), "3.6");

        Assert.Equal(3.6m, _priceLimits.LimitFor(ChargeControlMode.FastNoBattery).MaxPerKwh);
    }

    [Fact]
    public async Task TheTargetNumberSetsTheOneValueAtOnce()
    {
        await Worker().HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetPriceLimitNumber), "3.3");

        Assert.Equal(3.3m, _priceLimits.MaxPerKwh);
    }

    [Fact]
    public void ANumberStateKeepsFourDecimals() => Assert.Equal("3.574", HaDiscovery.NumberState(3.574));

    [Fact]
    public async Task TheUntilFullSwitchSetsTheFlag_AndStartsNothing()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.UntilFullSwitch), HaDiscovery.PayloadOn);

        Assert.True(_untilFull.UntilFull);
        Assert.Empty(_actions.Starts);

        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.UntilFullSwitch), "maybe");
        Assert.True(_untilFull.UntilFull);

        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.UntilFullSwitch), HaDiscovery.PayloadOff);
        Assert.False(_untilFull.UntilFull);
    }

    [Theory]
    [InlineData("PRESS")]
    [InlineData("1")]
    [InlineData("")]
    [InlineData(null)]
    public async Task APriceLimitSwitchIgnoresAnythingButOnAndOff(string? payload)
    {
        await Worker().HandleCommandAsync(Discovery.SwitchCommandTopic("fast_price_limit"), payload);

        Assert.False(_priceLimits.LimitFor(ChargeControlMode.FastNoBattery).Enabled);
    }

    [Fact]
    public async Task TheOffButtonStopsCharging()
    {
        await Worker().HandleCommandAsync(Discovery.ChargeOffCommandTopic, HaDiscovery.PayloadPress);

        Assert.Equal("Home Assistant", Assert.Single(_actions.Stops));
        Assert.Empty(_actions.Starts);
    }

    [Theory]
    [InlineData("press")]        // the rule is exact, not case-insensitive
    [InlineData("ON")]
    [InlineData("")]
    [InlineData(null)]
    public async Task AnythingOtherThanAPressIsIgnored(string? payload)
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.ButtonCommandTopic("start_solar"), payload);
        await worker.HandleCommandAsync(Discovery.ChargeOffCommandTopic, payload);

        Assert.Empty(_actions.Starts);
        Assert.Empty(_actions.Stops);
    }

    [Fact]
    public async Task TheRetiredModeTopicNoLongerDoesAnything()
    {
        // A retained payload can outlive the entity that produced it, and the select's set topic is
        // exactly the kind of thing a broker keeps for months.
        await Worker().HandleCommandAsync("solax/home-roof/charge_mode/set", "FastNoBattery");

        Assert.Empty(_actions.Starts);
    }

    [Fact]
    public async Task ActivateTargetSetsTheRequestAndThenStartsTheMode()
    {
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Equal(22_000, _target.Request!.RequiredEnergyWh);
        Assert.Equal((ChargeControlMode.Targeted, "Home Assistant"), Assert.Single(_actions.Starts));
    }

    [Fact]
    public async Task SunOnlyIsHeldUntilActivateTarget_AndThenCapsTheGridAtZero()
    {
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");
        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.TargetSunOnlySwitch), HaDiscovery.PayloadOn);

        // Held, like the energy and the departure: a switch flipped is not yet a request.
        Assert.Null(_target.Request);
        Assert.Empty(_actions.Starts);

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Equal(0, _target.Request!.Constraints!.MaxGridEnergyWh);
        Assert.Equal((ChargeControlMode.Targeted, "Home Assistant"), Assert.Single(_actions.Starts));
    }

    [Fact]
    public async Task WithSunOnlyOff_TheRequestCarriesNoConstraints()
    {
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");
        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.TargetSunOnlySwitch), HaDiscovery.PayloadOn);
        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.TargetSunOnlySwitch), HaDiscovery.PayloadOff);

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Null(_target.Request!.Constraints);
    }

    [Fact]
    public async Task ThePriceLimitIsHeldUntilActivateTarget_AndThenGoesOnTheRequest()
    {
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetPriceLimitNumber), "3.25");
        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.TargetPriceLimitSwitch), HaDiscovery.PayloadOn);

        Assert.Null(_target.Request);

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        // The request carries the on/off; the value is the one every mode shares, set by the number at once.
        Assert.True(_target.Request!.Constraints!.PriceLimit!.Enabled);
        Assert.Equal(3.25m, _priceLimits.MaxPerKwh);
        Assert.False(_target.Request.Constraints.IsSunOnly);
    }

    [Theory]
    [InlineData(HaDiscovery.TargetPriceLimitSwitch, "spot")]
    [InlineData(HaDiscovery.TargetPriceLimitSwitch, "one price")]
    [InlineData(HaDiscovery.TargetPriceLimitSwitch, "no tariff")]
    [InlineData(HaDiscovery.TargetLowTariffOnlySwitch, "spot")]
    public async Task ATargetPriceLimitWithNothingToCompareWithIsRefusedAndStaysOff(string objectId, string tariff)
    {
        // #583: it was taken, and the car charged at any price.
        _editor.Settings = tariff switch
        {
            "spot" => _editor.Settings with { ImportPricing = GridPricing.Spot },
            "one price" => _editor.Settings with { HighPricePerKwh = null },
            _ => TariffSettings.None,
        };
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");

        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(objectId), HaDiscovery.PayloadOn);
        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Null(_target.Request!.Constraints);
    }

    [Fact]
    public async Task ATargetPriceLimitTakesTheTariffsLowPriceWhenNoneIsSet()
    {
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");

        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.TargetPriceLimitSwitch), HaDiscovery.PayloadOn);
        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.True(_target.Request!.Constraints!.PriceLimit!.Enabled);
    }

    [Fact]
    public async Task SunOnlyWinsOverThePriceLimit()
    {
        // #382: sun only already buys nothing at any hour, so the two are never stored together.
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");
        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.TargetLowTariffOnlySwitch), HaDiscovery.PayloadOn);
        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.TargetSunOnlySwitch), HaDiscovery.PayloadOn);

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.True(_target.Request!.Constraints!.IsSunOnly);
        Assert.Null(_target.Request.Constraints.PriceLimit);
    }

    [Fact]
    public async Task SunOnlyOverridesJustInTime_AsTheWebFormDoes()
    {
        // A hold with no grid to make up a cloudy hour can only lose sun. The web form greys Just in time
        // out; a switch cannot grey a select, so the press charges as Cheapest instead.
        _vehicle.State = new VehicleState(Now, SocPercent: 40);
        var worker = Worker(EvInfo.Unknown with { BatteryCapacityWh = 77_000, ChargeEfficiency = 0.9 });
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "30");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");
        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.TargetPrioritySelect), "JustInTime");
        await worker.HandleCommandAsync(Discovery.SwitchCommandTopic(HaDiscovery.TargetSunOnlySwitch), HaDiscovery.PayloadOn);

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Equal(TargetedChargePriority.Cheapest, _target.Request!.Priority);
        Assert.False(_target.Request.HoldsTail);
    }

    [Fact]
    public async Task ActivateTargetRefusesADepartureBeyondTheHorizon()
    {
        // Through the same factory as the web form and the API now, so the same horizon applies.
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(
            Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "2026-08-20 07:00");

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Null(_target.Request);
        Assert.Empty(_actions.Starts);
    }

    [Fact]
    public async Task ActivateTargetStillRefusesToFireWithNoEnergy()
    {
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Null(_target.Request);
        Assert.Empty(_actions.Starts);
    }

    [Fact]
    public async Task ClearingTheDepartureBoxClearsTheDeparture()
    {
        // Issue #117: emptying the box is a thing to mean, and the entity can now express it -- so it
        // has to do something coherent. Activating afterwards must find nothing to activate rather than
        // the departure someone thought they had removed.
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "07:00");

        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "");
        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Null(_target.Request);
        Assert.Empty(_actions.Starts);
    }

    [Fact]
    public async Task ActivateTargetStillRefusesADepartureAlreadyPast()
    {
        var worker = Worker();
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.TargetEnergyNumber), "22");
        await worker.HandleCommandAsync(
            Discovery.TextCommandTopic(HaDiscovery.TargetDepartureText), "2026-08-10 06:00");

        await worker.HandleCommandAsync(Discovery.ActivateTargetCommandTopic, HaDiscovery.PayloadPress);

        Assert.Null(_target.Request);
        Assert.Empty(_actions.Starts);
    }

    [Fact]
    public async Task AChargerThatRefusesFastLeavesNothingLookingStarted()
    {
        _actions.Failure = "the charger did not answer";

        await Worker().HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_solar"), HaDiscovery.PayloadPress);

        // The press is recorded (it was made) but nothing else happened; the warning is the log's job.
        Assert.Single(_actions.Starts);
        Assert.Empty(_actions.Stops);
    }

    // -- The fast charge's amount (#119). Three entities and the button that was already there.

    [Fact]
    public async Task ChargeFastWithTheBasisLeftAloneStartsAnUnlimitedCharge()
    {
        // The dashboard nobody has touched: Full is the default, and the button does what it always did.
        await Worker().HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.Equal(ChargeControlMode.FastNoBattery, Assert.Single(_actions.Starts).Mode);
        Assert.Null(_fast.Limit);
    }

    [Fact]
    public async Task ChargeFastAppliesTheEnergyBoxUnderTheEnergyBasis()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Energy");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastEnergyNumber), "20");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.Equal(20_000, _fast.Limit!.RequiredEnergyWh);
        Assert.Single(_actions.Starts);
    }

    [Fact]
    public async Task ChargeFastConvertsTheSocBoxUnderTheSocBasis()
    {
        _vehicle.State = new VehicleState(Now, SocPercent: 42);
        var worker = Worker(EvInfo.Unknown with { BatteryCapacityWh = 77_000, ChargeEfficiency = 0.9 });

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Soc");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastTargetSocNumber), "60");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.Equal(15_400, _fast.Limit!.RequiredEnergyWh, 0);
        Assert.Equal(60, _fast.Limit.TargetSocPercent);
        Assert.Single(_actions.Starts);
    }

    /// <summary>
    /// The guard, at the third door (#179). A button cannot put a message in front of anybody, so the
    /// press is dropped and logged — which is what this surface already does with every other refusal.
    /// Starting anyway would run to full when a percentage was asked for.
    /// </summary>
    [Fact]
    public async Task ChargeFastRefusesTheSocBasisWhenTheReadingIsTooOldToConvert()
    {
        // 13 h against VehicleOptions.MaxAge's 12 h default.
        _vehicle.State = new VehicleState(Now.AddHours(-13), SocPercent: 42);
        var worker = Worker(EvInfo.Unknown with { BatteryCapacityWh = 77_000, ChargeEfficiency = 0.9 });

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Soc");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastTargetSocNumber), "60");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.Empty(_actions.Starts);
        Assert.Null(_fast.Limit);
    }

    /// <summary>
    /// The fallback: the same stale reading under the energy basis presses through. A dead feed must
    /// not be able to stop a charge asked for in kilowatt-hours.
    /// </summary>
    [Fact]
    public async Task ChargeFastStillTakesAnEnergyAmountWhenTheReadingIsStale()
    {
        _vehicle.State = new VehicleState(Now.AddHours(-13), SocPercent: 42);
        var worker = Worker(EvInfo.Unknown with { BatteryCapacityWh = 77_000, ChargeEfficiency = 0.9 });

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Energy");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastEnergyNumber), "20");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.Equal(20_000, _fast.Limit!.RequiredEnergyWh);
        Assert.Single(_actions.Starts);
    }

    [Fact]
    public async Task ARefusedAmountStopsThePressRatherThanChargingToFull()
    {
        // No capacity configured, so the SOC basis cannot be honoured. Starting anyway would run the
        // charge to full when a number was asked for, which is the opposite of the request.
        _vehicle.State = new VehicleState(Now, SocPercent: 42);
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Soc");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.Empty(_actions.Starts);
        Assert.Null(_fast.Limit);
    }

    [Fact]
    public async Task GoingBackToFullClearsAnAmountFromAnEarlierCharge()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Energy");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastEnergyNumber), "20");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Full");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.Null(_fast.Limit);
    }

    [Fact]
    public async Task AnUnrecognisedBasisIsIgnoredRatherThanGuessedAt()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Whatever");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastEnergyNumber), "20");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        // Still Full, so still unlimited -- not silently promoted to the energy that happens to be typed.
        Assert.Null(_fast.Limit);
        Assert.Single(_actions.Starts);
    }

    [Fact]
    public async Task ChargeFastCarriesTheDepartureWhenOneIsTyped()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Energy");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastEnergyNumber), "30");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.FastDepartureText), "07:00");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        // 22:00 Prague, so "07:00" is the next one -- tomorrow morning.
        Assert.True(_fast.Limit!.IsDeferred);
        Assert.Equal(7, TimeZoneInfo.ConvertTime(_fast.Limit.DepartBy!.Value, Prague).Hour);
    }

    [Fact]
    public async Task ClearingTheFastDepartureGoesBackToChargingNow()
    {
        // The box spends most of its life empty, and empty has to mean something coherent -- which is
        // what #117 was about on the targeted entity.
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Energy");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastEnergyNumber), "30");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.FastDepartureText), "07:00");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.FastDepartureText), "");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.NotNull(_fast.Limit);
        Assert.False(_fast.Limit!.IsDeferred);
    }

    [Fact]
    public async Task ADepartureWithTheBasisLeftOnFullIsRefused()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.FastDepartureText), "07:00");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        Assert.Empty(_actions.Starts);
        Assert.Null(_fast.Limit);
    }

    [Fact]
    public async Task AnUnparseableFastDepartureIsIgnoredRatherThanGuessedAt()
    {
        var worker = Worker();

        await worker.HandleCommandAsync(Discovery.SelectCommandTopic(HaDiscovery.FastBasisSelect), "Energy");
        await worker.HandleCommandAsync(Discovery.NumberCommandTopic(HaDiscovery.FastEnergyNumber), "30");
        await worker.HandleCommandAsync(Discovery.TextCommandTopic(HaDiscovery.FastDepartureText), "tomorrow-ish");
        await worker.HandleCommandAsync(
            Discovery.ButtonCommandTopic("start_fast_no_battery"), HaDiscovery.PayloadPress);

        // Charges now rather than at a time nobody meant.
        Assert.False(_fast.Limit!.IsDeferred);
    }

    private HomeAssistantMqttWorker Worker(EvInfo? ev = null) =>
        new(
            Options.Create(HaOptions),
            Options.Create(new BatteryHoldOptions()),
            _actions,
            new BatteryHoldSelector(initialHold: false, NullLogger<BatteryHoldSelector>.Instance),
            _forecastSettings,
            _target,
            _fast,
            new NoopShutdown(),
            new ChargeControlStatusHolder(),
            NullLogger<HomeAssistantMqttWorker>.Instance,
            Options.Create(new TargetedChargeOptions()),
            Options.Create(new VehicleOptions()),
            ev ?? EvInfo.Unknown,
            Discovery,
            _vehicle,
            // No manufacturer update service (#140): this suite is about the buttons, and the Car feed
            // entity is not published at all without one.
            vehicleFeed: null,
            new FixedTimeProvider(Now, TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague")),
            _solarGrid,
            _tariff,
            _priceLimits,
            tariffEditor: _editor,
            untilFull: _untilFull);

    /// <summary>Records presses without touching a charger; see <see cref="ChargeActionsTests"/> for the real one.</summary>
    private sealed class RecordingChargeActions : IChargeActions
    {
        public List<(ChargeControlMode Mode, string Source)> Starts { get; } = [];

        public List<string> Stops { get; } = [];

        public string? Failure { get; set; }

        public Task<ChargeActionResult> StartAsync(
            ChargeControlMode mode, string source, CancellationToken cancellationToken = default)
        {
            Starts.Add((mode, source));
            return Task.FromResult(Result());
        }

        public Task<ChargeActionResult> StopAsync(string source, CancellationToken cancellationToken = default)
        {
            Stops.Add(source);
            return Task.FromResult(Result());
        }

        private ChargeActionResult Result() =>
            Failure is { } failure ? ChargeActionResult.Failed(failure) : ChargeActionResult.Success;
    }

    private sealed class NoopShutdown : IServiceShutdown
    {
        public void RequestStop(string source) { }

        public void RequestRestart(string source) { }

        public ServiceSupervisor Supervisor => ServiceSupervisor.Container;
    }

    /// <summary>A clock that does not move, in the site's zone — "07:00" has to mean tomorrow morning.</summary>
    private sealed class FixedTimeProvider(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone { get; } = zone;
    }

    /// <summary>The car's last reading, or none at all — the two cases a SOC basis has to tell apart.</summary>
    private sealed class FakeVehicleTelemetry : IVehicleTelemetry
    {
        public VehicleState? State { get; set; }

        public VehicleState? GetCurrentState() => State;
    }
}
