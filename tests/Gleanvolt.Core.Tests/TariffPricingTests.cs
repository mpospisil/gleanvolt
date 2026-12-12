using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests;

public sealed class TariffPricingTests
{
    [Fact]
    public void ExportPriceForPicksTheRate()
    {
        var settings = TariffSettings.None with { ExportLowPricePerKwh = 1.1m, ExportHighPricePerKwh = 1.4m };

        Assert.Equal(1.1m, settings.ExportPriceFor(TariffRate.Low));
        Assert.Equal(1.4m, settings.ExportPriceFor(TariffRate.High));
        Assert.Null(TariffSettings.None.ExportPriceFor(TariffRate.Low));
    }

    [Fact]
    public void DefaultsAreFixedImportAndSpotExport()
    {
        Assert.Equal(GridPricing.Fixed, TariffSettings.None.ImportPricing);
        Assert.Equal(GridPricing.Spot, TariffSettings.None.ExportPricing);
    }

    [Fact]
    public void ExportPricesAreCheckedOnlyWhenExportIsFixed()
    {
        var spot = TariffSettings.None with { Provider = TariffProviderIds.Table, ExportLowPricePerKwh = -1m };

        Assert.DoesNotContain(TariffRules.CheckPricing(spot), problem => !problem.IsWarning);
        Assert.Contains(TariffRules.CheckPricing(spot with { ExportPricing = GridPricing.Fixed }), problem => !problem.IsWarning);
    }

    [Fact]
    public void TheImportPricesFollowTheImportPricing()
    {
        var settings = TariffSettings.None with
        {
            LowPricePerKwh = 2.1m,
            HighPricePerKwh = 4.8m,
            DistributionLowPerKwh = 0.9m,
            DistributionHighPerKwh = 1.2m,
        };

        Assert.Equal(new TariffPrices(2.1m, 4.8m, "CZK"), settings.PricesIn("CZK"));
        Assert.Equal(new TariffPrices(0.9m, 1.2m, "CZK"), (settings with { ImportPricing = GridPricing.Spot }).PricesIn("CZK"));
        Assert.Null((settings with { ImportPricing = GridPricing.Spot, DistributionHighPerKwh = null }).PricesIn("CZK"));
    }

    [Fact]
    public void OnlyTheImportPairInUseIsChecked()
    {
        var settings = TariffSettings.None with { LowPricePerKwh = -1m, DistributionLowPerKwh = 1m };

        Assert.Contains(TariffRules.CheckPrices(settings), problem => problem.Field == TariffFields.LowPrice);
        Assert.Empty(TariffRules.CheckPrices(settings with { ImportPricing = GridPricing.Spot }));
        Assert.Contains(
            TariffRules.CheckPrices(settings with { ImportPricing = GridPricing.Spot, DistributionHighPerKwh = -1m }),
            problem => problem.Field == TariffFields.DistributionHigh);
    }
}
