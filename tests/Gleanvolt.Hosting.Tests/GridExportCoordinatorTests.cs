using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;
using Gleanvolt.Devices.Solax;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.GridExport;
using Gleanvolt.Hosting.Resume;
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
        var (coordinator, _) = Build();
        Assert.Contains("live — writing", coordinator.StartupSummary());
        Assert.Contains("supports", coordinator.StartupSummary());
        var (off, _) = Build(enabled: false);
        Assert.StartsWith("disabled", off.StartupSummary());
    }

    [Fact]
    public async Task End_to_end_price_control_switches_off_and_writes_the_original_back_after_a_restart()
    {
        // The real driver, state file, settings file, settings and coordinator; only the inverter is faked,
        // and its 0x00B6 follows writes to 0x0042 as the real one does.
        var inverter = new LiveInverter(limit: 5_000);
        var options = Options.Create(new GridExportOptions { Enabled = true, DryRun = false });

        var (first, firstSettings) = BuildLive(inverter, options);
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

    private string DriverStatePath => Path.Combine(_directory, "driver-state.json");

    private (GridExportCoordinator Coordinator, GridExportSettings Settings) BuildLive(
        LiveInverter inverter, IOptions<GridExportOptions> options)
    {
        Directory.CreateDirectory(_directory);
        var providers = new Providers();
        var settings = new GridExportSettings(
            options, providers, NullLogger<GridExportSettings>.Instance,
            new ChargeSettingsFile(Path.Combine(_directory, "charge-settings.json"), NullLogger<ChargeSettingsFile>.Instance));
        var driver = new SolaxInverterDriver(inverter, options: new InverterDriverOptions
        {
            State = new DriverStateFile(DriverStatePath, NullLogger<DriverStateFile>.Instance),
            ExportDryRun = false,
        });
        var coordinator = new GridExportCoordinator(
            driver, settings, _prices, new Tariff(), providers, new GridExportStatusHolder(), options,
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
            new FakeDriver(_control), settings, _prices, new Tariff(), providers, _holder, options,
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
        public bool HoldsOriginal { get; set; }
        public string? Error { get; set; }
        public bool AtZero { get; set; }

        public Task<ExportControlState> ApplyAsync(ExportTarget target, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            Targets.Add(target);
            return Task.FromResult(new ExportControlState(
                Error is null ? target is ExportTarget.On or ExportTarget.Original : null, Error is null, AtZero, Error));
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
