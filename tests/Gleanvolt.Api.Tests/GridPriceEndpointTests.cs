using System.Net;
using System.Text.Json;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// The grid price slots over the API: import and export, each as spot and final, as the grid-price provider
/// published them, by default over today and tomorrow in the site's own zone.
/// </summary>
public sealed class GridPriceEndpointTests : IAsyncDisposable
{
    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    // The test clock is 14:00 on Thursday 15 January 2026, in Prague (+01:00).
    private static readonly DateTimeOffset Today = new(2026, 1, 15, 0, 0, 0, TimeSpan.FromHours(1));

    private static string Q(DateTimeOffset at) => Uri.EscapeDataString(at.ToString("o"));

    [Fact]
    public async Task Grid_prices_default_to_today_and_tomorrow()
    {
        var client = await _host.StartAsync();
        _host.Prices.GridSlots.Add(new GridPrice(Today.AddDays(1).AddHours(10), Today.AddDays(1).AddHours(11), "CZK", null, new GridSlotPrice(1m, 0.7m)));
        _host.Prices.GridSlots.Add(new GridPrice(Today.AddDays(2), Today.AddDays(2).AddHours(1), "CZK", null, new GridSlotPrice(1m, 0.7m)));

        var body = await (await client.GetAsync("/api/v1/grid-prices")).ReadAsync();

        Assert.Equal(Today, body.GetProperty("from").GetDateTimeOffset());
        Assert.Equal(Today.AddDays(2), body.GetProperty("to").GetDateTimeOffset());
        Assert.Equal(1, body.Number("count"));
    }

    [Fact]
    public async Task Grid_prices_return_import_and_export()
    {
        var client = await _host.StartAsync();
        var start = Today.AddHours(15);
        _host.Prices.GridSlots.Add(new GridPrice(start, start.AddMinutes(15), "CZK", new GridSlotPrice(2.1m, 2.5m), new GridSlotPrice(2.1m, 1.8m)));
        _host.Prices.GridSlots.Add(new GridPrice(start.AddMinutes(15), start.AddMinutes(30), "CZK", new GridSlotPrice(-0.4m, 0.1m), null));
        _host.Prices.Slots.Add(new ExportPrice(start.AddMinutes(30), start.AddMinutes(45), 1.25m, "CZK"));

        var slots = (await (await client.GetAsync("/api/v1/grid-prices")).ReadAsync()).GetProperty("slots");

        Assert.Equal(3, slots.GetArrayLength());
        Assert.Equal(start, slots[0].GetProperty("start").GetDateTimeOffset());
        Assert.Equal("CZK", slots[0].Text("currency"));
        Assert.Equal(2.1, slots[0].GetProperty("import").Number("spotPerKwh"));
        Assert.Equal(2.5, slots[0].GetProperty("import").Number("finalPerKwh"));
        Assert.Equal(1.8, slots[0].GetProperty("export").Number("finalPerKwh"));
        Assert.Equal(JsonValueKind.Null, slots[1].GetProperty("export").ValueKind);
        Assert.Equal(-0.4, slots[1].GetProperty("import").Number("spotPerKwh"));
        // Migrated history: export final only, no spot.
        Assert.Equal(JsonValueKind.Null, slots[2].GetProperty("export").GetProperty("spotPerKwh").ValueKind);
        Assert.Equal(1.25, slots[2].GetProperty("export").Number("finalPerKwh"));
    }

    [Fact]
    public async Task Grid_prices_from_alone_runs_two_days_forward()
    {
        var client = await _host.StartAsync();

        var body = await (await client.GetAsync($"/api/v1/grid-prices?from={Q(Today.AddDays(1))}")).ReadAsync();

        Assert.Equal(Today.AddDays(3), body.GetProperty("to").GetDateTimeOffset());
    }

    [Fact]
    public async Task Grid_prices_refuse_bad_range()
    {
        var client = await _host.StartAsync();

        var response = await client.GetAsync($"/api/v1/grid-prices?from={Q(Today.AddYears(-1))}&to={Q(Today)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Grid_prices_store_failure_is_503()
    {
        var client = await _host.StartAsync();
        _host.Prices.Fails = true;

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/v1/grid-prices")).StatusCode);
    }

    [Fact]
    public async Task Grid_prices_need_a_key()
    {
        await _host.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().GetAsync("/api/v1/grid-prices")).StatusCode);
    }

    [Fact]
    public async Task Export_prices_skip_import_only_slots()
    {
        var client = await _host.StartAsync();
        var start = Today.AddHours(15);
        _host.Prices.GridSlots.Add(new GridPrice(start, start.AddMinutes(15), "CZK", new GridSlotPrice(2.1m, 2.5m), null));
        _host.Prices.GridSlots.Add(new GridPrice(start.AddMinutes(15), start.AddMinutes(30), "CZK", new GridSlotPrice(2.1m, 2.5m), new GridSlotPrice(2.1m, 1.8m)));

        var body = await (await client.GetAsync("/api/v1/export-prices")).ReadAsync();

        Assert.Equal(1, body.Number("count"));
        Assert.Equal(1.8, body.GetProperty("slots")[0].Number("pricePerKwh"));
    }

    [Fact]
    public async Task Export_prices_operation_is_deprecated()
    {
        var client = await _host.StartAsync();

        var document = await (await client.GetAsync(GleanvoltApi.DocumentPath)).ReadAsync();
        var operation = document.GetProperty("paths").GetProperty("/api/v1/export-prices").GetProperty("get");

        Assert.True(operation.GetProperty("deprecated").GetBoolean());
        Assert.StartsWith("Deprecated: use /grid-prices", operation.Text("description"));
    }

    [Fact]
    public async Task The_timeline_answers_resolved_prices()
    {
        var client = await _host.StartAsync();
        _host.Tariff.Stored = TariffSettings.None with
        {
            Provider = TariffProviderIds.Table,
            DistributionLowPerKwh = 2.10m,
            DistributionHighPerKwh = 4.80m,
            ImportPricing = GridPricing.Spot,
        };
        var start = Fixtures.Now;
        _host.Prices.GridSlots.Add(new GridPrice(start, start.AddMinutes(15), "CZK", new GridSlotPrice(2m, 2.4m), new GridSlotPrice(2m, 1.7m)));

        var response = await client.GetAsync($"/api/v1/grid-prices/timeline?from={Uri.EscapeDataString(start.ToString("O"))}&to={Uri.EscapeDataString(start.AddMinutes(15).ToString("O"))}");
        var body = await response.ReadAsync();
        var slot = body.GetProperty("slots")[0];

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("CZK", body.Text("currency"));
        Assert.Equal(7.2, slot.Number("importFinalPerKwh"), 6);
        Assert.Equal(2, slot.Number("importSpotPerKwh"));
        Assert.Equal(1.7, slot.Number("exportFinalPerKwh"), 6);
        Assert.Equal(2, slot.Number("exportSpotPerKwh"));
    }

    [Fact]
    public async Task The_timeline_needs_a_key()
    {
        await _host.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().GetAsync("/api/v1/grid-prices/timeline")).StatusCode);
    }
}
