using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests.Configuration;

/// <summary>What a price limit needs before it can be switched on, and what low tariff only becomes.</summary>
public sealed class ChargePriceLimitRulesTests
{
    private static readonly TariffSettings Table = TariffSettings.None with
    {
        Provider = TariffProviderIds.Table,
        LowPricePerKwh = 2.10m,
        HighPricePerKwh = 4.80m,
    };

    [Fact]
    public void AnOutOfRangeLimitIsRefusedEvenWhileOff() =>
        Assert.Equal(PriceLimitSetResult.RefusedLimitOutOfRange, ChargePriceLimitRules.Check(new ChargePriceLimit(false, 150m), hasTariff: true));

    [Fact]
    public void OffIsAlwaysAccepted() =>
        Assert.Equal(PriceLimitSetResult.Accepted, ChargePriceLimitRules.Check(ChargePriceLimit.Off, TariffSettings.None));

    [Fact]
    public void OnWithALimitAndATariffIsAccepted() =>
        Assert.Equal(PriceLimitSetResult.Accepted, ChargePriceLimitRules.Check(new(true, 3m), Table));

    [Fact]
    public void OnWithoutALimitIsRefused() =>
        Assert.Equal(PriceLimitSetResult.RefusedNoLimit, ChargePriceLimitRules.Check(new(true, null), Table));

    [Theory]
    [InlineData(-100.01)]
    [InlineData(100.01)]
    public void ALimitOutsideTheRangeIsRefused(double limit) =>
        Assert.Equal(PriceLimitSetResult.RefusedLimitOutOfRange, ChargePriceLimitRules.Check(new(true, (decimal)limit), Table));

    [Fact]
    public void OnWithNoTariffIsRefused() =>
        Assert.Equal(PriceLimitSetResult.RefusedNoPriceSource, ChargePriceLimitRules.Check(new(true, 3m), TariffSettings.None));

    [Fact]
    public void LowTariffOnlyNeedsBothPrices() =>
        // With one price the tariff prices nothing (TariffSettings.PricesIn), so a limit at it would wait forever.
        Assert.Null(ChargePriceLimitRules.FromLowTariffOnly(Table with { HighPricePerKwh = null }));

    [Fact]
    public void LowTariffOnlyHasNoPriceUnderSpotImport() =>
        // Under spot import the tariff's prices are distribution only: the final price is always above them.
        Assert.Null(ChargePriceLimitRules.FromLowTariffOnly(Table with { ImportPricing = GridPricing.Spot }));

    [Fact]
    public void LowTariffOnlyBecomesTheLowPrice() =>
        Assert.Equal(new ChargePriceLimit(true, 2.10m), ChargePriceLimitRules.FromLowTariffOnly(Table));

    [Fact]
    public void LowTariffOnlyWithoutPricesBecomesNothing()
    {
        Assert.Null(ChargePriceLimitRules.FromLowTariffOnly(Table with { LowPricePerKwh = null }));
        Assert.Null(ChargePriceLimitRules.FromLowTariffOnly(TariffSettings.None with { LowPricePerKwh = 2.10m }));
    }
}
