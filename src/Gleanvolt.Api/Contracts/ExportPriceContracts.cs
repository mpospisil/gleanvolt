using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Contracts;

/// <summary>
/// One export price slot: what the grid pays per exported kWh, the grid-price provider's export final price,
/// over a stretch of 5 to 60 minutes.
/// </summary>
/// <param name="Start">Start of the slot, inclusive.</param>
/// <param name="End">End of the slot, exclusive.</param>
/// <param name="PricePerKwh">In <paramref name="Currency"/>. May be negative: exporting then costs money.</param>
/// <param name="Currency">ISO 4217 code.</param>
public sealed record ExportPriceSlotResponse(DateTimeOffset Start, DateTimeOffset End, decimal PricePerKwh, string Currency)
{
    internal static ExportPriceSlotResponse From(ExportPrice slot) => new(slot.Start, slot.End, slot.PricePerKwh, slot.Currency);
}

/// <summary>The export price slots for a requested range, oldest first.</summary>
/// <param name="From">The start of the range that was queried, inclusive.</param>
/// <param name="To">The end of the range that was queried, exclusive.</param>
/// <param name="Count">How many slots came back.</param>
/// <param name="Slots">Every stored slot that overlaps the range, so one straddling either end is included.</param>
public sealed record ExportPriceSeriesResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    int Count,
    IReadOnlyList<ExportPriceSlotResponse> Slots);
