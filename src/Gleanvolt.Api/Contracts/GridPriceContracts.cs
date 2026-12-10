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
