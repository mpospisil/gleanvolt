using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The Grid export page's price chart: today and tomorrow in the site's zone, a gap where the feed has no slot,
/// tomorrow known only once its slots arrive, and the owner's minimum only while export control is on.
/// </summary>
public class ExportPriceChartSeriesTests
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);

    private static readonly DateTimeOffset Now = new(2026, 12, 9, 15, 0, 0, Winter);
    private static readonly DateTimeOffset Today = new(2026, 12, 9, 0, 0, 0, Winter);

    private static ExportPrice Slot(DateTimeOffset start, decimal price, int minutes = 60) =>
        new(start, start.AddMinutes(minutes), price, "CZK");

    private static List<ExportPrice> Day(DateTimeOffset start, decimal price = 1.0m) =>
        Enumerable.Range(0, 24).Select(h => Slot(start.AddHours(h), price)).ToList();

    private static int IndexOf(ExportPriceChartSeries series, DateTimeOffset at) =>
        Array.IndexOf(series.Timestamps, at.ToUnixTimeSeconds());

    [Fact]
    public void Window_is_today_and_tomorrow_in_the_site_zone()
    {
        var (from, to) = ExportPriceChartSeries.Window(Now, Prague);

        Assert.Equal(Today, from);
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 0, 0, 0, Winter), to);
    }

    [Fact]
    public void Window_on_a_short_day_is_47_hours()
    {
        var (from, to) = ExportPriceChartSeries.Window(new DateTimeOffset(2026, 3, 29, 10, 0, 0, TimeSpan.FromHours(2)), Prague);

        Assert.Equal(TimeSpan.FromHours(47), to - from);
    }

    [Fact]
    public void Window_on_a_long_day_is_49_hours()
    {
        // 2026-10-25: Prague falls back an hour, so today and tomorrow run 25 + 24 hours.
        var (from, to) = ExportPriceChartSeries.Window(new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.FromHours(1)), Prague);

        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.FromHours(2)), from);
        Assert.Equal(TimeSpan.FromHours(49), to - from);
    }

    [Fact]
    public void Is_null_without_slots()
    {
        Assert.Null(ExportPriceChartSeries.From([], Now, Prague, minimum: null));
    }

    [Fact]
    public void Carries_the_window_now_and_the_unit()
    {
        var series = ExportPriceChartSeries.From(Day(Today), Now, Prague, minimum: null)!;

        Assert.Equal(Today.ToUnixTimeSeconds(), series.DayStart);
        Assert.Equal(Today.AddDays(1).ToUnixTimeSeconds(), series.TomorrowStart);
        Assert.Equal(Today.AddDays(2).ToUnixTimeSeconds(), series.DayEnd);
        Assert.Equal(Now.ToUnixTimeSeconds(), series.Now);
        Assert.Equal("CZK/kWh", series.PriceUnit);
        Assert.Equal("Europe/Prague", series.TimeZoneId);
    }

    [Fact]
    public void HasTomorrow_is_false_until_tomorrows_slots_arrive()
    {
        var slots = Day(Today);
        Assert.False(ExportPriceChartSeries.From(slots, Now, Prague, minimum: null)!.HasTomorrow);

        slots.Add(Slot(Today.AddDays(1), 0.8m));
        Assert.True(ExportPriceChartSeries.From(slots, Now, Prague, minimum: null)!.HasTomorrow);
    }

    [Fact]
    public void A_gap_between_slots_breaks_the_line()
    {
        var series = ExportPriceChartSeries.From(
            [Slot(Today.AddHours(10), 1.5m), Slot(Today.AddHours(12), 2.5m)], Now, Prague, minimum: null)!;

        Assert.Equal(1.5, series.PricePerKwh[IndexOf(series, Today.AddHours(10))]!.Value, 6);
        // The slot before the gap closes at its end with its own price, so it keeps its width (uPlot clips a gap
        // from the last non-null point), and the null comes a second later.
        Assert.Equal(1.5, series.PricePerKwh[IndexOf(series, Today.AddHours(11))]!.Value, 6);
        Assert.Null(series.PricePerKwh[IndexOf(series, Today.AddHours(11).AddSeconds(1))]);
        Assert.Equal(2.5, series.PricePerKwh[IndexOf(series, Today.AddHours(12))]!.Value, 6);
        // The last slot closes at its end, holding its price so the step has width.
        Assert.Equal(2.5, series.PricePerKwh[IndexOf(series, Today.AddHours(13))]!.Value, 6);
    }

    [Fact]
    public void Minimum_is_carried_only_when_given()
    {
        Assert.Equal(0.5, ExportPriceChartSeries.From(Day(Today), Now, Prague, minimum: 0.50m)!.MinimumPerKwh);
        Assert.Null(ExportPriceChartSeries.From(Day(Today), Now, Prague, minimum: null)!.MinimumPerKwh);
    }

    [Fact]
    public void Negative_prices_are_kept()
    {
        var series = ExportPriceChartSeries.From([Slot(Today.AddHours(13), -0.35m)], Now, Prague, minimum: null)!;

        Assert.Equal(-0.35, series.PricePerKwh[IndexOf(series, Today.AddHours(13))]!.Value, 6);
    }

    [Fact]
    public void Slots_outside_the_window_are_left_out()
    {
        var series = ExportPriceChartSeries.From(
            [Slot(Today.AddHours(-1), 9m), Slot(Today.AddHours(1), 1m), Slot(Today.AddDays(2), 9m)], Now, Prague, minimum: null)!;

        Assert.DoesNotContain(9.0, series.PricePerKwh);
    }
}
