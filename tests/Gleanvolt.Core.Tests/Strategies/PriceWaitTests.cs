using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Devices;
using Gleanvolt.Tests;

namespace Gleanvolt.Core.Tests.Strategies;

/// <summary>The wait a price limit asks for, and the reason it gives.</summary>
public sealed class PriceWaitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.FromHours(1));

    private static ChargingControlInput Input(PriceGate? gate) =>
        new(
            new EnergyState(Now, 60, BatteryPowerWatts: 0, SolarPowerWatts: 0, GridPowerWatts: 0, EvChargerStatus.Charging, EvChargerPowerWatts: 0),
            0,
            SolaxMode.Fast.At(16),
            true,
            EvDrewPower: true,
            PriceGate: gate);

    [Fact]
    public void NoGateOrAllowedMeansNoWait()
    {
        Assert.Null(PriceWait.For(Input(null), "Fast"));
        Assert.Null(PriceWait.For(Input(new PriceGate(true, Now.AddHours(1), null, 2m, 2.1m, null)), "Fast"));
    }

    [Fact]
    public void AboveTheLimitSaysThePriceAndUntilWhen()
    {
        var until = Now.AddHours(10);

        var wait = PriceWait.For(Input(new PriceGate(false, until, PriceGateReason.AboveLimit, 4.80m, 2.10m, null)), "Fast")!;

        Assert.StartsWith($"Import price 4.80 above 2.10 until {until.LocalDateTime:HH:mm}; waiting (Fast, price limit).", wait.Reason);
        Assert.Equal(until, wait.WaitUntil);
    }

    [Fact]
    public void NoPriceKnownSaysSo() =>
        Assert.StartsWith(
            "No import price known; waiting (SolarGrid, price limit).",
            PriceWait.For(Input(new PriceGate(false, null, PriceGateReason.NoPrice, null, 2.10m, null)), "SolarGrid")!.Reason);

    [Fact]
    public void PastTheKnownPricesSaysWhereTheyEnd()
    {
        var end = Now.AddHours(11);

        Assert.StartsWith(
            $"Import price 4.80 above 2.10, no price known after {end.LocalDateTime:HH:mm}; waiting (Fast, price limit).",
            PriceWait.For(Input(new PriceGate(false, null, PriceGateReason.AboveLimit, 4.80m, 2.10m, end)), "Fast")!.Reason);
    }
    [Fact]
    public void ShowsTheExactPriceAndLimit() =>
        Assert.StartsWith(
            "Import price 3.574 above 3.57",
            PriceWait.For(Input(new PriceGate(false, null, PriceGateReason.AboveLimit, 3.574m, 3.57m, Now.AddHours(2))), "Fast")!.Reason);

    [Fact]
    public void SaysNothingPassesWhenTheKnownPricesReach48Hours()
    {
        var reason = PriceWait.For(Input(new PriceGate(false, null, PriceGateReason.AboveLimit, 3.574m, 3.57m, Now.AddHours(48))), "Fast")!.Reason;

        Assert.StartsWith("Import price 3.574 above 3.57; nothing at or under the limit in the next 48 h; waiting (Fast, price limit).", reason);
        Assert.DoesNotContain("no price known after", reason);
    }

    [Fact]
    public void DatesTheEndOfKnownPricesOnAnotherDay()
    {
        var end = Now.AddHours(28);

        Assert.Contains(
            $"no price known after {end.LocalDateTime.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture)};",
            PriceWait.For(Input(new PriceGate(false, null, PriceGateReason.AboveLimit, 4.80m, 2.10m, end)), "Fast")!.Reason);
    }
}
