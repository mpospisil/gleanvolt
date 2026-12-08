using System.Net;
using System.Text.Json;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// <c>/site</c> — what this controller is connected to (issue #111). Every other endpoint reports what
/// it is <i>doing</i>, and two installations answer those identically; this is the one that says whose
/// answers they are.
/// </summary>
public sealed class SiteEndpointTests : IAsyncDisposable
{
    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private async Task<JsonElement> GetAsync(string url = "/api/v1/site")
    {
        var client = await _host.StartAsync();
        return await (await client.GetAsync(url)).ReadAsync();
    }

    [Fact]
    public async Task Reports_the_system_it_speaks_for()
    {
        var site = await GetAsync();

        Assert.Equal("home-roof", site.Text("id"));
        Assert.Equal("Home Roof", site.Text("name"));
        Assert.Equal("Krásného 12, Praha", site.Text("address"));
        Assert.Equal(50.0755, site.Number("latitude"), 4);
        Assert.Equal(14.4378, site.Number("longitude"), 4);
    }

    [Fact]
    public async Task Reports_what_the_array_is()
    {
        var site = await GetAsync();

        Assert.Equal(172, site.Number("azimuthDegrees"));
        Assert.Equal(35, site.Number("tiltDegrees"));
        Assert.Equal(9_200, site.Number("peakPowerWatts"));
        Assert.Equal(8_000, site.Number("inverterCapacityWatts"));
        Assert.Equal(0.9, site.Number("lossFactor"), 2);
        Assert.Equal("2024-05-01", site.Text("installDate"));
    }

    [Fact]
    public async Task Reports_what_it_is_made_of()
    {
        var site = await GetAsync();

        var inverter = site.GetProperty("inverter");
        Assert.Equal("SolaX X3-HYB-G4 PRO", inverter.Text("model"));
        Assert.Equal("192.168.2.10", inverter.Text("host"));
        Assert.Equal(502, inverter.Number("port"));

        // The charger is its plugin's since 1.4 (#445): the site names no charger and no charger driver.
        Assert.False(site.TryGetProperty("chargers", out _));
        Assert.False(site.TryGetProperty("chargerDriver", out _));
    }

    [Fact]
    public async Task Site_reports_the_inverter_the_plugin_described()
    {
        _host.DescribedInverter = new DescribedInverter(
            Current: new DescribedInverterDevice("huawei", "SUN2000-10KTL-M1", "Garage", "192.168.2.20", 6607, 3));

        var site = await GetAsync();

        var inverter = site.GetProperty("inverter");
        Assert.Equal("SUN2000-10KTL-M1", inverter.Text("model"));
        Assert.Equal("Garage", inverter.Text("name"));
        Assert.Equal("192.168.2.20", inverter.Text("host"));
        Assert.Equal(6607, inverter.Number("port"));
        Assert.Equal(3, inverter.Number("unitId"));
        Assert.Equal("huawei", site.Text("inverterDriver"));
    }

    [Fact]
    public async Task Site_before_any_plugin_has_described_its_inverter_has_empty_fields_not_null()
    {
        _host.DescribedInverter = new DescribedInverter(Current: null);

        var site = await GetAsync();

        var inverter = site.GetProperty("inverter");
        Assert.Equal(string.Empty, inverter.Text("host"));
        Assert.Equal(string.Empty, inverter.Text("model"));
        Assert.Equal(0, inverter.Number("port"));
        Assert.Equal(0, inverter.Number("unitId"));
        Assert.Equal(string.Empty, site.Text("inverterDriver"));
    }

    [Fact]
    public async Task Needs_a_key_like_everything_else()
    {
        // The configuration of somebody's house, down to the addresses of the two devices that can be
        // written to. The index is the endpoint that answers without a key; this is not it.
        var client = await _host.StartAsync();
        client.DefaultRequestHeaders.Remove("Authorization");

        var response = await client.GetAsync("/api/v1/site");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Health_says_which_installation_is_answering()
    {
        // A monitor polling several controllers gets otherwise identical payloads, and "is it working?"
        // is only useful once you know whose.
        var health = await GetAsync("/api/v1/health");

        Assert.Equal("home-roof", health.Text("systemId"));
        Assert.Equal("Home Roof", health.Text("systemName"));
    }
}

/// <summary>A plugin's description, as the host would hold it.</summary>
internal sealed record DescribedInverter(DescribedInverterDevice? Current) : IDescribedInverter;
