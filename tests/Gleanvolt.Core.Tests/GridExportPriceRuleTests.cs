using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;

namespace Gleanvolt.Core.Tests;

public class GridExportPriceRuleTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(int h, int m) => Day.AddHours(h).AddMinutes(m);

    private static ExportPrice Slot(DateTimeOffset start, decimal price, string currency = "CZK", int minutes = 15) =>
        new(start, start.AddMinutes(minutes), price, currency);

    [Fact]
    public void At_the_minimum_export_is_on()
    {
        var d = GridExportPriceRule.Decide([Slot(At(10, 0), 0.50m)], At(10, 5), 0.50m, "CZK");
        Assert.Equal(new GridExportDecision(true, GridExportReason.PriceAtOrAboveMinimum), d);
    }

    [Fact]
    public void Below_the_minimum_export_is_off()
    {
        var d = GridExportPriceRule.Decide([Slot(At(10, 0), -0.20m)], At(10, 5), 0m, "CZK");
        Assert.Equal(new GridExportDecision(false, GridExportReason.PriceBelowMinimum), d);
    }

    [Fact]
    public void A_negative_minimum_allows_a_less_negative_price()
    {
        var d = GridExportPriceRule.Decide([Slot(At(10, 0), -0.10m)], At(10, 5), -0.50m, "CZK");
        Assert.True(d.ExportOn);
    }

    [Fact]
    public void Slot_end_is_exclusive_and_a_gap_is_no_price()
    {
        IReadOnlyList<ExportPrice> slots = [Slot(At(13, 45), -1m), Slot(At(14, 15), 5m)];

        Assert.Equal(new GridExportDecision(false, GridExportReason.NoPrice),
            GridExportPriceRule.Decide(slots, At(14, 0), 0m, "CZK"));
        Assert.True(GridExportPriceRule.Decide(slots, At(14, 15), 0m, "CZK").ExportOn);
    }

    [Fact]
    public void No_slots_is_no_price()
    {
        Assert.Equal(new GridExportDecision(false, GridExportReason.NoPrice),
            GridExportPriceRule.Decide([], At(10, 0), 0m, "CZK"));
    }

    [Fact]
    public void A_slot_in_another_currency_is_no_price()
    {
        var d = GridExportPriceRule.Decide([Slot(At(10, 0), 5m, "EUR")], At(10, 5), 0m, "CZK");
        Assert.Equal(new GridExportDecision(false, GridExportReason.NoPrice), d);
    }

    [Fact]
    public void Currency_comparison_ignores_case_and_whitespace()
    {
        var d = GridExportPriceRule.Decide([Slot(At(10, 0), 5m, "czk")], At(10, 5), 0m, " CZK ");
        Assert.True(d.ExportOn);
    }
}
