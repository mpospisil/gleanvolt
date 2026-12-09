using Microsoft.Extensions.Configuration;
using System.Net;
using Gleanvolt.Devices.Hosting;
using Gleanvolt.Providers.Testing;

namespace Gleanvolt.Providers.Tests;

/// <summary>
/// Gleanvolt.Devices.Hosting: what any device plugin shares, charger or inverter — the address, the search, the
/// Modbus device and the recording, moved out of Gleanvolt.Chargers.Hosting.
/// </summary>
public sealed class DevicesHostingTests
{
    [Theory]
    [InlineData("192.168.1.10", 502, "192.168.1.10:502")]
    [InlineData("http://admin:pw@192.168.1.6", 80, null)]
    public void A_device_address_parses_as_before(string text, int defaultPort, string? expected)
    {
        Assert.Equal(expected, DeviceAddress.Parse(text, defaultPort)?.ToString());
    }

    [Fact]
    public async Task A_search_result_is_a_found_device()
    {
        await using var device = new FakeModbusServer();

        IReadOnlyList<FoundDevice> found = await LanScan.SearchAsync(
            [IPAddress.Loopback], device.Port, (address, _) => Task.FromResult<string?>($"inverter at {address}"), CancellationToken.None);

        var only = Assert.Single(found);
        Assert.Equal(device.Address, only.Address);
        Assert.Equal($"inverter at {device.Address}", only.Description);
    }

    [Fact]
    public async Task A_device_reaches_another_unit_on_its_connection_and_records_it()
    {
        // Huawei's EMMA: the grid on unit 0, the inverter behind it on its own, one connection for both.
        await using var gateway = new FakeModbusServer();
        gateway.Holding[31657] = 42;
        var recorder = new DeviceRecorder(TimeProvider.System);
        recorder.Start();
        await using var files = new TemporaryFiles();
        var settings = new Gleanvolt.Plugins.PluginSettings(
            files.Store,
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Test:host"] = gateway.Address.ToString() }).Build(),
            new Gleanvolt.Plugins.PluginInfo("test", "Test", "Test", 8110, 502));
        await using var device = new ModbusDevice(
            settings.Get("host"), settings.Get("unitId"), 502, 1, TimeSpan.Zero, recorder,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ModbusDevice>.Instance);

        var value = await device.UseAsync(client => client.ForUnit(0).ReadHoldingRegistersAsync(31657, 1), CancellationToken.None);

        Assert.Equal([(ushort)42], value);
        Assert.Contains("unit 0", recorder.ToJson("test", "1", null), StringComparison.Ordinal);
    }

    private sealed class TemporaryFiles : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "gleanvolt-devices-" + Guid.NewGuid().ToString("N"));

        public TemporaryFiles() => Store = new Gleanvolt.Providers.Client.ProviderSecretStore(_directory);

        public Gleanvolt.Providers.Client.ProviderSecretStore Store { get; }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }

            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public void No_address_names_the_device_not_the_charger()
    {
        var message = new NoAddressException().Message;

        Assert.Contains("device", message, StringComparison.Ordinal);
        Assert.DoesNotContain("charger", message, StringComparison.Ordinal);
    }
}
