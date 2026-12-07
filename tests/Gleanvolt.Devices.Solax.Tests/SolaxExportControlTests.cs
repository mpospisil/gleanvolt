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

    private static SolaxExportControl Control(IModbusClient client, IDriverStateStore state) =>
        new(client, state, NullLogger.Instance, Spacing);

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

        var result = await control.ApplyAsync(ExportTarget.Off, false, null, T0);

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

        var result = await Control(client, state).ApplyAsync(ExportTarget.On, false, null, T0);

        Assert.True(result is { ExportOn: true, Wrote: true });
        AssertWrites(client, Limit(5_000));
    }

    [Fact]
    public async Task A_steady_state_writes_nothing()
    {
        var client = new LiveClient(5_000);
        var control = Control(client, new InMemoryDriverStateStore());

        await control.ApplyAsync(ExportTarget.Off, false, null, T0);
        var again = await control.ApplyAsync(ExportTarget.Off, false, null, T0.AddMinutes(5));

        Assert.Equal(0, client.Limit);
        Assert.Single(client.Inner.Writes);
        Assert.True(again is { Wrote: false, ExportOn: false });
    }

    [Fact]
    public async Task On_at_the_original_writes_nothing()
    {
        var client = Inverter(5_000);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");

        var result = await Control(client, state).ApplyAsync(ExportTarget.On, false, null, T0);

        Assert.True(result is { ExportOn: true, Wrote: false, InverterAtZero: false });
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task A_changed_cap_that_cannot_be_stored_is_not_overwritten()
    {
        var client = Inverter(4_000);
        var state = new StoreFailingOnSet("5000");

        var result = await Control(client, state).ApplyAsync(ExportTarget.On, false, null, T0);

        Assert.NotNull(result.Error);
        Assert.False(result.Wrote);
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task A_failed_zero_write_forgets_the_original_stored_for_it()
    {
        var state = new InMemoryDriverStateStore();
        var control = Control(new FailingWriteClient(Inverter(5_000)), state);

        var result = await control.ApplyAsync(ExportTarget.Off, false, null, T0);

        Assert.NotNull(result.Error);
        Assert.False(control.HoldsOriginal);
        Assert.Null(state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task A_zero_write_refused_by_the_write_gate_stores_no_original_and_reports_an_error()
    {
        // The gate refuses when export control was switched off between the decision and the write: nothing
        // was changed, so nothing may be left behind to give back (no false "export may still be off").
        var state = new InMemoryDriverStateStore();
        var control = Control(new FailingWriteClient(Inverter(5_000), new ModbusWriteRefusedException("writes are off")), state);

        var result = await control.ApplyAsync(ExportTarget.Off, false, null, T0);

        Assert.NotNull(result.Error);
        Assert.Contains("writes are off", result.Error);
        Assert.False(result.Wrote);
        Assert.False(control.HoldsOriginal);
        Assert.Null(state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task A_failed_zero_write_keeps_an_original_from_an_earlier_call()
    {
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");
        var control = Control(new FailingWriteClient(Inverter(5_000)), state);

        await control.ApplyAsync(ExportTarget.Off, false, null, T0);

        Assert.Equal("5000", state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task On_with_the_inverter_at_zero_and_nothing_stored_is_refused()
    {
        var client = Inverter(0);

        var result = await Control(client, new InMemoryDriverStateStore()).ApplyAsync(ExportTarget.On, false, null, T0);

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

        var off = await control.ApplyAsync(ExportTarget.Off, false, null, T0);

        Assert.False(off.Wrote);
        Assert.Equal("5000", state.Get(SolaxExportControl.OriginalKey));
        Assert.Empty(client.Writes);

        await control.ApplyAsync(ExportTarget.On, false, null, T0.AddMinutes(5));

        AssertWrites(client, Limit(5_000));
    }

    [Fact]
    public async Task A_changed_cap_while_on_becomes_the_original()
    {
        var client = Inverter(4_000);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");

        var result = await Control(client, state).ApplyAsync(ExportTarget.Unchanged, false, null, T0);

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

        var result = await control.ApplyAsync(ExportTarget.Original, false, null, T0);

        Assert.True(result is { ExportOn: true, Wrote: true });
        AssertWrites(client, Limit(5_000));
        Assert.Null(state.Get(SolaxExportControl.OriginalKey));
        Assert.False(control.HoldsOriginal);
    }

    [Fact]
    public async Task Original_with_nothing_stored_does_nothing()
    {
        var client = Inverter(0);

        var result = await Control(client, new InMemoryDriverStateStore()).ApplyAsync(ExportTarget.Original, false, null, T0);

        Assert.False(result.Wrote);
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task Turning_off_again_is_spaced_but_on_never_is()
    {
        var client = new LiveClient(5_000);
        var control = Control(client, new InMemoryDriverStateStore());

        await control.ApplyAsync(ExportTarget.Off, false, null, T0);
        AssertWrites(client.Inner, Limit(0));

        // Somebody raises the cap again within the spacing: switching off waits.
        client.Limit = 5_000;
        var tooSoon = await control.ApplyAsync(ExportTarget.Off, false, null, T0.AddSeconds(20));
        Assert.False(tooSoon.Wrote);
        AssertWrites(client.Inner, Limit(0));

        // On is never delayed: straight after the off write it puts the original back.
        client.Limit = 0;
        var on = await control.ApplyAsync(ExportTarget.On, false, null, T0.AddSeconds(1));
        Assert.True(on.Wrote);
        AssertWrites(client.Inner, Limit(0), Limit(5_000));
    }

    [Fact]
    public async Task Dry_run_writes_nothing()
    {
        var client = Inverter(5_000);
        var state = new InMemoryDriverStateStore();
        var control = Control(client, state);

        var off = await control.ApplyAsync(ExportTarget.Off, true, null, T0);
        var on = await control.ApplyAsync(ExportTarget.On, true, null, T0.AddMinutes(5));

        Assert.True(off is { ExportOn: false, Wrote: true });
        Assert.True(on is { ExportOn: true, Wrote: true });
        Assert.Empty(client.Writes);
        Assert.Null(state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task A_simulated_switch_off_holds_no_original()
    {
        var control = Control(Inverter(5_000), new InMemoryDriverStateStore());

        await control.ApplyAsync(ExportTarget.Off, true, null, T0);

        Assert.False(control.HoldsOriginal);
    }

    [Fact]
    public async Task Dry_run_is_decided_per_call()
    {
        var client = new LiveClient(5_000);
        var state = new InMemoryDriverStateStore();
        var control = Control(client, state);

        // A dry run first: the switch off is only simulated.
        var simulated = await control.ApplyAsync(ExportTarget.Off, true, null, T0);
        Assert.True(simulated is { ExportOn: false, Wrote: true });
        Assert.Empty(client.Inner.Writes);
        Assert.Null(state.Get(SolaxExportControl.OriginalKey));

        // Live straight after: the simulated state is dropped, the real register read, and neither the
        // simulated zero nor its spacing holds the real switch off back.
        var live = await control.ApplyAsync(ExportTarget.Off, false, null, T0.AddSeconds(10));
        Assert.True(live is { ExportOn: false, Wrote: true });
        AssertWrites(client.Inner, Limit(0));
        Assert.Equal("5000", state.Get(SolaxExportControl.OriginalKey));

        // Dry run again starts fresh from what is real: the write back is simulated, the store untouched.
        var simulatedOn = await control.ApplyAsync(ExportTarget.On, true, null, T0.AddMinutes(5));
        Assert.True(simulatedOn is { ExportOn: true, Wrote: true });
        AssertWrites(client.Inner, Limit(0));
        Assert.Equal("5000", state.Get(SolaxExportControl.OriginalKey));

        // And live again reads the real zero, not the simulated 5000.
        var real = await control.ApplyAsync(ExportTarget.Unchanged, false, null, T0.AddMinutes(10));
        Assert.False(real.ExportOn);
    }

    [Fact]
    public async Task A_store_that_fails_means_no_write()
    {
        var client = Inverter(5_000);

        var result = await Control(client, new FailingStore()).ApplyAsync(ExportTarget.Off, false, null, T0);

        Assert.NotNull(result.Error);
        Assert.False(result.Wrote);
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task A_failed_write_is_an_error_not_an_exception()
    {
        var client = new FailingWriteClient(Inverter(5_000));

        var result = await Control(client, new InMemoryDriverStateStore()).ApplyAsync(ExportTarget.Off, false, null, T0);

        Assert.NotNull(result.Error);
        Assert.False(result.Wrote);
    }

    [Fact]
    public void Dry_run_sees_an_original_stored_by_a_live_run()
    {
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");

        var control = Control(Inverter(0), state);

        Assert.True(control.HoldsOriginal);
    }

    [Fact]
    public async Task Dry_run_on_with_a_stored_original_reports_the_write_back_not_inverter_at_zero()
    {
        var client = Inverter(0);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");

        var result = await Control(client, state).ApplyAsync(ExportTarget.On, true, null, T0);

        Assert.True(result is { InverterAtZero: false, Wrote: true, ExportOn: true, Error: null });
        Assert.Empty(client.Writes);
        Assert.Equal("5000", state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task Dry_run_hand_back_reports_the_write_and_forgets_only_in_memory()
    {
        var client = Inverter(0);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "5000");
        var control = Control(client, state);

        var result = await control.ApplyAsync(ExportTarget.Original, true, null, T0);
        var again = await control.ApplyAsync(ExportTarget.Original, true, null, T0.AddMinutes(5));

        Assert.True(result is { ExportOn: true, Wrote: true, Error: null });
        Assert.False(again.Wrote);
        Assert.True(control.HoldsOriginal);
        Assert.Empty(client.Writes);
        Assert.Equal("5000", state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task Hand_back_at_the_original_that_cannot_be_forgotten_is_an_error_not_an_exception()
    {
        var client = Inverter(5_000);

        var result = await Control(client, new StoreFailingOnForget("5000")).ApplyAsync(ExportTarget.Original, false, null, T0);

        Assert.NotNull(result.Error);
        Assert.True(result is { ExportOn: true, Wrote: false });
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task Hand_back_written_but_not_forgotten_is_an_error_not_an_exception()
    {
        var client = Inverter(0);

        var result = await Control(client, new StoreFailingOnForget("5000")).ApplyAsync(ExportTarget.Original, false, null, T0);

        Assert.NotNull(result.Error);
        Assert.True(result is { ExportOn: true, Wrote: true });
        AssertWrites(client, Limit(5_000));
    }

    [Fact]
    public async Task On_writes_the_maximum()
    {
        var client = Inverter(750);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");

        var result = await Control(client, state).ApplyAsync(ExportTarget.On, false, 6_000, T0);

        Assert.True(result is { ExportOn: true, Wrote: true, Error: null, LimitWatts: 6_000, OriginalWatts: 7_500 });
        AssertWrites(client, Limit(600));
        Assert.Equal("750", state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task The_maximum_is_rounded_to_tens_of_watts()
    {
        var client = Inverter(750);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");

        await Control(client, state).ApplyAsync(ExportTarget.On, false, 6_005, T0);

        AssertWrites(client, Limit(601));
    }

    [Fact]
    public async Task Off_still_writes_zero()
    {
        var client = Inverter(750);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");

        var result = await Control(client, state).ApplyAsync(ExportTarget.Off, false, null, T0);

        Assert.True(result is { ExportOn: false, Wrote: true, LimitWatts: 0, OriginalWatts: 7_500 });
        AssertWrites(client, Limit(0));
    }

    [Fact]
    public async Task Null_maximum_restores_the_original()
    {
        var client = Inverter(0);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");

        var result = await Control(client, state).ApplyAsync(ExportTarget.On, false, null, T0);

        Assert.True(result is { ExportOn: true, Wrote: true, LimitWatts: 7_500 });
        AssertWrites(client, Limit(750));
    }

    [Fact]
    public async Task Own_maximum_is_not_adopted_as_the_original()
    {
        var client = new LiveClient(750);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");
        var control = Control(client, state);

        await control.ApplyAsync(ExportTarget.On, false, 6_000, T0);
        Assert.Equal(600, client.Limit);

        // The next poll reads the 600 Gleanvolt wrote: not a cap somebody else changed.
        var next = await control.ApplyAsync(ExportTarget.On, false, 6_000, T0.AddMinutes(1));

        Assert.True(next is { Wrote: false, Error: null, OriginalWatts: 7_500 });
        Assert.Equal("750", state.Get(SolaxExportControl.OriginalKey));
        AssertWrites(client.Inner, Limit(600));
    }

    [Fact]
    public async Task Changed_maximum_is_written_and_original_kept()
    {
        var client = new LiveClient(750);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");
        var control = Control(client, state);

        await control.ApplyAsync(ExportTarget.On, false, 6_000, T0);
        var changed = await control.ApplyAsync(ExportTarget.On, false, 5_000, T0.AddMinutes(1));

        Assert.True(changed is { Wrote: true, LimitWatts: 5_000, OriginalWatts: 7_500 });
        AssertWrites(client.Inner, Limit(600), Limit(500));
        Assert.Equal("750", state.Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task Last_written_survives_a_restart()
    {
        var client = new LiveClient(750);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");

        await Control(client, state).ApplyAsync(ExportTarget.On, false, 5_000, T0);

        // A new instance over the same store, with the maximum changed meanwhile: the 500 it reads is still
        // known as Gleanvolt's own, so it is not adopted as the original.
        var restarted = Control(client, state);
        var result = await restarted.ApplyAsync(ExportTarget.On, false, 6_000, T0.AddMinutes(5));

        Assert.True(result is { Wrote: true, OriginalWatts: 7_500 });
        Assert.Equal("750", state.Get(SolaxExportControl.OriginalKey));
        AssertWrites(client.Inner, Limit(500), Limit(600));
    }

    [Fact]
    public async Task Original_stored_before_the_first_on_write()
    {
        var state = new InMemoryDriverStateStore();
        var client = new LiveClient(750);
        var originalAtWrite = new List<string?>();
        client.BeforeWrite = () => originalAtWrite.Add(state.Get(SolaxExportControl.OriginalKey));
        var control = Control(client, state);

        var on = await control.ApplyAsync(ExportTarget.On, false, 6_000, T0);

        Assert.True(on is { Wrote: true, ExportOn: true, OriginalWatts: 7_500 });
        Assert.Equal(["750"], originalAtWrite);
        Assert.True(control.HoldsOriginal);

        var back = await control.ApplyAsync(ExportTarget.Original, false, null, T0.AddMinutes(5));

        Assert.True(back is { Wrote: true, ExportOn: true, LimitWatts: 7_500, OriginalWatts: null });
        AssertWrites(client.Inner, Limit(600), Limit(750));
        Assert.False(control.HoldsOriginal);
        Assert.Null(state.Get(SolaxExportControl.WrittenKey));
    }

    [Fact]
    public async Task On_with_a_maximum_and_the_inverter_at_zero_with_nothing_stored_is_refused()
    {
        var client = Inverter(0);

        var result = await Control(client, new InMemoryDriverStateStore()).ApplyAsync(ExportTarget.On, false, 6_000, T0);

        Assert.True(result is { InverterAtZero: true, Wrote: false, ExportOn: false });
        Assert.Empty(client.Writes);
    }

    [Fact]
    public async Task A_cap_changed_by_someone_else_is_still_adopted()
    {
        var client = new LiveClient(750);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");
        var control = Control(client, state);

        await control.ApplyAsync(ExportTarget.On, false, 6_000, T0);
        client.Limit = 400;
        await control.ApplyAsync(ExportTarget.On, false, 6_000, T0.AddMinutes(1));

        Assert.Equal("400", state.Get(SolaxExportControl.OriginalKey));
        AssertWrites(client.Inner, Limit(600), Limit(600));
    }

    [Fact]
    public async Task Dry_run_keeps_the_last_written_in_memory()
    {
        var client = Inverter(750);
        var state = new InMemoryDriverStateStore();
        state.Set(SolaxExportControl.OriginalKey, "750");
        var control = Control(client, state);

        await control.ApplyAsync(ExportTarget.On, true, 6_000, T0);
        var again = await control.ApplyAsync(ExportTarget.On, true, 6_000, T0.AddMinutes(1));

        Assert.True(again is { Wrote: false, Error: null, OriginalWatts: 7_500, LimitWatts: 6_000 });
        Assert.Null(state.Get(SolaxExportControl.WrittenKey));
        Assert.Equal("750", state.Get(SolaxExportControl.OriginalKey));
        Assert.Empty(client.Writes);

        // Live again: the simulated value is dropped and the real 750 read; it is the original, not a change.
        var live = await control.ApplyAsync(ExportTarget.On, false, 6_000, T0.AddMinutes(2));
        Assert.True(live is { Wrote: true, OriginalWatts: 7_500 });
        AssertWrites(client, Limit(600));
    }

    // A client whose 0x00B6 follows writes to 0x0042, as the inverter does; ReplayModbusClient does not.
    private sealed class LiveClient(ushort limit) : IModbusClient
    {
        public ReplayModbusClient Inner { get; } = Inverter(limit);

        public ushort Limit { get; set; } = limit;

        public bool IsConnected => Inner.IsConnected;

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Inner.ConnectAsync(cancellationToken);

        public Task<ushort[]> ReadHoldingRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            startAddress == InverterRegisterMap.ExportLimitRead && numberOfPoints == 1
                ? Task.FromResult(new[] { Limit })
                : Inner.ReadHoldingRegistersAsync(startAddress, numberOfPoints, cancellationToken);

        public Task<ushort[]> ReadInputRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            Inner.ReadInputRegistersAsync(startAddress, numberOfPoints, cancellationToken);

        public Action? BeforeWrite { get; set; }

        public async Task WriteSingleRegisterAsync(ushort address, ushort value, CancellationToken cancellationToken = default)
        {
            BeforeWrite?.Invoke();
            await Inner.WriteSingleRegisterAsync(address, value, cancellationToken);
            if (address == InverterRegisterMap.ExportLimitWrite)
            {
                Limit = value;
            }
        }

        public Task WriteMultipleRegistersAsync(ushort startAddress, ushort[] values, CancellationToken cancellationToken = default) =>
            Inner.WriteMultipleRegistersAsync(startAddress, values, cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StoreFailingOnSet(string original) : IDriverStateStore
    {
        public string? Get(string key) => original;

        public void Set(string key, string? value) => throw new IOException("disk full");
    }

    // Keeps the original, but forgetting it (Set to null) fails.
    private sealed class StoreFailingOnForget(string original) : IDriverStateStore
    {
        public string? Get(string key) => original;

        public void Set(string key, string? value)
        {
            if (value is null)
            {
                throw new IOException("disk full");
            }
        }
    }

    private sealed class FailingStore : IDriverStateStore
    {
        public string? Get(string key) => null;

        public void Set(string key, string? value) => throw new IOException("disk full");
    }

    private sealed class FailingWriteClient(IModbusClient inner, Exception? failure = null) : IModbusClient
    {
        public bool IsConnected => inner.IsConnected;

        public Task ConnectAsync(CancellationToken cancellationToken = default) => inner.ConnectAsync(cancellationToken);

        public Task<ushort[]> ReadHoldingRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            inner.ReadHoldingRegistersAsync(startAddress, numberOfPoints, cancellationToken);

        public Task<ushort[]> ReadInputRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            inner.ReadInputRegistersAsync(startAddress, numberOfPoints, cancellationToken);

        public Task WriteSingleRegisterAsync(ushort address, ushort value, CancellationToken cancellationToken = default) =>
            Task.FromException(failure ?? new IOException("link down"));

        public Task WriteMultipleRegistersAsync(ushort startAddress, ushort[] values, CancellationToken cancellationToken = default) =>
            Task.FromException(failure ?? new IOException("link down"));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
