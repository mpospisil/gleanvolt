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
    public void No_address_names_the_device_not_the_charger()
    {
        var message = new NoAddressException().Message;

        Assert.Contains("device", message, StringComparison.Ordinal);
        Assert.DoesNotContain("charger", message, StringComparison.Ordinal);
    }
}
