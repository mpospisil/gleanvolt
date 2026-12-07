using System.Net;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Tests;

/// <summary>Grid export control over the API: the status, the price-control settings and the client's commands.</summary>
public sealed class GridExportEndpointTests : IAsyncDisposable
{
    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private void Publish(
        GridExportController controller = GridExportController.Price,
        bool? exportOn = true,
        GridExportReason reason = GridExportReason.PriceAtOrAboveMinimum,
        bool feed = true) =>
        _host.GridExport.Set(new GridExportStatus(
            Enabled: true, Supported: true, DryRun: false, PriceFeedConfigured: feed,
            Controller: controller, ExportOn: exportOn, Reason: reason, PricePerKwh: 1.25m,
            MinimumPricePerKwh: 0.5m, Currency: "CZK", Since: Fixtures.Now.AddHours(-1),
            LastWriteError: null, Timestamp: Fixtures.Now, MaximumExportWatts: 7_500, InverterLimitWatts: 6_000));

    [Fact]
    public async Task Status_reads_controller_reason_and_price()
    {
        var client = await _host.StartAsync();
        Publish();

        var response = await client.GetAsync("/api/v1/grid-export");
        var body = await response.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("price", body.Text("controller"));
        Assert.Equal("priceAtOrAboveMinimum", body.Text("reason"));
        Assert.True(body.GetProperty("exportOn").GetBoolean());
        Assert.Equal(1.25, body.Number("pricePerKwh"));
        Assert.Equal(0.5, body.Number("minimumPricePerKwh"));
        Assert.Equal("CZK", body.Text("currency"));
        Assert.Equal(7.5, body.Number("maximumExportPowerKw"));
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
        Publish(GridExportController.Inverter, null, GridExportReason.Released);

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { maximumExportPowerKw = 6.2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["maximum:6200:API (tests)"], _host.GridExportSettings.Calls);
        Assert.Equal(6_200, _host.GridExportSettings.MaximumExportWatts);
    }

    [Fact]
    public async Task On_without_a_maximum_says_to_set_it()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedInverterAtZero;

        var response = await client.PostAsync("/api/v1/grid-export/on", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("set maximumExportPowerKw first", (await response.ReadAsync()).Text("detail"));
    }

    [Fact]
    public async Task Status_is_503_before_the_first_poll()
    {
        var client = await _host.StartAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/v1/grid-export")).StatusCode);
    }

