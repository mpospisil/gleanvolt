using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;

namespace Gleanvolt.Core.Tests.Strategies;

/// <summary>The spec's table, row by row, and how slot and tariff edges tile a range.</summary>
public class GridPriceResolverTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset H(double hours) => Day.AddHours(hours);

    // Low 0–6 at 2.00 (or its own price), high 6–24 at 5.00.
    private static TariffTimeline Tariff(decimal? lowOwn = null, decimal? lowExportOwn = null) => new(
        [
            new TariffWindow(new TimeWindow(H(0), H(6)), TariffRate.Low, lowOwn, lowExportOwn),
            new TariffWindow(new TimeWindow(H(6), H(24)), TariffRate.High),
        ],
        new TariffPrices(2.00m, 5.00m, "CZK"));

    private static TariffSettings Settings(GridPricing import, GridPricing export) =>
        TariffSettings.None with
        {
            Provider = TariffProviderIds.Table,
            ImportPricing = import,
            ExportPricing = export,
            ExportLowPricePerKwh = 0.90m,
            ExportHighPricePerKwh = 1.10m,
        };

    private static GridPrice Slot(double from, double to, decimal? importSpot, decimal? exportSpot, string currency = "CZK") =>
        new(H(from), H(to), currency,
            importSpot is { } i ? new GridSlotPrice(i, i + 0.40m) : null,
            exportSpot is { } e ? new GridSlotPrice(e, e - 0.30m) : null);

    private static GridPriceTimeline Resolve(
        IReadOnlyList<GridPrice> slots, TariffTimeline? tariff, TariffSettings settings, double from = 0, double to = 24) =>
        GridPriceResolver.Resolve(slots, tariff, settings, "CZK", H(from), H(to));

    [Fact]
    public void ImportFixedIsTheTariffPrice()
    {
        var timeline = Resolve([Slot(0, 24, 3m, 3m)], Tariff(), Settings(GridPricing.Fixed, GridPricing.Spot));

        var night = timeline.At(H(1))!;
        Assert.Equal(2.00m, night.ImportFinal);
        Assert.Null(night.ImportSpot);
        Assert.Equal(5.00m, timeline.At(H(12))!.ImportFinal);
    }

    [Fact]
    public void ImportFixedUsesTheWindowsOwnPrice() =>
        Assert.Equal(1.50m, Resolve([], Tariff(lowOwn: 1.50m), Settings(GridPricing.Fixed, GridPricing.Spot)).At(H(1))!.ImportFinal);

    [Fact]
    public void ImportSpotAddsDistribution()
    {
        var slot = Resolve([Slot(0, 24, 3m, null)], Tariff(), Settings(GridPricing.Spot, GridPricing.Spot)).At(H(1))!;

        Assert.Equal(3m + 0.40m + 2.00m, slot.ImportFinal);
        Assert.Equal(3m, slot.ImportSpot);
    }

    [Fact]
    public void ImportSpotWithoutRateIsUnknown()
    {
        var slot = Resolve([Slot(0, 24, 3m, null)], null, Settings(GridPricing.Spot, GridPricing.Spot)).At(H(1))!;

        Assert.Null(slot.ImportFinal);
        Assert.Equal(3m, slot.ImportSpot);
    }

    [Fact]
    public void ImportSpotWithoutSlotIsUnknown()
    {
        var timeline = Resolve([Slot(0, 12, 3m, null)], Tariff(), Settings(GridPricing.Spot, GridPricing.Spot));

        Assert.Null(timeline.At(H(13)));
    }

    [Fact]
    public void ImportSpotWithAnExportOnlySlotIsUnknown()
    {
        var slot = Resolve([Slot(0, 24, null, 3m)], Tariff(), Settings(GridPricing.Spot, GridPricing.Spot)).At(H(1))!;

        Assert.Null(slot.ImportFinal);
        Assert.Null(slot.ImportSpot);
        Assert.Equal(2.70m, slot.ExportFinal);
    }

    [Fact]
    public void ExportFixedUsesWindowPriceFirst() =>
        Assert.Equal(0.50m, Resolve([], Tariff(lowExportOwn: 0.50m), Settings(GridPricing.Fixed, GridPricing.Fixed)).At(H(1))!.ExportFinal);

    [Fact]
    public void ExportFixedFallsBackToRatePrice()
    {
        var timeline = Resolve([Slot(0, 24, 3m, 3m)], Tariff(), Settings(GridPricing.Fixed, GridPricing.Fixed));

        Assert.Equal(0.90m, timeline.At(H(1))!.ExportFinal);
        Assert.Equal(1.10m, timeline.At(H(12))!.ExportFinal);
        Assert.Null(timeline.At(H(12))!.ExportSpot);
    }

    [Fact]
    public void ExportFixedWithoutTariffIsUnknown() =>
        Assert.Empty(Resolve([], null, Settings(GridPricing.Fixed, GridPricing.Fixed)).Slots);

    [Fact]
    public void ExportSpotIsTheSlot()
    {
        var slot = Resolve([Slot(0, 24, null, 3m)], null, Settings(GridPricing.Fixed, GridPricing.Spot)).At(H(1))!;

        Assert.Equal(2.70m, slot.ExportFinal);
        Assert.Equal(3m, slot.ExportSpot);
    }

    [Fact]
    public void SlotEdgesSplitAtTariffEdge()
    {
        // A slot 05:45–06:15 straddles the 06:00 edge: two stretches, each at its own rate's distribution.
        var timeline = Resolve([Slot(5.75, 6.25, 3m, null)], Tariff(), Settings(GridPricing.Spot, GridPricing.Spot), 5.75, 6.25);

        Assert.Collection(timeline.Slots,
            first => { Assert.Equal((H(5.75), H(6)), (first.Start, first.End)); Assert.Equal(5.40m, first.ImportFinal); },
            second => { Assert.Equal((H(6), H(6.25)), (second.Start, second.End)); Assert.Equal(8.40m, second.ImportFinal); });
    }

    [Fact]
    public void TheRangeClipsSlotsAndWindows()
    {
        var timeline = Resolve([Slot(0, 24, null, 3m)], Tariff(), Settings(GridPricing.Fixed, GridPricing.Spot), 5, 7);

        Assert.Equal(H(5), timeline.Slots[0].Start);
        Assert.Equal(H(7), timeline.Slots[^1].End);
    }

    [Theory]
    [InlineData(2026, 3, 29)]
    [InlineData(2026, 10, 25)]
    public void ShortAndLongClockChangeDaysTile(int year, int month, int day)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
        var date = new DateTime(year, month, day);
        DateTimeOffset Local(DateTime local) => new(local, zone.GetUtcOffset(local));
        var from = Local(date);
        var to = Local(date.AddDays(1));
        var tariff = new TariffTimeline(
            [
                new TariffWindow(new TimeWindow(from, Local(date.AddHours(6))), TariffRate.Low),
                new TariffWindow(new TimeWindow(Local(date.AddHours(6)), Local(date.AddHours(22))), TariffRate.High),
                new TariffWindow(new TimeWindow(Local(date.AddHours(22)), to), TariffRate.Low),
            ],
            new TariffPrices(2m, 5m, "CZK"));
        var slots = new List<GridPrice>();
        for (var start = from.ToUniversalTime(); start < to; start = start.AddMinutes(15))
        {
            slots.Add(new GridPrice(start, start.AddMinutes(15), "CZK", new GridSlotPrice(1m, 1m), new GridSlotPrice(1m, 1m)));
        }

        var timeline = GridPriceResolver.Resolve(slots, tariff, Settings(GridPricing.Spot, GridPricing.Spot), "CZK", from, to);

        Assert.Equal(from, timeline.Slots[0].Start);
        Assert.Equal(to, timeline.Slots[^1].End);
        for (var i = 1; i < timeline.Slots.Count; i++)
        {
            Assert.Equal(timeline.Slots[i - 1].End, timeline.Slots[i].Start);
        }

        Assert.All(timeline.Slots, slot => Assert.NotNull(slot.ImportFinal));
        Assert.Equal(to - from, TimeSpan.FromTicks(timeline.Slots.Sum(slot => (slot.End - slot.Start).Ticks)));
    }

    [Fact]
    public void OtherCurrencySlotsIgnored() =>
        Assert.Empty(Resolve([Slot(0, 24, 3m, 3m, currency: "EUR")], null, Settings(GridPricing.Spot, GridPricing.Spot)).Slots);

    [Fact]
    public void ExportFinalProjectsOnlyKnownExport()
    {
        var timeline = Resolve([Slot(0, 12, 3m, 3m), Slot(12, 24, 3m, null)], Tariff(), Settings(GridPricing.Spot, GridPricing.Spot));

        var export = timeline.ExportFinal();

        Assert.All(export, price => Assert.Equal(2.70m, price.PricePerKwh));
        Assert.Equal(H(12), export[^1].End);
        Assert.All(export, price => Assert.Equal("CZK", price.Currency));
    }

    [Fact]
    public void EmptyIsEmpty() => Assert.Empty(GridPriceTimeline.Empty.Slots);

    [Fact]
    public void SaysWhenTheTariffPricedSomething()
    {
        Assert.True(Resolve([], Tariff(), Settings(GridPricing.Fixed, GridPricing.Spot)).UsesTariffPrices);
        Assert.True(Resolve([Slot(0, 24, 3m, null)], Tariff(), Settings(GridPricing.Spot, GridPricing.Spot)).UsesTariffPrices);
        Assert.False(Resolve([Slot(0, 24, null, 3m)], null, Settings(GridPricing.Fixed, GridPricing.Spot)).UsesTariffPrices);
        Assert.False(GridPriceTimeline.Empty.UsesTariffPrices);
    }
}
