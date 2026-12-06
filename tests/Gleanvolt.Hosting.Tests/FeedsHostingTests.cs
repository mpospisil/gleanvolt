using System.Runtime.CompilerServices;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Feeds;
using Gleanvolt.Hosting.Chargers;
using Gleanvolt.Hosting.ExportPrice;
using Gleanvolt.Hosting.Forecasting.External;
using Gleanvolt.Infrastructure.Monitoring;
using Gleanvolt.Hosting.Tariff;
using Gleanvolt.Hosting.Tariff.External;
using Gleanvolt.Hosting.Weather;
using Gleanvolt.Plugins;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.ExportPrice;
using Gleanvolt.Providers.Client.SolarForecast;
using Gleanvolt.Providers.Client.Tariff;
using Gleanvolt.Providers.Client.Weather;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.ExportPrice;
using Gleanvolt.Providers.Contracts.SolarForecast;
using Gleanvolt.Providers.Contracts.Tariff;
using Gleanvolt.Providers.Contracts.Weather;
using Gleanvolt.Providers.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ISolarForecastSource = Gleanvolt.Providers.Client.SolarForecast.ISolarForecastSource;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// Gleanvolt.Feeds.Hosting, what every weather, solar-forecast and tariff plugin shares: the feed is the source the
/// SDK asks, the page's guard knows the kind, and the feed's status reaches Gleanvolt through each kind's real hub.
/// Here rather than in Providers.Tests because the real hubs are Gleanvolt's own, in Gleanvolt.Hosting.
/// </summary>
public sealed class FeedsHostingTests : IAsyncLifetime
{
    private static readonly Words NotSetUp = new("Enter the API key on this page.", "Zadejte na této stránce klíč API.");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "gleanvolt-feeds-" + Guid.NewGuid().ToString("N"));
    private readonly List<WebApplication> _plugins = [];

    private WebApplication? _gleanvolt;
    private SqliteEnergyIntervalStore? _prices;
    private string _token = string.Empty;

    private ExternalProviderRegistry Registry => _gleanvolt!.Services.GetRequiredService<ExternalProviderRegistry>();

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);

        // Gleanvolt's three feed hubs, each on whatever its own setting says: switched on here, since the selection is
        // not what is tested.
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ISecretStore>(new RecordingSecretStore());
        builder.Services.AddSingleton(new ProviderHostInfo("1.4.0-test"));
        builder.Services.AddSingleton(Site);

        builder.Services.AddSingleton<ExternalWeatherService>();
        builder.Services.AddExternalProvider<WeatherHub>(WeatherHub.Kind with { IsEnabled = _ => true });

        builder.Services.AddSingleton(new SolarForecastStore(TimeProvider.System));
        builder.Services.AddExternalProvider<SolarForecastHub>(SolarForecastHub.Kind with { IsEnabled = _ => true });

        builder.Services.AddSingleton(provider => new ExternalTariffProvider(new HubTariffRequests(provider, TimeProvider.System)));
        builder.Services.AddSingleton<ITariffEditor>(provider => new TariffSettingsFile(
            Path.Combine(_root, "tariff.json"),
            "CZK",
            [new NoTariffProvider(), new TableTariffProvider(), provider.GetRequiredService<ExternalTariffProvider>()],
            NullLogger<TariffSettingsFile>.Instance));
        builder.Services.AddSingleton<TariffSchedule>();
        builder.Services.AddExternalProvider<TariffHub>(TariffHub.Kind with { IsEnabled = _ => true });

        _prices = new SqliteEnergyIntervalStore(Path.Combine(_root, "energy.db"), NullLogger<SqliteEnergyIntervalStore>.Instance);
        builder.Services.AddSingleton<IRememberedProviders>(new RememberedProviders(builder.Configuration));
        builder.Services.AddSingleton<IExportPriceStore>(_prices);
        builder.Services.AddExternalProvider<ExportPriceHub>(ExportPriceHub.Kind);

        _gleanvolt = builder.Build();
        _gleanvolt.UseAuthentication();
        _gleanvolt.UseAuthorization();
        _gleanvolt.MapExternalProviders();
        await _gleanvolt.StartAsync();

        _token = await Registry.CreateTokenAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var plugin in _plugins)
        {
            await plugin.StopAsync();
            await plugin.DisposeAsync();
        }

        if (_gleanvolt is not null)
        {
            await _gleanvolt.StopAsync();
            await _gleanvolt.DisposeAsync();
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(WeatherContract.Kind)]
    [InlineData(SolarForecastContract.Kind)]
    [InlineData(TariffContract.Kind)]
    public async Task AFeedConnectsAndItsStatusReachesGleanvolt(string kind)
    {
        var plugin = Build(kind);
        var feed = (TestFeed)plugin.Services.GetRequiredService<PluginFeed>();
        feed.Needs(NotSetUp, ProviderStatusCodes.NotSetUp);

        await plugin.StartAsync();

        await Eventually(() => Registry.Find(kind)?.NeedsOwner == true, $"the {kind} feed's status should reach Gleanvolt");
        var status = Registry.Find(kind)!;
        Assert.Equal(ExternalProviderState.Connected, status.State);
        Assert.Equal(ProviderStatusCodes.NotSetUp, status.StatusCode);
        Assert.Equal(NotSetUp.Cs, status.StatusMessages!["cs"]);
        Assert.True(plugin.Services.GetRequiredService<FeedConnection>().IsAttached);
    }

    // A feed that says what is wrong and then has nothing to publish throws: Gleanvolt keeps the feed's own status, with
    // its code and both languages, rather than the bare exception the SDK used to report over it.
    [Theory]
    [InlineData(WeatherContract.Kind)]
    [InlineData(SolarForecastContract.Kind)]
    [InlineData(TariffContract.Kind)]
    [InlineData(ExportPriceContract.Kind)]
    public async Task AFeedThatThrowsKeepsItsOwnStatus(string kind)
    {
        var plugin = Build(kind);
        var feed = (TestFeed)plugin.Services.GetRequiredService<PluginFeed>();
        feed.Needs(NotSetUp, ProviderStatusCodes.NotSetUp);
        feed.Fail = true;

        await plugin.StartAsync();
        await Eventually(() => feed.Calls >= 1 && Registry.Find(kind)?.NeedsOwner == true, $"the {kind} feed's status should reach Gleanvolt");

        // Asked again once the session has settled: the feed's status is already reported, so nothing re-sends it.
        Assert.Null(await PublishNowAsync(plugin, kind));

        var status = Registry.Find(kind)!;
        Assert.True(status.NeedsOwner);
        Assert.Equal(ProviderStatusCodes.NotSetUp, status.StatusCode);
        Assert.Equal(NotSetUp.Cs, status.StatusMessages!["cs"]);
    }

    // A feed whose status is healthy but whose source throws: Gleanvolt still hears that it failed, and why.
    [Fact]
    public async Task AFeedThatThrowsWhileHealthyReportsTheFailure()
    {
        var plugin = Build(TariffContract.Kind);
        var feed = (TestFeed)plugin.Services.GetRequiredService<PluginFeed>();
        feed.Fine();
        feed.Fail = true;

        await plugin.StartAsync();
        await Eventually(() => Registry.Find(TariffContract.Kind)?.Healthy == false, "the failure should reach Gleanvolt");

        Assert.Equal("the service is down", Registry.Find(TariffContract.Kind)!.StatusMessage);
    }

    [Fact]
    public void TheFeedIsTheSourceTheSdkAsks()
    {
        var plugin = Build(WeatherContract.Kind);

        var feed = plugin.Services.GetRequiredService<PluginFeed>();

        Assert.Same(feed, plugin.Services.GetRequiredService<IWeatherSource>());
        Assert.Same(feed, plugin.Services.GetRequiredService<WeatherFeed>());
    }

    [Theory]
    [InlineData(WeatherContract.Kind)]
    [InlineData(SolarForecastContract.Kind)]
    [InlineData(TariffContract.Kind)]
    public void TheGuardKnowsTheKind(string kind)
    {
        var plugin = Build(kind);

        Assert.Equal(kind, plugin.Services.GetRequiredService<IOptions<ProviderPageOptions>>().Value.Kind);
    }

    [Fact]
    public void An_export_price_feed_builds_with_its_kind()
    {
        var plugin = Build(ExportPriceContract.Kind);

        Assert.NotNull(plugin.Services.GetRequiredService<ExportPriceProviderConnection>());
        Assert.Equal("export-price", plugin.Services.GetRequiredService<IOptions<ProviderPageOptions>>().Value.Kind);
    }

    // A feed plugin's whole app, as FeedPluginHost builds it, on a test server, with the token for Gleanvolt's hubs.
    private WebApplication Build(string kind)
    {
        var plugin = new PluginInfo("test-" + kind, "Test " + kind, "TestFeed", 8130) { PageAssembly = typeof(FeedsHostingTests).Assembly };
        string[] args =
        [
            $"--DataDirectory={Path.Combine(_root, kind)}",
            $"--Gleanvolt:Endpoint={_gleanvolt!.GetTestServer().BaseAddress}",
            $"--Gleanvolt:Token={_token}",
            "--applicationName=Gleanvolt.Plugins.Hosting",
            "--environment=Development",
        ];

        var builder = kind switch
        {
            WeatherContract.Kind => FeedPluginHost.CreateWeatherBuilder<WeatherFeed>(args, plugin),
            SolarForecastContract.Kind => FeedPluginHost.CreateSolarForecastBuilder<SolarForecastFeed>(args, plugin),
            TariffContract.Kind => FeedPluginHost.CreateTariffBuilder<TariffFeed>(args, plugin),
            ExportPriceContract.Kind => FeedPluginHost.CreateExportPriceBuilder<ExportPriceFeed>(args, plugin),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IGleanvoltFinder, NoGleanvolt>();
        builder.Services.PostConfigure<ProviderOptions>(options =>
        {
            options.InitialRetryDelay = TimeSpan.FromMilliseconds(50);
            options.MaxRetryDelay = TimeSpan.FromMilliseconds(200);
            options.RefusedRetryDelay = TimeSpan.FromMilliseconds(100);
            options.ConfigureHttp = http =>
            {
                http.HttpMessageHandlerFactory = _ => _gleanvolt!.GetTestServer().CreateHandler();
                http.Transports = HttpTransportType.LongPolling;
            };
        });

        var app = FeedPluginHost.Build(builder);
        _plugins.Add(app);
        return app;
    }

    private static Task<PublishResult?> PublishNowAsync(WebApplication plugin, string kind) => kind switch
    {
        WeatherContract.Kind => plugin.Services.GetRequiredService<WeatherProviderConnection>().PublishNowAsync(),
        SolarForecastContract.Kind => plugin.Services.GetRequiredService<SolarForecastProviderConnection>().PublishNowAsync(),
        TariffContract.Kind => plugin.Services.GetRequiredService<TariffProviderConnection>().PublishNowAsync(),
        ExportPriceContract.Kind => plugin.Services.GetRequiredService<ExportPriceProviderConnection>().PublishNowAsync(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static PvSystemInfo Site { get; } = new(
        Id: "test-site",
        Name: "Test site",
        Address: string.Empty,
        Latitude: 49.2678,
        Longitude: 16.5295,
        AzimuthDegrees: 180,
        TiltDegrees: 35,
        PeakPowerWatts: 5000,
        InverterCapacityWatts: null,
        LossFactor: null,
        InstallDate: null,
        Inverter: new PvDeviceInfo("Inverter", string.Empty, string.Empty, new DeviceConfig { Host = "127.0.0.1" }));

    private static async Task Eventually(Func<bool> condition, string because)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(condition(), because);
    }

    private sealed class NoGleanvolt : IGleanvoltFinder
    {
        public async IAsyncEnumerable<Uri> CandidatesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            yield break;
        }
    }

    // A feed whose service is never asked: what it publishes is not what is tested, its status is.
    public abstract class TestFeed : PluginFeed
    {
        private int _calls;

        /// <summary>When set, the source throws instead of answering.</summary>
        public bool Fail { get; set; }

        public int Calls => Volatile.Read(ref _calls);

        public void Needs(Words what, string code) => NeedsOwner(what, code);

        public void Fine() => Healthy();

        protected T Answer<T>(T answer)
        {
            Interlocked.Increment(ref _calls);
            return Fail ? throw new InvalidOperationException("the service is down") : answer;
        }
    }

    public sealed class WeatherFeed : TestFeed, IWeatherSource
    {
        public Task<WeatherData?> GetReadingAsync(WeatherSite site, CancellationToken cancellationToken) =>
            Task.FromResult(Answer<WeatherData?>(null));
    }

    public sealed class SolarForecastFeed : TestFeed, ISolarForecastSource
    {
        public Task<SolarForecastData> GetForecastAsync(PvSite site, CancellationToken cancellationToken) =>
            Task.FromResult(Answer(new SolarForecastData(DateTimeOffset.UtcNow, null, [])));
    }

    public sealed class TariffFeed : TestFeed, ITariffSource
    {
        public Task<TariffData> GetTariffAsync(TariffWelcome site, CancellationToken cancellationToken) =>
            Task.FromResult(Answer(new TariffData(DateTimeOffset.UtcNow, null, "CZK", [])));
    }

    public sealed class ExportPriceFeed : TestFeed, IExportPriceSource
    {
        public Task<ExportPriceData> GetPricesAsync(ExportPriceWelcome site, CancellationToken cancellationToken) =>
            Task.FromResult(Answer(new ExportPriceData(DateTimeOffset.UtcNow, null, "CZK", [])));
    }
}
