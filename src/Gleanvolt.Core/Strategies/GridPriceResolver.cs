using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Strategies;

/// <summary>
/// Works out the final and spot price of import and export from the grid price plugin's slots, the tariff and the
/// owner's pricing settings: the one place the grid-price design's table lives.
///
/// <list type="table">
/// <item><term>Import, Fixed</term><description>final: the tariff's price at the instant; no spot.</description></item>
/// <item><term>Import, Spot</term><description>final: the slot's import final plus the tariff's price (distribution),
/// unknown when either is missing; spot: the slot's.</description></item>
/// <item><term>Export, Fixed</term><description>final: the window's own export price, else the rate's; no spot.</description></item>
/// <item><term>Export, Spot</term><description>the slot's export final and spot.</description></item>
/// </list>
/// </summary>
public static class GridPriceResolver
{
    /// <summary>The resolved prices over [<paramref name="from"/>, <paramref name="to"/>).</summary>
    /// <param name="slots">The grid price plugin's slots; those in another currency than <paramref name="currency"/> are ignored.</param>
    /// <param name="tariff">The tariff over the range, or null without one.</param>
    /// <param name="settings">How each direction is priced, and the fixed export prices.</param>
    /// <param name="currency">The site's currency.</param>
    /// <param name="from">Start of the range.</param>
    /// <param name="to">End of the range, not included.</param>
    public static GridPriceTimeline Resolve(
        IReadOnlyList<GridPrice> slots,
        TariffTimeline? tariff,
        TariffSettings settings,
        string currency,
        DateTimeOffset from,
        DateTimeOffset to)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(settings);

        if (to <= from)
        {
            return GridPriceTimeline.Empty;
        }

        var site = currency.Trim();
        var priced = slots
            .Where(slot => slot.End > from && slot.Start < to
                && string.Equals(slot.Currency.Trim(), site, StringComparison.OrdinalIgnoreCase))
            .OrderBy(slot => slot.Start)
            .ToList();

        // Every instant where something may change: the range's ends, and each slot's and tariff window's edges inside it.
        var edges = new SortedSet<DateTimeOffset>(Comparer<DateTimeOffset>.Create((a, b) => a.UtcTicks.CompareTo(b.UtcTicks))) { from, to };
        foreach (var slot in priced)
        {
            AddInside(edges, slot.Start, from, to);
            AddInside(edges, slot.End, from, to);
        }

        foreach (var window in tariff?.Windows ?? [])
        {
            AddInside(edges, window.Window.Start, from, to);
            AddInside(edges, window.Window.End, from, to);
        }

        var resolved = new List<ResolvedGridPrice>();
        var points = edges.ToList();
        for (var i = 0; i < points.Count - 1; i++)
        {
            var start = points[i];
            var slot = priced.FirstOrDefault(candidate => candidate.Start <= start && start < candidate.End);
            var window = tariff?.WindowAt(start);
            var tariffPrice = tariff?.PriceAt(start);

            decimal? importFinal;
            decimal? importSpot;
            if (settings.ImportPricing == GridPricing.Spot)
            {
                importSpot = slot?.Import?.SpotPerKwh;
                importFinal = slot?.Import?.FinalPerKwh + tariffPrice;
            }
            else
            {
                importSpot = null;
                importFinal = tariffPrice;
            }

            decimal? exportFinal;
            decimal? exportSpot;
            if (settings.ExportPricing == GridPricing.Spot)
            {
                exportSpot = slot?.Export?.SpotPerKwh;
                exportFinal = slot?.Export?.FinalPerKwh;
            }
            else
            {
                exportSpot = null;
                exportFinal = window is null ? null : window.ExportPricePerKwh ?? settings.ExportPriceFor(window.Rate);
            }

            if (importFinal is null && importSpot is null && exportFinal is null && exportSpot is null)
            {
                continue;
            }

            resolved.Add(new ResolvedGridPrice(start, points[i + 1], site, importFinal, importSpot, exportFinal, exportSpot));
        }

        return new GridPriceTimeline(resolved)
        {
            // Every import final has a tariff price in it (the whole of it, or the distribution added).
            UsesTariffPrices = resolved.Any(slot =>
                slot.ImportFinal is not null || (settings.ExportPricing == GridPricing.Fixed && slot.ExportFinal is not null)),
        };
    }

    private static void AddInside(SortedSet<DateTimeOffset> edges, DateTimeOffset edge, DateTimeOffset from, DateTimeOffset to)
    {
        if (edge > from && edge < to)
        {
            edges.Add(edge);
        }
    }
}
