using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// The resolved import and export prices over a range: the grid price plugin's slots, the tariff and the owner's
/// pricing settings put together by <see cref="Strategies.GridPriceResolver"/>. What every surface and rule reads
/// prices from.
/// </summary>
public interface IGridPriceTimelineSource
{
    /// <summary>
    /// The prices over [<paramref name="from"/>, <paramref name="to"/>). Never throws for a store that cannot be read:
    /// the plugin's prices are then unknown, and the tariff's still count.
    /// </summary>
    Task<GridPriceTimeline> GetAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
}
