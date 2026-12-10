namespace Gleanvolt.Core.Models;

/// <summary>What the grid pays for each kWh exported between two instants: a grid price slot's export final price.</summary>
/// <param name="Start">Start of the slot.</param>
/// <param name="End">End of the slot, not included.</param>
/// <param name="PricePerKwh">In <paramref name="Currency"/>. May be negative.</param>
/// <param name="Currency">ISO 4217 code.</param>
public sealed record ExportPrice(DateTimeOffset Start, DateTimeOffset End, decimal PricePerKwh, string Currency);
