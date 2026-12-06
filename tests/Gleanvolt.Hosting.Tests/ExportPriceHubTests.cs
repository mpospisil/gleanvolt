using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Hosting.Chargers;
using Gleanvolt.Hosting.ExportPrice;
using Gleanvolt.Hosting.Tariff;
using Gleanvolt.Hosting.Tests.Fixtures;
using Gleanvolt.Infrastructure.Monitoring;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.ExportPrice;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.ExportPrice;
using Gleanvolt.Providers.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The export-price kind end to end: the real hub, store and refresh worker on a TestServer, and a
/// fixture source as the provider, connecting the way a provider author's would.
/// </summary>
public sealed class ExportPriceHubTests : IAsyncLifetime
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "gleanvolt-export-price-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(SampleExportPrice.First);
    private readonly SampleExportPrice _source = new();

    private WebApplication? _app;
    private SqliteEnergyIntervalStore? _database;
    private IExportPriceStore? _store;
    private string _token = string.Empty;

    private ExternalProviderRegistry Registry => _app!.Services.GetRequiredService<ExternalProviderRegistry>();

    private ExternalProviderStatus Status => Registry.Find(ExportPriceContract.Kind)!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        _time.SetLocalTimeZone(Prague);
        _database = new SqliteEnergyIntervalStore(Path.Combine(_root, "energy.db"), NullLogger<SqliteEnergyIntervalStore>.Instance);
        _store = _database;
        await _database.InitializeAsync(CancellationToken.None);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<TimeProvider>(_time);
        builder.Services.AddSingleton<ISecretStore>(new RecordingSecretStore());
        builder.Services.AddSingleton(new ProviderHostInfo("1.4.0-test"));
        builder.Services.AddSingleton<IRememberedProviders>(new RememberedProviders(builder.Configuration));
        builder.Services.AddSingleton<IExportPriceStore>(_store);
        builder.Services.AddSingleton(provider => new TariffSettingsFile(
            Path.Combine(_root, "tariff.json"),
            "CZK",
            [new NoTariffProvider()],
            NullLogger<TariffSettingsFile>.Instance));
        builder.Services.AddSingleton<ITariffEditor>(provider => provider.GetRequiredService<TariffSettingsFile>());
        builder.Services.AddExternalProvider<ExportPriceHub>(ExportPriceHub.Kind);
        builder.Services.AddHostedService<ExportPriceRefreshWorker>();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapExternalProviders();
        await _app.StartAsync();

        _token = await Registry.CreateTokenAsync();
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        _database?.Dispose();

        if (Directory.Exists(_root))
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // SQLite may still hold the file for a moment; the temp folder is not worth a failure.
            }
        }
    }

    [Fact]
    public async Task A_provider_is_welcomed_with_the_zone_and_currency()
    {
        using var provider = Provider();
        ExportPriceWelcome? welcome = null;
        provider.Welcomed += site => welcome = site;

        await provider.StartAsync(CancellationToken.None);
        await Eventually(() => welcome is not null, "the provider should be welcomed");

        Assert.Equal("Europe/Prague", welcome!.TimeZone);
        Assert.Equal("CZK", welcome.Currency);

        await provider.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Published_slots_are_stored()
    {
        using var provider = Provider();
        await provider.StartAsync(CancellationToken.None);
        await Eventually(() => Status.LastDataAt is not null, "the provider should publish after its hello");

        var slots = await _store!.GetSlotsAsync(SampleExportPrice.First, SampleExportPrice.First.AddHours(2), CancellationToken.None);

        Assert.Equal(8, slots.Count);
        Assert.Equal(Enumerable.Range(0, 8).Select(i => 1.00m + 0.10m * i), slots.Select(slot => slot.PricePerKwh));
        Assert.All(slots, slot => Assert.Equal("CZK", slot.Currency));

        await provider.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_refused_publish_stores_nothing_and_lists_the_problems()
    {
        _source.Currency = "EUR";
        using var provider = Provider();
        await provider.StartAsync(CancellationToken.None);
        await Eventually(() => Status.LastProblem is not null, "the refusal should show on the registry");

        var result = await provider.PublishNowAsync();

        Assert.False(result!.Accepted);
        Assert.Contains("EUR", Assert.Single(result.Problems));
        Assert.Contains("CZK", result.Problems[0]);
        Assert.Equal("ExportPrice.Currency", Status.LastProblemPhrases![0]!.Key);
        Assert.Empty(await _store!.GetSlotsAsync(SampleExportPrice.First, SampleExportPrice.First.AddHours(2), CancellationToken.None));

        await provider.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task The_hourly_refresh_asks_again()
    {
        using var provider = Provider();
        await provider.StartAsync(CancellationToken.None);
        await Eventually(() => _source.Calls == 1, "the hello should be answered once");

        _time.Advance(TimeSpan.FromHours(1));

        await Eventually(() => _source.Calls == 2, "the hourly refresh should ask the provider again");

        await provider.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_refresh_answer_quotes_the_request()
    {
        using var provider = Provider();
        await provider.StartAsync(CancellationToken.None);
        await Eventually(() => _source.Calls == 1, "the hello should be answered once");

        _time.Advance(TimeSpan.FromHours(1));
        await Eventually(() => _source.Calls == 2 && Status.LastDataAt == _time.GetUtcNow(), "the provider should answer the request");

        // A publish that did not quote the request would leave it pending, and time it out as unanswered.
        _time.Advance(ExportPriceRefreshWorker.Timeout + TimeSpan.FromSeconds(1));
        await Task.Delay(100);

        Assert.False(Status.Unanswered);

        await provider.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_failing_source_reports_its_status()
    {
        _source.Failure = new InvalidOperationException("the price feed is down");
        using var provider = Provider();
        await provider.StartAsync(CancellationToken.None);
        await Eventually(() => Status.Healthy == false, "the provider should report itself unhealthy");

        Assert.Equal("the price feed is down", Status.StatusMessage);
        Assert.Empty(await _store!.GetSlotsAsync(SampleExportPrice.First, SampleExportPrice.First.AddHours(2), CancellationToken.None));

        await provider.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Only_the_first_provider_is_let_in()
    {
        await using var first = await ConnectAsync();
        Assert.True((await first.InvokeAsync<ExportPriceWelcome>("Hello", Hello("a"))).Accepted);

        await using var second = await ConnectAsync();
        var welcome = await second.InvokeAsync<ExportPriceWelcome>("Hello", Hello("b"));

        Assert.False(welcome.Accepted);
        Assert.Equal(RefusalCodes.AnotherProvider, welcome.ReasonCode);
        Assert.Equal("a", Status.RememberedProviderId);
    }

    private ExportPriceProviderConnection Provider() => new(
        Options.Create(new ProviderOptions
        {
            Endpoint = _app!.GetTestServer().BaseAddress,
            Token = _token,
            ProviderId = "export-sample",
            Name = "Export sample",
            Version = "1.0",
            InitialRetryDelay = TimeSpan.FromMilliseconds(50),
            MaxRetryDelay = TimeSpan.FromMilliseconds(200),
            RefusedRetryDelay = TimeSpan.FromMilliseconds(100),
            ConfigureHttp = Configure,
        }),
        _source,
        NullLogger<ExportPriceProviderConnection>.Instance);

    private async Task<HubConnection> ConnectAsync()
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_app!.GetTestServer().BaseAddress, ExportPriceContract.HubPath), Configure)
            .Build();
        await connection.StartAsync();
        return connection;
    }

    private void Configure(Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions options)
    {
        options.HttpMessageHandlerFactory = _ => _app!.GetTestServer().CreateHandler();
        options.Transports = HttpTransportType.LongPolling;
        options.AccessTokenProvider = () => Task.FromResult<string?>(_token);
    }

    private static ProviderHello Hello(string id) => new(id, "Raw client", "0.1", ExportPriceContract.Major, ExportPriceContract.Minor);

    private static async Task Eventually(Func<bool> condition, string because)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(condition(), because);
    }
}
