using Gleanvolt.Hosting.Tariff;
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

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The quote, as against the promise (#99): <see cref="ITargetedChargePreview"/> answers "what would
/// this request do?" for a request nobody has made, so the plan can be put in front of the owner
/// before the button that starts the charger rather than after it.
///
/// <para>What has to be true of it is mostly negative — it must not set a request, must not disturb
/// the delivery metering behind a running target, and must survive being called when nothing has been
/// requested at all — which is exactly why it is worth a suite rather than a line in
/// <see cref="TargetedModeTests"/>.</para>
/// </summary>
public class TargetedChargePreviewTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 8, 22, 0, 0, TimeSpan.Zero);

    // 16A x 230V x 3 phases, as everywhere else in these tests.
    private const double MaxPowerWatts = 11_040;

    private readonly TargetedChargeSelector _selector = new(NullLogger<TargetedChargeSelector>.Instance);
    private readonly TargetedChargeProvider _provider;

    public TargetedChargePreviewTests()
    {
        var chargeControl = new ChargeControlOptions { Phases = 3, MaxChargingCurrentAmps = 16 };
        var forecast = new NoForecastService();
        var power = new ChargePowerConverter(chargeControl.NominalVoltage, chargeControl.Phases);
        var forecastOptions = Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 });

        _provider = TargetedCharge.Provider(
            forecast,
            new DayPlanProvider(
                forecast, forecastOptions, Options.Create(chargeControl), power,
                NullLogger<DayPlanProvider>.Instance),
            power,
            chargeControl,
            forecastOptions,
            _selector,
            new TargetedChargeOptions { SafetyMargin = TimeSpan.Zero });
    }

    [Theory]
    [InlineData(GridPricing.Fixed, 2.10)]
    [InlineData(GridPricing.Spot, null)]
    public void OnWithNoLimitIsTheLowTariffPriceOnlyWhenTheTariffPricesImport(GridPricing import, double? expected)
    {
        // Under spot import the tariff's prices are distribution only: no limit to take from them. It stays on, with
        // nothing to compare with, so the charge waits instead of buying at any price (#583).
        var chargeControl = new ChargeControlOptions { Phases = 3, MaxChargingCurrentAmps = 16 };
        var forecast = new NoForecastService();
        var power = new ChargePowerConverter(chargeControl.NominalVoltage, chargeControl.Phases);
        var forecastOptions = Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 });
        var editor = new GridPriceTimelineSourceTests.Editor
        {
            Settings = TariffSettings.None with
            {
                Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m, ImportPricing = import,
            },
        };
        var provider = TargetedCharge.Provider(
            forecast,
            new DayPlanProvider(forecast, forecastOptions, Options.Create(chargeControl), power, NullLogger<DayPlanProvider>.Instance),
            power, chargeControl, forecastOptions,
            tariff: new FixedTariffSchedule(new TariffTimeline([], TariffPriceSource.LowHigh)),
            tariffEditor: editor);

        var resolved = provider.Resolve(new ChargePriceLimit(true, null));

        Assert.Equal(new ChargePriceLimit(true, (decimal?)expected), resolved);
    }

    [Fact]
    public void ARunningTargetComparesWithTheSharedValue()
    {
        var (provider, limits) = WithSharedLimit(3.574m);

        Assert.Equal(new ChargePriceLimit(true, 3.574m), provider.Resolve(new ChargePriceLimit(true, 2.50m)));
        Assert.Null(provider.Resolve(null));
        Assert.Equal(new ChargePriceLimit(false, 2.50m), provider.Resolve(new ChargePriceLimit(false, 2.50m)));
        _ = limits;
    }

    [Fact]
    public void ANewSharedValueReachesARunningTarget()
    {
        var (provider, limits) = WithSharedLimit(3.0m);

        limits.SetMax(3.6m, "test");

        Assert.Equal(3.6m, provider.Resolve(new ChargePriceLimit(true, 2.50m))!.MaxPerKwh);
    }

    // A provider over a real price limit holding value, as the host wires it.
    private static (TargetedChargeProvider Provider, ChargePriceLimitSettings Limits) WithSharedLimit(decimal value)
    {
        var chargeControl = new ChargeControlOptions { Phases = 3, MaxChargingCurrentAmps = 16 };
        var forecast = new NoForecastService();
        var power = new ChargePowerConverter(chargeControl.NominalVoltage, chargeControl.Phases);
        var forecastOptions = Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 });
        var editor = new GridPriceTimelineSourceTests.Editor
        {
            Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m },
        };
        var limits = new ChargePriceLimitSettings(
            Options.Create(new FastChargeOptions()), Options.Create(new SolarGridChargeOptions()), editor,
            NullLogger<ChargePriceLimitSettings>.Instance);
        limits.SetMax(value, "test");
        var provider = TargetedCharge.Provider(
            forecast,
            new DayPlanProvider(forecast, forecastOptions, Options.Create(chargeControl), power, NullLogger<DayPlanProvider>.Instance),
            power, chargeControl, forecastOptions,
            tariffEditor: editor,
            priceLimits: limits);
        return (provider, limits);
    }

    [Fact]
    public void SaysNothingCanBePlannedBeforeTheFirstPoll()
    {
        // No reading means no battery SOC, no house load and no instant to anchor to. A plan built on
        // zeroes would look like an answer; null is one the caller can put into words.
        Assert.Null(Preview(20_000, Now.AddHours(9)));
    }

    [Fact]
    public void PricesARequestAgainstTheLatestReading()
    {
        _provider.Update(Idle(Now));

        var plan = Preview(20_000, Now.AddHours(9));

        Assert.NotNull(plan);
        Assert.Equal(Now, plan!.Now);
        Assert.Equal(20_000, plan.RequiredEnergyWh);

        // Nothing delivered: the whole request is still ahead of a charge that has not started.
        Assert.Equal(0, plan.DeliveredEnergyWh);
        Assert.Equal(20_000, plan.RemainingEnergyWh);

        // No forecast here, so the mode's grid-only degradation -- which still meets the target.
        Assert.Equal(TargetedChargeStrategy.SolarPlusGrid, plan.Strategy);
        Assert.Equal(0, plan.ShortfallWh);
    }

    [Fact]
    public void PricesTheShortfallSoItCanBeSeenBeforeTheChargerStarts()
    {
        // The case the preview earns its keep on: 25 kWh in two hours is more than the charger can
        // deliver however the plan is arranged, and finding that out afterwards is finding it out at
        // 05:00 with a car that is short.
        _provider.Update(Idle(Now));

        var plan = Preview(25_000, Now.AddHours(2))!;

        Assert.Equal(TargetedChargeStrategy.Maximum, plan.Strategy);
        Assert.Equal(25_000 - (2 * MaxPowerWatts), plan.ShortfallWh, 0);
        Assert.NotNull(plan.FeasibleDeparture);
    }

    [Fact]
    public void PricingIsNotRequesting()
    {
        _provider.Update(Idle(Now));

        Preview(20_000, Now.AddHours(9));
        Preview(30_000, Now.AddHours(4));

        // The whole point of a separate seam: nothing was promised, and the poll loop has nothing to
        // drive.
        Assert.Null(_selector.Request);
        Assert.Null(_provider.Update(Idle(Now.AddMinutes(5))));
    }

    [Fact]
    public void DoesNotDisturbTheMeteringBehindARunningTarget()
    {
        _selector.Set(new TargetedChargeRequest(20_000, Now.AddHours(9), Now), "test");
        // A minute apart: the integrator skips gaps longer than five, which is a stalled poll loop
        // rather than a slow charge.
        _provider.Update(Idle(Now));
        _provider.Update(Drawing(Now.AddMinutes(1), MaxPowerWatts));
        _provider.Update(Drawing(Now.AddMinutes(2), MaxPowerWatts));

        var deliveredBefore = _provider.DeliveredWh;
        Assert.True(deliveredBefore > 0);

        Preview(30_000, Now.AddHours(6));

        // A preview reads the same telemetry the running plan does and writes nothing back to it, so
        // the owner may press it as often as they like while a target is being delivered.
        Assert.Equal(deliveredBefore, _provider.DeliveredWh);

        var running = _provider.Update(Drawing(Now.AddMinutes(2), MaxPowerWatts))!;
        Assert.Equal(20_000, running.RequiredEnergyWh);
        Assert.Equal(deliveredBefore, running.DeliveredEnergyWh, 0);
        Assert.Equal(Now.AddHours(9), running.DepartBy);
    }

    [Fact]
    public void ADroppedChargerReading_IsNotCountedAsTheCarDrawingNothing()
    {
        // 2026-09-29: a third of polls lost, each read as 0W, and an 8.6kWh request ran on to 11.8kWh
        // before this total caught up. The car drew straight through every blink.
        _selector.Set(new TargetedChargeRequest(20_000, Now.AddHours(9), Now), "test");
        _provider.Update(Drawing(Now, 6_000));
        _provider.Update(Drawing(Now.AddMinutes(2), 0) with { EvChargerStatus = EvChargerStatus.Unknown });
        _provider.Update(Drawing(Now.AddMinutes(4), 6_000));

        Assert.Equal(400, _provider.DeliveredWh, 0);   // 6kW for four minutes
    }

    [Fact]
    public void KeepsAnsweringWhileNoTargetIsRunning()
    {
        // Update returns null with no request, and used to return before recording the reading. That
        // left the preview answering "no poll has completed yet" on a service that had been up for
        // hours -- at exactly the moment the owner is deciding whether to trust it.
        Assert.Null(_provider.Update(Idle(Now)));

        Assert.NotNull(Preview(20_000, Now.AddHours(9)));
    }

    [Fact]
    public async Task TargetedForbidsExpensiveAndUnknownStretches()
    {
        // #382, now a price limit at the low price: high (4.80) until 00:00, low (2.10) until 01:00, high after.
        // A 20 kWh request due at 01:00 gets one cheap hour -- 11 kWh -- and the rest is shortfall, said before
        // the charger starts rather than bought above the limit. With no prices known, nothing can be planned.
        var midnight = Now.AddHours(2);
        var tariff = new FixedTariffSchedule(new TariffTimeline(
        [
            new(new TimeWindow(Now.AddHours(-22), midnight), TariffRate.High),
            new(new TimeWindow(midnight, midnight.AddHours(1)), TariffRate.Low),
            new(new TimeWindow(midnight.AddHours(1), midnight.AddDays(1)), TariffRate.High),
        ], TariffPriceSource.LowHigh));

        var chargeControl = new ChargeControlOptions { Phases = 3, MaxChargingCurrentAmps = 16 };
        var forecast = new NoForecastService();
        var power = new ChargePowerConverter(chargeControl.NominalVoltage, chargeControl.Phases);
        var forecastOptions = Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 });
        var provider = TargetedCharge.Provider(
            forecast,
            new DayPlanProvider(forecast, forecastOptions, Options.Create(chargeControl), power, NullLogger<DayPlanProvider>.Instance),
            power,
            chargeControl,
            forecastOptions,
            options: new TargetedChargeOptions { SafetyMargin = TimeSpan.Zero },
            tariff: tariff);
        var prices = await new TariffPriceSource(tariff).GetAsync(Now, Now.AddDays(2), CancellationToken.None);
        provider.Update(Idle(Now), prices);

        var request = new TargetedChargeRequest(20_000, midnight.AddHours(1), Now);
        var anyHour = provider.Preview(request)!;
        var atLowPrice = provider.Preview(request with { Constraints = TargetedChargeConstraints.Of(false, new ChargePriceLimit(true, 2.10m)) })!;
        var onWithNoLimit = provider.Preview(request with { Constraints = TargetedChargeConstraints.Of(false, new ChargePriceLimit(true, null)) })!;

        Assert.Equal(0, anyHour.ShortfallWh, 0);
        Assert.Equal(MaxPowerWatts, atLowPrice.CeilingEnergyWh, 0);
        Assert.Equal(20_000 - MaxPowerWatts, atLowPrice.ShortfallWh, 0);
        Assert.Equal(atLowPrice.ShortfallWh, onWithNoLimit.ShortfallWh, 0); // on with no limit is the tariff's low price

        provider.Update(Idle(Now), GridPriceTimeline.Empty);
        var unknown = provider.Preview(request with { Constraints = TargetedChargeConstraints.Of(false, new ChargePriceLimit(true, 2.10m)) })!;
        Assert.Equal(20_000, unknown.ShortfallWh, 0);
    }

    [Fact]
    public async Task AQuoteWithItsOwnValuePlansWithItAndSetsNothing()
    {
        // #561: starting a request with its own value makes that the shared value and plans with it, so the quote has
        // to plan with it too, or the quote is not the promise. Shared 4.80 lets every hour in; the request's own 2.10
        // only the low hour, 00:00-01:00. A request that is only on keeps comparing with the shared value.
        var midnight = Now.AddHours(2);
        var tariff = new FixedTariffSchedule(new TariffTimeline(
        [
            new(new TimeWindow(Now.AddHours(-22), midnight), TariffRate.High),
            new(new TimeWindow(midnight, midnight.AddHours(1)), TariffRate.Low),
            new(new TimeWindow(midnight.AddHours(1), midnight.AddDays(1)), TariffRate.High),
        ], TariffPriceSource.LowHigh));

        var chargeControl = new ChargeControlOptions { Phases = 3, MaxChargingCurrentAmps = 16 };
        var forecast = new NoForecastService();
        var power = new ChargePowerConverter(chargeControl.NominalVoltage, chargeControl.Phases);
        var forecastOptions = Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 });
        var editor = new GridPriceTimelineSourceTests.Editor
        {
            Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m },
        };
        var limits = new ChargePriceLimitSettings(
            Options.Create(new FastChargeOptions()), Options.Create(new SolarGridChargeOptions()), editor,
            NullLogger<ChargePriceLimitSettings>.Instance);
        limits.SetMax(4.80m, "test");
        var provider = TargetedCharge.Provider(
            forecast,
            new DayPlanProvider(forecast, forecastOptions, Options.Create(chargeControl), power, NullLogger<DayPlanProvider>.Instance),
            power,
            chargeControl,
            forecastOptions,
            options: new TargetedChargeOptions { SafetyMargin = TimeSpan.Zero },
            tariff: tariff,
            tariffEditor: editor,
            priceLimits: limits);
        var prices = await new TariffPriceSource(tariff).GetAsync(Now, Now.AddDays(2), CancellationToken.None);
        provider.Update(Idle(Now), prices);

        var request = new TargetedChargeRequest(20_000, midnight.AddHours(1), Now);
        var ownValue = provider.Preview(request with { Constraints = TargetedChargeConstraints.Of(false, new ChargePriceLimit(true, 2.10m)) })!;
        var onlyOn = provider.Preview(request with { Constraints = TargetedChargeConstraints.Of(false, new ChargePriceLimit(true, null)) })!;

        Assert.Equal(20_000 - MaxPowerWatts, ownValue.ShortfallWh, 0);
        Assert.Equal(0, onlyOn.ShortfallWh, 0);
        Assert.Equal(4.80m, limits.MaxPerKwh);
    }

    private TargetedChargePlan? Preview(double energyWh, DateTimeOffset departBy) =>
        ((ITargetedChargePreview)_provider).Preview(new TargetedChargeRequest(energyWh, departBy, Now));

    private static EnergyState Idle(DateTimeOffset at) =>
        new(at, BatterySocPercent: 90, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 300,
            EvChargerStatus.Preparing, EvChargerPowerWatts: 0);

    private static EnergyState Drawing(DateTimeOffset at, double evWatts) =>
        new(at, BatterySocPercent: 90, BatteryPowerWatts: 0, SolarPowerWatts: 0,
            GridPowerWatts: evWatts + 300, EvChargerStatus.Charging, EvChargerPowerWatts: evWatts);
}
