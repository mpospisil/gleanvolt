using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests.Strategies;

/// <summary>The price limit at one instant, and over a range: a stretch is allowed when its import final price is at or under the limit; unknown is not.</summary>
public sealed class PriceGateTests
{
    private static readonly DateTimeOffset Midnight = new(2026, 12, 10, 0, 0, 0, TimeSpan.FromHours(1));

    private static DateTimeOffset At(int hour) => Midnight.AddHours(hour);

    private static ResolvedGridPrice Slot(int from, int to, decimal import) =>
        new(At(from), At(to), "CZK", import, null, null, null);

    // A two-rate tariff as prices: low 2.10 until 06:00 and from 22:00, high 4.80 between.
    private static readonly GridPriceTimeline Tariff = new([Slot(0, 6, 2.10m), Slot(6, 22, 4.80m), Slot(22, 30, 2.10m)]);

    private static readonly ChargePriceLimit LowPrice = new(true, 2.10m);

    [Fact]
    public void LowPriceAsLimitPassesLowAndStopsHigh()
    {
        var low = PriceGate.For(LowPrice, Tariff, At(3))!;
        Assert.True(low.Allowed);
        Assert.Equal(At(6), low.NextChange);

        var high = PriceGate.For(LowPrice, Tariff, At(12))!;
        Assert.False(high.Allowed);
        Assert.Equal(PriceGateReason.AboveLimit, high.Reason);
        Assert.Equal(4.80m, high.PricePerKwh);
        Assert.Equal(2.10m, high.LimitPerKwh);
        Assert.Equal(At(22), high.NextChange);
    }

    [Fact]
    public void OffMeansNoGate()
    {
        Assert.Null(PriceGate.For(ChargePriceLimit.Off, Tariff, At(12)));
    }

    [Fact]
    public void OnWithNothingToCompareWithHoldsEveryHour()
    {
        // #583: it read as no limit, and the car charged at any price.
        var gate = PriceGate.For(new ChargePriceLimit(true, null), Tariff, At(3))!;

        Assert.False(gate.Allowed);
        Assert.Equal(PriceGateReason.NoLimit, gate.Reason);
        Assert.Null(gate.LimitPerKwh);
        Assert.Null(gate.NextChange);
        Assert.Equal([new TimeWindow(At(0), At(24))], PriceGate.Forbidden(new ChargePriceLimit(true, null), Tariff, At(0), At(24)));
    }

    [Fact]
    public void AtTheLimitIsAllowed() =>
        Assert.True(PriceGate.For(new ChargePriceLimit(true, 4.80m), Tariff, At(12))!.Allowed);

    [Fact]
    public void AboveTheLimitWaitsUntilThePriceFalls()
    {
        var spot = new GridPriceTimeline([Slot(12, 13, 4.12m), Slot(13, 14, 2.10m)]);

        var gate = PriceGate.For(new ChargePriceLimit(true, 2.50m), spot, At(12))!;

        Assert.False(gate.Allowed);
        Assert.Equal(At(13), gate.NextChange);
        Assert.Equal(4.12m, gate.PricePerKwh);
    }

    [Fact]
    public void NoPriceIsNotAllowed()
    {
        var gate = PriceGate.For(LowPrice, GridPriceTimeline.Empty, At(12))!;

        Assert.False(gate.Allowed);
        Assert.Equal(PriceGateReason.NoPrice, gate.Reason);
        Assert.Null(gate.PricePerKwh);
        Assert.Null(gate.NextChange);
        Assert.Null(gate.KnownUntil);
    }

    [Fact]
    public void NoPriceNowWaitsForTheNextAllowedSlot()
    {
        var gate = PriceGate.For(LowPrice, new GridPriceTimeline([Slot(14, 15, 2.00m)]), At(12))!;

        Assert.Equal(PriceGateReason.NoPrice, gate.Reason);
        Assert.Equal(At(14), gate.NextChange);
    }

    [Fact]
    public void NextChangeStopsAtTheEndOfKnownPrices()
    {
        var gate = PriceGate.For(LowPrice, new GridPriceTimeline([Slot(12, 23, 4.80m)]), At(12))!;

        Assert.False(gate.Allowed);
        Assert.Null(gate.NextChange);
        Assert.Equal(At(23), gate.KnownUntil);
    }

    [Fact]
    public void AnAllowedStretchEndsWhereThePricesEnd()
    {
        var gate = PriceGate.For(LowPrice, new GridPriceTimeline([Slot(0, 2, 2.00m), Slot(2, 3, 1.00m)]), At(1))!;

        Assert.True(gate.Allowed);
        Assert.Equal(At(3), gate.NextChange);
    }

    [Fact]
    public void ForbiddenCoversEveryStretchAboveTheLimitAndEverythingUnknown()
    {
        var prices = new GridPriceTimeline([Slot(0, 6, 2.10m), Slot(6, 22, 4.80m), Slot(23, 24, 2.10m)]);

        var forbidden = PriceGate.Forbidden(LowPrice, prices, At(0), At(30));

        Assert.Equal(
            [new TimeWindow(At(6), At(23)), new TimeWindow(At(24), At(30))],
            forbidden);
    }

    [Fact]
    public void ForbiddenIsEmptyWhileOff() =>
        Assert.Empty(PriceGate.Forbidden(ChargePriceLimit.Off, GridPriceTimeline.Empty, At(0), At(24)));
}
