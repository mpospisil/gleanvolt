using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;
using Gleanvolt.Hosting.Inverters;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.Inverter;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;
using Gleanvolt.Providers.Server;
using InverterReading = Gleanvolt.Providers.Contracts.Inverter.InverterReading;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// An inverter behind a plugin, end to end: the real inverter hub and link on a TestServer, and a plugin on the
/// ordinary SDK whose inverter is <see cref="TestInverter"/>. What Gleanvolt sees is what the link answers.
/// </summary>
public sealed class ExternalInverterTests : IAsyncLifetime, IDisposable
{
    private readonly TestInverter _inverter = new();
    private readonly List<InverterProviderConnection> _plugins = [];
    private readonly string _description = Path.Combine(Path.GetTempPath(), $"gleanvolt-inverter-{Guid.NewGuid():N}.json");

    private WebApplication? _app;
    private string _token = string.Empty;
    private bool _usePlugin = true;

    private ExternalInverterLink Link => _app!.Services.GetRequiredService<ExternalInverterLink>();

    private ExternalProviderRegistry Registry => _app!.Services.GetRequiredService<ExternalProviderRegistry>();

    private ExternalProviderStatus Status => Registry.Find(InverterContract.Kind)!;

    public async Task InitializeAsync() => await StartGleanvoltAsync();

    public async Task DisposeAsync()
    {
        await StopPluginsAsync();
        await StopGleanvoltAsync();
    }

    public void Dispose() => File.Delete(_description);

    [Fact]
    public async Task A_plugin_reading_arrives_through_the_link()
    {
        await StartPluginAsync();

        var reading = await Link.ReadAsync();

        Assert.Equal(63, reading.BatterySocPercent);
        Assert.Equal(-1500, reading.GridWatts);
        Assert.Equal(new InverterFeatures(true, true, true), Link.Features);
        Assert.True(Link.IsAttached);
        Assert.Equal("Test inverter", Status.ProviderName);
    }

    [Fact]
    public async Task Without_a_plugin_a_read_fails_at_once_with_InverterNotConnected()
    {
        var error = await Assert.ThrowsAsync<InverterNotConnectedException>(() => Link.ReadAsync());
        Assert.Contains("No inverter plugin is connected", error.Message);
    }

    [Fact]
    public async Task A_plugin_that_said_hello_but_never_publishes_fails_the_read_after_the_timeout()
    {
        _inverter.Silent = true;
        await StartPluginAsync();

        var error = await Assert.ThrowsAsync<TimeoutException>(() => Link.ReadAsync());

        Assert.Contains("did not answer a read", error.Message);
    }

    [Fact]
    public async Task A_stale_or_impossible_reading_is_refused_and_the_read_fails_with_why()
    {
        await StartPluginAsync();
        _inverter.SocPercent = 630;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Link.ReadAsync());

        Assert.Contains("refused", error.Message);
        Assert.Contains("state of charge is 630", error.Message);

