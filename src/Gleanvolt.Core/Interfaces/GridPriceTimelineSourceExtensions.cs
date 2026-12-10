using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>Reading one moment from an <see cref="IGridPriceTimelineSource"/>.</summary>
public static class GridPriceTimelineSourceExtensions
{
    /// <summary>
    /// The resolved prices over the stretch covering <paramref name="at"/>, or null when nothing is known then. Under
    /// spot import its <see cref="ResolvedGridPrice.ImportFinal"/> is the plugin's price plus distribution, which is
    /// what a grid kWh costs; the tariff's own price is then only the distribution (#544).
    /// </summary>
    public static async Task<ResolvedGridPrice?> PriceAtAsync(
        this IGridPriceTimelineSource source, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        var timeline = await source.GetAsync(at, at.AddMinutes(1), cancellationToken).ConfigureAwait(false);
        return timeline.At(at);
    }
}
