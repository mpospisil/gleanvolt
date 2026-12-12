using Gleanvolt.Core.Models;
using System.Net;
using System.Text.Json;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// The tariff over the API (issue #265): the timeline and the rate now, the strategies there are, and
/// the settings — refused by the same rules Settings uses, with each problem's field and row, and
/// never costing an unselected strategy its settings.
/// </summary>
public sealed class TariffEndpointTests : IAsyncDisposable
{
    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    // The test clock is 14:00 on Thursday 15 January 2026, in Prague.
    private static object Night(string provider = "Table") => new
    {
        provider,
        lowPricePerKwh = 2.10m,
        highPricePerKwh = 4.80m,
        settings = new
        {
            table = new
            {
                weekday = new[] { new { start = "22:00", end = "24:00" }, new { start = "0:00", end = "06:00" } },
                weekend = Array.Empty<object>(),
            },
        },
    };

    [Fact]
    public async Task WithNoTariffTheTimelineIsEmptyAndThereIsNoRateNow()
    {
        var client = await _host.StartAsync();

        var tariff = await (await client.GetAsync("/api/v1/tariff")).ReadAsync();

        Assert.Equal("None", tariff.Text("provider"));
        Assert.Equal("CZK", tariff.Text("currency"));
        Assert.Equal(JsonValueKind.Null, tariff.GetProperty("now").ValueKind);
        Assert.Equal(0, tariff.GetProperty("windows").GetArrayLength());
    }

    [Fact]
    public async Task ListsTheStrategiesAndWhichIsSelected()
    {
        var client = await _host.StartAsync();

        var providers = await (await client.GetAsync("/api/v1/tariff/providers")).ReadAsync();

        Assert.Equal(["None", "Table"], providers.EnumerateArray().Select(provider => provider.Text("id")));
        Assert.True(providers[0].GetProperty("selected").GetBoolean());
    }

    [Fact]
    public async Task APutAppliesAtOnceAndTheTimelineSaysSo()
    {
        var client = await _host.StartAsync();

        var saved = await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var tariff = await (await client.GetAsync("/api/v1/tariff")).ReadAsync();
        var now = tariff.GetProperty("now");

        Assert.Equal("Table", tariff.Text("provider"));
        Assert.Equal("high", now.Text("rate"));
        Assert.Equal(4.80, now.Number("pricePerKwh"));
        Assert.Equal(
            new DateTimeOffset(2026, 1, 15, 22, 0, 0, TimeSpan.FromHours(1)),
            now.GetProperty("until").GetDateTimeOffset());
        Assert.Equal("low", tariff.GetProperty("windows")[0].Text("rate"));
    }

