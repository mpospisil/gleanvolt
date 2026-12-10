using Gleanvolt.Core.Interfaces;

namespace Gleanvolt.Core.Models;

/// <summary>
/// Whether a grid price plugin is set up: one paired with Gleanvolt, connected right now or not. Grid export
/// control needs one to switch on, and the Grid export page and its link show for one (2026-12-09).
/// </summary>
public static class GridPriceFeed
{
    /// <summary>The kind's id; the same as the contract's <c>GridPriceContract.Kind</c>.</summary>
    public const string Kind = "grid-price";

    // A provider that is remembered is a paired one; Find returns an entry for every kind this build has.
    public static bool IsConfigured(IExternalProviders providers) =>
        providers.Find(Kind)?.RememberedProviderId is not null;

    /// <summary>
    /// Whether export has somewhere to get a price from, which grid export control needs: a paired grid price plugin
    /// when export is priced by it, or a tariff with an export price entered when export is fixed.
    /// </summary>
    public static bool ExportPriceConfigured(TariffSettings settings, IExternalProviders providers)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.ExportPricing == GridPricing.Spot
            ? IsConfigured(providers)
            : !settings.Selects(TariffProviderIds.None)
                && (settings.ExportLowPricePerKwh is not null || settings.ExportHighPricePerKwh is not null);
    }
}
