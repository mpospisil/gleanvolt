using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// Persists what grid energy costs and earns, slot by slot, as published by the grid-price provider.
///
/// <para><b>History is frozen.</b> A slot that has ended is never changed by a later publish; a late
/// publish can only fill a gap where nothing overlapping is stored. A slot that has not ended is
/// replaced, both directions, by whatever overlaps it in the new publish, so an hourly publish can
/// supersede stored quarter hours without the two ever coexisting.</para>
/// </summary>
public interface IGridPriceStore
{
    /// <summary>
    /// Stores accepted slots under the merge rule: a slot is skipped when any stored slot overlapping it
    /// has ended at <paramref name="now"/>; otherwise the stored slots overlapping it are replaced by it.
    /// Returns how many rows were written.
    /// </summary>
    Task<int> UpsertAsync(IReadOnlyList<GridPrice> slots, GridPriceOrigin origin, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Slots overlapping [<paramref name="from"/>, <paramref name="to"/>), oldest first.</summary>
    Task<IReadOnlyList<GridPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    /// <summary>Removes slots that ended longer ago than <paramref name="retention"/>; returns how many.</summary>
    Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken);
}

/// <summary>The export side of the store, for the consumers that act on export prices alone.</summary>
public static class GridPriceStoreExtensions
{
    /// <summary>The slots overlapping the range that price export, as their export final price (<see cref="GridPrices.ExportFinal"/>).</summary>
    public static async Task<IReadOnlyList<ExportPrice>> GetExportSlotsAsync(
        this IGridPriceStore store, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        return (await store.GetSlotsAsync(from, to, cancellationToken).ConfigureAwait(false)).ExportFinal();
    }
}
