namespace Gleanvolt.Core.Models;

/// <summary>Which price a rule judges by: the final price (what is paid or earned), or the market's spot price alone.</summary>
public enum PriceBasis
{
    /// <summary>The final price.</summary>
    Final,

    /// <summary>The spot price, known only for a direction priced by the grid price plugin.</summary>
    Spot,
}

/// <summary>
/// The import and export price over one stretch, as the owner's pricing settings make them (the grid-price design,
/// 2026-12-10). Final prices are what a rule judges by and what the charts draw; spot prices are the market's alone.
/// Each is null when not known.
/// </summary>
/// <param name="Start">Start of the stretch.</param>
/// <param name="End">End of the stretch, not included.</param>
/// <param name="Currency">ISO 4217 code of every price here: the site's.</param>
/// <param name="ImportFinal">What a kWh bought costs, distribution included.</param>
/// <param name="ImportSpot">The market price of import, when import is priced by the grid price plugin.</param>
/// <param name="ExportFinal">What a kWh sold earns.</param>
/// <param name="ExportSpot">The market price of export, when export is priced by the grid price plugin.</param>
public sealed record ResolvedGridPrice(
    DateTimeOffset Start,
    DateTimeOffset End,
    string Currency,
    decimal? ImportFinal,
    decimal? ImportSpot,
    decimal? ExportFinal,
    decimal? ExportSpot);

/// <summary>
/// Resolved prices over a range, in time order and without overlap. A stretch where nothing is known is left out, so
/// a gap means "no price", never a price of zero.
/// </summary>
/// <param name="Slots">The stretches.</param>
public sealed record GridPriceTimeline(IReadOnlyList<ResolvedGridPrice> Slots)
{
    /// <summary>
    /// Whether a price here came from the tariff: a fixed import or export price, or distribution added to a plugin's
    /// import price. Tariff prices are today's, so a past day priced with them shows any change made since.
    /// </summary>
    public bool UsesTariffPrices { get; init; }

    /// <summary>No prices at all.</summary>
    public static GridPriceTimeline Empty { get; } = new([]);

    /// <summary>The stretch covering <paramref name="instant"/>, or null.</summary>
    public ResolvedGridPrice? At(DateTimeOffset instant) =>
        Slots.FirstOrDefault(slot => slot.Start <= instant && instant < slot.End);

    /// <summary>
    /// The stretches with a known export final price, as that price: what the export chart, the Energy page's earnings
    /// and grid export control act on.
    /// </summary>
    public IReadOnlyList<ExportPrice> ExportFinal() => ExportPrices(PriceBasis.Final);

    /// <summary>The stretches with a known export price on <paramref name="basis"/>, as that price.</summary>
    public IReadOnlyList<ExportPrice> ExportPrices(PriceBasis basis) =>
    [
        .. Slots
            .Select(slot => (slot, price: basis == PriceBasis.Spot ? slot.ExportSpot : slot.ExportFinal))
            .Where(pair => pair.price is not null)
            .Select(pair => new ExportPrice(pair.slot.Start, pair.slot.End, pair.price!.Value, pair.slot.Currency)),
    ];

    /// <summary>The stretches with a known import price, as their import final price, in the same shape as <see cref="ExportFinal"/>.</summary>
    public IReadOnlyList<ExportPrice> ImportFinal() => ImportPrices(PriceBasis.Final);

    /// <summary>The stretches with a known import price on <paramref name="basis"/>, as that price.</summary>
    public IReadOnlyList<ExportPrice> ImportPrices(PriceBasis basis) =>
    [
        .. Slots
            .Select(slot => (slot, price: basis == PriceBasis.Spot ? slot.ImportSpot : slot.ImportFinal))
            .Where(pair => pair.price is not null)
            .Select(pair => new ExportPrice(pair.slot.Start, pair.slot.End, pair.price!.Value, pair.slot.Currency)),
    ];
}
