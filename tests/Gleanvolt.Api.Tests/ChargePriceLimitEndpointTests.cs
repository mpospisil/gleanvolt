using System.Net;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// One price limit value for every mode over the API (2026-12-11): set at the top level, echoed per mode, and the
/// per-mode values of older clients kept for one release as aliases that set the same one value.
/// </summary>
public sealed class ChargePriceLimitEndpointTests : IAsyncDisposable
{
    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task PutTopLevelValueSetsItForBoth()
    {
        var client = await _host.StartAsync();

        await client.PutAsJsonAsync("/api/v1/charging/price-limit", new { maxPricePerKwh = 3.574m });
        var limits = await (await client.GetAsync("/api/v1/charging/price-limit")).ReadAsync();

        Assert.Equal(3.574m, limits.GetProperty("maxPricePerKwh").GetDecimal());
        Assert.Equal(3.574m, limits.GetProperty("fastNoBattery").GetProperty("maxPricePerKwh").GetDecimal());
        Assert.Equal(3.574m, limits.GetProperty("solarGrid").GetProperty("maxPricePerKwh").GetDecimal());
    }

    [Fact]
    public async Task PerModeOnOffUsesTheSharedValue()
    {
        var client = await _host.StartAsync();

        var limits = await (await client.PutAsJsonAsync("/api/v1/charging/price-limit",
            new { maxPricePerKwh = 3.574m, fastNoBattery = new { enabled = true } })).ReadAsync();

        Assert.True(limits.GetProperty("fastNoBattery").GetProperty("enabled").GetBoolean());
        Assert.Equal(new ChargePriceLimit(true, 3.574m), _host.PriceLimits.LimitFor(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public async Task PerModeValueStillSetsTheSharedOne()
    {
        var client = await _host.StartAsync();

        var limits = await (await client.PutAsJsonAsync("/api/v1/charging/price-limit",
            new { fastNoBattery = new { enabled = true, maxPricePerKwh = 3.6m } })).ReadAsync();

        Assert.Equal(3.6m, limits.GetProperty("maxPricePerKwh").GetDecimal());
        Assert.Equal(3.6m, limits.GetProperty("solarGrid").GetProperty("maxPricePerKwh").GetDecimal());
    }

    [Fact]
    public async Task DifferentPerModeValuesAreRefused()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/charging/price-limit", new
        {
            fastNoBattery = new { enabled = true, maxPricePerKwh = 3.6m },
            solarGrid = new { enabled = true, maxPricePerKwh = 3.0m },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("one value for every mode", await response.Content.ReadAsStringAsync());
        Assert.Empty(_host.PriceLimits.Sets);
        Assert.Null(_host.PriceLimits.MaxPerKwh);
    }

    [Fact]
    public async Task ATopLevelValueDifferentFromAPerModeOneIsRefused()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/charging/price-limit",
            new { maxPricePerKwh = 3.0m, solarGrid = new { enabled = true, maxPricePerKwh = 3.6m } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_host.PriceLimits.Sets);
    }

    [Fact]
    public async Task ClearingWhileAModeIsOnIsRefused()
    {
        var client = await _host.StartAsync();
        _host.PriceLimits.Seed(ChargeControlMode.SolarGrid, new ChargePriceLimit(true, 3m));

        var response = await client.PutAsJsonAsync("/api/v1/charging/price-limit", new { clearMaxPricePerKwh = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("cannot be cleared while a mode has its price limit on", await response.Content.ReadAsStringAsync());
        Assert.Equal(3m, _host.PriceLimits.MaxPerKwh);
    }

    [Fact]
    public async Task LowTariffOnlyOnSeedsTheValueOnlyWhenNoneIsSet()
    {
        var client = await _host.StartAsync();
        await client.PutAsJsonAsync("/api/v1/tariff/settings", Night());
        _host.PriceLimits.MaxPerKwh = 3.6m;

        await client.PutAsJsonAsync("/api/v1/charging/low-tariff-only", new { fastNoBattery = true });

        Assert.Equal(new ChargePriceLimit(true, 3.6m), _host.PriceLimits.LimitFor(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public async Task TargetedRequestValueSetsTheSharedOne()
    {
        var client = await _host.StartAsync();
        _host.Status.Set(Fixtures.Status());

        var body = await (await client.PostAsJsonAsync("/api/v1/charging/start/targeted", new
        {
            energyWh = 22_000,
            departBy = Fixtures.Now.AddHours(9).ToString("o"),
            editable = new { priceLimit = new { enabled = true, maxPricePerKwh = 3.2m } },
        })).ReadAsync();

        Assert.True(body.GetProperty("succeeded").GetBoolean());
        Assert.Equal(3.2m, _host.PriceLimits.MaxPerKwh);
    }

    [Fact]
    public async Task ATargetedRequestWithItsLimitOffSetsNoValue()
    {
        var client = await _host.StartAsync();
        _host.Status.Set(Fixtures.Status());

        await client.PostAsJsonAsync("/api/v1/charging/start/targeted", new
        {
            energyWh = 22_000,
            departBy = Fixtures.Now.AddHours(9).ToString("o"),
            editable = new { priceLimit = new { enabled = false, maxPricePerKwh = 2.5m } },
        });

        Assert.Null(_host.PriceLimits.MaxPerKwh);
    }

    [Fact]
    public async Task APreviewSetsNothing()
    {
        var client = await _host.StartAsync();
        _host.Status.Set(Fixtures.Status());

        await client.PostAsJsonAsync("/api/v1/plans/targeted/preview", new
        {
            energyWh = 22_000,
            departBy = Fixtures.Now.AddHours(9).ToString("o"),
            editable = new { priceLimit = new { enabled = true, maxPricePerKwh = 3.2m } },
        });

        Assert.Null(_host.PriceLimits.MaxPerKwh);
    }

    [Theory]
    [InlineData("/api/v1/plans/targeted/preview", "spot")]
    [InlineData("/api/v1/charging/start/targeted", "spot")]
    [InlineData("/api/v1/charging/start", "spot")]
    [InlineData("/api/v1/charging/start/targeted", "one price")]
    [InlineData("/api/v1/charging/start/targeted", "no tariff")]
    public async Task ATargetedLimitWithNothingToCompareWithIsRefused(string path, string tariff)
    {
        // #583: it started, and the car charged at any price.
        var client = await _host.StartAsync();
        _host.Status.Set(Fixtures.Status());
        _host.Tariff.Stored = tariff switch
        {
            "spot" => Priced with { ImportPricing = GridPricing.Spot },
            "one price" => Priced with { HighPricePerKwh = null },
            _ => TariffSettings.None,
        };

        foreach (var editable in new object[] { new { priceLimit = new { enabled = true } }, new { lowTariffOnly = true } })
        {
            var target = new { energyWh = 22_000, departBy = Fixtures.Now.AddHours(9).ToString("o"), editable };
            var response = await client.PostAsJsonAsync(path, path.EndsWith("/start", StringComparison.Ordinal) ? new { mode = "targeted", target } : (object)target);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("no price limit is set", (await response.ReadAsync()).Text("detail"));
        }

        Assert.Null(_host.Target.Request);
        Assert.Empty(_host.Actions.Starts);
    }

    [Theory]
    [InlineData(3.0, true)]
    [InlineData(null, false)]
    public async Task ATargetedLimitWithASharedValueOrALowPriceStarts(double? shared, bool spot)
    {
        var client = await _host.StartAsync();
        _host.Status.Set(Fixtures.Status());
        _host.Tariff.Stored = Priced with { ImportPricing = spot ? GridPricing.Spot : GridPricing.Fixed };
        _host.PriceLimits.MaxPerKwh = (decimal?)shared;

        var response = await client.PostAsJsonAsync("/api/v1/charging/start/targeted", new
        {
            energyWh = 22_000,
            departBy = Fixtures.Now.AddHours(9).ToString("o"),
            editable = new { priceLimit = new { enabled = true } },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(_host.Target.Request!.Constraints!.PriceLimit!.Enabled);
    }

    [Fact]
    public async Task SunOnlyNeedsNoPriceLimit()
    {
        // Sun only wins over a price limit, so there is nothing to refuse.
        var client = await _host.StartAsync();
        _host.Status.Set(Fixtures.Status());

        var response = await client.PostAsJsonAsync("/api/v1/charging/start/targeted", new
        {
            energyWh = 22_000,
            departBy = Fixtures.Now.AddHours(9).ToString("o"),
            editable = new { maxGridEnergyWh = 0, priceLimit = new { enabled = true } },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static TariffSettings Priced => TariffSettings.None with
    {
        Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m,
    };

    private static object Night() => new
    {
        provider = "Table",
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
}
