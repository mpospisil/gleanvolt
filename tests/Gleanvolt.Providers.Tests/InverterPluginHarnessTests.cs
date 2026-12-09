using Gleanvolt.Devices.Hosting;
using Gleanvolt.Inverters;
using Gleanvolt.Plugins;
using Gleanvolt.Providers.Contracts.Inverter;
using Gleanvolt.Providers.Testing;

namespace Gleanvolt.Providers.Tests;

/// <summary>The testing package's harness for inverter plugins, as a plugin's repository uses it.</summary>
public sealed class InverterPluginHarnessTests
{
    private static readonly PluginInfo Plugin = new("sample-inverter", "Sample inverter", "SampleInverter", 8113, 502);

    [Fact]
    public async Task A_sample_inverter_attaches_reads_and_obeys_commands_through_the_harness()
    {
        await using var device = new FakeModbusServer();
        device.Input[0] = 63;
        await using var harness = new InverterPluginHarness(Plugin, new Dictionary<string, string?> { ["SampleInverter:Host"] = device.Address.ToString() });
        var inverter = new SampleInverter(harness.Modbus(), harness.State);

        var hub = await harness.ConnectAsync(inverter);
        var reading = await hub.ReadAsync();
        var hold = await hub.SetBatteryHoldAsync(true, targetWatts: 0, dryRun: false);

        Assert.Equal("sample-inverter", hub.Hello!.ProviderId);
        Assert.Equal(63, reading.BatterySocPercent);
        Assert.True(hold.Held);
        Assert.Equal(["0x0001=1"], device.Writes);
        Assert.Equal("1", harness.State.Get("held"));
        Assert.True(harness.Connection!.IsAttached);
    }

    // The smallest inverter: SOC in input register 0, a hold written to holding register 1.
    private sealed class SampleInverter(ModbusDevice modbus, DeviceStateStore state) : PluginInverter
    {
        public override InverterFeatures Features { get; } = new(HasBatteryHold: true, HasPhaseOutput: false, HasExportControl: false);

        public override InverterDevice Device { get; } = new("sample", "S1", "Sample", "127.0.0.1", 502, 1);

        public override async Task<InverterReading> ReadAsync(CancellationToken cancellationToken)
        {
            var soc = await modbus.UseAsync(client => client.ReadInputRegistersAsync(0, 1, cancellationToken), cancellationToken);
            LastReading = new InverterReading(DateTimeOffset.UtcNow, 0, 0, 0, soc[0], null);
            Healthy();
            return LastReading;
        }

        public override async Task<InverterHoldResult> SetBatteryHoldAsync(InverterHoldCommand command, CancellationToken cancellationToken)
        {
            if (!command.DryRun)
            {
                await modbus.UseAsync(async client =>
                {
                    await client.WriteSingleRegisterAsync(1, command.Hold ? (ushort)1 : (ushort)0, cancellationToken);
                    return true;
                }, cancellationToken);
                state.Set("held", command.Hold ? "1" : null);
            }

            return new InverterHoldResult(command.Id, null, command.Hold, command.ActivePowerTargetWatts, null, Wrote: !command.DryRun);
        }

        public override Task<InverterExportResult> SetExportAsync(InverterExportCommand command, CancellationToken cancellationToken) =>
            Task.FromResult(new InverterExportResult(command.Id, null, false, false, "No export control."));

        public override Task GleanvoltWentQuietAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
