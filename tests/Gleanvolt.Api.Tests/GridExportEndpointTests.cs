using System.Net;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Tests;

/// <summary>Grid export control over the API: the status and the settings, the same as the Grid export page.</summary>
public sealed class GridExportEndpointTests : IAsyncDisposable
{
    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private void Publish(
        bool enabled = true,
        bool? exportOn = true,
        GridExportReason reason = GridExportReason.PriceAtOrAboveMinimum,
        bool feed = true) =>
        _host.GridExport.Set(new GridExportStatus(
            Enabled: enabled, Supported: true, DryRun: false, PriceFeedConfigured: feed,
            ExportOn: exportOn, Reason: reason, PricePerKwh: 1.25m,
            MinimumPricePerKwh: 0.5m, Currency: "CZK", Since: Fixtures.Now.AddHours(-1),
            LastWriteError: null, Timestamp: Fixtures.Now, MaximumExportWatts: 7_500, InverterLimitWatts: 6_000));

    [Fact]
    public async Task Status_reads_reason_and_price()
    {
        var client = await _host.StartAsync();
        Publish();

        var response = await client.GetAsync("/api/v1/grid-export");
        var body = await response.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(body.GetProperty("enabled").GetBoolean());
        Assert.False(body.TryGetProperty("controller", out _));
        Assert.Equal("priceAtOrAboveMinimum", body.Text("reason"));
        Assert.True(body.GetProperty("exportOn").GetBoolean());
        Assert.Equal(1.25, body.Number("pricePerKwh"));
        Assert.Equal(0.5, body.Number("minimumPricePerKwh"));
        Assert.Equal("CZK", body.Text("currency"));
        Assert.Equal(7.5, body.Number("maximumExportPowerKw"));
    }

