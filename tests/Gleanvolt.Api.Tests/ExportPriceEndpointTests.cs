using System.Net;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// The export price slots over the API: what the export-price provider published, tomorrow's included,
/// by default over today and tomorrow in the site's own zone.
/// </summary>
public sealed class ExportPriceEndpointTests : IAsyncDisposable
{
    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    // The test clock is 14:00 on Thursday 15 January 2026, in Prague (+01:00).
    private static readonly DateTimeOffset Today = new(2026, 1, 15, 0, 0, 0, TimeSpan.FromHours(1));

    private static ExportPrice Slot(DateTimeOffset start, double hours = 1, decimal price = 2.5m) =>
        new(start, start.AddHours(hours), price, "CZK");

    private static string Q(DateTimeOffset at) => Uri.EscapeDataString(at.ToString("o"));

    [Fact]
    public async Task Export_prices_default_to_today_and_tomorrow()
    {
        var client = await _host.StartAsync();
        _host.Prices.Slots.Add(Slot(Today.AddDays(1).AddHours(10), price: -0.3m));
        _host.Prices.Slots.Add(Slot(Today.AddDays(2)));

        var body = await (await client.GetAsync("/api/v1/export-prices")).ReadAsync();

        Assert.Equal(Today, body.GetProperty("from").GetDateTimeOffset());
        Assert.Equal(Today.AddDays(2), body.GetProperty("to").GetDateTimeOffset());
        Assert.Equal(1, body.Number("count"));
        var slot = body.GetProperty("slots")[0];
        Assert.Equal(Today.AddDays(1).AddHours(10), slot.GetProperty("start").GetDateTimeOffset());
        Assert.Equal(-0.3, slot.Number("pricePerKwh"));
        Assert.Equal("CZK", slot.Text("currency"));
    }

    [Fact]
    public async Task Export_prices_default_window_is_49_hours_over_the_autumn_change()
    {
        // Sunday 25 October 2026 is the day Prague's clocks go back: 25 hours long.
        _host.Now = new DateTimeOffset(2026, 10, 25, 9, 0, 0, TimeSpan.Zero);
        var client = await _host.StartAsync();

        var body = await (await client.GetAsync("/api/v1/export-prices")).ReadAsync();
        var from = body.GetProperty("from").GetDateTimeOffset();
        var to = body.GetProperty("to").GetDateTimeOffset();

        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.FromHours(2)), from);
        Assert.Equal(TimeSpan.FromHours(49), to - from);
    }

    [Fact]
    public async Task Export_prices_include_a_slot_that_straddles_from()
    {
        var client = await _host.StartAsync();
        _host.Prices.Slots.Add(Slot(Today.AddHours(10)));

        var body = await (await client.GetAsync(
            $"/api/v1/export-prices?from={Q(Today.AddHours(10.5))}&to={Q(Today.AddHours(12))}")).ReadAsync();

        Assert.Equal(1, body.Number("count"));
    }

    [Fact]
    public async Task Export_prices_from_alone_runs_two_days_forward()
    {
        var client = await _host.StartAsync();
        _host.Prices.Slots.Add(Slot(Today.AddDays(1).AddHours(10)));

        var response = await client.GetAsync($"/api/v1/export-prices?from={Q(Today.AddDays(1))}");
        var body = await response.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Today.AddDays(3), body.GetProperty("to").GetDateTimeOffset());
        Assert.Equal(1, body.Number("count"));
    }

    [Fact]
    public async Task Export_prices_refuse_a_range_wider_than_the_cap()
    {
        var client = await _host.StartAsync();

        var response = await client.GetAsync(
            $"/api/v1/export-prices?from={Q(Today.AddYears(-1))}&to={Q(Today)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("several requests", (await response.ReadAsync()).Text("detail"));
    }

    [Fact]
    public async Task Export_prices_answer_without_the_plugins_prices_when_the_store_fails()
    {
        var client = await _host.StartAsync();
        _host.Prices.Fails = true;

        var response = await client.GetAsync("/api/v1/export-prices");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await response.ReadAsync()).Number("count"));
    }

    [Fact]
    public async Task Export_prices_answer_the_fixed_export_price()
    {
        var client = await _host.StartAsync();
        _host.Tariff.Stored = TariffSettings.None with
        {
            Provider = TariffProviderIds.Table,
            ExportPricing = GridPricing.Fixed,
            ExportLowPricePerKwh = 0.9m,
            ExportHighPricePerKwh = 1.1m,
        };

        var body = await (await client.GetAsync("/api/v1/export-prices")).ReadAsync();

        Assert.True(body.Number("count") > 0);
        Assert.Equal(1.1, body.GetProperty("slots")[0].Number("pricePerKwh"));
    }

    [Fact]
    public async Task Export_prices_with_none_stored_is_an_empty_list()
    {
        var client = await _host.StartAsync();

        var response = await client.GetAsync("/api/v1/export-prices");
        var body = await response.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, body.Number("count"));
        Assert.Equal(0, body.GetProperty("slots").GetArrayLength());
    }

    [Fact]
    public async Task Export_prices_need_a_key()
    {
        await _host.StartAsync();

        var response = await _host.Anonymous().GetAsync("/api/v1/export-prices");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
