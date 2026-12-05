namespace Gleanvolt.Core.Models;

/// <summary>What the grid pays for each kWh exported between two instants.</summary>
/// <param name="Start">Start of the slot.</param>
/// <param name="End">End of the slot, not included.</param>
/// <param name="PricePerKwh">In <paramref name="Currency"/>. May be negative.</param>
/// <param name="Currency">ISO 4217 code.</param>
public sealed record ExportPrice(DateTimeOffset Start, DateTimeOffset End, decimal PricePerKwh, string Currency);

/// <summary>Where the export prices Gleanvolt holds came from.</summary>
/// <param name="ProviderId">The provider that published them.</param>
/// <param name="IssuedAt">When it made them.</param>
public sealed record ExportPriceOrigin(string ProviderId, DateTimeOffset IssuedAt);

/// <summary>One reason published export prices were refused.</summary>
/// <param name="Slot">The 0-based slot at fault, or null when it is the data as a whole.</param>
/// <param name="Message">In English, as the log and the API carry it.</param>
/// <param name="Phrase">The same, for the web UI to say in the viewer's language.</param>
public sealed record ExportPriceProblem(int? Slot, string Message, Phrase Phrase);
