using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests.Models;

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
        var interval = Interval(T0, exportKwh: 0.80);

        Assert.Equal(-0.40m, EnergyExportPrices.EarningsFor(interval, -0.50m));
    }

    [Fact]
    public void No_price_no_earnings()
    {
        Assert.Null(EnergyExportPrices.EarningsFor(Interval(T0, exportKwh: 0.2), null));
    }
    [Fact]
    public void ValueFor_a_covered_interval_is_price_earnings_and_currency()
    {
        var value = EnergyExportPrices.ValueFor(Interval(T0, exportKwh: 0.4), [Slot(0, 15, 2.50m)]);

        Assert.Equal(new ExportValue(2.50m, 1.00m, "CZK"), value);
    }

    [Fact]
    public void ValueFor_a_partly_covered_interval_is_null() =>
        Assert.Null(EnergyExportPrices.ValueFor(Interval(T0, 0.4), [Slot(0, 10, 2.50m)]));

    [Fact]
    public void ValueFor_slots_in_two_currencies_is_null() =>
        Assert.Null(EnergyExportPrices.ValueFor(Interval(T0, 0.4),
            [Slot(0, 5, 1m), new ExportPrice(T0.AddMinutes(5), T0.AddMinutes(15), 1m, "EUR")]));

    [Fact]
    public void ValueFor_ignores_a_slot_in_another_currency_outside_the_interval() =>
        Assert.NotNull(EnergyExportPrices.ValueFor(Interval(T0, 0.4),
            [Slot(0, 15, 1m), new ExportPrice(T0.AddMinutes(15), T0.AddMinutes(30), 1m, "EUR")]));

    [Fact]
    public void ValueFor_a_negative_price_earns_negative() =>
        Assert.Equal(-0.2m, EnergyExportPrices.ValueFor(Interval(T0, 0.4), [Slot(0, 15, -0.5m)])!.Earnings);

    private static EnergyInterval Interval(DateTimeOffset start, double exportKwh) => new(
        PeriodStart: start,
        PeriodEnd: start.AddMinutes(15),
        TimeZoneId: "Europe/Prague",
        LocalDate: DateOnly.FromDateTime(start.UtcDateTime),
        SolarKwh: 1,
        ForecastSolarKwh: null,
        GridImportKwh: 0,
        GridExportKwh: exportKwh,
        EvKwh: 0,
        BatteryChargeKwh: 0,
        BatteryDischargeKwh: 0,
        SocStartPercent: 60,
        SocEndPercent: 60,
        SocMinPercent: 60,
        SocMaxPercent: 60,
        SocMeanPercent: 60,
        Covered: TimeSpan.FromMinutes(15),
        SampleCount: 180);
}
