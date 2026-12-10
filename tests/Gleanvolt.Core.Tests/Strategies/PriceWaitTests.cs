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
}
