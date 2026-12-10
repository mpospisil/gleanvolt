using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The Energy page's second chart: what was exported each quarter hour and what it was paid. The bars must
/// be the table's own figure, and the price must be matched by instant, like the price column.
/// </summary>
public class ExportDayChartSeriesTests
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private static readonly DateTimeOffset DayStart = new(2026, 8, 12, 0, 0, 0, TimeSpan.FromHours(2));
    private static readonly DateTimeOffset DayEnd = DayStart.AddDays(1);

    private static DateTimeOffset At(int hour, int minute = 0) => DayStart.AddHours(hour).AddMinutes(minute);

    private static List<EnergyInterval> Quarters(DateTimeOffset from, int count, double exportKwh = 0.2) =>
        Enumerable.Range(0, count).Select(i => TestIntervals.Sample(from.AddMinutes(15 * i), gridExportKwh: exportKwh)).ToList();

    private static int IndexOf(ExportDayChartSeries series, DateTimeOffset at) =>
        Array.IndexOf(series.Timestamps, at.ToUnixTimeSeconds());

    [Fact]
    public void Is_null_without_prices()
    {
        Assert.Null(ExportDayChartSeries.From(Quarters(At(10), 4), DayStart, DayEnd, Prague, []));
    }

    [Fact]
    public void Spot_lines_carry_the_spot_prices_beside_the_final_ones()
    {
        var series = ExportDayChartSeries.From(Quarters(At(10), 4), DayStart, DayEnd, Prague,
            [new ExportPrice(At(10), At(11), 0.80m, "CZK")],
            [new ExportPrice(At(10), At(11), 4.10m, "CZK")],
            exportSpots: [new ExportPrice(At(10), At(11), 1.20m, "CZK")],
            importSpots: [new ExportPrice(At(10), At(11), 2.40m, "CZK")])!;

        Assert.Equal(1.20, series.ExportSpotPerKwh![IndexOf(series, At(10, 15))]!.Value, 6);
        Assert.Equal(2.40, series.ImportSpotPerKwh![IndexOf(series, At(10, 15))]!.Value, 6);
        Assert.Equal(0.80, series.PricePerKwh[IndexOf(series, At(10, 15))]!.Value, 6);
    }

    [Fact]
    public void Without_spot_prices_there_are_no_spot_lines()
    {
        var series = ExportDayChartSeries.From(Quarters(At(10), 4), DayStart, DayEnd, Prague,
            [new ExportPrice(At(10), At(11), 0.80m, "CZK")])!;

        Assert.Null(series.ExportSpotPerKwh);
        Assert.Null(series.ImportSpotPerKwh);
    }

    [Fact]
    public void Exported_is_the_tables_grid_export_figure()
    {
        var intervals = Quarters(At(10), 2, exportKwh: 0.83);

        var series = ExportDayChartSeries.From(intervals, DayStart, DayEnd, Prague,
            [new ExportPrice(At(10), At(11), 1.20m, "CZK")])!;

        Assert.Equal(0.83, series.ExportedKwh[IndexOf(series, At(10))]!.Value, 6);
        Assert.Equal(0.83, series.ExportedKwh[IndexOf(series, At(10, 15))]!.Value, 6);
        Assert.Equal("CZK/kWh", series.PriceUnit);
        Assert.Equal("Europe/Prague", series.TimeZoneId);
        Assert.Equal(DayStart.ToUnixTimeSeconds(), series.DayStart);
        Assert.Equal(DayEnd.ToUnixTimeSeconds(), series.DayEnd);
    }

    [Fact]
    public void An_hourly_slot_prices_its_four_quarters()
    {
        var series = ExportDayChartSeries.From(Quarters(At(10), 5), DayStart, DayEnd, Prague,
            [new ExportPrice(At(10), At(11), 1.20m, "CZK")])!;

        foreach (var minute in new[] { 0, 15, 30, 45 })
        {
            Assert.Equal(1.20, series.PricePerKwh[IndexOf(series, At(10, minute))]!.Value, 6);
        }

        Assert.Null(series.PricePerKwh[IndexOf(series, At(11))]);
    }

    [Fact]
    public void A_priced_quarter_before_an_unpriced_one_keeps_its_price_to_its_end()
    {
        // uPlot ends a stepped line at the last point before a null; without a closing point the 10:45 quarter's
        // price would be cut off at 10:45, as if the slot had ended a quarter early.
        var series = ExportDayChartSeries.From(Quarters(At(10), 5), DayStart, DayEnd, Prague,
            [new ExportPrice(At(10), At(11), 1.20m, "CZK")])!;

        var close = Array.IndexOf(series.Timestamps, At(11).ToUnixTimeSeconds() - 1);
        Assert.True(close > IndexOf(series, At(10, 45)), "a closing point just before 11:00");
        Assert.Equal(1.20, series.PricePerKwh[close]!.Value, 6);
        Assert.Null(series.ExportedKwh[close]);
        Assert.Null(series.PricePerKwh[IndexOf(series, At(11))]);
        Assert.Equal(0.2, series.ExportedKwh[IndexOf(series, At(11))]!.Value, 6);
    }

    [Fact]
    public void Earnings_are_the_export_times_the_price()
    {
        var series = ExportDayChartSeries.From(Quarters(At(10), 1, exportKwh: 0.8), DayStart, DayEnd, Prague,
            [new ExportPrice(At(10), At(11), 2.5m, "CZK")])!;

        Assert.Equal(2.0, series.Earnings[IndexOf(series, At(10))]!.Value, 6);
    }

    [Fact]
    public void Negative_prices_are_kept()
    {
        var series = ExportDayChartSeries.From(Quarters(At(13), 1, exportKwh: 1.0), DayStart, DayEnd, Prague,
            [new ExportPrice(At(13), At(14), -0.35m, "CZK")])!;

        Assert.Equal(-0.35, series.PricePerKwh[IndexOf(series, At(13))]!.Value, 6);
        Assert.Equal(-0.35, series.Earnings[IndexOf(series, At(13))]!.Value, 6);
    }

    [Fact]
    public void Earnings_are_dashed_with_mixed_currencies()
    {
        var series = ExportDayChartSeries.From(Quarters(At(10), 8), DayStart, DayEnd, Prague,
            [new ExportPrice(At(10), At(11), 1.20m, "CZK"), new ExportPrice(At(11), At(12), 0.05m, "EUR")])!;

        Assert.All(series.Earnings, e => Assert.Null(e));
        Assert.Equal(1.20, series.PricePerKwh[IndexOf(series, At(10))]!.Value, 6);
        Assert.Equal(0.05, series.PricePerKwh[IndexOf(series, At(11))]!.Value, 6);
    }

    [Fact]
    public void A_long_day_has_both_two_oclock_hours()
    {
        // 2026-10-25: Prague falls back at 03:00 local, so 02:00 happens twice (+02:00 then +01:00).
        var start = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.FromHours(2));
        var end = new DateTimeOffset(2026, 10, 26, 0, 0, 0, TimeSpan.FromHours(1));
        var first = new DateTimeOffset(2026, 10, 25, 2, 0, 0, TimeSpan.FromHours(2));
        var second = new DateTimeOffset(2026, 10, 25, 2, 0, 0, TimeSpan.FromHours(1));

        var series = ExportDayChartSeries.From(Quarters(start, 100), start, end, Prague,
            [
                new ExportPrice(first, first.AddMinutes(15), 4.07m, "CZK"),
                new ExportPrice(second, second.AddMinutes(15), 3.95m, "CZK"),
            ])!;

        Assert.Equal(4.07, series.PricePerKwh[IndexOf(series, first)]!.Value, 6);
        Assert.Equal(3.95, series.PricePerKwh[IndexOf(series, second)]!.Value, 6);
    }

    [Fact]
    public void ImportPricesAloneStillDrawTheChart()
    {
        var series = ExportDayChartSeries.From(Quarters(At(10), 2), DayStart, DayEnd, Prague, [],
            [new ExportPrice(At(10), At(11), 4.8m, "CZK")]);

        Assert.NotNull(series);
        Assert.Equal(4.8, series!.ImportPricePerKwh[IndexOf(series, At(10))]!.Value, 6);
        Assert.Null(series.PricePerKwh[IndexOf(series, At(10))]);
    }
}
