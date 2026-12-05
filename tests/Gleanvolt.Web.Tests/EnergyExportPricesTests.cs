using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>Matching the price feed's slots to the recorded quarter hours, and what the export earned.</summary>
public class EnergyExportPricesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 8, 12, 8, 0, 0, TimeSpan.Zero);

    private static ExportPrice Slot(int fromMinute, int toMinute, decimal price) =>
        new(T0.AddMinutes(fromMinute), T0.AddMinutes(toMinute), price, "CZK");

    [Fact]
    public void Same_quarter_is_its_slot_price()
    {
        var price = EnergyExportPrices.PriceFor(T0, T0.AddMinutes(15), [Slot(0, 15, 1.25m)]);

        Assert.Equal(1.25m, price);
    }

    [Fact]
    public void An_hour_slot_prices_each_of_its_quarters()
    {
        var slots = new[] { Slot(0, 60, 2.00m) };

        for (var q = 0; q < 4; q++)
        {
            Assert.Equal(2.00m, EnergyExportPrices.PriceFor(T0.AddMinutes(q * 15), T0.AddMinutes(q * 15 + 15), slots));
        }
    }

    [Fact]
    public void A_half_hour_interval_averages_two_quarters()
    {
        var price = EnergyExportPrices.PriceFor(T0, T0.AddMinutes(30), [Slot(0, 15, 1.00m), Slot(15, 30, 2.00m)]);

        Assert.Equal(1.50m, price);
    }

    [Fact]
    public void A_partly_covered_interval_has_no_price()
    {
        Assert.Null(EnergyExportPrices.PriceFor(T0, T0.AddMinutes(15), [Slot(0, 10, 1.00m)]));
        Assert.Null(EnergyExportPrices.PriceFor(T0, T0.AddMinutes(15), [Slot(5, 20, 1.00m)]));
        Assert.Null(EnergyExportPrices.PriceFor(T0, T0.AddMinutes(30), [Slot(0, 10, 1.00m), Slot(20, 30, 1.00m)]));
        Assert.Null(EnergyExportPrices.PriceFor(T0, T0.AddMinutes(15), []));
    }

    [Fact]
    public void Earnings_are_export_times_price()
    {
        var interval = TestIntervals.Sample(T0, gridExportKwh: 0.80);

        Assert.Equal(-0.40m, EnergyExportPrices.EarningsFor(interval, -0.50m));
    }

    [Fact]
    public void No_price_no_earnings()
    {
        Assert.Null(EnergyExportPrices.EarningsFor(TestIntervals.Sample(T0), null));
    }
}
