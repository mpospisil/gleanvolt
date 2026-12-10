using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Contracts;

/// <summary>One direction's price in a slot, per kWh. Either may be negative.</summary>
/// <param name="SpotPerKwh">The raw market price, without fees, distribution or tax; null when not known (prices stored before grid prices carried none).</param>
/// <param name="FinalPerKwh">
/// The price on the owner's terms as the provider knows them. For import: what the owner pays before distribution.
/// For export: what the owner is paid.
/// </param>
public sealed record GridSlotPriceResponse(decimal? SpotPerKwh, decimal FinalPerKwh)
{
    internal static GridSlotPriceResponse? From(GridSlotPrice? price) =>
        price is null ? null : new(price.SpotPerKwh, price.FinalPerKwh);
}

/// <summary>One grid price slot as the grid-price provider published it, over a stretch of 5 to 60 minutes.</summary>
/// <param name="Start">Start of the slot, inclusive.</param>
/// <param name="End">End of the slot, exclusive.</param>
/// <param name="Currency">ISO 4217 code of both directions' prices.</param>
/// <param name="Import">What a kWh bought from the grid costs; null when the provider does not price import.</param>
/// <param name="Export">What a kWh sold to the grid earns; null when the provider does not price export.</param>
public sealed record GridPriceSlotResponse(
    DateTimeOffset Start,
    DateTimeOffset End,
    string Currency,
    GridSlotPriceResponse? Import,
    GridSlotPriceResponse? Export)
{
    internal static GridPriceSlotResponse From(GridPrice slot) =>
        new(slot.Start, slot.End, slot.Currency, GridSlotPriceResponse.From(slot.Import), GridSlotPriceResponse.From(slot.Export));
}

/// <summary>The grid price slots for a requested range, oldest first.</summary>
/// <param name="From">The start of the range that was queried, inclusive.</param>
/// <param name="To">The end of the range that was queried, exclusive.</param>
/// <param name="Count">How many slots came back.</param>
/// <param name="Slots">Every stored slot that overlaps the range, so one straddling either end is included.</param>
public sealed record GridPriceSeriesResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    int Count,
    IReadOnlyList<GridPriceSlotResponse> Slots);

/// <summary>One stretch of the resolved price timeline: import and export, final and spot, per kWh. Null is not known.</summary>
/// <param name="Start">Start of the stretch, inclusive.</param>
/// <param name="End">End of the stretch, exclusive.</param>
/// <param name="ImportFinalPerKwh">What a kWh bought costs, distribution included.</param>
/// <param name="ImportSpotPerKwh">The market price of import, when import is priced by the grid price plugin.</param>
/// <param name="ExportFinalPerKwh">What a kWh sold earns.</param>
/// <param name="ExportSpotPerKwh">The market price of export, when export is priced by the grid price plugin.</param>
public sealed record ResolvedGridPriceResponse(
    DateTimeOffset Start,
    DateTimeOffset End,
    decimal? ImportFinalPerKwh,
    decimal? ImportSpotPerKwh,
    decimal? ExportFinalPerKwh,
    decimal? ExportSpotPerKwh)
{
    internal static ResolvedGridPriceResponse From(ResolvedGridPrice slot) =>
        new(slot.Start, slot.End, slot.ImportFinal, slot.ImportSpot, slot.ExportFinal, slot.ExportSpot);
}

/// <summary>The resolved price timeline for a requested range.</summary>
/// <param name="From">The start of the range that was queried, inclusive.</param>
/// <param name="To">The end of the range that was queried, exclusive.</param>
/// <param name="Currency">ISO 4217 code of every price: the site's.</param>
/// <param name="Slots">The stretches, in order and without overlap; a stretch where nothing is known is left out.</param>
public sealed record GridPriceTimelineResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    string Currency,
    IReadOnlyList<ResolvedGridPriceResponse> Slots);