    [Fact]
    public async Task GridExportPriceBasisRoundTrips()
    {
        var client = await _host.StartAsync();
        _host.GridExport.Set(new GridExportStatus(
            Enabled: true, Supported: true, DryRun: false, PriceFeedConfigured: true, ExportOn: true,
            Reason: GridExportReason.PriceAtOrAboveMinimum, PricePerKwh: 1.20m, MinimumPricePerKwh: 1m, Currency: "CZK",
            Since: null, LastWriteError: null, Timestamp: Fixtures.Now, PriceBasis: PriceBasis.Spot));

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { priceBasis = "spot" });
        var body = await response.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(PriceBasis.Spot, _host.GridExportSettings.PriceBasis);
        Assert.Equal("spot", body.Text("priceBasis"));
    }

    [Fact]
    public async Task SpotPriceBasisWithFixedExportIs400()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.FixedExport = true;

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { priceBasis = "spot" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("fixed export prices", await response.Content.ReadAsStringAsync());
        Assert.Equal(PriceBasis.Final, _host.GridExportSettings.PriceBasis);
    }

    [Fact]
    public async Task Status_reads_disabled()
    {
        var client = await _host.StartAsync();
        Publish(enabled: false, exportOn: null, reason: GridExportReason.Disabled);

        var body = await (await client.GetAsync("/api/v1/grid-export")).ReadAsync();

        Assert.False(body.GetProperty("enabled").GetBoolean());
        Assert.Equal("disabled", body.Text("reason"));
    }

    [Fact]
    public async Task Response_has_inverter_limit()
    {
        var client = await _host.StartAsync();
        Publish();

        var body = await (await client.GetAsync("/api/v1/grid-export")).ReadAsync();

        Assert.Equal(6.0, body.Number("inverterLimitKw"));
    }

    [Fact]
    public async Task Put_maximum_while_disabled_is_accepted()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Enabled = false;
        Publish(enabled: false, exportOn: null, reason: GridExportReason.Disabled);

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { maximumExportPowerKw = 6.2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["maximum:6200:API (tests)"], _host.GridExportSettings.Calls);
        Assert.Equal(6_200, _host.GridExportSettings.MaximumExportWatts);
    }

    [Fact]
    public async Task Put_maximum_while_enabled_is_409()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Enabled = true;
        Publish();

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { maximumExportPowerKw = 6.2 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("enabled = false", (await response.ReadAsync()).Text("detail"));
        Assert.Null(_host.GridExportSettings.MaximumExportWatts);
    }

    [Fact]
    public async Task Disable_and_set_maximum_in_one_request()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Enabled = true;

        var response = await client.PutAsJsonAsync(
            "/api/v1/grid-export/settings", new { enabled = false, maximumExportPowerKw = 6.2 });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["enabled:False:API (tests)", "maximum:6200:API (tests)"], _host.GridExportSettings.Calls);
    }

    [Fact]
    public async Task Set_maximum_then_enable_in_one_request()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Enabled = false;
        Publish(enabled: false, exportOn: null, reason: GridExportReason.Disabled);

        var response = await client.PutAsJsonAsync(
            "/api/v1/grid-export/settings",
            new { enabled = true, dryRun = false, minimumPricePerKwh = 0.8, maximumExportPowerKw = 6.2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Switching on comes last, so the maximum is saved while export control is still off.
        Assert.Equal(
            ["dryRun:False:API (tests)", "minimum:0.8:API (tests)", "maximum:6200:API (tests)", "enabled:True:API (tests)"],
            _host.GridExportSettings.Calls);
        Assert.True(_host.GridExportSettings.Enabled);
        Assert.False(_host.GridExportSettings.DryRun);
    }

    [Fact]
    public async Task Enable_needs_a_price_feed()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.PriceFeed = false;
        Publish(enabled: false, exportOn: null, reason: GridExportReason.Disabled, feed: false);

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { enabled = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Export has no price", (await response.ReadAsync()).Text("detail"));
        Assert.False(_host.GridExportSettings.Enabled);
    }

    [Fact]
    public async Task Removed_endpoints_are_gone()
    {
        var client = await _host.StartAsync();
        Publish();

        foreach (var route in new[] { "on", "off", "release" })
        {
            var response = await client.PostAsync($"/api/v1/grid-export/{route}", null);

            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        }

        Assert.Empty(_host.GridExportSettings.Calls);

        // Not in the document either (and so not in the checked-in contract), nor the old request field.
        var document = (await (await client.GetAsync(GleanvoltApi.DocumentPath)).ReadAsync()).ToString();
        Assert.DoesNotContain("/grid-export/on", document);
        Assert.DoesNotContain("/grid-export/off", document);
        Assert.DoesNotContain("/grid-export/release", document);
        Assert.DoesNotContain("priceControl", document);
        var contract = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "OpenApiContract.json"));
        Assert.DoesNotContain("/grid-export/on", contract);
        Assert.DoesNotContain("/grid-export/release", contract);
    }

    [Fact]
    public async Task Price_control_field_is_not_a_setting()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { priceControl = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_host.GridExportSettings.Calls);
    }

    [Fact]
    public async Task Status_is_503_before_the_first_poll()
    {
        var client = await _host.StartAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/v1/grid-export")).StatusCode);
    }

    [Fact]
    public async Task Settings_can_switch_only_dry_run()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { dryRun = true });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["dryRun:True:API (tests)"], _host.GridExportSettings.Calls);
    }

    [Fact]
    public async Task Settings_set_the_minimum_while_enabled()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Enabled = true;

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { minimumPricePerKwh = 0.8 });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["minimum:0.8:API (tests)"], _host.GridExportSettings.Calls);
    }

    [Fact]
    public async Task Settings_with_nothing_to_change_is_400()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_host.GridExportSettings.Calls);
    }

    [Fact]
    public async Task Settings_minimum_out_of_range_is_400()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { minimumPricePerKwh = 500 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_host.GridExportSettings.Calls);
    }

    [Fact]
    public async Task Maximum_out_of_range_is_400()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.MaximumExportWattsLimit = 10_000;
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedOutOfRange;

        var response = await client.PutAsJsonAsync(
            "/api/v1/grid-export/settings", new { maximumExportPowerKw = 12, enabled = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("between 0.1 and 10 kW", (await response.ReadAsync()).Text("detail"));
        // Refused before switching on.
        Assert.Equal(["maximum:12000:API (tests)"], _host.GridExportSettings.Calls);
    }

    [Fact]
    public async Task Maximum_too_large_for_watts_is_400()
    {
        var client = await _host.StartAsync();

        var response = await client.PutAsJsonAsync(
            "/api/v1/grid-export/settings", new { maximumExportPowerKw = 1e15 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_host.GridExportSettings.Calls);
    }

    [Fact]
    public async Task Status_reads_the_maximum_and_null_before_it_is_seeded()
    {
        var client = await _host.StartAsync();
        _host.GridExport.Set(new GridExportStatus(
            Enabled: false, Supported: true, DryRun: true, PriceFeedConfigured: true,
            ExportOn: null, Reason: GridExportReason.Disabled,
            PricePerKwh: null, MinimumPricePerKwh: 0m, Currency: "CZK", Since: null,
            LastWriteError: null, Timestamp: Fixtures.Now, MaximumExportWatts: null));

        var body = await (await client.GetAsync("/api/v1/grid-export")).ReadAsync();

        Assert.Equal(System.Text.Json.JsonValueKind.Null, body.GetProperty("maximumExportPowerKw").ValueKind);
    }
}