    [Fact]
    public async Task TheStoredTableComesBackNormalized()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());

        var settings = await (await client.GetAsync("/api/v1/tariff/settings")).ReadAsync();
        var weekday = settings.GetProperty("settings").GetProperty("table").GetProperty("weekday");

        Assert.Equal("00:00", weekday[0].Text("start"));
        Assert.Equal("22:00", weekday[1].Text("start"));
    }

    [Fact]
    public async Task AnInvalidTableIsA400ListingEachProblemAndNothingIsStored()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/tariff/settings", new
        {
            provider = "Table",
            settings = new
            {
                table = new
                {
                    weekday = new[] { new { start = "05:00", end = "07:00" }, new { start = "06:00", end = "08:00" } },
                    weekend = new[] { new { start = "22:00", end = "06:00" } },
                },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problems = (await response.ReadAsync()).GetProperty("problems").EnumerateArray().ToList();

        Assert.Equal(3, problems.Count);
        Assert.Contains(problems, problem => problem.Text("field") == "table.weekday" && problem.GetProperty("row").GetInt32() == 1);
        Assert.Contains(problems, problem => problem.Text("field") == "table.weekend" && problem.Text("message")!.Contains("Split a period"));
        Assert.Equal(0, _host.Tariff.Saves);
    }

    [Fact]
    public async Task AnUnknownStrategyIsA400OnTheProvider()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/tariff/settings", new { provider = "Egd" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("provider", (await response.ReadAsync()).GetProperty("problems")[0].Text("field"));
    }

    [Fact]
    public async Task WarningsAreSavedThroughAndReturned()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/tariff/settings", new
        {
            provider = "Table",
            lowPricePerKwh = 9m,
            highPricePerKwh = 4m,
            settings = new { table = new { weekday = new[] { new { start = "00:00", end = "06:00" } } } },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var warning = Assert.Single((await response.ReadAsync()).GetProperty("warnings").EnumerateArray());
        Assert.Equal("lowPricePerKwh", warning.Text("field"));
    }

    [Fact]
    public async Task SelectingNoneKeepsTheTableForLater()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());

        var response = await client.PutAsJsonAsync("/api/v1/tariff/settings", new { provider = "None" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var settings = await (await client.GetAsync("/api/v1/tariff/settings")).ReadAsync();
        Assert.Equal("None", settings.Text("provider"));
        Assert.Equal(2, settings.GetProperty("settings").GetProperty("table").GetProperty("weekday").GetArrayLength());

        var tariff = await (await client.GetAsync("/api/v1/tariff")).ReadAsync();
        Assert.Equal(0, tariff.GetProperty("windows").GetArrayLength());
    }

    [Fact]
    public async Task AMissingProviderIsA400()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/tariff/settings", new { lowPricePerKwh = 1m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EveryTariffRouteNeedsAKey()
    {
        await _host.StartAsync();
        var anonymous = _host.Anonymous();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/tariff")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/tariff/settings")).StatusCode);
    }

    // -- The price limit (once low tariff only, #274)

    [Fact]
    public async Task PriceLimitsAreOffByDefaultAndCarryTheLowTariffsPrice()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());

        var limits = await (await client.GetAsync("/api/v1/charging/price-limit")).ReadAsync();

        Assert.False(limits.GetProperty("fastNoBattery").GetProperty("enabled").GetBoolean());
        Assert.False(limits.GetProperty("solarGrid").GetProperty("enabled").GetBoolean());
        Assert.Equal(2.10m, limits.GetProperty("lowTariffPricePerKwh").GetDecimal());
    }

    [Fact]
    public async Task APriceLimitPutSetsOnlyTheModesItNames()
    {
        var client = await _host.StartAsync();

        var first = await (await client.PutAsJsonAsync("/api/v1/charging/price-limit",
            new { solarGrid = new { enabled = true, maxPricePerKwh = 3.25m } })).ReadAsync();

        Assert.True(first.GetProperty("solarGrid").GetProperty("enabled").GetBoolean());
        Assert.Equal(3.25m, first.GetProperty("solarGrid").GetProperty("maxPricePerKwh").GetDecimal());
        Assert.False(first.GetProperty("fastNoBattery").GetProperty("enabled").GetBoolean());
        // The value (one for every mode), then the mode it was sent with turned on.
        Assert.Equal(2, _host.PriceLimits.Sets.Count);
        var (mode, limit, source) = _host.PriceLimits.Sets[^1];
        Assert.Equal(Gleanvolt.Core.Enums.ChargeControlMode.SolarGrid, mode);
        Assert.Equal(new Gleanvolt.Core.Models.ChargePriceLimit(true, 3.25m), limit);
        Assert.Equal($"API ({ApiTestHost.KeyName})", source);
    }

    [Theory]
    [InlineData(null, "needs maxPricePerKwh")]
    [InlineData(150.0, "-100 to 100")]
    public async Task APriceLimitWithoutAUsableLimitIsRefused(double? max, string said)
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/charging/price-limit",
            new { fastNoBattery = new { enabled = true, maxPricePerKwh = (decimal?)max } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(said, await response.Content.ReadAsStringAsync());
        Assert.Empty(_host.PriceLimits.Sets);
    }

    [Fact]
    public async Task APriceLimitWithNoTariffIsRefused()
    {
        var client = await _host.StartAsync();
        _host.PriceLimits.HasTariff = false;

        var response = await client.PutAsJsonAsync("/api/v1/charging/price-limit",
            new { fastNoBattery = new { enabled = true, maxPricePerKwh = 2.10m } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("needs a tariff", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheOldLowTariffOnlyPutSetsALimitAtTheLowPrice()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());

        var flags = await (await client.PutAsJsonAsync("/api/v1/charging/low-tariff-only", new { solarGrid = true })).ReadAsync();

        Assert.True(flags.GetProperty("solarGrid").GetBoolean());
        Assert.False(flags.GetProperty("fastNoBattery").GetBoolean());
        Assert.Equal(new Gleanvolt.Core.Models.ChargePriceLimit(true, 2.10m), _host.PriceLimits.LimitFor(Gleanvolt.Core.Enums.ChargeControlMode.SolarGrid));

        var off = await (await client.PutAsJsonAsync("/api/v1/charging/low-tariff-only", new { solarGrid = false })).ReadAsync();
        Assert.False(off.GetProperty("solarGrid").GetBoolean());
    }

    [Fact]
    public async Task TheOldLowTariffOnlyPutIsRefusedWithNoLowPrice()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/charging/low-tariff-only", new { fastNoBattery = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("no low price", await response.Content.ReadAsStringAsync());
    }

    // #544: under spot import the tariff's prices are only the distribution, and the price now is the whole price.
    [Fact]
    public async Task UnderSpotImportThePriceNowIsThePluginsPricePlusDistribution()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());
        _host.Tariff.Stored = _host.Tariff.Read() with { ImportPricing = GridPricing.Spot, DistributionLowPerKwh = 2.10m, DistributionHighPerKwh = 4.80m };
        var hour = new DateTimeOffset(_host.Now.Year, _host.Now.Month, _host.Now.Day, _host.Now.Hour, 0, 0, _host.Now.Offset);
        _host.Prices.GridSlots.Add(new GridPrice(hour, hour.AddHours(1), _host.Tariff.Currency, new GridSlotPrice(1.50m, 1.50m), null));

        var tariff = await (await client.GetAsync("/api/v1/tariff")).ReadAsync();

        Assert.Equal("spot", tariff.Text("importPricing"));
        Assert.Equal(6.30, tariff.GetProperty("now").Number("pricePerKwh"));
        Assert.Equal(4.80, tariff.Number("highPricePerKwh"));
    }

    [Fact]
    public async Task UnderSpotImportWithNoPluginPriceThePriceNowIsUnknown()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());
        _host.Tariff.Stored = _host.Tariff.Read() with { ImportPricing = GridPricing.Spot };

        var now = (await (await client.GetAsync("/api/v1/tariff")).ReadAsync()).GetProperty("now");

        Assert.Equal(JsonValueKind.Null, now.GetProperty("pricePerKwh").ValueKind);
    }

    [Fact]
    public async Task TheOldLowTariffOnlyPutUnderSpotImportPointsToThePriceLimit()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());
        _host.Tariff.Stored = _host.Tariff.Read() with { ImportPricing = GridPricing.Spot };

        var response = await client.PutAsJsonAsync("/api/v1/charging/low-tariff-only", new { fastNoBattery = true });
        var said = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("/charging/price-limit", said);
        Assert.DoesNotContain("Enter the tariff's prices", said);
    }

    [Fact]
    public async Task TheStatusSaysWhenAModeIsWaitingAboveItsLimit()
    {
        var client = await _host.StartAsync();
        var until = new DateTimeOffset(2026, 1, 15, 22, 0, 0, TimeSpan.FromHours(1));
        var limit = new Gleanvolt.Core.Models.PriceLimitStatus(true, until, Gleanvolt.Core.Models.PriceGateReason.AboveLimit, 4.80m, 2.10m, until.AddHours(26));
        _host.Status.Set(Fixtures.Status() with
        {
            Mode = Gleanvolt.Core.Enums.ChargeControlMode.FastNoBattery,
            PriceLimit = limit,
            LowTariff = limit.AsLowTariff(),
        });

        var status = await (await client.GetAsync("/api/v1/status")).ReadAsync();
        var price = status.GetProperty("priceLimit");

        Assert.True(price.GetProperty("waiting").GetBoolean());
        Assert.Equal("aboveLimit", price.Text("reason"));
        Assert.Equal(4.80m, price.GetProperty("pricePerKwh").GetDecimal());
        Assert.Equal(2.10m, price.GetProperty("limitPerKwh").GetDecimal());
        Assert.Equal(until, price.GetProperty("until").GetDateTimeOffset());
        Assert.True(status.GetProperty("lowTariff").GetProperty("waiting").GetBoolean());
    }

    [Fact]
    public async Task APutSetsPricingAndExportPrices()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/tariff/settings", new
        {
            provider = "Table",
            lowPricePerKwh = 2.10m,
            highPricePerKwh = 4.80m,
            importPricing = "spot",
            exportPricing = "fixed",
            exportLowPricePerKwh = 0.90m,
            exportHighPricePerKwh = 1.10m,
        });
        var body = await response.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("spot", body.Text("importPricing"));
        Assert.Equal("fixed", body.Text("exportPricing"));
        Assert.Equal(0.9, body.Number("exportLowPricePerKwh"));
        Assert.Equal(GridPricing.Spot, _host.Tariff.Read().ImportPricing);
        Assert.Equal(1.10m, _host.Tariff.Read().ExportHighPricePerKwh);
    }

    [Fact]
    public async Task APutWithoutTheNewFieldsKeepsThem()
    {
        var client = await _host.StartAsync();
        _host.Tariff.Stored = TariffSettings.None with
        {
            ImportPricing = GridPricing.Spot,
            ExportPricing = GridPricing.Fixed,
            ExportLowPricePerKwh = 0.9m,
            ExportHighPricePerKwh = 1.1m,
            DistributionLowPerKwh = 0.5m,
            DistributionHighPerKwh = 0.7m,
        };

        var response = await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = _host.Tariff.Read();
        Assert.Equal(GridPricing.Spot, stored.ImportPricing);
        Assert.Equal(GridPricing.Fixed, stored.ExportPricing);
        Assert.Equal(0.9m, stored.ExportLowPricePerKwh);
        Assert.Equal(1.1m, stored.ExportHighPricePerKwh);
        Assert.Equal(0.5m, stored.DistributionLowPerKwh);
        Assert.Equal(2.10m, stored.LowPricePerKwh);
    }

    [Fact]
    public async Task APutWithImportPricingTakesTheDistributionAsSent()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/tariff/settings", new
        {
            provider = "Table",
            lowPricePerKwh = 2.10m,
            highPricePerKwh = 4.80m,
            importPricing = "spot",
            distributionLowPerKwh = 0.90m,
            distributionHighPerKwh = 1.20m,
        });
        var body = await response.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0.9, body.Number("distributionLowPerKwh"));
        Assert.Equal(2.1, body.Number("lowPricePerKwh"));
        Assert.Equal(1.20m, _host.Tariff.Read().DistributionHighPerKwh);
    }

    [Fact]
    public async Task APutWithExportPricingTakesItsPricesAsSent()
    {
        var client = await _host.StartAsync();
        _host.Tariff.Stored = TariffSettings.None with { ExportPricing = GridPricing.Fixed, ExportLowPricePerKwh = 0.9m };

        await client.PutAsJsonAsync("/api/v1/tariff/settings", new { provider = "None", exportPricing = "fixed", exportHighPricePerKwh = 1.2m });

        Assert.Null(_host.Tariff.Read().ExportLowPricePerKwh);
        Assert.Equal(1.2m, _host.Tariff.Read().ExportHighPricePerKwh);
    }

    [Fact]
    public async Task TheTimelineCarriesTheExportPrice()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", new
        {
            provider = "Table",
            lowPricePerKwh = 2.10m,
            highPricePerKwh = 4.80m,
            exportPricing = "fixed",
            exportLowPricePerKwh = 0.90m,
            exportHighPricePerKwh = 1.10m,
        });

        var tariff = await (await client.GetAsync("/api/v1/tariff")).ReadAsync();

        Assert.Equal(1.1, tariff.GetProperty("now").Number("exportPricePerKwh"));
        Assert.Equal(1.1, tariff.GetProperty("windows")[0].Number("exportPricePerKwh"));
    }
}
