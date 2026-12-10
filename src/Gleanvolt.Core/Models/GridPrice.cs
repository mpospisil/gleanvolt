namespace Gleanvolt.Core.Models;

/// <summary>One direction's price in a slot, per kWh. Either may be negative.</summary>
/// <param name="SpotPerKwh">The raw market price, or null when it is not known: history stored before grid prices had none.</param>
/// <param name="FinalPerKwh">
/// The price on the owner's terms as the provider knows them. For import, before distribution; for export, what
/// the owner is paid.
/// </param>
public sealed record GridSlotPrice(decimal? SpotPerKwh, decimal FinalPerKwh);

/// <summary>What a kWh bought from or sold to the grid is worth between two instants.</summary>
/// <param name="Start">Start of the slot.</param>
/// <param name="End">End of the slot, not included.</param>
/// <param name="Currency">ISO 4217 code of every price in the slot.</param>
/// <param name="Import">What a kWh bought costs, or null when the provider does not price import.</param>
/// <param name="Export">What a kWh sold earns, or null when the provider does not price export.</param>
public sealed record GridPrice(DateTimeOffset Start, DateTimeOffset End, string Currency, GridSlotPrice? Import, GridSlotPrice? Export);

/// <summary>Where the grid prices Gleanvolt holds came from.</summary>
/// <param name="ProviderId">The provider that published them.</param>
/// <param name="IssuedAt">When it made them.</param>
public sealed record GridPriceOrigin(string ProviderId, DateTimeOffset IssuedAt);

/// <summary>One reason published grid prices were refused.</summary>
/// <param name="Slot">The 0-based slot at fault, or null when it is the data as a whole.</param>
/// <param name="Message">In English, as the log and the API carry it.</param>
/// <param name="Phrase">The same, for the web UI to say in the viewer's language.</param>
public sealed record GridPriceProblem(int? Slot, string Message, Phrase Phrase);

/// <summary>Views of grid price slots for the consumers that need one direction.</summary>
public static class GridPrices
{
    /// <summary>
    /// The slots that price export, as their export final price, in the order given: what the export chart, the
    /// Energy page's earnings and grid export control act on. Import-only slots are left out.
    /// </summary>
    public static IReadOnlyList<ExportPrice> ExportFinal(this IReadOnlyList<GridPrice> slots) =>
    [
        .. slots
            .Where(slot => slot.Export is not null)
            .Select(slot => new ExportPrice(slot.Start, slot.End, slot.Export!.FinalPerKwh, slot.Currency)),
    ];
}
