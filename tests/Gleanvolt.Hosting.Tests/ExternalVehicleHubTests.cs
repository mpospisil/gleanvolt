using System.Net.Http.Json;
using System.Text.Json;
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
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;
using Gleanvolt.Hosting.Chargers;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.HomeAssistant;
using Gleanvolt.Hosting.Vehicles;
using Gleanvolt.Hosting.Vehicles.External;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.Vehicle;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Vehicle;
using Gleanvolt.Providers.Server;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The car as an external provider (#408), end to end: the real hub, feed, holder and refresh on a
/// TestServer, with the vehicle sample as the provider, connecting the way a provider author's would.
/// </summary>
public sealed class ExternalVehicleHubTests : IAsyncDisposable
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private static readonly EvInfo Car = EvInfo.Unknown with
    {
        Id = "id4",
        Name = "Rosie",
        Make = "Volkswagen",
        Model = "ID.4",
        BatteryCapacityWh = 77_000,
    };

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 15, 9, 0, 0, TimeSpan.Zero));

    private readonly ChargeControlStatusHolder _status = new();

    private WebApplication? _app;
    private string _token = string.Empty;

    private VehicleStateHolder Holder => _app!.Services.GetRequiredService<VehicleStateHolder>();

    private ConfiguredVehicleFeed Feed => _app!.Services.GetRequiredService<ConfiguredVehicleFeed>();

    private IVehicleStateRefresh Refresh => _app!.Services.GetRequiredService<IVehicleStateRefresh>();

    private ExternalProviderStatus Status => _app!.Services.GetRequiredService<ExternalProviderRegistry>().Find(VehicleContract.Kind)!;

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    [Fact]
    public async Task TheSampleConnectsLearnsTheCarAndItsReadingIsWhatTheTelemetryServes()
    {
        await StartAsync();
        using var sample = Sample();
        VehicleWelcome? welcome = null;
        sample.Welcomed += car => welcome = car;

        await sample.StartAsync(CancellationToken.None);
        await Eventually(() => Holder.GetCurrentState() is not null, "the sample's reading should reach the holder");

        Assert.Equal(new VehicleInfo("id4", "Rosie", "Volkswagen", "ID.4", 77, "Europe/Prague"), welcome!.Car);

        var reading = _app!.Services.GetRequiredService<IVehicleTelemetry>().GetCurrentState()!;
        Assert.Equal(StandInCar.StartSocPercent, reading.SocPercent);
        Assert.Equal(VehicleChargeState.Charging, reading.ChargeState);
        Assert.Equal(VehiclePlugState.Connected, reading.PlugState);
        Assert.Equal(_time.GetUtcNow(), reading.CapturedAt);
        // 40 % of 77 kWh at 18 kWh per 100 km.
        Assert.Equal(171_000, reading.RangeMetres);
        Assert.Equal("Vehicle sample", reading.SourceId);

        Assert.Equal(VehicleSourceState.Ok, Feed.Health!.State);
        Assert.Equal("Vehicle sample", Feed.Service!.DisplayName);

        await sample.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task AskTheCarSendsARequestAndTheAnswerQuotingItIsFresh()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        RefreshRequest? asked = null;
        connection.On<RefreshRequest>(ProviderMethods.RefreshRequested, request => asked = request);
        Assert.True((await connection.InvokeAsync<VehicleWelcome>("Hello", Hello())).Accepted);

        var asking = Refresh.RefreshAsync();
        await Eventually(() => asked is not null, "Ask the car should reach the provider");

        var result = await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 64, inReplyTo: asked!.Id));
        Assert.True(result.Accepted, string.Join(" ", result.Problems));

        var answer = await asking.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(answer.Succeeded);
        Assert.True(answer.IsFresh);
        Assert.Equal(64, answer.State!.SocPercent);
        Assert.Equal("Raw client", answer.Source);
        Assert.False(Status.Unanswered);
    }

    [Fact]
    public async Task AMissingAnswerEndsDegradedAndKeepsTheLastReading()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        RefreshRequest? asked = null;
        connection.On<RefreshRequest>(ProviderMethods.RefreshRequested, request => asked = request);
        await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());
        Assert.True((await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 55))).Accepted);

        var asking = Refresh.RefreshAsync();
        await Eventually(() => asked is not null, "Ask the car should reach the provider");

        for (var i = 0; i < 100 && !asking.IsCompleted; i++)
        {
            _time.Advance(ExternalVehicleFeed.Timeout + TimeSpan.FromSeconds(1));
            await Task.Delay(25);
        }

        var answer = await asking.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(answer.Succeeded);
        Assert.Equal(55, answer.State!.SocPercent);
        Assert.Contains("didn't answer", answer.Message);
        Assert.Equal(VehicleSourceState.Degraded, Feed.Health!.State);
        Assert.Equal("ExternalVehicle.NoAnswer", Feed.Health.Phrase!.Key);
        Assert.Equal(55, Holder.GetCurrentState()!.SocPercent);

        // The next reading clears it.
        Assert.True((await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 56))).Accepted);
        Assert.Equal(VehicleSourceState.Ok, Feed.Health.State);
    }

    [Fact]
    public async Task AProviderThatNeedsItsOwnerBlocksTheFeedAndHomeAssistantSaysSo()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());

        await connection.InvokeAsync("ReportStatus", new ProviderStatus(false, "The login expired.", NeedsOwner: true));
        await Eventually(() => Feed.Health!.IsBlocked, "NeedsOwner should block the feed");

        Assert.Contains("The login expired.", Feed.Health!.Message);
        Assert.Contains("The login expired.", Feed.Service!.OwnerAction);
        Assert.True(Status.NeedsOwner);

        var discovery = new HaDiscovery(new HomeAssistantOptions(), Sites.Home, vehicleFeedConfigured: true);
        using var json = JsonDocument.Parse(discovery.StateJson(HaStatus(), Feed.Health));
        Assert.Equal("NeedsOwner", json.RootElement.GetProperty("car_feed").GetString());

        // Unhealthy alone is something the provider is working on, not something for the owner.
        await connection.InvokeAsync("ReportStatus", new ProviderStatus(false, "The car's cloud is down."));
        await Eventually(() => !Feed.Health!.IsBlocked, "unhealthy without NeedsOwner should not block");
        Assert.Equal(VehicleSourceState.Degraded, Feed.Health!.State);
        Assert.False(Status.NeedsOwner);
    }

    [Fact]
    public async Task ARefusedReadingChangesNothingAndSaysWhy()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());

        var result = await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 140));

        Assert.False(result.Accepted);
        Assert.Contains("SOC is 140", Assert.Single(result.Problems));
        Assert.Null(Holder.GetCurrentState());
        Assert.Equal("Vehicle.Soc", Status.LastProblemPhrases![0]!.Key);
        Assert.Equal("ExternalVehicle.Refused", Feed.Health!.Phrase!.Key);
    }

    [Fact]
    public async Task BesideTheMqttTopicTheNewestReadingWins()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());

        // What the MQTT worker writes: a reading a minute ago.
        Holder.Set(new VehicleState(_time.GetUtcNow().AddMinutes(-1), SocPercent: 50, SourceId: "id4"));

        var older = await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 49, capturedAt: _time.GetUtcNow().AddMinutes(-2)));
        Assert.False(older.Accepted);
        Assert.Contains("older than the reading Gleanvolt holds", Assert.Single(older.Problems));
        Assert.Equal(50, Holder.GetCurrentState()!.SocPercent);

        Assert.True((await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 51))).Accepted);
        Assert.Equal(51, Holder.GetCurrentState()!.SocPercent);

        // A newer topic reading wins over the provider's in turn.
        Assert.True(Holder.Set(new VehicleState(_time.GetUtcNow().AddSeconds(1), SocPercent: 52, SourceId: "id4")));
        Assert.Equal("id4", Holder.GetCurrentState()!.SourceId);
    }

    [Fact]
    public async Task AfterADisconnectTheReadingStaysAndTheFeedSaysFromWhen()
    {
        await StartAsync();
        using var sample = Sample();
        await sample.StartAsync(CancellationToken.None);
        await Eventually(() => Holder.GetCurrentState() is not null, "the sample should publish");

        await sample.StopAsync(CancellationToken.None);
        await Eventually(() => Status.State == ExternalProviderState.Disconnected, "the session should end");

        Assert.NotNull(Holder.GetCurrentState());
        Assert.Equal(VehicleSourceState.Degraded, Feed.Health!.State);
        Assert.Equal("ExternalVehicle.Disconnected", Feed.Health.Phrase!.Key);
        Assert.StartsWith("external car provider disconnected, reading from", Feed.Health.Message);

        // Nothing to ask; the last reading comes back with the failure.
        var answer = await Refresh.RefreshAsync();
        Assert.False(answer.Succeeded);
        Assert.NotNull(answer.State);
    }

    [Fact]
    public async Task TheReadingTravelsWithNamesAndTimeSpanStrings()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());

        // What a client in another language sends.
        var result = await connection.InvokeAsync<PublishResult>("Publish", new
        {
            capturedAt = _time.GetUtcNow(),
            socPercent = 72.5,
            chargeTimeRemaining = "01:30:00",
            chargeState = "charging",
            plugState = "connected",
        });

        Assert.True(result.Accepted, string.Join(" ", result.Problems));
        var held = Holder.GetCurrentState()!;
        Assert.Equal(72.5, held.SocPercent);
        Assert.Equal(TimeSpan.FromMinutes(90), held.ChargeTimeRemaining);
        Assert.Equal(VehicleChargeState.Charging, held.ChargeState);
        Assert.Equal(VehiclePlugState.Connected, held.PlugState);
        Assert.Null(held.RangeMetres);
    }

    [Fact]
    public async Task TheFirstCarPluginIsRememberedAndBecomesTheFeed()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();

        Assert.True((await connection.InvokeAsync<VehicleWelcome>("Hello", Hello())).Accepted);

        Assert.Equal("raw-client", _app!.Services.GetRequiredService<IRememberedProviders>().Find(VehicleContract.Kind));
        Assert.IsType<ExternalVehicleFeed>(Feed.Service);

        // The first reading after the hello is the feed's, not lost to a feed that was not there yet.
        Assert.True((await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 61))).Accepted);
        Assert.Equal(61, Holder.GetCurrentState()!.SocPercent);
        Assert.Equal(VehicleSourceState.Ok, Feed.Health!.State);
    }

    [Fact]
    public async Task AReadingFromAForgottenPluginIsNotHeld()
    {
        // The moment between Forget and the session closing: the plugin is no longer the feed, and its reading would
        // outlive it on every page.
        await StartAsync();
        await using var connection = await ConnectAsync();
        await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());
        _app!.Services.GetRequiredService<IRememberedProviders>().Forget(VehicleContract.Kind);

        var result = await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 61));

        Assert.False(result.Accepted);
        Assert.Null(Holder.GetCurrentState());
    }

    [Fact]
    public async Task ASecondCarPluginIsRefusedWhileOneIsRemembered()
    {
        await StartAsync((RememberedProviders.KeyFor(VehicleContract.Kind), "a"));
        await using var connection = await ConnectAsync();

        var welcome = await connection.InvokeAsync<VehicleWelcome>("Hello", Hello() with { ProviderId = "b" });

        Assert.False(welcome.Accepted);
        Assert.Equal(RefusalCodes.AnotherProvider, welcome.ReasonCode);
        Assert.Equal("a", Status.RememberedProviderId);
    }

    [Fact]
    public async Task ASecondCarPluginIsBlockedWhileOneIsRemembered()
    {
        await StartAsync((RememberedProviders.KeyFor(VehicleContract.Kind), "a"));

        var knock = new PairingKnock(VehicleContract.HubPath, "b", "Plugin b", "1.0", null, PairingSecret.Hash("b-secret"));
        var response = await _app!.GetTestClient().PostAsJsonAsync(PairingPaths.Knock, knock);
        response.EnsureSuccessStatusCode();

        var request = Assert.Single(_app!.Services.GetRequiredService<IExternalProviders>().Pairing);
        Assert.Equal(PairingBlock.AnotherProvider, request.Block);
    }

    [Fact]
    public async Task ForgettingTheCarPluginClearsTheReading()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());
        Assert.True((await connection.InvokeAsync<PublishResult>("Publish", Reading(soc: 58))).Accepted);
        Assert.NotNull(Holder.GetCurrentState());

        await _app!.Services.GetRequiredService<IExternalProviders>().ForgetAsync(VehicleContract.Kind);

        Assert.Null(Holder.GetCurrentState());
        Assert.Null(Feed.Service);
        Assert.Null(Status.RememberedProviderId);
    }

    [Fact]
    public async Task ASessionOpenAsTheProviderSaysHelloIsInTheWelcome()
    {
        await StartAsync();
        _status.Set(Session(ChargeControlMode.FastNoBattery));
        await using var connection = await ConnectAsync();

        var welcome = await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());

        Assert.Equal(new ChargingSessionInfo(true, _time.GetUtcNow(), "FastNoBattery"), welcome.Session);
    }

    [Fact]
    public async Task OpeningAndClosingASessionIsSaidOnceEach()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        var heard = new List<ChargingSessionInfo>();
        connection.On<ChargingSessionInfo>(ProviderMethods.ChargingSessionChanged, session => { lock (heard) { heard.Add(session); } });
        Assert.Null((await connection.InvokeAsync<VehicleWelcome>("Hello", Hello())).Session?.Mode);
        await Eventually(() => Count(heard) == 1, "a new provider is told the state once it attaches");

        var opened = _time.GetUtcNow();
        _status.Set(Session(ChargeControlMode.Solar));
        _time.Advance(TimeSpan.FromSeconds(7));
        _status.Set(Session(ChargeControlMode.Solar));
        await Eventually(() => Count(heard) == 2, "the session opening should be said");

        _status.Set(Session(ChargeControlMode.Solar) with { SessionEndReason = ChargingSessionEndReason.SessionComplete });
        _status.Set(Session(ChargeControlMode.Off));
        await Eventually(() => Count(heard) == 3, "the session closing should be said");
        await Task.Delay(100);

        Assert.Equal(
            [ChargingSessionInfo.Closed, new ChargingSessionInfo(true, opened, "Solar"), ChargingSessionInfo.Closed],
            heard);
    }

    [Fact]
    public async Task AnOlderProviderIsNotSentTheMessage()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        var heard = 0;
        connection.On<ChargingSessionInfo>(ProviderMethods.ChargingSessionChanged, _ => Interlocked.Increment(ref heard));
        Assert.True((await connection.InvokeAsync<VehicleWelcome>("Hello", Hello() with { ContractMinor = 1 })).Accepted);

        _status.Set(Session(ChargeControlMode.FastNoBattery));
        await Task.Delay(200);

        Assert.Equal(0, heard);
    }

    [Fact]
    public async Task TheSdkKeepsTheSessionAndSaysWhenItChanges()
    {
        await StartAsync();
        using var sample = Sample();
        var changes = new List<ChargingSessionInfo?>();
        sample.SessionChanged += session => { lock (changes) { changes.Add(session); } };

        await sample.StartAsync(CancellationToken.None);
        await Eventually(() => sample.Session is { Open: false }, "the welcome says no session is open");

        _status.Set(Session(ChargeControlMode.Targeted));
        await Eventually(() => sample.Session is { Open: true, Mode: "Targeted" }, "the opening should reach the SDK");
        await Task.Delay(100);

        // The welcome's closed state, then the opening: the repeat on attaching is not news.
        Assert.Equal([ChargingSessionInfo.Closed, new ChargingSessionInfo(true, _time.GetUtcNow(), "Targeted")], changes);

        await sample.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ThePollingWorkerLeavesAPushedFeedAlone()
    {
        await StartAsync();
        await using var connection = await ConnectAsync();
        await connection.InvokeAsync<VehicleWelcome>("Hello", Hello());
        var worker = new VehicleUpdateWorker(Feed, Holder, NullLogger<VehicleUpdateWorker>.Instance, time: _time);

        await worker.StartAsync(CancellationToken.None);
        await (worker.ExecuteTask ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(CancellationToken.None);

        // It asked nothing: no request was ever started.
        Assert.False(Status.Unanswered);
        Assert.Null(Holder.GetCurrentState());
    }

    private async Task StartAsync(params (string Key, string? Value)[] settings)
    {
        _time.SetLocalTimeZone(Prague);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)));
        builder.Services.AddSingleton<TimeProvider>(_time);
        builder.Services.AddSingleton<ISecretStore>(new RecordingSecretStore());
        builder.Services.AddSingleton(new ProviderHostInfo("1.3.0-test"));
        builder.Services.AddSingleton(Car);
        builder.Services.AddSingleton(new VehicleStateHolder());
        builder.Services.AddSingleton<IVehicleTelemetry>(provider => provider.GetRequiredService<VehicleStateHolder>());
        builder.Services.AddSingleton<IRememberedProviders>(new RememberedProviders(builder.Configuration));

        // The car's feed as the composition root registers it.
        GleanvoltHostingExtensions.AddCarPluginFeed(builder.Services);

        builder.Services.AddSingleton<IVehicleStateRefresh>(provider => new VehicleStateRefresh(
            provider.GetRequiredService<ConfiguredVehicleFeed>(), provider.GetRequiredService<VehicleStateHolder>()));
        builder.Services.AddSingleton(_status);
        builder.Services.AddSingleton<ChargingSessionNotifier>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<ChargingSessionNotifier>());

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapExternalProviders();
        _app.MapProviderPairing();
        await _app.StartAsync();

        _token = await _app.Services.GetRequiredService<ExternalProviderRegistry>().CreateTokenAsync();
    }

    private VehicleReading Reading(double soc, RequestId? inReplyTo = null, DateTimeOffset? capturedAt = null) =>
        new(capturedAt ?? _time.GetUtcNow(), inReplyTo, soc, ChargeState: CarChargeState.Charging, PlugState: CarPlugState.Connected);

    private VehicleProviderConnection Sample() => new(
        Options.Create(new ProviderOptions
        {
            Endpoint = _app!.GetTestServer().BaseAddress,
            Token = _token,
            ProviderId = "vehicle-sample",
            Name = "Vehicle sample",
            Version = "1.0",
            InitialRetryDelay = TimeSpan.FromMilliseconds(50),
            MaxRetryDelay = TimeSpan.FromMilliseconds(200),
            RefusedRetryDelay = TimeSpan.FromMilliseconds(100),
            ConfigureHttp = Configure,
        }),
        new StandInCar(_time),
        NullLogger<VehicleProviderConnection>.Instance);

    private async Task<HubConnection> ConnectAsync()
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_app!.GetTestServer().BaseAddress, VehicleContract.HubPath), Configure)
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

    private static ProviderHello Hello() => new("raw-client", "Raw client", "0.1", VehicleContract.Major, VehicleContract.Minor);

    private static ChargeControlStatus HaStatus() =>
        new(ChargeControlMode.Solar, DryRun: true, HoldingControl: true, ChargeControlState.Charging, 4000, 6, 16, BatterySocPercent: 90,
            ChargerStatus: EvChargerStatus.Charging, CarConnected: true, SolarPowerWatts: 7000,
            ForecastSolarPowerWatts: 6500,
            EvChargerPowerWatts: 4000, EvChargingCurrentAmps: 6, BatteryPowerWatts: 0,
            GridPowerWatts: 0,
            BatteryHoldEnabled: false, BatteryHoldRequested: false, BatteryHoldActive: false,
            BatteryHoldTargetWatts: null, Plan: null, LoanPowerWatts: 0, SessionEnergyWh: 0,
            LoanedTodayWh: 0, TomorrowForecastWh: null, Timestamp: DateTimeOffset.UtcNow);

    private static int Count<T>(List<T> list)
    {
        lock (list)
        {
            return list.Count;
        }
    }

    // A charge-control status with a session open in mode, or closed with Off.
    private ChargeControlStatus Session(ChargeControlMode mode) => HaStatus() with { Mode = mode, Timestamp = _time.GetUtcNow() };

    private static async Task Eventually(Func<bool> condition, string because)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(condition(), because);
    }

    /// <summary>
    /// The vehicle sample's car as it is when it starts (the sample itself now lives in gleanvolt-cars, #474): plugged
    /// in and charging at 40 %, captured now, with the range from the welcome's pack at 18 kWh per 100 km.
    /// </summary>
    private sealed class StandInCar(TimeProvider time) : IVehicleSource
    {
        public const double StartSocPercent = 40;

        public Task<VehicleReading?> GetReadingAsync(VehicleInfo car, CancellationToken cancellationToken) =>
            Task.FromResult<VehicleReading?>(new VehicleReading(
                time.GetUtcNow(),
                SocPercent: StartSocPercent,
                RangeMetres: Math.Round(StartSocPercent / 100 * (car.BatteryCapacityKWh ?? 60) / 0.18) * 1000,
                ChargeTimeRemaining: TimeSpan.FromMinutes(3 * (80 - StartSocPercent)),
                ChargeState: CarChargeState.Charging,
                PlugState: CarPlugState.Connected));
    }
}
