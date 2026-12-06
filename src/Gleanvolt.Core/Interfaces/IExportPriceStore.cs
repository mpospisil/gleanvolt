using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// Persists what the grid pays for exported energy, as published by the export-price provider.
///
/// <para><b>History is frozen.</b> A slot that has ended is never changed by a later publish; a late
/// publish can only fill a gap where nothing overlapping is stored. A slot that has not ended is
/// replaced by whatever overlaps it in the new publish, so an hourly publish can supersede stored
/// quarter hours without the two ever coexisting.</para>
/// </summary>
public interface IExportPriceStore
{
    /// <summary>
    /// Stores accepted slots under the merge rule: a slot is skipped when any stored slot overlapping it
    /// has ended at <paramref name="now"/>; otherwise the stored slots overlapping it are replaced by it.
    /// Returns how many rows were written.
    /// </summary>
    Task<int> UpsertAsync(IReadOnlyList<ExportPrice> slots, ExportPriceOrigin origin, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Slots overlapping [<paramref name="from"/>, <paramref name="to"/>), oldest first.</summary>
    Task<IReadOnlyList<ExportPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    /// <summary>Removes slots that ended longer ago than <paramref name="retention"/>; returns how many.</summary>
    Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken);
}
