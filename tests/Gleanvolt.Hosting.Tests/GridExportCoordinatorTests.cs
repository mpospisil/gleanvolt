using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;
using Gleanvolt.Devices.Solax;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.GridExport;
using Gleanvolt.Hosting.Resume;
using Gleanvolt.Infrastructure.Modbus;
using Gleanvolt.Modbus;
using Gleanvolt.Providers.Contracts.ExportPrice;

namespace Gleanvolt.Hosting.Tests;

using ExportPrice = Gleanvolt.Core.Models.ExportPrice;

/// <summary>What the coordinator asks of the driver each poll, and what it reports.</summary>
public sealed class GridExportCoordinatorTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"grid-export-coord-{Guid.NewGuid():N}");
    private readonly FakeControl _control = new();
    private readonly FakePrices _prices = new();
    private readonly GridExportStatusHolder _holder = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Price_below_minimum_turns_export_off()
    {
        _prices.Slots = [Slot(0.01m)];
        var (coordinator, _) = Build(price: true, minimum: 0.05m);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.PriceBelowMinimum, status.Reason);
        Assert.Equal(0.01m, status.PricePerKwh);
        Assert.Same(status, _holder.Current);
    }

    [Fact]
    public async Task Price_at_minimum_turns_it_on()
    {
        _prices.Slots = [Slot(0.05m)];
        var (coordinator, _) = Build(price: true, minimum: 0.05m);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.On], _control.Targets);
        Assert.Equal(GridExportReason.PriceAtOrAboveMinimum, status.Reason);
        Assert.True(status.ExportOn);
        Assert.Equal(Now, status.Since);
    }

    [Fact]
    public async Task No_price_turns_export_off_and_says_why()
    {
        var (coordinator, _) = Build(price: true);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.NoPrice, status.Reason);
    }

    [Fact]
    public async Task A_failing_price_store_is_no_price()
    {
        _prices.Throw = true;
        var (coordinator, _) = Build(price: true);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.NoPrice, status.Reason);
    }

    [Fact]
    public async Task A_failed_write_is_reported_and_retried_next_poll()
    {
        _control.Error = "timeout";
        var (coordinator, _) = Build(price: true);

        var first = await coordinator.ApplyAsync(Now, default);
        await coordinator.ApplyAsync(Now.AddSeconds(30), default);

        Assert.Equal("timeout", first.LastWriteError);
        Assert.Equal([ExportTarget.Off, ExportTarget.Off], _control.Targets);
    }

    [Fact]
    public async Task Api_with_no_command_leaves_export_unchanged()
    {
        var (coordinator, settings) = Build();
        settings.Command(true, "test");
        settings.Release("test");
        // Api controller without a command: price control off hands over to the API with none.
        settings.SetPriceControl(true, "test");
        settings.SetPriceControl(false, "test");

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(GridExportController.Api, status.Controller);
        Assert.Equal([ExportTarget.Unchanged], _control.Targets);
        Assert.Equal(GridExportReason.KeptAsLastSet, status.Reason);
    }

    [Fact]
    public async Task Api_command_is_applied()
    {
        var (coordinator, settings) = Build();
        settings.Command(false, "test");

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.ApiCommand, status.Reason);
    }

    [Fact]
    public async Task Inverter_controller_restores_the_original()
    {
        var (coordinator, _) = Build();

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Original], _control.Targets);
        Assert.Equal(GridExportReason.Released, status.Reason);
    }

    [Fact]
    public async Task Disabled_with_a_stored_original_warns_export_may_be_off()
    {
        _control.HoldsOriginal = true;
        var (coordinator, _) = Build(enabled: false);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Empty(_control.Targets);
        Assert.Equal(GridExportReason.MayStillBeOff, status.Reason);
        Assert.False(status.Enabled);
    }

    [Fact]
    public async Task Inverter_at_zero_is_reported_and_remembered()
    {
        _prices.Slots = [Slot(1m)];
        _control.AtZero = true;
        var (coordinator, settings) = Build(price: true);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(GridExportReason.InverterAtZero, status.Reason);
        Assert.Equal(GridExportCommandResult.RefusedInverterAtZero, settings.SetPriceControl(true, "test"));
    }

    [Fact]
    public void Startup_summary_says_whether_it_writes()
    {
        var (coordinator, settings) = Build();
        Assert.Contains("live — writing", coordinator.StartupSummary());
        Assert.Contains("supports", coordinator.StartupSummary());
        settings.SetDryRun(true, "test");
        Assert.Contains("dry run", coordinator.StartupSummary());
        var (off, _) = Build(enabled: false);
        Assert.StartsWith("disabled", off.StartupSummary());
    }

    [Fact]
    public async Task End_to_end_price_control_switches_off_and_writes_the_original_back_after_a_restart()
    {
        // The real driver, state file, settings file, settings and coordinator; only the inverter is faked,
        // and its 0x00B6 follows writes to 0x0042 as the real one does.
        // The feature is switched on at runtime, over a configuration that only seeds off and dry run.
        var inverter = new LiveInverter(limit: 5_000);
        var options = Options.Create(new GridExportOptions { Enabled = false, DryRun = true });

        var (first, firstSettings) = BuildLive(inverter, options);
        firstSettings.SetEnabled(true, "test");
        firstSettings.SetDryRun(false, "test");
        firstSettings.SetMinimum(0.05m, "test");
        Assert.Equal(GridExportCommandResult.Accepted, firstSettings.SetPriceControl(true, "test"));

        _prices.Slots = [Slot(0.01m)];
        var off = await first.ApplyAsync(Now, default);

        Assert.Equal(GridExportReason.PriceBelowMinimum, off.Reason);
        Assert.False(off.ExportOn);
        Assert.Equal([(InverterRegisterMap.ExportLimitWrite, (ushort)0)], inverter.Writes);
        Assert.Equal(0, inverter.Limit);
        Assert.Equal("5000", new DriverStateFile(DriverStatePath, NullLogger<DriverStateFile>.Instance).Get(SolaxExportControl.OriginalKey));

        // Stopping: the first instances are dropped and nothing calls them, so nothing is written.
        Assert.Single(inverter.Writes);

        // The restart: new instances over the same files and the same inverter.
        var (second, secondSettings) = BuildLive(inverter, options);
        Assert.True(secondSettings.WritesLive);
        Assert.Equal(GridExportController.Price, secondSettings.Controller);
        Assert.Equal(0.05m, secondSettings.MinimumPricePerKwh);

        var later = Now.AddMinutes(30);
        _prices.Slots = [new ExportPrice(later.AddMinutes(-5), later.AddMinutes(5), 0.10m, "EUR")];
        var on = await second.ApplyAsync(later, default);

        Assert.Equal(GridExportReason.PriceAtOrAboveMinimum, on.Reason);
        Assert.True(on.ExportOn);
        Assert.Null(on.LastWriteError);
        Assert.Equal(
            [(InverterRegisterMap.ExportLimitWrite, (ushort)0), (InverterRegisterMap.ExportLimitWrite, (ushort)5_000)],
            inverter.Writes);
        Assert.Equal(5_000, inverter.Limit);
    }

    [Fact]
    public async Task Each_call_gets_the_dry_run_switch_as_it_is_now()
    {
        var (coordinator, settings) = Build();

        await coordinator.ApplyAsync(Now, default);
        settings.SetDryRun(true, "test");
        var status = await coordinator.ApplyAsync(Now.AddSeconds(30), default);

        Assert.Equal([false, true], _control.DryRuns);
        Assert.True(status.DryRun);
    }

    [Fact]
    public async Task Disabling_while_off_warns_and_writes_nothing()
    {
        var inverter = new LiveInverter(limit: 5_000);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal(0, inverter.Limit);

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));
        var status = await coordinator.ApplyAsync(Now.AddMinutes(5), default);

        Assert.Equal(GridExportReason.MayStillBeOff, status.Reason);
        Assert.False(status.Enabled);
        Assert.Single(inverter.Writes);
        Assert.Equal(0, inverter.Limit);
    }

    [Fact]
    public async Task Dry_run_switched_on_at_runtime_stops_writes()
    {
        var inverter = new LiveInverter(limit: 5_000);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal([(InverterRegisterMap.ExportLimitWrite, (ushort)0)], inverter.Writes);

        settings.SetDryRun(true, "test");
        settings.Command(true, "test");
        var on = await coordinator.ApplyAsync(Now.AddMinutes(5), default);
        settings.Release("test");
        var released = await coordinator.ApplyAsync(Now.AddMinutes(10), default);

        Assert.True(on.DryRun);
        Assert.True(on.ExportOn);
        Assert.Equal(GridExportReason.Released, released.Reason);
        Assert.Single(inverter.Writes);
        Assert.Equal(0, inverter.Limit);
        Assert.Equal("5000", new DriverStateFile(DriverStatePath, NullLogger<DriverStateFile>.Instance).Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task Disabled_after_a_simulated_hand_back_still_warns_about_the_real_switch_off()
    {
        // A live run switched export off; a dry-run hand-back only simulated giving it back, so the inverter
        // is still at 0 and the original is still stored: disabling must still warn.
        var inverter = new LiveInverter(limit: 5_000);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal(0, inverter.Limit);

        settings.SetDryRun(true, "test");
        settings.Release("test");
        var simulated = await coordinator.ApplyAsync(Now.AddMinutes(5), default);
        Assert.Equal(GridExportReason.Released, simulated.Reason);

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));
        var status = await coordinator.ApplyAsync(Now.AddMinutes(10), default);

        Assert.Equal(GridExportReason.MayStillBeOff, status.Reason);
        Assert.Single(inverter.Writes);
        Assert.Equal(0, inverter.Limit);
        Assert.Equal("5000", new DriverStateFile(DriverStatePath, NullLogger<DriverStateFile>.Instance).Get(SolaxExportControl.OriginalKey));
    }

    [Fact]
    public async Task Disabled_after_a_simulated_switch_off_does_not_warn()
    {
        // Only a dry run ever switched export off: the inverter was never written, so there is nothing to warn about.
        var inverter = new LiveInverter(limit: 5_000);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = true }));
        settings.SetMinimum(0.05m, "test");
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetPriceControl(true, "test"));
        _prices.Slots = [Slot(0.01m)];
        var simulated = await coordinator.ApplyAsync(Now, default);
        Assert.False(simulated.ExportOn);

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));
        var status = await coordinator.ApplyAsync(Now.AddMinutes(5), default);

        Assert.Equal(GridExportReason.Released, status.Reason);
        Assert.Empty(inverter.Writes);
        Assert.Equal(5_000, inverter.Limit);
    }

    [Fact]
    public async Task A_write_refused_at_the_moment_of_a_switch_leaves_no_false_warning()
    {
        // The poll decided to switch export off while it was live, and export control was disabled before its
        // write reached the gate: the gate refuses, so no original may be left behind to warn about.
        var inverter = new LiveInverter(limit: 5_000);
        var switchedAtThatMoment = true;
        var (coordinator, settings) = BuildLive(
            inverter,
            Options.Create(new GridExportOptions { Enabled = true, DryRun = false }),
            settings => new WriteGateModbusClient(
                inverter, () => !switchedAtThatMoment && settings.WritesLive, NullLogger<WriteGateModbusClient>.Instance));
        settings.Command(false, "test");

        var refused = await coordinator.ApplyAsync(Now, default);
        settings.SetEnabled(false, "test");
        switchedAtThatMoment = false;
        var after = await coordinator.ApplyAsync(Now.AddMinutes(5), default);

        Assert.NotNull(refused.LastWriteError);
        Assert.Empty(inverter.Writes);
        Assert.Null(new DriverStateFile(DriverStatePath, NullLogger<DriverStateFile>.Instance).Get(SolaxExportControl.OriginalKey));
        Assert.Equal(GridExportReason.Released, after.Reason);
    }

    [Fact]
    public async Task The_maximum_is_passed_only_when_export_is_on()
    {
        var (coordinator, settings) = Build();
        settings.SetMaximum(6_000, "test");

        settings.Command(true, "test");
        await coordinator.ApplyAsync(Now, default);
        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now.AddMinutes(1), default);
        settings.Release("test");
        await coordinator.ApplyAsync(Now.AddMinutes(2), default);

        Assert.Equal([ExportTarget.On, ExportTarget.Off, ExportTarget.Original], _control.Targets);
        Assert.Equal([6_000, null, null], _control.Maximums);
    }

    [Fact]
    public async Task Seeded_from_the_original_on_first_poll()
    {
        _control.OriginalWatts = 7_500;
        _control.LimitWatts = 0;
        var (coordinator, settings) = Build();
        settings.Command(false, "test");

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(7_500, settings.MaximumExportWatts);
        Assert.Equal(7_500, status.MaximumExportWatts);
    }

    [Fact]
    public async Task Seeded_from_the_reading_when_no_original_is_held()
    {
        _control.LimitWatts = 7_500;
        var (coordinator, settings) = Build();

        await coordinator.ApplyAsync(Now, default);

        Assert.Equal(7_500, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task A_zero_reading_seeds_nothing()
    {
        _control.LimitWatts = 0;
        var (coordinator, settings) = Build();

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Null(settings.MaximumExportWatts);
        Assert.Null(status.MaximumExportWatts);
    }

    [Fact]
    public async Task Nothing_is_seeded_while_disabled()
    {
        _control.LimitWatts = 7_500;
        var (coordinator, settings) = Build(enabled: false);

        await coordinator.ApplyAsync(Now, default);

        Assert.Null(settings.MaximumExportWatts);
    }

    [Fact]
    public async Task Seed_does_not_overwrite_the_owner_value()
    {
        _control.OriginalWatts = 7_500;
        _control.LimitWatts = 7_500;
        var (coordinator, settings) = Build();
        settings.SetMaximum(5_000, "test");

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(5_000, status.MaximumExportWatts);
        Assert.Equal(5_000, settings.MaximumExportWatts);

        // The restart: the owner's value is read back, and the poll after it still does not seed over it.
        var (restarted, after) = Build();
        await restarted.ApplyAsync(Now.AddMinutes(5), default);
        Assert.Equal(5_000, after.MaximumExportWatts);
    }

    [Fact]
    public async Task End_to_end_maximum_on_off_on_and_hand_back_to_the_original()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.SetMaximum(6_000, "test");

        settings.Command(true, "test");
        var on = await coordinator.ApplyAsync(Now, default);
        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now.AddMinutes(5), default);
        settings.Command(true, "test");
        await coordinator.ApplyAsync(Now.AddMinutes(10), default);
        settings.Release("test");
        var released = await coordinator.ApplyAsync(Now.AddMinutes(15), default);

        Assert.True(on.ExportOn);
        Assert.Equal(6_000, on.MaximumExportWatts);
        Assert.Equal(GridExportReason.Released, released.Reason);
        Assert.Equal(
            [
                (InverterRegisterMap.ExportLimitWrite, (ushort)600),
                (InverterRegisterMap.ExportLimitWrite, (ushort)0),
                (InverterRegisterMap.ExportLimitWrite, (ushort)600),
                (InverterRegisterMap.ExportLimitWrite, (ushort)750),
            ],
            inverter.Writes);
        Assert.Equal(750, inverter.Limit);
        Assert.Null(new DriverStateFile(DriverStatePath, NullLogger<DriverStateFile>.Instance).Get(SolaxExportControl.OriginalKey));
    }

    private string DriverStatePath => Path.Combine(_directory, "driver-state.json");

    private (GridExportCoordinator Coordinator, GridExportSettings Settings) BuildLive(
        LiveInverter inverter, IOptions<GridExportOptions> options, Func<GridExportSettings, IModbusClient>? client = null)
    {
        Directory.CreateDirectory(_directory);
        var providers = new Providers();
        var settings = new GridExportSettings(
            options, providers, NullLogger<GridExportSettings>.Instance,
            new ChargeSettingsFile(Path.Combine(_directory, "charge-settings.json"), NullLogger<ChargeSettingsFile>.Instance));
        var driver = new SolaxInverterDriver(client?.Invoke(settings) ?? inverter, options: new InverterDriverOptions
        {
            State = new DriverStateFile(DriverStatePath, NullLogger<DriverStateFile>.Instance),
        });
        var coordinator = new GridExportCoordinator(
            driver, settings, _prices, new Tariff(), providers, new GridExportStatusHolder(),
            NullLogger<GridExportCoordinator>.Instance);
        return (coordinator, settings);
    }

    private static ExportPrice Slot(decimal price) => new(Now.AddMinutes(-5), Now.AddMinutes(5), price, "EUR");

    private (GridExportCoordinator Coordinator, GridExportSettings Settings) Build(bool enabled = true, bool price = false, decimal minimum = 0m)
    {
        var options = Options.Create(new GridExportOptions { Enabled = enabled, DryRun = false });
        var providers = new Providers();
        var settings = new GridExportSettings(
            options, providers, NullLogger<GridExportSettings>.Instance,
            new ChargeSettingsFile(Path.Combine(_directory, "charge-settings.json"), NullLogger<ChargeSettingsFile>.Instance));
        settings.SetMinimum(minimum, "test");
        if (price)
        {
            settings.SetPriceControl(true, "test");
        }

        var coordinator = new GridExportCoordinator(
            new FakeDriver(_control), settings, _prices, new Tariff(), providers, _holder,
            NullLogger<GridExportCoordinator>.Instance);
        return (coordinator, settings);
    }

    // A SolaX inverter's export limit: 0x00B6 reads what was last written to 0x0042.
    private sealed class LiveInverter(ushort limit) : IModbusClient
    {
        public ushort Limit { get; private set; } = limit;

        public List<(ushort Address, ushort Value)> Writes { get; } = [];

        public bool IsConnected => true;

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<ushort[]> ReadHoldingRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            startAddress == InverterRegisterMap.ExportLimitRead && numberOfPoints == 1
                ? Task.FromResult(new[] { Limit })
                : throw new NotSupportedException($"read 0x{startAddress:X4}");

        public Task<ushort[]> ReadInputRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException($"read input 0x{startAddress:X4}");

        public Task WriteSingleRegisterAsync(ushort address, ushort value, CancellationToken cancellationToken = default)
        {
            Writes.Add((address, value));
            if (address == InverterRegisterMap.ExportLimitWrite)
            {
                Limit = value;
            }

            return Task.CompletedTask;
        }

        public Task WriteMultipleRegistersAsync(ushort startAddress, ushort[] values, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException($"write 0x{startAddress:X4}");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeControl : IExportControl
    {
        public List<ExportTarget> Targets { get; } = [];
        public List<bool> DryRuns { get; } = [];
        public bool HoldsOriginal { get; set; }
        public string? Error { get; set; }
        public bool AtZero { get; set; }

        public List<int?> Maximums { get; } = [];
        public int? LimitWatts { get; set; }
        public int? OriginalWatts { get; set; }

        public Task<ExportControlState> ApplyAsync(
            ExportTarget target, bool dryRun, int? maximumWatts, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            Targets.Add(target);
            DryRuns.Add(dryRun);
            Maximums.Add(maximumWatts);
            return Task.FromResult(new ExportControlState(
                Error is null ? target is ExportTarget.On or ExportTarget.Original : null, Error is null, AtZero, Error,
                LimitWatts, OriginalWatts));
        }
    }

    private sealed class FakeDriver(IExportControl control) : IInverterDriver
    {
        public InverterCapabilities Capabilities => new(false, false, HasExportControl: true);
        public IBatteryDischargeControl? BatteryHold => null;
        public IExportControl? ExportControl => control;

        public Task<InverterReading> ReadAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<InverterProbeResult> ProbeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakePrices : IExportPriceStore
    {
        public IReadOnlyList<ExportPrice> Slots { get; set; } = [];
        public bool Throw { get; set; }

        public Task<int> UpsertAsync(IReadOnlyList<ExportPrice> slots, ExportPriceOrigin origin, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ExportPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken) =>
            Throw ? throw new InvalidOperationException("db") : Task.FromResult(Slots);

        public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Tariff : ITariffEditor
    {
        public IReadOnlyList<ITariffProvider> Providers => [];
        public string Currency => "EUR";
        public event Action? Saved { add { } remove { } }
        public TariffSettings Read() => throw new NotSupportedException();
        public TariffSaveResult Save(TariffSettings settings) => throw new NotSupportedException();
        public IReadOnlyList<TariffProblem> Check(TariffSettings settings) => throw new NotSupportedException();
    }

    private sealed class Providers : IExternalProviders
    {
        public IReadOnlyList<ExternalProviderStatus> All =>
        [
            new ExternalProviderStatus(ExportPriceContract.Kind, "Export price", "/providers/export-price", true, ExternalProviderState.Waiting, RememberedProviderId: "feed"),
        ];

        public IReadOnlyList<PairingRequestView> Pairing => [];
        public event Action? Changed { add { } remove { } }
        public Task<string> CreateTokenAsync() => throw new NotSupportedException();
        public string? ReadToken() => null;
        public Task<bool> AcceptPairingAsync(string id) => throw new NotSupportedException();
        public void RejectPairing(string id) => throw new NotSupportedException();
    }
}
