using Gleanvolt.Core.Models;

namespace Gleanvolt.Web.Components;

/// <summary>
/// The Grid export page's price chart: the export price from local midnight today to local midnight the day after
/// tomorrow. Tomorrow's half stays empty until the feed publishes it (day-ahead prices come in the afternoon), and the
/// owner's minimum is drawn only while export control is on, since it decides nothing otherwise.
/// </summary>
/// <param name="Timestamps">Unix seconds: each slot's start, the end of a slot the next does not follow (and a second later, a break), and the last slot's end.</param>
/// <param name="PricePerKwh">The slot's price; null where the feed has no slot.</param>
/// <param name="PriceUnit">The price axis' label, e.g. "CZK/kWh".</param>
/// <param name="DayStart">Local midnight today, unix seconds.</param>
/// <param name="TomorrowStart">Local midnight tomorrow, unix seconds.</param>
/// <param name="DayEnd">Local midnight the day after tomorrow, unix seconds.</param>
/// <param name="Now">The instant the series was built, for the "now" marker.</param>
/// <param name="HasTomorrow">Whether any slot starts tomorrow.</param>
/// <param name="MinimumPerKwh">The minimum export price, or null while export control is off.</param>
/// <param name="TimeZoneId">The site's IANA zone, for the axis.</param>
internal sealed record ExportPriceChartSeries(
    long[] Timestamps,
    double?[] PricePerKwh,
    string PriceUnit,
    long DayStart,
    long TomorrowStart,
    long DayEnd,
    long Now,
    bool HasTomorrow,
    double? MinimumPerKwh,
    string TimeZoneId)
{
    /// <summary>Local midnight today to local midnight the day after tomorrow: 47, 48 or 49 hours.</summary>
    public static (DateTimeOffset From, DateTimeOffset To) Window(DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        return (Midnight(today, zone), Midnight(today.AddDays(2), zone));
    }

    /// <summary>The chart's series, or null when no slot falls in the window.</summary>
    public static ExportPriceChartSeries? From(IReadOnlyList<ExportPrice> slots, DateTimeOffset now, TimeZoneInfo zone, decimal? minimum)
    {
        var (from, to) = Window(now, zone);
        var tomorrow = Midnight(TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(1), zone);

        var inWindow = slots.Where(s => s.End > from && s.Start < to).OrderBy(s => s.Start).ToList();
        if (inWindow.Count == 0)
        {
            return null;
        }

        var timestamps = new List<long>();
        var prices = new List<double?>();

        for (var i = 0; i < inWindow.Count; i++)
        {
            var slot = inWindow[i];
            timestamps.Add(slot.Start.ToUnixTimeSeconds());
            prices.Add((double)slot.PricePerKwh);

            var last = i == inWindow.Count - 1;
            if (!last && inWindow[i + 1].Start <= slot.End)
            {
                continue;
            }

            // Close the step at the slot's end with its own price so it has width -- uPlot clips a gap from the last
            // non-null point, which would otherwise take the whole slot with it -- then, unless it is the last, break
            // the line a second later.
            timestamps.Add(slot.End.ToUnixTimeSeconds());
            prices.Add((double)slot.PricePerKwh);
            if (!last)
            {
                timestamps.Add(slot.End.ToUnixTimeSeconds() + 1);
                prices.Add(null);
            }
        }

        return new ExportPriceChartSeries(
            [.. timestamps],
            [.. prices],
            string.Join("/", inWindow.Select(s => s.Currency).Distinct(StringComparer.Ordinal)) + "/kWh",
            from.ToUnixTimeSeconds(),
            tomorrow.ToUnixTimeSeconds(),
            to.ToUnixTimeSeconds(),
            now.ToUnixTimeSeconds(),
            inWindow.Any(s => s.Start >= tomorrow),
            (double?)minimum,
            ChartTimeZone.IanaId(zone));
    }

    private static DateTimeOffset Midnight(DateTime localDate, TimeZoneInfo zone) =>
        new(localDate, zone.GetUtcOffset(localDate));
}
