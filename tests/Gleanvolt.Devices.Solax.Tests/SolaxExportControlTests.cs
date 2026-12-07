using Gleanvolt.Devices.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Gleanvolt.Modbus;

namespace Gleanvolt.Devices.Solax.Tests;

/// <summary>
/// SolaX export control: the limit is a lasting setting, read at 0x00B6 and written at 0x0042 (raw, in tens
/// of watts), so every path that puts the original back and every refusal to write is tested.
/// </summary>
public class SolaxExportControlTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Spacing = TimeSpan.FromMinutes(1);

    private static ReplayModbusClient Inverter(ushort limit) => new(new RegisterDump
    {
        Holding = new Dictionary<ushort, ushort> { [InverterRegisterMap.ExportLimitRead] = limit },
    });

    private static SolaxExportControl Control(IModbusClient client, IDriverStateStore state, bool dryRun = false) =>
        new(client, state, NullLogger.Instance, dryRun, Spacing);

    private static RegisterWrite Limit(ushort value) => new(InverterRegisterMap.ExportLimitWrite, [value]);

    private static void AssertWrites(ReplayModbusClient client, params RegisterWrite[] expected) =>
        Assert.Equal(
            expected.Select(write => (write.Start, string.Join(",", write.Values), write.UnitId)),
            client.Writes.Select(write => (write.Start, string.Join(",", write.Values), write.UnitId)));

    [Fact]
    public async Task Off_stores_the_original_before_writing_zero()
    {
        var client = Inverter(5_000);
        var state = new InMemoryDriverStateStore();
        var control = Control(client, state);

        var result = await control.ApplyAsync(ExportTarget.Off, T0);

        Assert.True(result is { ExportOn: false, Wrote: true, InverterAtZero: false, Error: null });
        Assert.Equal("5000", state.Get(SolaxExportControl.OriginalKey));
        Assert.True(control.HoldsOriginal);
        AssertWrites(client, Limit(0));
    }

    [Fact]
    public async Task On_writes_the_stored_original_back()
    {
        var client = Inverter(0);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");

        var result = await Control(client, state).ApplyAsync(ExportTarget.On, T0);

        Assert.True(result is { ExportOn: true, Wrote: true });
        AssertWrites(client, Limit(5_000));
    }

    [Fact]
    public async Task A_steady_state_writes_nothing()
    {
        var client = Inverter(5_000);
        var control = Control(client, new InMemoryDriverStateStore());

        await control.ApplyAsync(ExportTarget.Off, T0);
        // The replay does not change what is read back, so the second call still sees 5000: the spacing is
        // what keeps a repeat from writing again. On the inverter the register would read 0 by now.
        var again = await control.ApplyAsync(ExportTarget.Off, T0.AddSeconds(5));

        Assert.Single(client.Writes);
        Assert.False(again.Wrote);
    }

    [Fact]
    public async Task On_with_the_inverter_at_zero_and_nothing_stored_is_refused()
    {
        var client = Inverter(0);

        var result = await Control(client, new InMemoryDriverStateStore()).ApplyAsync(ExportTarget.On, T0);

        Assert.True(result is { InverterAtZero: true, Wrote: false, ExportOn: false });
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task Restart_while_off_keeps_the_stored_original()
    {
        var client = Inverter(0);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");
        var control = Control(client, state);

        var off = await control.ApplyAsync(ExportTarget.Off, T0);

        Assert.False(off.Wrote);
        Assert.Equal("5000", state.Get(SolaxExportControl.OriginalKey));
        Assert.Empty(client.Writes);

        await control.ApplyAsync(ExportTarget.On, T0.AddMinutes(5));

        AssertWrites(client, Limit(5_000));
    }

    [Fact]
    public async Task A_changed_cap_while_on_becomes_the_original()
    {
        var client = Inverter(4_000);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");

        var result = await Control(client, state).ApplyAsync(ExportTarget.Unchanged, T0);

        Assert.Equal("4000", state.Get(SolaxExportControl.OriginalKey));
        Assert.True(result is { ExportOn: true, Wrote: false });
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task Original_writes_back_and_forgets()
    {
        var client = Inverter(0);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");
        var control = Control(client, state);

        var result = await control.ApplyAsync(ExportTarget.Original, T0);

        Assert.True(result is { ExportOn: true, Wrote: true });
        AssertWrites(client, Limit(5_000));
        Assert.Null(state.Get(SolaxExportControl.OriginalKey));
        Assert.False(control.HoldsOriginal);
    }

    [Fact]
    public async Task Original_with_nothing_stored_does_nothing()
    {
        var client = Inverter(0);

        var result = await Control(client, new InMemoryDriverStateStore()).ApplyAsync(ExportTarget.Original, T0);

        Assert.False(result.Wrote);
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task Turning_off_again_is_spaced_but_on_never_is()
    {
        var client = Inverter(5_000);
        var state = new InMemoryDriverStateStore();
        var control = Control(client, state);

        await control.ApplyAsync(ExportTarget.Off, T0);
        // The recorded register still reads 5000 (the replay ignores writes), as if somebody raised it again.
        var tooSoon = await control.ApplyAsync(ExportTarget.Off, T0.AddSeconds(20));
        Assert.False(tooSoon.Wrote);
        AssertWrites(client, Limit(0));

        var later = await control.ApplyAsync(ExportTarget.Off, T0.AddSeconds(61));
        Assert.True(later.Wrote);

        var on = Inverter(0);
        var onState = new InMemoryDriverStateStore();
        onState.Set(SolaxExportControl.OriginalKey, "5000");
        var onControl = Control(on, onState);
        await onControl.ApplyAsync(ExportTarget.Off, T0);
        await onControl.ApplyAsync(ExportTarget.On, T0.AddSeconds(1));
        AssertWrites(on, Limit(5_000));
    }

    [Fact]
    public async Task Dry_run_writes_nothing()
    {
        var client = Inverter(5_000);
        var state = new InMemoryDriverStateStore();
        var control = Control(client, state, dryRun: true);

        var off = await control.ApplyAsync(ExportTarget.Off, T0);
        var on = await control.ApplyAsync(ExportTarget.On, T0.AddMinutes(5));

        Assert.True(off is { ExportOn: false, Wrote: true });
        Assert.True(on is { ExportOn: true, Wrote: true });
        Assert.Empty(client.Writes);
        Assert.Null(state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task A_store_that_fails_means_no_write()
    {
        var client = Inverter(5_000);

        var result = await Control(client, new FailingStore()).ApplyAsync(ExportTarget.Off, T0);

        Assert.NotNull(result.Error);
        Assert.False(result.Wrote);
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task A_failed_write_is_an_error_not_an_exception()
    {
        var client = new FailingWriteClient(Inverter(5_000));

        var result = await Control(client, new InMemoryDriverStateStore()).ApplyAsync(ExportTarget.Off, T0);

        Assert.NotNull(result.Error);
        Assert.False(result.Wrote);
    }

    private sealed class FailingStore : IDriverStateStore
    {
        public string? Get(string key) => null;

        public void Set(string key, string? value) => throw new IOException("disk full");
    }

    private sealed class FailingWriteClient(IModbusClient inner) : IModbusClient
    {
        public bool IsConnected => inner.IsConnected;

        public Task ConnectAsync(CancellationToken cancellationToken = default) => inner.ConnectAsync(cancellationToken);

        public Task<ushort[]> ReadHoldingRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            inner.ReadHoldingRegistersAsync(startAddress, numberOfPoints, cancellationToken);

        public Task<ushort[]> ReadInputRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            inner.ReadInputRegistersAsync(startAddress, numberOfPoints, cancellationToken);

        public Task WriteSingleRegisterAsync(ushort address, ushort value, CancellationToken cancellationToken = default) =>
            throw new IOException("link down");

        public Task WriteMultipleRegistersAsync(ushort startAddress, ushort[] values, CancellationToken cancellationToken = default) =>
            throw new IOException("link down");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