        _inverter.SocPercent = 63;
        _inverter.Age = TimeSpan.FromMinutes(2);
        error = await Assert.ThrowsAsync<InvalidOperationException>(() => Link.ReadAsync());
        Assert.Contains("seconds ago", error.Message);
    }

    [Fact]
    public async Task A_second_inverter_plugin_is_refused_until_the_owner_forgets_the_first()
    {
        var first = await StartPluginAsync();
        await first.StopAsync(CancellationToken.None);
        await Eventually(() => !Link.IsAttached, "the first plugin should be gone");

        await StartPluginAsync(attaches: false, id: "huawei-inverter");

        await Eventually(() => Status.LastRefusal is not null, "the second plugin should be refused");
        Assert.Equal(RefusalCodes.AnotherProvider, Status.LastRefusal!.Code);

        await Registry.ForgetAsync(InverterContract.Kind);

        await Eventually(() => Link.IsAttached, "after Forget the next plugin should get in");
        Assert.Equal("huawei-inverter", Status.ProviderId);
    }

    [Fact]
    public async Task A_hello_without_the_inverter_field_is_refused_as_invalid()
    {
        await StartPluginAsync(new TestInverter { Features = null! }, attaches: false);

        await Eventually(() => Status.LastRefusal is not null, "the plugin should be refused");
        Assert.Equal(RefusalCodes.Invalid, Status.LastRefusal!.Code);
    }

    [Fact]
    public async Task Commands_reach_the_plugin_and_their_results_come_back()
    {
        await StartPluginAsync();

        var hold = await Link.SetBatteryHoldAsync(true, 0, dryRun: true, "test");
        var export = await Link.SetExportAsync(InverterExportTarget.Maximum, 7500, dryRun: false, "test");

        Assert.True(hold.Held);
        Assert.False(hold.Wrote);
        Assert.Equal(7500, export.LimitWatts);
        Assert.Equal(["hold=True dryRun=True", "export=Maximum max=7500 dryRun=False"], _inverter.Commands);
    }

    [Fact]
    public async Task The_described_device_survives_a_restart_and_a_new_description_replaces_it()
    {
        await StartPluginAsync();
        await Eventually(() => Link.Device == _inverter.Device, "the hello's device should be kept");

        var moved = _inverter.Device with { Host = "192.168.2.11" };
        _inverter.Change(moved);
        await Eventually(() => Link.Device == moved, "the described device should replace it");

        await StopPluginsAsync();
        await StopGleanvoltAsync();
        await StartGleanvoltAsync();

        Assert.False(Link.IsAttached);
        Assert.Equal(moved, Link.Device);
    }

    [Fact]
    public async Task With_UsePlugin_off_the_inverter_hub_refuses_as_disabled()
    {
        await StopGleanvoltAsync();
        _usePlugin = false;
        await StartGleanvoltAsync();

        var plugin = await StartPluginAsync(attaches: false);
        await Task.Delay(500);

        // A kind that is off refuses quietly: nothing for the owner to see beside the session.
        Assert.False(Registry.IsEnabled(InverterHub.Kind));
        Assert.False(Link.IsAttached);
        Assert.False(plugin.IsAttached);
    }

    private async Task StartGleanvoltAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ISecretStore>(new RecordingSecretStore());
        builder.Services.AddSingleton(new ProviderHostInfo("1.5.0-test"));
        builder.Services.AddSingleton(Options.Create(new ExternalInverterOptions
        {
            UsePlugin = _usePlugin,
            ReadTimeout = TimeSpan.FromSeconds(1),
            CommandTimeout = TimeSpan.FromSeconds(2),
            ReadingMaxAge = TimeSpan.Zero,
            DescriptionPath = _description,
        }));
        builder.Services.AddSingleton<ExternalInverterLink>();
        builder.Services.AddExternalProvider<InverterHub>(InverterHub.Kind);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapExternalProviders();
        await _app.StartAsync();

        _token = await _app.Services.GetRequiredService<ExternalProviderRegistry>().CreateTokenAsync();
    }

    private async Task StopGleanvoltAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _app = null;
        }
    }

    private async Task StopPluginsAsync()
    {
        foreach (var plugin in _plugins)
        {
            await plugin.StopAsync(CancellationToken.None);
            plugin.Dispose();
        }

        _plugins.Clear();
    }

    private Task<InverterProviderConnection> StartPluginAsync(bool attaches = true, string id = "solax-inverter") =>
        StartPluginAsync(_inverter, attaches, id);

    private async Task<InverterProviderConnection> StartPluginAsync(IInverterSource source, bool attaches = true, string id = "solax-inverter")
    {
        var plugin = new InverterProviderConnection(
            Options.Create(new ProviderOptions
            {
                Endpoint = _app!.GetTestServer().BaseAddress,
                Token = _token,
                ProviderId = id,
                Name = "Test inverter",
                Version = "1.0",
                InitialRetryDelay = TimeSpan.FromMilliseconds(50),
                MaxRetryDelay = TimeSpan.FromMilliseconds(200),
                RefusedRetryDelay = TimeSpan.FromMilliseconds(100),
                ConfigureHttp = Configure,
            }),
            source,
            NullLogger<InverterProviderConnection>.Instance);
        _plugins.Add(plugin);

        await plugin.StartAsync(CancellationToken.None);

        if (attaches)
        {
            await Eventually(() => Link.IsAttached, "the plugin should attach");
        }

        return plugin;
    }

    private void Configure(Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions options)
    {
        options.HttpMessageHandlerFactory = _ => _app!.GetTestServer().CreateHandler();
        options.Transports = HttpTransportType.LongPolling;
        options.AccessTokenProvider = () => Task.FromResult<string?>(_token);
    }

    private static async Task Eventually(Func<bool> condition, string because)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(condition(), because);
    }
}

/// <summary>An inverter behind a plugin, for Gleanvolt's tests: reads as its properties say, keeps what it is sent.</summary>
internal sealed class TestInverter : IInverterSource
{
    private InverterDevice _device = new("solax", "X3-Hybrid G4", "Roof", "192.168.2.10", 502, 1);

    public InverterFeatures Features { get; set; } = new(HasBatteryHold: true, HasPhaseOutput: true, HasExportControl: true);

    public InverterDevice Device => _device;

    public event Action? DeviceChanged;

    public double SocPercent { get; set; } = 63;

    public TimeSpan Age { get; set; }

    public bool Silent { get; set; }

    public string? RefuseCommands { get; set; }

    public System.Collections.Concurrent.ConcurrentQueue<string> Commands { get; } = new();

    public void Change(InverterDevice device)
    {
        _device = device;
        DeviceChanged?.Invoke();
    }

    public async Task<InverterReading> ReadAsync(CancellationToken cancellationToken)
    {
        if (Silent)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        return new InverterReading(DateTimeOffset.UtcNow - Age, 4200, -1500, -800, SocPercent, new PhasePower(1400, 1400, 1400));
    }

    public Task<InverterHoldResult> SetBatteryHoldAsync(InverterHoldCommand command, CancellationToken cancellationToken)
    {
        Commands.Enqueue($"hold={command.Hold} dryRun={command.DryRun}");
        return RefuseCommands is { } refusal
            ? Task.FromResult(new InverterHoldResult(command.Id, refusal, false, null, null, false))
            : Task.FromResult(new InverterHoldResult(command.Id, null, command.Hold, command.ActivePowerTargetWatts, DateTimeOffset.UtcNow, Wrote: !command.DryRun));
    }

    public Task<InverterExportResult> SetExportAsync(InverterExportCommand command, CancellationToken cancellationToken)
    {
        Commands.Enqueue($"export={command.Target} max={command.MaximumWatts} dryRun={command.DryRun}");
        if (RefuseCommands is { } refusal)
        {
            return Task.FromResult(new InverterExportResult(command.Id, null, false, false, refusal));
        }

        var on = command.Target != InverterExportTarget.Off;
        return Task.FromResult(new InverterExportResult(command.Id, on, Wrote: !command.DryRun, InverterAtZero: false, Error: null,
            LimitWatts: on ? command.MaximumWatts : 0, ReadWatts: 10000, RegisterWatts: on ? command.MaximumWatts : 0, HoldsExportOff: !on));
    }

    public Task GleanvoltWentQuietAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
