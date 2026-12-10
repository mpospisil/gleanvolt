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
}
