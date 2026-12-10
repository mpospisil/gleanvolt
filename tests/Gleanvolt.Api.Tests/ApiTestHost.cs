using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// The API over TestServer, wired the way <c>GleanvoltHostingExtensions</c> wires it but with the
/// hardware seams faked — the same routes, the same key check and the same generated document as
/// production, with no Modbus client, database or broker anywhere near it.
/// </summary>
internal sealed class ApiTestHost : IAsyncDisposable
{
    internal const string Key = "test-key-0123456789";

    internal const string KeyName = "tests";

    private WebApplication? _app;

    internal ChargeControlStatusHolder Status { get; } = new();

    internal FakeChargeActions Actions { get; } = new();

    internal FakeTargetedChargeSelector Target { get; } = new();

    internal FakeFastChargeSelector Fast { get; } = new();

    internal FakeBatteryHoldSelector Hold { get; } = new();

    internal FakeTargetedChargePreview Preview { get; } = new();

    internal FakeSolarForecastService Forecast { get; } = new();

    internal FakeWeatherService Weather { get; } = new();

    internal FakeEnergyIntervalStore Energy { get; } = new();

    internal FakeGridPriceStore Prices { get; } = new();

    /// <summary>The fixed clock's instant; set before <see cref="StartAsync"/> to move it.</summary>
    internal DateTimeOffset Now { get; set; } = Fixtures.Now;

    internal FakeChargingSessionStore Sessions { get; } = new();

    internal VehicleStateHolder Vehicle { get; } = new();

    internal FakeSecretStore Secrets { get; } = new();

    internal FakeTariffEditor Tariff { get; } = new();

    internal FakeChargePriceLimitSettings PriceLimits { get; } = new();

    internal FakeUntilFullSettings UntilFull { get; } = new();

    internal FakeChargingSettings Settings { get; } = new();

    internal GridExportStatusHolder GridExport { get; } = new();

    internal FakeGridExportSettings GridExportSettings { get; } = new();

    internal FakeExternalProviders Providers { get; } = new();

    /// <summary>
    /// The configured car (#124) — what it <em>is</em>, as opposed to <see cref="Vehicle"/>, which is
    /// what it last <em>said</em>. Unknown unless a test describes one.
    /// </summary>
    internal EvInfo Car { get; set; } = EvInfo.Unknown;

    /// <summary>The car's feed, or null for a host that registers none.</summary>
    internal ConfiguredVehicleFeed? VehicleFeed { get; set; }

    /// <summary>The inverter a plugin described; null registers none, as with the built-in driver.</summary>
    internal Gleanvolt.Core.Interfaces.IDescribedInverter? DescribedInverter { get; set; }

    internal TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    /// <summary>Starts the host and returns a client that already presents a valid key.</summary>
    internal async Task<HttpClient> StartAsync(ApiOptions? options = null, double batteryCapacityWh = 77_000)
    {
        var api = options ?? new ApiOptions
        {
            Enabled = true,
            Keys = new Dictionary<string, string> { [KeyName] = Key },
        };

        // Slim rather than the default builder: the default one watches appsettings.json for changes,
        // and a suite that stands a host up per test then runs out of the machine's inotify instances
        // long before it runs out of tests. Nothing here reads configuration files anyway.
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddSingleton(Options.Create(api));
        builder.Services.AddSingleton(Status);
        builder.Services.AddSingleton<IChargeActions>(Actions);
        builder.Services.AddSingleton<ITargetedChargeSelector>(Target);
        builder.Services.AddSingleton<IFastChargeSelector>(Fast);
        builder.Services.AddSingleton<IBatteryHoldSelector>(Hold);
        builder.Services.AddSingleton<ITargetedChargePreview>(Preview);
        builder.Services.AddSingleton<ISolarForecastService>(Forecast);
        builder.Services.AddSingleton<IWeatherService>(Weather);
        builder.Services.AddSingleton<IEnergyIntervalStore>(Energy);
        builder.Services.AddSingleton<IGridPriceStore>(Prices);
        builder.Services.AddSingleton<IChargingSessionStore>(Sessions);
        builder.Services.AddSingleton<IVehicleTelemetry>(Vehicle);
        builder.Services.AddSingleton<ISecretStore>(Secrets);
        builder.Services.AddSingleton(new ApiHostInfo("1.2.3-test", TimeSpan.FromHours(12)));
        builder.Services.AddSingleton(Fixtures.Site);
        if (DescribedInverter is { } described)
        {
            builder.Services.AddSingleton(described);
        }

        builder.Services.AddSingleton(Car);
        if (VehicleFeed is { } feed)
        {
            builder.Services.AddSingleton(feed);
        }

        builder.Services.AddSingleton(new TargetedChargeRequestLimits(
            MaxHorizon: TimeSpan.FromHours(36),
            BatteryCapacityWh: batteryCapacityWh,
            ChargeEfficiency: 0.9,
            DefaultRestSocPercent: 80));
        var clock = new FixedTimeProvider(Now, Zone);
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<ITariffEditor>(Tariff);
        builder.Services.AddSingleton<IChargePriceLimitSettings>(PriceLimits);
        builder.Services.AddSingleton<IUntilFullSettings>(UntilFull);
        builder.Services.AddSingleton<IForecastRuntimeSettings>(Settings);
        builder.Services.AddSingleton<ISolarGridSettings>(Settings);
        builder.Services.AddSingleton<ITariffSchedule>(new FakeTariffSchedule(Tariff, clock));
        builder.Services.AddSingleton<IGridPriceTimelineSource>(provider => new FakeGridPriceTimelineSource(
            provider.GetRequiredService<IGridPriceStore>(), provider.GetRequiredService<ITariffSchedule>(), Tariff));
        builder.Services.AddSingleton<IExternalProviders>(Providers);
        builder.Services.AddSingleton(GridExport);
        builder.Services.AddSingleton<IGridExportSettings>(GridExportSettings);

        builder.Services.AddGleanvoltApi(api);

        _app = builder.Build();
        _app.MapGleanvoltApi(api, _app.Logger);

        await _app.StartAsync();

        var client = _app.GetTestClient();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {Key}");

        return client;
    }

    /// <summary>A client with no key at all, for the endpoints-are-shut tests.</summary>
    internal HttpClient Anonymous() => _app!.GetTestClient();

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
