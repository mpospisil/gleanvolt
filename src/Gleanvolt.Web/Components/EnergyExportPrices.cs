using Gleanvolt.Core.Models;

namespace Gleanvolt.Web.Components;

/// <summary>
/// Puts an export price on a recorded interval. The price feed publishes slots of 5 to 60 minutes and
/// the energy store records quarter hours, so the two are matched by instant (never by local clock
/// time, which repeats on the autumn clocks-change day) and an interval spanning several slots gets
/// the time-weighted mean of them.
/// </summary>
internal static class EnergyExportPrices
{
    /// <summary>
    /// The time-weighted price over [<paramref name="start"/>, <paramref name="end"/>), or null unless
    /// the slots cover all of it. A price for part of an interval is not a price for the interval:
    /// averaging what is there would put a made-up figure on the earnings.
    /// </summary>
    public static decimal? PriceFor(DateTimeOffset start, DateTimeOffset end, IReadOnlyList<ExportPrice> slots)
    {
        if (end <= start)
        {
            return null;
        }

        var cursor = start;
        var weighted = 0m;

        foreach (var slot in slots.Where(s => s.End > start && s.Start < end).OrderBy(s => s.Start))
        {
            if (slot.Start > cursor)
            {
                return null;
            }

            var from = slot.Start > cursor ? slot.Start : cursor;
            var to = slot.End < end ? slot.End : end;
            if (to <= from)
            {
                continue;
            }

            weighted += slot.PricePerKwh * (decimal)(to - from).Ticks;
            cursor = to;

            if (cursor >= end)
            {
                break;
            }
        }

        return cursor >= end ? weighted / (decimal)(end - start).Ticks : null;
    }

    /// <summary>
    /// What the interval's export was worth: <see cref="EnergyInterval.GridExportKwh"/> times the price,
    /// or null when there is no price. Negative when the price is.
    /// </summary>
    public static decimal? EarningsFor(EnergyInterval interval, decimal? price) =>
        price is { } p ? (decimal)interval.GridExportKwh * p : null;
}
