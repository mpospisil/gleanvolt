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
    public async Task Inverter_controller_releases()
    {
        var (coordinator, _) = Build();

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Release], _control.Targets);
        Assert.Equal(GridExportReason.Released, status.Reason);
    }

    [Fact]
    public async Task Disabled_still_reads_through_the_driver()
    {
        var (coordinator, _) = Build(enabled: false, price: true);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Release], _control.Targets);
        Assert.Equal(GridExportReason.Released, status.Reason);
        Assert.False(status.Enabled);
    }

    [Fact]
    public async Task Disabled_while_the_driver_holds_export_off_warns_export_may_be_off()
    {
        _control.HoldsExportOff = true;
        var (coordinator, _) = Build(enabled: false);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(GridExportReason.MayStillBeOff, status.Reason);
        Assert.False(status.Enabled);
    }

    [Fact]
    public async Task Status_reports_the_inverter_limit_while_disabled()
    {
        _control.LimitWatts = 7_500;
        var (coordinator, settings) = Build(enabled: false);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(7_500, status.InverterLimitWatts);
        Assert.Equal(7_500, status.MaximumExportWatts);
        Assert.Equal(7_500, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task Dry_run_reports_the_real_register_and_the_simulated_limit_apart()
    {
        // Price below the minimum: dry run "switches off" (simulated 0) while the register still holds 7.5 kW.
        var (coordinator, settings) = AdoptedInDryRun(7_500);
        _prices.Slots = [Slot(0.1m)];
        _control.LimitWatts = 0;
        _control.RegisterWatts = 7_500;

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(7_500, status.InverterLimitWatts);
        Assert.Equal(0, status.DryRunLimitWatts);
        Assert.Equal(7_500, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task A_register_reading_beside_a_simulated_limit_is_not_adopted()
    {
        // In dry run the simulated limit is the maximum; the real register differs. Neither becomes a new maximum:
        // the simulation is Gleanvolt's own value, and the register is not what the decisions run on.
        var (coordinator, settings) = AdoptedInDryRun(7_500);
        _prices.Slots = [Slot(1m)];
        _control.LimitWatts = 7_500;
        _control.RegisterWatts = 9_000;

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(7_500, settings.MaximumExportWatts);
        Assert.Equal(9_000, status.InverterLimitWatts);
    }

    [Fact]
    public async Task Out_of_dry_run_there_is_no_simulated_limit()
    {
        _control.LimitWatts = 7_500;
        var (coordinator, _) = Build(enabled: false);

        Assert.Null((await coordinator.ApplyAsync(Now, default)).DryRunLimitWatts);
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
    public async Task The_maximum_is_always_passed_and_a_save_is_written_as_the_maximum()
    {
        var (coordinator, settings) = Build();
        settings.SetMaximum(6_000, "test");

        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now, default);
        settings.Command(true, "test");
        await coordinator.ApplyAsync(Now.AddMinutes(1), default);
        await coordinator.ApplyAsync(Now.AddMinutes(2), default);
        settings.Release("test");
        await coordinator.ApplyAsync(Now.AddMinutes(3), default);

        // Off keeps the Save pending; the first On writes it; after that On is plain on.
        Assert.Equal([ExportTarget.Off, ExportTarget.Maximum, ExportTarget.On, ExportTarget.Release], _control.Targets);
        Assert.Equal([6_000, 6_000, 6_000, 6_000], _control.Maximums);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public async Task End_to_end_price_control_switches_off_and_on_at_the_maximum_after_a_restart()
    {
        // The real driver, state file, settings file, settings and coordinator; only the inverter is faked,
        // and its 0x00B6 follows writes to 0x0042 as the real one does.
        var inverter = new LiveInverter(limit: 750);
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
        Assert.Equal(7_500, off.MaximumExportWatts);
        Assert.Equal([(InverterRegisterMap.ExportLimitWrite, (ushort)0)], inverter.Writes);
        Assert.NotNull(StoredMarker());

        // The restart: new instances over the same files and the same inverter.
        var (second, secondSettings) = BuildLive(inverter, options);
        Assert.Equal(GridExportController.Price, secondSettings.Controller);
        Assert.Equal(7_500, secondSettings.MaximumExportWatts);

        var later = Now.AddMinutes(30);
        _prices.Slots = [new ExportPrice(later.AddMinutes(-5), later.AddMinutes(5), 0.10m, "EUR")];
        var on = await second.ApplyAsync(later, default);

        Assert.Equal(GridExportReason.PriceAtOrAboveMinimum, on.Reason);
        Assert.True(on.ExportOn);
        Assert.Null(on.LastWriteError);
        Assert.Equal(7_500, on.InverterLimitWatts);
        Assert.Equal(
            [(InverterRegisterMap.ExportLimitWrite, (ushort)0), (InverterRegisterMap.ExportLimitWrite, (ushort)750)],
            inverter.Writes);
        Assert.Null(StoredMarker());
    }

    [Fact]
    public async Task Save_writes_while_disabled()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = false, DryRun = false }));

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetMaximum(6_000, "test"));
        var status = await coordinator.ApplyAsync(Now, default);
        await coordinator.ApplyAsync(Now.AddMinutes(1), default);

        Assert.Equal([(InverterRegisterMap.ExportLimitWrite, (ushort)600)], inverter.Writes);
        Assert.Equal(6_000, status.InverterLimitWatts);
        Assert.Equal(6_000, settings.MaximumExportWatts);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public async Task Save_in_dry_run_writes_nothing()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(
            inverter,
            Options.Create(new GridExportOptions { Enabled = false, DryRun = true }),
            settings => new WriteGateModbusClient(inverter, () => !settings.DryRun, NullLogger<WriteGateModbusClient>.Instance));

        settings.SetMaximum(6_000, "test");
        var status = await coordinator.ApplyAsync(Now, default);
        await coordinator.ApplyAsync(Now.AddMinutes(1), default);

        Assert.Empty(inverter.Writes);
        Assert.Null(status.LastWriteError);
        Assert.Equal(750, inverter.Limit);

        // Only simulated: the Save is still pending, and the inverter's 750 is not adopted over it.
        Assert.True(settings.MaximumPending);
        Assert.Equal(6_000, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task Save_in_dry_run_is_written_once_dry_run_is_off()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(
            inverter,
            Options.Create(new GridExportOptions { Enabled = false, DryRun = true }),
            settings => new WriteGateModbusClient(inverter, () => !settings.DryRun, NullLogger<WriteGateModbusClient>.Instance));
        settings.SetMaximum(6_000, "test");
        await coordinator.ApplyAsync(Now, default);
        Assert.Empty(inverter.Writes);

        settings.SetDryRun(false, "test");
        await coordinator.ApplyAsync(Now.AddMinutes(1), default);
        await coordinator.ApplyAsync(Now.AddMinutes(2), default);

        Assert.Equal([(InverterRegisterMap.ExportLimitWrite, (ushort)600)], inverter.Writes);
        Assert.False(settings.MaximumPending);
        Assert.Equal(6_000, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task A_save_made_during_the_write_of_another_is_written_next_poll()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = false, DryRun = false }));
        settings.SetMaximum(6_000, "test");

        // The owner saves 5 kW while the poll is writing 6 kW.
        inverter.BeforeWrite = () =>
        {
            inverter.BeforeWrite = null;
            settings.SetMaximum(5_000, "test");
        };
        await coordinator.ApplyAsync(Now, default);

        Assert.True(settings.MaximumPending);
        Assert.Equal(5_000, settings.MaximumExportWatts);

        await coordinator.ApplyAsync(Now.AddMinutes(1), default);

        Assert.Equal(
            [(InverterRegisterMap.ExportLimitWrite, (ushort)600), (InverterRegisterMap.ExportLimitWrite, (ushort)500)],
            inverter.Writes);
        Assert.False(settings.MaximumPending);
        Assert.Equal(5_000, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task Save_while_off_waits_for_on()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.SetMinimum(0.05m, "test");
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetPriceControl(true, "test"));
        _prices.Slots = [Slot(0.01m)];
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal(0, inverter.Limit);

        settings.SetMaximum(6_000, "test");
        var stillOff = await coordinator.ApplyAsync(Now.AddMinutes(5), default);

        Assert.False(stillOff.ExportOn);
        Assert.Equal([(InverterRegisterMap.ExportLimitWrite, (ushort)0)], inverter.Writes);
        Assert.True(settings.MaximumPending);

        var later = Now.AddMinutes(10);
        _prices.Slots = [new ExportPrice(later.AddMinutes(-5), later.AddMinutes(5), 0.10m, "EUR")];
        var on = await coordinator.ApplyAsync(later, default);

        Assert.True(on.ExportOn);
        Assert.Equal(
            [(InverterRegisterMap.ExportLimitWrite, (ushort)0), (InverterRegisterMap.ExportLimitWrite, (ushort)600)],
            inverter.Writes);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public async Task Disable_while_off_writes_the_maximum_once()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal(0, inverter.Limit);
        Assert.NotNull(StoredMarker());

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));
        var status = await coordinator.ApplyAsync(Now.AddMinutes(5), default);
        await coordinator.ApplyAsync(Now.AddMinutes(10), default);

        Assert.Equal(GridExportReason.Released, status.Reason);
        Assert.False(status.Enabled);
        Assert.Equal(
            [(InverterRegisterMap.ExportLimitWrite, (ushort)0), (InverterRegisterMap.ExportLimitWrite, (ushort)750)],
            inverter.Writes);
        Assert.Null(StoredMarker());
    }

    [Fact]
    public async Task Hand_back_writes_the_maximum()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now, default);

        Assert.Equal(GridExportCommandResult.Accepted, settings.Release("test"));
        var released = await coordinator.ApplyAsync(Now.AddMinutes(5), default);
        await coordinator.ApplyAsync(Now.AddMinutes(10), default);

        Assert.Equal(GridExportReason.Released, released.Reason);
        Assert.Equal(
            [(InverterRegisterMap.ExportLimitWrite, (ushort)0), (InverterRegisterMap.ExportLimitWrite, (ushort)750)],
            inverter.Writes);
        Assert.Null(StoredMarker());
    }

    [Fact]
    public async Task App_change_is_adopted()
    {
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = false, DryRun = false }));
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal(7_500, settings.MaximumExportWatts);

        // Not controlling: somebody sets 6.5 kW in the SolaX app.
        inverter.Limit = 650;
        var adopted = await coordinator.ApplyAsync(Now.AddMinutes(1), default);

        Assert.Equal(6_500, settings.MaximumExportWatts);
        Assert.Equal(6_500, adopted.MaximumExportWatts);
        Assert.Equal(6_500, adopted.InverterLimitWatts);

        // Controlling with export on: the app's 5 kW is adopted too, not fought.
        settings.SetEnabled(true, "test");
        settings.Command(true, "test");
        inverter.Limit = 500;
        await coordinator.ApplyAsync(Now.AddMinutes(2), default);

        Assert.Equal(5_000, settings.MaximumExportWatts);
        Assert.Empty(inverter.Writes);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public async Task Pending_save_survives_restart_and_wins()
    {
        var inverter = new LiveInverter(limit: 650);
        var options = Options.Create(new GridExportOptions { Enabled = false, DryRun = false });
        var (_, before) = BuildLive(inverter, options);
        Assert.Equal(GridExportCommandResult.Accepted, before.SetMaximum(7_500, "test"));

        // Restarted before the next poll: the Save is still pending and is written, not replaced by the 650.
        var (coordinator, after) = BuildLive(inverter, options);
        Assert.True(after.MaximumPending);
        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([(InverterRegisterMap.ExportLimitWrite, (ushort)750)], inverter.Writes);
        Assert.Equal(7_500, after.MaximumExportWatts);
        Assert.Equal(7_500, status.InverterLimitWatts);
        Assert.False(after.MaximumPending);
    }

    [Fact]
    public async Task Dry_run_switched_on_at_runtime_stops_writes()
    {
        var inverter = new LiveInverter(limit: 750);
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
        Assert.Equal(GridExportReason.MayStillBeOff, released.Reason);
        Assert.Single(inverter.Writes);
        Assert.Equal(0, inverter.Limit);
        Assert.NotNull(StoredMarker());
    }

    [Fact]
    public async Task Disabled_in_dry_run_after_a_real_switch_off_warns()
    {
        // A live run switched export off; with dry run on, disabling only simulates writing the maximum back,
        // so the inverter is still at 0 and the marker is still stored: it must warn.
        var inverter = new LiveInverter(limit: 750);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.Command(false, "test");
        await coordinator.ApplyAsync(Now, default);

        settings.SetDryRun(true, "test");
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));
        var status = await coordinator.ApplyAsync(Now.AddMinutes(5), default);
        var again = await coordinator.ApplyAsync(Now.AddMinutes(10), default);

        Assert.Equal(GridExportReason.MayStillBeOff, status.Reason);
        Assert.Equal(GridExportReason.MayStillBeOff, again.Reason);
        Assert.Single(inverter.Writes);
        Assert.Equal(0, inverter.Limit);
    }

    [Fact]
    public async Task Disabled_after_a_simulated_switch_off_does_not_warn()
    {
        // Only a dry run ever switched export off: the inverter was never written, so there is nothing to warn about.
        var inverter = new LiveInverter(limit: 750);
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
        Assert.Equal(750, inverter.Limit);
    }

    [Fact]
    public async Task A_write_refused_at_the_moment_of_a_switch_leaves_no_false_warning()
    {
        // The poll decided to switch export off while it was live, and dry run was switched on before its
        // write reached the gate: the gate refuses, so no marker may be left behind to warn about.
        var inverter = new LiveInverter(limit: 750);
        var switchedAtThatMoment = true;
        var (coordinator, settings) = BuildLive(
            inverter,
            Options.Create(new GridExportOptions { Enabled = true, DryRun = false }),
            settings => new WriteGateModbusClient(
                inverter, () => !switchedAtThatMoment && !settings.DryRun, NullLogger<WriteGateModbusClient>.Instance));
        settings.Command(false, "test");

        var refused = await coordinator.ApplyAsync(Now, default);
        settings.SetEnabled(false, "test");
        switchedAtThatMoment = false;
        var after = await coordinator.ApplyAsync(Now.AddMinutes(5), default);

        Assert.NotNull(refused.LastWriteError);
        Assert.Empty(inverter.Writes);
        Assert.Null(StoredMarker());
        Assert.Equal(GridExportReason.Released, after.Reason);
    }

    private string? StoredMarker() =>
        new DriverStateFile(DriverStatePath, NullLogger<DriverStateFile>.Instance).Get(SolaxExportControl.MarkerKey);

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

    // Price control at a minimum of 0.5, the maximum taken from a first reading, then dry run on.
    private (GridExportCoordinator Coordinator, GridExportSettings Settings) AdoptedInDryRun(int maximum)
    {
        var (coordinator, settings) = Build(price: true, minimum: 0.5m);
        _prices.Slots = [Slot(1m)];
        _control.LimitWatts = maximum;
        coordinator.ApplyAsync(Now, default).GetAwaiter().GetResult();
        Assert.Equal(maximum, settings.MaximumExportWatts);
        settings.SetDryRun(true, "test");
        return (coordinator, settings);
    }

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
        public ushort Limit { get; set; } = limit;

        public List<(ushort Address, ushort Value)> Writes { get; } = [];

        public bool IsConnected => true;

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<ushort[]> ReadHoldingRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            startAddress == InverterRegisterMap.ExportLimitRead && numberOfPoints == 1
                ? Task.FromResult(new[] { Limit })
                : throw new NotSupportedException($"read 0x{startAddress:X4}");

        public Task<ushort[]> ReadInputRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException($"read input 0x{startAddress:X4}");

        public Action? BeforeWrite { get; set; }

        public Task WriteSingleRegisterAsync(ushort address, ushort value, CancellationToken cancellationToken = default)
        {
            BeforeWrite?.Invoke();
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
        public bool HoldsExportOff { get; set; }
        public string? Error { get; set; }
        public bool AtZero { get; set; }

        public List<int?> Maximums { get; } = [];
        public int? LimitWatts { get; set; }

        // The real register; unset, it is the limit after the call (live) or LimitWatts (dry run, nothing written).
        public int? RegisterWatts { get; set; }

        public Task<ExportControlState> ApplyAsync(
            ExportTarget target, bool dryRun, int? maximumWatts, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            Targets.Add(target);
            DryRuns.Add(dryRun);
            Maximums.Add(maximumWatts);
            var limit = Error is null && target == ExportTarget.Maximum ? maximumWatts : LimitWatts;
            return Task.FromResult(new ExportControlState(
                Error is null ? target is ExportTarget.On or ExportTarget.Maximum or ExportTarget.Release : null,
                Error is null, AtZero, Error, limit, LimitWatts, RegisterWatts ?? (dryRun ? LimitWatts : limit)));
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
