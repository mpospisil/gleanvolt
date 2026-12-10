using Gleanvolt.Core.Models;

namespace Gleanvolt.Web.Components;

/// <summary>
/// The Energy page's second chart, *Export and price*: the energy sent to the grid in each recorded interval and
/// the export price it was paid at. Kept apart from <see cref="EnergyChartSeries"/> on purpose: a price per kWh shares
/// no unit with the watts and per cent of the day chart, and a third axis made that chart hard to read.
/// </summary>
/// <param name="Timestamps">Unix seconds: each interval's start, and a closing point where the next does not follow on
/// or has no price.</param>
/// <param name="ExportedKwh">The interval's grid export, the table's own figure; null on a closing point.</param>
/// <param name="PricePerKwh">The interval's export price; null where the slots do not cover it.</param>
/// <param name="ImportPricePerKwh">The interval's import price (final, distribution included); null where it is not known.</param>
/// <param name="Earnings">Export times price; null without a price, and everywhere when the day's prices are in more than one currency.</param>
/// <param name="PriceUnit">The price axis' label, e.g. "CZK/kWh".</param>
/// <param name="DayStart">Start of the day drawn, unix seconds.</param>
/// <param name="DayEnd">End of the day drawn, unix seconds.</param>
/// <param name="TimeZoneId">The site's IANA zone, for the axis.</param>
internal sealed record ExportDayChartSeries(
    long[] Timestamps,
    double?[] ExportedKwh,
    double?[] PricePerKwh,
    double?[] ImportPricePerKwh,
    double?[] Earnings,
    string PriceUnit,
    long DayStart,
    long DayEnd,
    string TimeZoneId)
{
    private static readonly TimeSpan Adjacent = TimeSpan.FromSeconds(1);

    /// <summary>The day's series, or null when the day has neither an export nor an import price: no chart then.</summary>
    public static ExportDayChartSeries? From(
        IReadOnlyList<EnergyInterval> intervals,
        DateTimeOffset dayStart,
        DateTimeOffset dayEnd,
        TimeZoneInfo zone,
        IReadOnlyList<ExportPrice> slots,
        IReadOnlyList<ExportPrice>? imports = null)
    {
        imports ??= [];
        if (slots.Count == 0 && imports.Count == 0)
        {
            return null;
        }

        var currencies = slots.Concat(imports).Select(slot => slot.Currency).Distinct(StringComparer.Ordinal).ToList();
        var oneCurrency = currencies.Count == 1;
        var ordered = intervals.OrderBy(i => i.PeriodStart).ToList();

        var timestamps = new List<long>();
        var exported = new List<double?>();
        var prices = new List<double?>();
        var importPrices = new List<double?>();
        var earnings = new List<double?>();

        void Append(long seconds, double? kwh, decimal? price, decimal? import, decimal? earned)
        {
            timestamps.Add(seconds);
            exported.Add(kwh);
            prices.Add((double?)price);
            importPrices.Add((double?)import);
            earnings.Add((double?)earned);
        }

        for (var i = 0; i < ordered.Count; i++)
        {
            var interval = ordered[i];
            // Matched by instant, so the repeated 02:00 hour of the autumn clocks change gets its own two prices.
            var price = EnergyExportPrices.PriceFor(interval.PeriodStart, interval.PeriodEnd, slots);
            var import = EnergyExportPrices.PriceFor(interval.PeriodStart, interval.PeriodEnd, imports);
            Append(interval.PeriodStart.ToUnixTimeSeconds(), interval.GridExportKwh, price, import,
                oneCurrency ? EnergyExportPrices.EarningsFor(interval, price) : null);

            var last = i == ordered.Count - 1;
            if (!last && ordered[i + 1].PeriodStart - interval.PeriodEnd <= Adjacent)
            {
                // uPlot ends a stepped line at the last point before a null, so a priced quarter followed by an
                // unpriced one closes a second before the next starts, or its price would stop at its start.
                var next = ordered[i + 1];
                var priceEnds = price is not null && EnergyExportPrices.PriceFor(next.PeriodStart, next.PeriodEnd, slots) is null;
                var importEnds = import is not null && EnergyExportPrices.PriceFor(next.PeriodStart, next.PeriodEnd, imports) is null;
                if (priceEnds || importEnds)
                {
                    Append(next.PeriodStart.ToUnixTimeSeconds() - 1, null, price, import, null);
                }

                continue;
            }

            // The step holds the price to the interval's end; then a gap, never a line across a stretch unseen.
            Append(interval.PeriodEnd.ToUnixTimeSeconds(), null, price, import, null);
            if (!last)
            {
                Append(interval.PeriodEnd.ToUnixTimeSeconds() + 1, null, null, null, null);
            }
        }

        return new ExportDayChartSeries(
            [.. timestamps],
            [.. exported],
            [.. prices],
            [.. importPrices],
            [.. earnings],
            string.Join("/", currencies) + "/kWh",
            dayStart.ToUnixTimeSeconds(),
            dayEnd.ToUnixTimeSeconds(),
            ChartTimeZone.IanaId(zone));
    }
}
