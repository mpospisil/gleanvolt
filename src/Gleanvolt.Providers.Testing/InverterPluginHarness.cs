using Gleanvolt.Devices.Hosting;
using Gleanvolt.Inverters;
using Gleanvolt.Plugins;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.Inverter;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using InverterSession = Gleanvolt.Inverters.GleanvoltSession;
using InverterStatusReporter = Gleanvolt.Inverters.StatusReporter;

namespace Gleanvolt.Providers.Testing;

/// <summary>
/// An inverter plugin built on <c>Gleanvolt.Inverters.Hosting</c>, as its host wires it, without the page: its
/// settings, state store and recording in a data directory of its own, a Modbus device at the settings' address, and
/// its connection to an <see cref="InverterTestHub"/>. What <see cref="PluginHarness"/> is for a charger plugin.
/// </summary>
public sealed class InverterPluginHarness : IAsyncDisposable
{
    private readonly List<IAsyncDisposable> _owned = [];

    /// <param name="plugin">What the plugin is, as its Program.cs names it.</param>
    /// <param name="configuration">The plugin's configuration, e.g. <c>SolaxInverter:Host</c>.</param>
    public InverterPluginHarness(PluginInfo plugin, IDictionary<string, string?>? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(plugin);

        Plugin = plugin;
        Directory = Path.Combine(Path.GetTempPath(), "gleanvolt-inverters-" + Guid.NewGuid().ToString("N"));
        Configuration = new ConfigurationBuilder().AddInMemoryCollection(configuration ?? new Dictionary<string, string?>()).Build();
        Files = new ProviderSecretStore(Directory);
        Settings = new PluginSettings(Files, Configuration, plugin);
        State = new DeviceStateStore(Files);
    }

    /// <summary>The plugin.</summary>
    public PluginInfo Plugin { get; }

    /// <summary>Its data directory, deleted on dispose.</summary>
    public string Directory { get; }

    /// <summary>Its configuration.</summary>
    public IConfiguration Configuration { get; }

    /// <summary>The SDK's store over the data directory.</summary>
    public ProviderSecretStore Files { get; }

    /// <summary>The settings its page saves.</summary>
    public PluginSettings Settings { get; }

    /// <summary>What the driver keeps across restarts. A new store on <see cref="Files"/> sees the same values, as a restart does.</summary>
    public DeviceStateStore State { get; }

    /// <summary>The recording for testers.</summary>
    public DeviceRecorder Recorder { get; } = new(TimeProvider.System);

    /// <summary>What Gleanvolt said in the welcome, kept by the status reporter.</summary>
    public InverterSession Session { get; } = new();

    /// <summary>The hub, once connected.</summary>
    public InverterTestHub? Hub { get; private set; }

    /// <summary>The plugin's connection, once connected.</summary>
    public InverterProviderConnection? Connection { get; private set; }

    /// <summary>A Modbus device at the settings' address and unit id (502 and 1 by default), as a Modbus plugin registers it.</summary>
    public ModbusDevice Modbus(TimeSpan? interval = null)
    {
        var device = new ModbusDevice(
            Settings.Address, Settings.UnitId, 502, 1, interval ?? TimeSpan.Zero, Recorder, NullLogger<ModbusDevice>.Instance);
        _owned.Add(device);
        return device;
    }

    /// <summary>
    /// Connects <paramref name="inverter"/> to a test hub and, with <paramref name="attaches"/>, waits for it to be
    /// attached. <paramref name="quietAfter"/> and <paramref name="time"/> drive the failsafe
    /// (<see cref="InverterProviderOptions.QuietAfter"/>; a fake clock moves it on without waiting).
    /// </summary>
    public async Task<InverterTestHub> ConnectAsync(
        PluginInverter inverter, bool attaches = true, TimeSpan? quietAfter = null, TimeProvider? time = null, bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(inverter);

        Hub = await InverterTestHub.StartAsync(new InverterTestHubOptions { Timeout = TimeSpan.FromSeconds(5), DryRun = dryRun }).ConfigureAwait(false);
        var options = new ProviderOptions();
        Hub.Configure(options);
        options.ProviderId = Plugin.ProviderId;
        options.Name = Plugin.Name;
        options.InitialRetryDelay = TimeSpan.FromMilliseconds(100);
        options.RefusedRetryDelay = TimeSpan.FromMilliseconds(100);

        var credentials = new ProviderCredentials(Options.Create(options), Files);
        Connection = new InverterProviderConnection(
            Options.Create(options),
            inverter,
            NullLogger<InverterProviderConnection>.Instance,
            Options.Create(new InverterProviderOptions { QuietAfter = quietAfter ?? TimeSpan.FromMinutes(2) }),
            time,
            credentials);
        _ = new InverterStatusReporter(Connection, inverter, Session, NullLogger<InverterStatusReporter>.Instance);
        await Connection.StartAsync(CancellationToken.None).ConfigureAwait(false);

        if (attaches)
        {
            await Hub.WaitForHelloAsync().ConfigureAwait(false);
            await PluginHarness.Eventually(() => Connection.IsAttached, "the plugin should have its welcome").ConfigureAwait(false);
        }

        return Hub;
    }

    /// <summary>Waits up to 5 seconds for <paramref name="condition"/>; throws with <paramref name="because"/> when it never holds.</summary>
    public static Task Eventually(Func<bool> condition, string because) => PluginHarness.Eventually(condition, because);

    public async ValueTask DisposeAsync()
    {
        if (Connection is not null)
        {
            await Connection.StopAsync(CancellationToken.None).ConfigureAwait(false);
            Connection.Dispose();
        }

        if (Hub is not null)
        {
            await Hub.DisposeAsync().ConfigureAwait(false);
        }

        foreach (var owned in _owned)
        {
            await owned.DisposeAsync().ConfigureAwait(false);
        }

        if (System.IO.Directory.Exists(Directory))
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
    }
}
