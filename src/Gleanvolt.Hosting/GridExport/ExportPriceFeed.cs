using Gleanvolt.Core.Interfaces;
using Gleanvolt.Providers.Contracts.ExportPrice;

namespace Gleanvolt.Hosting.GridExport;

/// <summary>Whether an export price feed is set up.</summary>
internal static class ExportPriceFeed
{
    // A provider that is remembered is a paired one; Find returns an entry for every kind this build has.
    public static bool IsConfigured(IExternalProviders providers) =>
        providers.Find(ExportPriceContract.Kind)?.RememberedProviderId is not null;
}