    [Fact]
    public async Task On_is_refused_with_409_under_price_control()
    {
        var client = await _host.StartAsync();
        Publish();
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedPriceControl;

        var response = await client.PostAsync("/api/v1/grid-export/on", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("controlled by price", (await response.ReadAsync()).Text("detail"));
    }

    [Fact]
    public async Task Off_moves_control_to_the_api()
    {
        var client = await _host.StartAsync();
        Publish(GridExportController.Inverter, null, GridExportReason.Released);

        var response = await client.PostAsync("/api/v1/grid-export/off", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["command:False:API (tests)"], _host.GridExportSettings.Calls);
        Assert.Equal(GridExportController.Api, _host.GridExportSettings.Controller);
        Assert.False(_host.GridExportSettings.ApiCommand);
    }

    [Fact]
    public async Task Settings_switch_price_control_on()
    {
        var client = await _host.StartAsync();
        Publish(GridExportController.Inverter, null, GridExportReason.Released);

        var response = await client.PutAsJsonAsync(
            "/api/v1/grid-export/settings", new { priceControl = true, minimumPricePerKwh = 0.8 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // The minimum first, so one request can set it and switch on.
        Assert.Equal(["minimum:0.8:API (tests)", "price:True:API (tests)"], _host.GridExportSettings.Calls);
        Assert.Equal(GridExportController.Price, _host.GridExportSettings.Controller);
    }

    [Fact]
    public async Task Settings_set_enabled_and_dry_run()
    {
        var client = await _host.StartAsync();
        Publish(GridExportController.Inverter, null, GridExportReason.Released);

        var response = await client.PutAsJsonAsync(
            "/api/v1/grid-export/settings",
            new { priceControl = true, minimumPricePerKwh = 0.8, dryRun = false, enabled = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Enabled, then dry run, then the minimum, then price control: one request can set export control up.
        Assert.Equal(
            ["enabled:True:API (tests)", "dryRun:False:API (tests)", "minimum:0.8:API (tests)", "price:True:API (tests)"],
            _host.GridExportSettings.Calls);
        Assert.True(_host.GridExportSettings.Enabled);
        Assert.False(_host.GridExportSettings.DryRun);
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
    public async Task Settings_set_maximum_export_power()
    {
        var client = await _host.StartAsync();
        Publish(GridExportController.Inverter, null, GridExportReason.Released);

        var response = await client.PutAsJsonAsync(
            "/api/v1/grid-export/settings",
            new { priceControl = true, minimumPricePerKwh = 0.8, maximumExportPowerKw = 6.2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // After the minimum, before price control.
        Assert.Equal(
            ["minimum:0.8:API (tests)", "maximum:6200:API (tests)", "price:True:API (tests)"],
            _host.GridExportSettings.Calls);
        Assert.Equal(7.5, (await response.ReadAsync()).Number("maximumExportPowerKw"));
    }

    [Fact]
    public async Task Maximum_out_of_range_is_400()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.MaximumExportWattsLimit = 10_000;
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedOutOfRange;

        var response = await client.PutAsJsonAsync(
            "/api/v1/grid-export/settings", new { maximumExportPowerKw = 12, priceControl = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("between 0.1 and 10 kW", (await response.ReadAsync()).Text("detail"));
        // Refused before price control.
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
            Enabled: true, Supported: true, DryRun: true, PriceFeedConfigured: true,
            Controller: GridExportController.Inverter, ExportOn: null, Reason: GridExportReason.Released,
            PricePerKwh: null, MinimumPricePerKwh: 0m, Currency: "CZK", Since: null,
            LastWriteError: null, Timestamp: Fixtures.Now, MaximumExportWatts: null));

        var body = await (await client.GetAsync("/api/v1/grid-export")).ReadAsync();

        Assert.Equal(System.Text.Json.JsonValueKind.Null, body.GetProperty("maximumExportPowerKw").ValueKind);
    }

    [Fact]
    public async Task Price_control_without_a_feed_is_400()
    {
        var client = await _host.StartAsync();
        Publish(GridExportController.Inverter, null, GridExportReason.Released, feed: false);
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedNoPriceFeed;

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { priceControl = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Release_is_400_while_disabled()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedNotAvailable;

        var response = await client.PostAsync("/api/v1/grid-export/release", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("export control is switched off", (await response.ReadAsync()).Text("detail"));
    }

    [Fact]
    public async Task Price_control_on_is_400_while_disabled()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedNotAvailable;

        var response = await client.PutAsJsonAsync("/api/v1/grid-export/settings", new { priceControl = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("export control is switched off", (await response.ReadAsync()).Text("detail"));
    }

    [Fact]
    public async Task Not_available_is_400()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedNotAvailable;

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/grid-export/on", null)).StatusCode);
    }

    [Fact]
    public async Task Release_is_refused_under_price_control()
    {
        var client = await _host.StartAsync();
        Publish();
        _host.GridExportSettings.Result = GridExportCommandResult.RefusedPriceControl;

        var response = await client.PostAsync("/api/v1/grid-export/release", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Release_hands_control_back()
    {
        var client = await _host.StartAsync();
        _host.GridExportSettings.Controller = GridExportController.Api;

        var response = await client.PostAsync("/api/v1/grid-export/release", null);

        // No status published yet: nothing to report, and the change still happened.
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(GridExportController.Inverter, _host.GridExportSettings.Controller);
    }
}
