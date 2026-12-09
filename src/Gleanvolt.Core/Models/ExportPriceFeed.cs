using Gleanvolt.Core.Interfaces;

namespace Gleanvolt.Core.Models;

/// <summary>
/// Whether an export price plugin is set up: one paired with Gleanvolt, connected right now or not. Grid export
/// control needs one to switch on, and the Grid export page and its link show for one (2026-12-09).
/// </summary>
public static class ExportPriceFeed
{
    /// <summary>The kind's id; the same as the contract's <c>ExportPriceContract.Kind</c>.</summary>
    public const string Kind = "export-price";

    // A provider that is remembered is a paired one; Find returns an entry for every kind this build has.
    public static bool IsConfigured(IExternalProviders providers) =>
        providers.Find(Kind)?.RememberedProviderId is not null;
}
