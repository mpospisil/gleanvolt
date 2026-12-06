
namespace Gleanvolt.Core.Models;

/// <summary>
/// Puts an export price on a recorded interval. The price feed publishes slots of 5 to 60 minutes and
/// the energy store records quarter hours, so the two are matched by instant (never by local clock
/// time, which repeats on the autumn clocks-change day) and an interval spanning several slots gets
/// the time-weighted mean of them.
/// </summary>
public static class EnergyExportPrices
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
    /// <summary>
    /// The interval's price, what its export earned and the currency both are in, or null when it has no
    /// price: the slots do not cover all of it, or the ones that do are in more than one currency, since a
    /// mean across currencies is not a price.
    /// </summary>
    public static ExportValue? ValueFor(EnergyInterval interval, IReadOnlyList<ExportPrice> slots)
    {
        ArgumentNullException.ThrowIfNull(interval);
        ArgumentNullException.ThrowIfNull(slots);

        var currencies = slots
            .Where(s => s.End > interval.PeriodStart && s.Start < interval.PeriodEnd)
            .Select(s => s.Currency)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (currencies.Count != 1
            || PriceFor(interval.PeriodStart, interval.PeriodEnd, slots) is not { } price)
        {
            return null;
        }

        return new ExportValue(price, EarningsFor(interval, price)!.Value, currencies[0]);
    }
}

/// <summary>What one interval's export was worth.</summary>
/// <param name="PricePerKwh">The time-weighted price over the interval, in <paramref name="Currency"/>. May be negative.</param>
/// <param name="Earnings">The interval's grid export times the price. Negative when the price is.</param>
/// <param name="Currency">ISO 4217 code.</param>
public sealed record ExportValue(decimal PricePerKwh, decimal Earnings, string Currency);
