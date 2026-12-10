using Gleanvolt.Hosting.GridPrices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.GridExport;
using Gleanvolt.Hosting.Resume;
using Gleanvolt.Providers.Contracts.GridPrice;

using GridSlotPrice = Gleanvolt.Core.Models.GridSlotPrice;

namespace Gleanvolt.Hosting.Tests;

using ExportPrice = Gleanvolt.Core.Models.ExportPrice;

/// <summary>What the coordinator asks of the driver each poll, and what it reports.</summary>
public sealed class GridExportCoordinatorTests : IDisposable
{    [Fact]
    public void The_feed_check_names_the_contracts_kind()
    {
        Assert.Equal(GridPriceContract.Kind, GridPriceFeed.Kind);
    }


    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"grid-export-coord-{Guid.NewGuid():N}");
    private readonly FakeControl _control = new();
    private readonly FakePrices _prices = new();
    private readonly GridExportStatusHolder _holder = new();
    private readonly Providers _providers = new();
    private readonly Tariff _tariff = new();
    private readonly GridPriceTimelineSourceTests.Schedule _schedule = new();

    private GridPriceTimelineSource Source() =>
        new(_prices, _schedule, _tariff, TimeProvider.System, NullLogger<GridPriceTimelineSource>.Instance);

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
        var (coordinator, _) = Build(minimum: 0.05m);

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
        var (coordinator, _) = Build(minimum: 0.05m);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.On], _control.Targets);
        Assert.Equal(GridExportReason.PriceAtOrAboveMinimum, status.Reason);
        Assert.True(status.ExportOn);
        Assert.Equal(Now, status.Since);
    }

    [Fact]
    public async Task No_price_turns_export_off_and_says_why()
    {
        var (coordinator, _) = Build();

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.NoPrice, status.Reason);
    }

    [Fact]
    public async Task Import_only_slot_counts_as_no_price()
    {
        _prices.GridSlots = [new GridPrice(Now.AddMinutes(-5), Now.AddMinutes(5), "EUR", new GridSlotPrice(0.30m, 0.35m), null)];
        var (coordinator, _) = Build();

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.NoPrice, status.Reason);
    }

    [Fact]
    public async Task Fixed_export_price_turns_export_on_without_a_plugin()
    {
        _providers.Configured = false;
        _tariff.Settings = TariffSettings.None with
        {
            Provider = TariffProviderIds.Table,
            ExportPricing = GridPricing.Fixed,
            ExportHighPricePerKwh = 0.08m,
        };
        _schedule.Timeline = new TariffTimeline(
            [new TariffWindow(new TimeWindow(Now.AddHours(-12), Now.AddHours(12)), TariffRate.High)], null);
        var (coordinator, _) = Build(minimum: 0.05m);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.On], _control.Targets);
        Assert.Equal(GridExportReason.PriceAtOrAboveMinimum, status.Reason);
        Assert.Equal(0.08m, status.PricePerKwh);
        Assert.True(status.PriceFeedConfigured);
    }

    [Theory]
    [InlineData(PriceBasis.Final, false, 0.80)]
    [InlineData(PriceBasis.Spot, true, 1.20)]
    public async Task SpotBasisDecidesFromTheSpotPrice(PriceBasis basis, bool exportOn, double price)
    {
        // Final 0.80 is under the 1.00 minimum; spot 1.20 is over it.
        _prices.GridSlots = [new GridPrice(Now.AddMinutes(-5), Now.AddMinutes(5), "EUR", null, new GridSlotPrice(1.20m, 0.80m))];
        var (coordinator, settings) = Build(minimum: 1.00m);
        settings.SetPriceBasis(basis, "test");

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(exportOn, status.ExportOn);
        Assert.Equal((decimal)price, status.PricePerKwh);
        Assert.Equal(basis, status.PriceBasis);
    }

    [Fact]
    public async Task SpotBasisOnMigratedHistoryIsUnknown()
    {
        // Prices stored before spot was kept carry a final price only: on the spot basis that is no price.
        _prices.GridSlots = [new GridPrice(Now.AddMinutes(-5), Now.AddMinutes(5), "EUR", null, new GridSlotPrice(null, 1.50m))];
        var (coordinator, settings) = Build(minimum: 1.00m);
        settings.SetPriceBasis(PriceBasis.Spot, "test");

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.NoPrice, status.Reason);
    }

    [Fact]
    public async Task A_failing_price_store_is_no_price()
    {
        _prices.Throw = true;
        var (coordinator, _) = Build();

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.NoPrice, status.Reason);
    }

    [Fact]
    public async Task A_failed_write_is_reported_and_retried_next_poll()
    {
        _control.Error = "timeout";
        var (coordinator, _) = Build();

        var first = await coordinator.ApplyAsync(Now, default);
        await coordinator.ApplyAsync(Now.AddSeconds(30), default);

        Assert.Equal("timeout", first.LastWriteError);
        Assert.Equal([ExportTarget.Off, ExportTarget.Off], _control.Targets);
    }

    [Fact]
    public async Task A_feed_that_goes_away_while_enabled_turns_export_off()
    {
        // Prices stored from before still cover now, but with no feed set up any more there is no price to go by.
        _prices.Slots = [Slot(1m)];
        var (coordinator, _) = Build();
        _providers.Configured = false;

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Off], _control.Targets);
        Assert.Equal(GridExportReason.NoPrice, status.Reason);
        Assert.False(status.ExportOn);
        Assert.False(status.PriceFeedConfigured);
    }

    [Fact]
    public async Task Disabled_still_reads_through_the_driver()
    {
        var (coordinator, _) = Build(enabled: false);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([ExportTarget.Release], _control.Targets);
        Assert.Equal(GridExportReason.Disabled, status.Reason);
        Assert.False(status.Enabled);
        Assert.Null(status.ExportOn);
    }

    [Fact]
    public async Task Disabled_while_the_driver_holds_export_off_warns_export_may_be_off()
    {
        _control.HoldsExportOff = true;
        var (coordinator, _) = Build(enabled: false);

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(GridExportReason.MayStillBeOff, status.Reason);
        Assert.False(status.Enabled);
        Assert.True(status.HoldsExportOff);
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
        var (coordinator, _) = Build();

        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal(GridExportReason.InverterAtZero, status.Reason);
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
        var (coordinator, settings) = Build(enabled: false);
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetMaximum(6_000, "test"));

        await coordinator.ApplyAsync(Now, default);
        settings.SetEnabled(true, "test");
        _prices.Slots = [Slot(1m)];
        await coordinator.ApplyAsync(Now, default);
        settings.SetEnabled(false, "test");
        await coordinator.ApplyAsync(Now, default);

        // Disabled, the Save is written at the next poll; enabled, the price switches it on; disabled again, Release.
        Assert.Equal([ExportTarget.Maximum, ExportTarget.On, ExportTarget.Release], _control.Targets);
        Assert.Equal([6_000, 6_000, 6_000], _control.Maximums);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public async Task Status_says_when_the_driver_holds_export_off()
    {
        var (coordinator, _) = Build();

        Assert.False((await coordinator.ApplyAsync(Now, default)).HoldsExportOff);

        _control.HoldsExportOff = true;
        Assert.True((await coordinator.ApplyAsync(Now.AddMinutes(1), default)).HoldsExportOff);
    }

    [Fact]
    public async Task End_to_end_price_control_switches_off_and_on_at_the_maximum_after_a_restart()
    {
        // The real settings file, settings and coordinator, over an export control that behaves as the inverter
        // plugins' do (LiveInverter).
        var inverter = new LiveInverter(limitWatts: 7_500);
        var options = Options.Create(new GridExportOptions { Enabled = false, DryRun = true });

        var (first, firstSettings) = BuildLive(inverter, options);
        Assert.Equal(GridExportCommandResult.Accepted, firstSettings.SetEnabled(true, "test"));
        firstSettings.SetDryRun(false, "test");
        firstSettings.SetMinimum(0.05m, "test");

        _prices.Slots = [Slot(0.01m)];
        var off = await first.ApplyAsync(Now, default);

        Assert.Equal(GridExportReason.PriceBelowMinimum, off.Reason);
        Assert.False(off.ExportOn);
        Assert.Equal(7_500, off.MaximumExportWatts);
        Assert.Equal([0], inverter.Writes);
        Assert.NotNull(StoredMarker());

        // The restart: new instances over the same files and the same inverter.
        var (second, secondSettings) = BuildLive(inverter, options);
        Assert.True(secondSettings.Enabled);
        Assert.Equal(7_500, secondSettings.MaximumExportWatts);

        var later = Now.AddMinutes(30);
        _prices.Slots = [new ExportPrice(later.AddMinutes(-5), later.AddMinutes(5), 0.10m, "EUR")];
        var on = await second.ApplyAsync(later, default);

        Assert.Equal(GridExportReason.PriceAtOrAboveMinimum, on.Reason);
        Assert.True(on.ExportOn);
        Assert.Null(on.LastWriteError);
        Assert.Equal(7_500, on.InverterLimitWatts);
        Assert.Equal(
            [0, 7_500],
            inverter.Writes);
        Assert.Null(StoredMarker());
    }

    [Fact]
    public async Task Save_writes_while_disabled()
    {
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = false, DryRun = false }));

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetMaximum(6_000, "test"));
        var status = await coordinator.ApplyAsync(Now, default);
        await coordinator.ApplyAsync(Now.AddMinutes(1), default);

        Assert.Equal([6_000], inverter.Writes);
        Assert.Equal(6_000, status.InverterLimitWatts);
        Assert.Equal(6_000, settings.MaximumExportWatts);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public async Task Save_in_dry_run_writes_nothing()
    {
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(
            inverter,
            Options.Create(new GridExportOptions { Enabled = false, DryRun = true }),
            settings => () => !settings.DryRun);

        settings.SetMaximum(6_000, "test");
        var status = await coordinator.ApplyAsync(Now, default);
        await coordinator.ApplyAsync(Now.AddMinutes(1), default);

        Assert.Empty(inverter.Writes);
        Assert.Null(status.LastWriteError);
        Assert.Equal(7_500, inverter.Limit);

        // Only simulated: the Save is still pending, and the inverter's 750 is not adopted over it.
        Assert.True(settings.MaximumPending);
        Assert.Equal(6_000, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task Save_in_dry_run_is_written_once_dry_run_is_off()
    {
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(
            inverter,
            Options.Create(new GridExportOptions { Enabled = false, DryRun = true }),
            settings => () => !settings.DryRun);
        settings.SetMaximum(6_000, "test");
        await coordinator.ApplyAsync(Now, default);
        Assert.Empty(inverter.Writes);

        settings.SetDryRun(false, "test");
        await coordinator.ApplyAsync(Now.AddMinutes(1), default);
        await coordinator.ApplyAsync(Now.AddMinutes(2), default);

        Assert.Equal([6_000], inverter.Writes);
        Assert.False(settings.MaximumPending);
        Assert.Equal(6_000, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task A_save_made_during_the_write_of_another_is_written_next_poll()
    {
        var inverter = new LiveInverter(limitWatts: 7_500);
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
            [6_000, 5_000],
            inverter.Writes);
        Assert.False(settings.MaximumPending);
        Assert.Equal(5_000, settings.MaximumExportWatts);
    }

    [Fact]
    public async Task A_save_pending_from_before_enable_is_written_at_the_next_on()
    {
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = false, DryRun = false }));
        settings.SetMinimum(0.05m, "test");
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetMaximum(6_000, "test"));

        // Enabled before the poll wrote the Save, with the price below the minimum: export goes off, the Save waits.
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(true, "test"));
        _prices.Slots = [Slot(0.01m)];
        var off = await coordinator.ApplyAsync(Now, default);

        Assert.False(off.ExportOn);
        Assert.Equal([0], inverter.Writes);
        Assert.True(settings.MaximumPending);

        var later = Now.AddMinutes(10);
        _prices.Slots = [new ExportPrice(later.AddMinutes(-5), later.AddMinutes(5), 0.10m, "EUR")];
        var on = await coordinator.ApplyAsync(later, default);

        Assert.True(on.ExportOn);
        Assert.Equal(
            [0, 6_000],
            inverter.Writes);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public async Task Disable_while_off_writes_the_maximum_once()
    {
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.SetMinimum(0.05m, "test");
        _prices.Slots = [Slot(0.01m)];
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal(0, inverter.Limit);
        Assert.NotNull(StoredMarker());

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));
        var status = await coordinator.ApplyAsync(Now.AddMinutes(1), default);
        await coordinator.ApplyAsync(Now.AddMinutes(2), default);
        await coordinator.ApplyAsync(Now.AddMinutes(3), default);

        Assert.Equal(GridExportReason.Disabled, status.Reason);
        Assert.False(status.Enabled);
        Assert.Equal(
            [0, 7_500],
            inverter.Writes);
        Assert.Null(StoredMarker());
    }

    [Fact]
    public async Task App_change_is_adopted()
    {
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = false, DryRun = false }));
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal(7_500, settings.MaximumExportWatts);

        // Not controlling: somebody sets 6.5 kW in the SolaX app.
        inverter.Limit = 6_500;
        var adopted = await coordinator.ApplyAsync(Now.AddMinutes(1), default);

        Assert.Equal(6_500, settings.MaximumExportWatts);
        Assert.Equal(6_500, adopted.MaximumExportWatts);
        Assert.Equal(6_500, adopted.InverterLimitWatts);

        // Controlling with export on: the app's 5 kW is adopted too, not fought.
        settings.SetEnabled(true, "test");
        _prices.Slots = [Slot(1m)];
        inverter.Limit = 5_000;
        await coordinator.ApplyAsync(Now.AddMinutes(2), default);

        Assert.Equal(5_000, settings.MaximumExportWatts);
        Assert.Empty(inverter.Writes);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public async Task Pending_save_survives_restart_and_wins()
    {
        var inverter = new LiveInverter(limitWatts: 6_500);
        var options = Options.Create(new GridExportOptions { Enabled = false, DryRun = false });
        var (_, before) = BuildLive(inverter, options);
        Assert.Equal(GridExportCommandResult.Accepted, before.SetMaximum(7_500, "test"));

        // Restarted before the next poll: the Save is still pending and is written, not replaced by the 650.
        var (coordinator, after) = BuildLive(inverter, options);
        Assert.True(after.MaximumPending);
        var status = await coordinator.ApplyAsync(Now, default);

        Assert.Equal([7_500], inverter.Writes);
        Assert.Equal(7_500, after.MaximumExportWatts);
        Assert.Equal(7_500, status.InverterLimitWatts);
        Assert.False(after.MaximumPending);
    }

    [Fact]
    public async Task Dry_run_switched_on_at_runtime_stops_writes()
    {
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.SetMinimum(0.05m, "test");
        _prices.Slots = [Slot(0.01m)];
        await coordinator.ApplyAsync(Now, default);
        Assert.Equal([0], inverter.Writes);

        settings.SetDryRun(true, "test");
        var later = Now.AddMinutes(5);
        _prices.Slots = [new ExportPrice(later.AddMinutes(-5), later.AddMinutes(5), 0.10m, "EUR")];
        var on = await coordinator.ApplyAsync(later, default);
        settings.SetEnabled(false, "test");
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
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = false }));
        settings.SetMinimum(0.05m, "test");
        _prices.Slots = [Slot(0.01m)];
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
        var inverter = new LiveInverter(limitWatts: 7_500);
        var (coordinator, settings) = BuildLive(inverter, Options.Create(new GridExportOptions { Enabled = true, DryRun = true }));
        settings.SetMinimum(0.05m, "test");
        _prices.Slots = [Slot(0.01m)];
        var simulated = await coordinator.ApplyAsync(Now, default);
        Assert.False(simulated.ExportOn);

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));
        var status = await coordinator.ApplyAsync(Now.AddMinutes(5), default);

        Assert.Equal(GridExportReason.Disabled, status.Reason);
        Assert.Empty(inverter.Writes);
        Assert.Equal(7_500, inverter.Limit);
    }

    [Fact]
    public async Task A_write_refused_at_the_moment_of_a_switch_leaves_no_false_warning()
    {
        // The poll decided to switch export off while it was live, and dry run was switched on before its
        // write reached the gate: the gate refuses, so no marker may be left behind to warn about.
        var inverter = new LiveInverter(limitWatts: 7_500);
        var switchedAtThatMoment = true;
        var (coordinator, settings) = BuildLive(
            inverter,
            Options.Create(new GridExportOptions { Enabled = true, DryRun = false }),
            settings => () => !switchedAtThatMoment && !settings.DryRun);
        settings.SetMinimum(0.05m, "test");
        _prices.Slots = [Slot(0.01m)];

        var refused = await coordinator.ApplyAsync(Now, default);
        settings.SetEnabled(false, "test");
        switchedAtThatMoment = false;
        var after = await coordinator.ApplyAsync(Now.AddMinutes(5), default);

        Assert.NotNull(refused.LastWriteError);
        Assert.Empty(inverter.Writes);
        Assert.Null(StoredMarker());
        Assert.Equal(GridExportReason.Disabled, after.Reason);
    }

    private bool? _marker;

    // The plugin's record that it set the limit to 0: what LiveInverter keeps across a restart.
    private string? StoredMarker() => _marker == true ? "1" : null;

    private (GridExportCoordinator Coordinator, GridExportSettings Settings) BuildLive(
        LiveInverter inverter, IOptions<GridExportOptions> options, Func<GridExportSettings, Func<bool>>? gate = null)
    {
        Directory.CreateDirectory(_directory);
        var providers = _providers;
        var settings = new GridExportSettings(
            options, providers, NullLogger<GridExportSettings>.Instance,
            new ChargeSettingsFile(Path.Combine(_directory, "charge-settings.json"), NullLogger<ChargeSettingsFile>.Instance));
        inverter.Gate = gate?.Invoke(settings) ?? (() => true);
        inverter.Restart(() => _marker == true, on => _marker = on);
        var coordinator = new GridExportCoordinator(
            new FakeDriver(inverter), settings, Source(), _tariff, providers, new GridExportStatusHolder(),
            NullLogger<GridExportCoordinator>.Instance);
        return (coordinator, settings);
    }

    private static ExportPrice Slot(decimal price) => new(Now.AddMinutes(-5), Now.AddMinutes(5), price, "EUR");

    // Export control on at a minimum of 0.5, the maximum taken from a first reading, then dry run on.
    private (GridExportCoordinator Coordinator, GridExportSettings Settings) AdoptedInDryRun(int maximum)
    {
        var (coordinator, settings) = Build(minimum: 0.5m);
        _prices.Slots = [Slot(1m)];
        _control.LimitWatts = maximum;
        coordinator.ApplyAsync(Now, default).GetAwaiter().GetResult();
        Assert.Equal(maximum, settings.MaximumExportWatts);
        settings.SetDryRun(true, "test");
        return (coordinator, settings);
    }

    private (GridExportCoordinator Coordinator, GridExportSettings Settings) Build(bool enabled = true, decimal minimum = 0m)
    {
        var options = Options.Create(new GridExportOptions { Enabled = enabled, DryRun = false });
        var settings = new GridExportSettings(
            options, _providers, NullLogger<GridExportSettings>.Instance,
            new ChargeSettingsFile(Path.Combine(_directory, "charge-settings.json"), NullLogger<ChargeSettingsFile>.Instance));
        settings.SetMinimum(minimum, "test");

        var coordinator = new GridExportCoordinator(
            new FakeDriver(_control), settings, Source(), _tariff, _providers, _holder,
            NullLogger<GridExportCoordinator>.Instance);
        return (coordinator, settings);
    }

    // An inverter's export limit behind its plugin, as the plugins' export control (gleanvolt-inverters) handles it:
    // a marker kept before writing 0, the maximum written back on release, dry run simulated per call, a switch off
    // spaced a minute from the last write, and the owner's limit adopted rather than fought. Gate stands for the
    // plugin's refusal of a live write: a refused write throws, as a failed one does.
    private sealed class LiveInverter(int limitWatts) : IExportControl
    {
        private static readonly TimeSpan OffSpacing = TimeSpan.FromMinutes(1);
        private Func<bool> _stored = () => false;
        private Action<bool> _store = _ => { };
        private bool _dryRun;
        private int? _dryLimit;
        private bool? _dryMarker;
        private DateTimeOffset? _lastWriteAt;
        private DateTimeOffset? _dryLastWriteAt;

        public int Limit { get; set; } = limitWatts;

        public List<int> Writes { get; } = [];

        public Action? BeforeWrite { get; set; }

        public Func<bool> Gate { get; set; } = () => true;

        public bool HoldsExportOff => _stored();

        // A new plugin process over the same inverter and the same state file: only the stored marker carries over.
        public void Restart(Func<bool> stored, Action<bool> store)
        {
            (_stored, _store) = (stored, store);
            (_dryRun, _dryLimit, _dryMarker, _lastWriteAt, _dryLastWriteAt) = (false, null, null, null, null);
        }

        public Task<ExportControlState> ApplyAsync(
            ExportTarget target, bool dryRun, int? maximumWatts, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            if (dryRun != _dryRun)
            {
                (_dryRun, _dryLimit, _dryMarker, _dryLastWriteAt) = (dryRun, null, null, null);
            }

            var register = Limit;
            var reading = _dryLimit ?? register;

            ExportControlState State(bool? on, bool wrote, bool atZero, string? error, int limit) =>
                new(on, wrote, atZero, error, limit, reading, _dryRun ? register : limit);

            int? write = null;
            var atZero = false;
            var markedNow = false;

            switch (target)
            {
                case ExportTarget.Off when reading > 0:
                    if ((_dryRun ? _dryLastWriteAt : _lastWriteAt) is { } last && now - last < OffSpacing)
                    {
                        break;
                    }

                    if (!Marked())
                    {
                        SetMarker(true);
                        markedNow = true;
                    }

                    write = 0;
                    break;
                case ExportTarget.On when reading == 0:
                    atZero = maximumWatts is null;
                    write = maximumWatts;
                    break;
                case ExportTarget.Release when reading == 0 && Marked():
                    write = maximumWatts;
                    break;
                case ExportTarget.Maximum when maximumWatts is { } desired && reading != desired:
                    write = desired;
                    break;
            }

            if (write is not { } value)
            {
                if (reading > 0 && target is ExportTarget.On or ExportTarget.Release or ExportTarget.Maximum && Marked())
                {
                    SetMarker(false);
                }

                return Task.FromResult(State(reading > 0, false, atZero, null, reading));
            }

            if (_dryRun)
            {
                _dryLimit = value;
                _dryLastWriteAt = now;
            }
            else if (!Gate())
            {
                if (markedNow)
                {
                    SetMarker(false);
                }

                return Task.FromResult(State(reading > 0, false, false, "The export limit could not be written: refused", reading));
            }
            else
            {
                BeforeWrite?.Invoke();
                Writes.Add(value);
                Limit = value;
                _lastWriteAt = now;
            }

            if (value > 0 && Marked())
            {
                SetMarker(false);
            }

            return Task.FromResult(State(value > 0, true, false, null, value));
        }

        private bool Marked() => _dryRun ? _dryMarker ?? _stored() : _stored();

        private void SetMarker(bool on)
        {
            if (_dryRun)
            {
                _dryMarker = on;
            }
            else
            {
                _store(on);
            }
        }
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

    private sealed class FakePrices : IGridPriceStore
    {
        // Export-only slots, as most tests set them; GridSlots, when set, is stored as is.
        public IReadOnlyList<ExportPrice> Slots { get; set; } = [];
        public IReadOnlyList<GridPrice>? GridSlots { get; set; }
        public bool Throw { get; set; }

        public Task<int> UpsertAsync(IReadOnlyList<GridPrice> slots, GridPriceOrigin origin, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<GridPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken) =>
            Throw
                ? throw new InvalidOperationException("db")
                : Task.FromResult(GridSlots ?? [.. Slots.Select(s => new GridPrice(s.Start, s.End, s.Currency, null, new GridSlotPrice(null, s.PricePerKwh)))]);

        public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Tariff : ITariffEditor
    {
        public IReadOnlyList<ITariffProvider> Providers => [];
        public string Currency => "EUR";
        public event Action? Saved { add { } remove { } }
        public TariffSettings Settings { get; set; } = TariffSettings.None;
        public TariffSettings Read() => Settings;
        public TariffSaveResult Save(TariffSettings settings) => throw new NotSupportedException();
        public IReadOnlyList<TariffProblem> Check(TariffSettings settings) => throw new NotSupportedException();
    }

    private sealed class Providers : IExternalProviders
    {
        public bool Configured { get; set; } = true;

        public IReadOnlyList<ExternalProviderStatus> All =>
        [
            new ExternalProviderStatus(GridPriceContract.Kind, "Grid prices", "/providers/grid-price", true, ExternalProviderState.Waiting, RememberedProviderId: Configured ? "feed" : null),
        ];

        public IReadOnlyList<PairingRequestView> Pairing => [];
        public event Action? Changed { add { } remove { } }
        public Task<string> CreateTokenAsync() => throw new NotSupportedException();
        public string? ReadToken() => null;
        public Task<bool> AcceptPairingAsync(string id) => throw new NotSupportedException();
        public void RejectPairing(string id) => throw new NotSupportedException();
    }
}
