using Gleanvolt.Inverters;
using Gleanvolt.Plugins;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.Inverter;
using Gleanvolt.Providers.Contracts.Inverter;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Gleanvolt.Providers.Tests;

/// <summary>Gleanvolt.Inverters.Hosting: what every inverter plugin shares, as the charger host is for chargers.</summary>
public sealed class InvertersHostingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gleanvolt-inverter-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void An_inverter_plugin_without_its_devices_port_is_refused_at_start(int port)
    {
        var plugin = new PluginInfo("no-port", "No port", "NoPort", 8113, port);

        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => PluginHost.CreateBuilder<TestInverter>([], plugin));
        Assert.Contains("DefaultDevicePort", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_state_store_survives_a_new_store_on_the_same_directory()
    {
        new DeviceStateStore(new ProviderSecretStore(_directory)).Set("solax:exportOff", "true");

        var again = new DeviceStateStore(new ProviderSecretStore(_directory));

        Assert.Equal("true", again.Get("solax:exportOff"));
        again.Set("solax:exportOff", null);
        Assert.Null(new DeviceStateStore(new ProviderSecretStore(_directory)).Get("solax:exportOff"));
    }

    [Fact]
    public void A_value_that_could_not_be_kept_is_reported()
    {
        var store = new DeviceStateStore(new FailingFiles(_directory));

        Assert.False(store.Set("huawei:original", "5000"));
    }

    [Fact]
    public void A_kept_value_that_cannot_be_read_throws_rather_than_reading_as_none()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "state-huawei_original"), "sealed for someone else");
        var store = new DeviceStateStore(new FailingFiles(_directory));

        Assert.Throws<IOException>(() => store.Get("huawei:original"));
        Assert.Null(store.Get("never-kept"));
    }

    [Fact]
    public void The_device_line_tolerates_missing_parts_and_speaks_czech()
    {
        Assert.Equal(string.Empty, InverterText.DescribeDevice(new InverterDevice("x", null!, null!, null!, 502, 1)));

        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("cs");
        try
        {
            Assert.Equal("Střecha, 192.168.2.10:502, jednotka 1",
                InverterText.DescribeDevice(new InverterDevice("x", string.Empty, "Střecha", "192.168.2.10", 502, 1)));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }
    }

    // Writes nothing and reads nothing: a full disk, or a value sealed for another user.
    private sealed class FailingFiles(string directory) : IProviderSecretStore
    {
        public string Directory => directory;

        public bool IsEncrypted => false;

        public string? Read(string name) => null;

        public bool Write(string name, string value) => false;

        public bool Delete(string name) => false;
    }

    [Fact]
    public void A_problem_sets_the_status_and_raises_changed()
    {
        var inverter = new TestInverter();
        var changed = 0;
        inverter.Changed += () => changed++;

        inverter.Fail();

        Assert.False(inverter.Status!.Healthy);
        Assert.Equal("unreachable", inverter.Status.Code);
        Assert.Equal("The inverter could not be reached.", inverter.StatusWords!.En);
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task Stopping_the_host_calls_the_inverters_stop()
    {
        var plugin = new PluginInfo("test-inverter", "Test inverter", "Test", 8113, 502);
        var builder = PluginHost.CreateBuilder<TestInverter>(
            [$"--DataDirectory={_directory}", "--applicationName=Gleanvolt.Plugins.Hosting", "--environment=Development"], plugin);
        builder.WebHost.UseTestServer();
        await using var app = PluginHost.Build(builder);
        await app.StartAsync();
        var inverter = app.Services.GetRequiredService<TestInverter>();
        inverter.Connection = app.Services.GetRequiredService<InverterProviderConnection>();

        await app.StopAsync();

        Assert.Equal(1, inverter.Stops);
        Assert.True(inverter.ConnectionStoppedFirst);
        Assert.Same(inverter, app.Services.GetRequiredService<PluginInverter>());
    }

    internal sealed class TestInverter : PluginInverter
    {
        public int Stops { get; private set; }

        public InverterProviderConnection? Connection { get; set; }

        public bool ConnectionStoppedFirst { get; private set; }

        public override InverterFeatures Features { get; } = new(HasBatteryHold: true, HasPhaseOutput: false, HasExportControl: false);

        public override InverterDevice Device { get; } = new("test", "Test 1", "Test", "127.0.0.1", 502, 1);

        public void Fail() => Problem(new Words("The inverter could not be reached.", "Střídač není dostupný."), "unreachable", needsOwner: false);

        public override Task<InverterReading> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new InverterReading(DateTimeOffset.UtcNow, 0, 0, 0, 50, null));

        public override Task<InverterHoldResult> SetBatteryHoldAsync(InverterHoldCommand command, CancellationToken cancellationToken) =>
            Task.FromResult(new InverterHoldResult(command.Id, null, command.Hold, null, null, Wrote: false));

        public override Task<InverterExportResult> SetExportAsync(InverterExportCommand command, CancellationToken cancellationToken) =>
            Task.FromResult(new InverterExportResult(command.Id, null, false, false, "No export control."));

        public override Task GleanvoltWentQuietAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override Task StopAsync(CancellationToken cancellationToken)
        {
            Stops++;
            ConnectionStoppedFirst = Connection?.ExecuteTask?.IsCompleted == true;
            return Task.CompletedTask;
        }
    }
}
