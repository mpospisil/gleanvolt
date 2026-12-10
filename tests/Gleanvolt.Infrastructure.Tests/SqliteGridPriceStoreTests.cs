using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Infrastructure.Monitoring;

namespace Gleanvolt.Infrastructure.Tests;

/// <summary>
/// The grid-price half of the energy store, against a real SQLite file: the schema migrations and
/// the merge rule (history frozen once a slot has ended) are what a fake would fail to check.
/// </summary>
public sealed class SqliteGridPriceStoreTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly DateTimeOffset Day = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly GridPriceOrigin Origin = new("spotovky", Day);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"gleanvolt-grid-prices-{Guid.NewGuid():N}");

    private string DbPath => Path.Combine(_directory, "energy.db");

    private SqliteEnergyIntervalStore NewStore() =>
        new(DbPath, NullLogger<SqliteEnergyIntervalStore>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Migrates_a_version_1_file_and_keeps_its_intervals()
    {
        var start = Day.AddHours(12);
        using (var first = NewStore())
        {
            await first.InitializeAsync(Ct);
            await first.AppendAsync([Interval(start)], Ct);
        }

        // Turn the file back into what a version 1 build left: no price table, user_version 1.
        await using (var raw = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            await raw.OpenAsync(Ct);
            await using var command = raw.CreateCommand();
            command.CommandText = "DROP TABLE grid_prices; PRAGMA user_version = 1;";
            await command.ExecuteNonQueryAsync(Ct);
        }

        using var store = NewStore();
        await store.InitializeAsync(Ct);

        Assert.Single(await store.GetIntervalsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(3, await UserVersionAsync());
        Assert.Empty(await ((IGridPriceStore)store).GetSlotsAsync(Day, Day.AddDays(1), Ct));
    }

    [Fact]
    public async Task Upsert_before_initialize_creates_the_table()
    {
        using var store = NewStore();
        var prices = (IGridPriceStore)store;

        var written = await prices.UpsertAsync([Slot(12, 0, 15, 1.5m)], Origin, Day.AddHours(10), Ct);

        Assert.Equal(1, written);
        Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
    }

    [Fact]
    public async Task Stores_and_reads_back_slots_in_order()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        var slots = new[]
        {
            Slot(12, 30, 45, 1.2345m),
            Slot(12, 0, 15, -0.40m),
            Slot(12, 15, 30, 0m),
        };

        var written = await prices.UpsertAsync(slots, Origin, Day.AddHours(10), Ct);

        Assert.Equal(3, written);
        var read = await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct);
        Assert.Equal(slots.OrderBy(s => s.Start), read);
    }

    [Fact]
    public async Task Replaces_a_slot_that_has_not_ended()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        await prices.UpsertAsync([Slot(12, 0, 15, 1.00m)], Origin, Day.AddHours(10), Ct);

        await prices.UpsertAsync([Slot(12, 0, 15, 1.10m)], Origin, Day.AddHours(10), Ct);

        var read = Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(1.10m, read.Export!.FinalPerKwh);
    }

    [Fact]
    public async Task Never_changes_a_slot_that_has_ended()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        await prices.UpsertAsync([Slot(9, 0, 15, 1.00m)], Origin, Day.AddHours(9), Ct);

        var written = await prices.UpsertAsync([Slot(9, 0, 15, 2.00m)], Origin, Day.AddHours(10), Ct);

        Assert.Equal(0, written);
        var read = Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(1.00m, read.Export!.FinalPerKwh);
    }

    [Fact]
    public async Task Fills_a_past_gap()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;

        var written = await prices.UpsertAsync([Slot(8, 0, 15, 0.75m)], Origin, Day.AddHours(10), Ct);

        Assert.Equal(1, written);
        Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
    }

    [Fact]
    public async Task Hourly_replaces_future_quarters_without_overlap()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        await prices.UpsertAsync(
            [Slot(12, 0, 15, 1m), Slot(12, 15, 30, 1m), Slot(12, 30, 45, 1m), Slot(12, 45, 60, 1m)],
            Origin, Day.AddHours(10), Ct);

        await prices.UpsertAsync([Slot(12, 0, 60, 1.5m)], Origin, Day.AddHours(10), Ct);

        var read = Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(Day.AddHours(13), read.End);
        Assert.Equal(1.5m, read.Export!.FinalPerKwh);
    }

    [Fact]
    public async Task Skips_an_incoming_slot_overlapping_an_ended_one()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        await prices.UpsertAsync([Slot(9, 45, 60, 1m)], Origin, Day.AddHours(9).AddMinutes(45), Ct);

        var written = await prices.UpsertAsync([Slot(9, 0, 60, 2m)], Origin, Day.AddHours(10), Ct);

        Assert.Equal(0, written);
        var read = Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(Day.AddHours(9).AddMinutes(45), read.Start);
    }

    [Fact]
    public async Task Reads_slots_overlapping_the_range()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        var slot = Price(Day.AddMinutes(-15), Day.AddMinutes(15), 1m);
        await prices.UpsertAsync([slot], Origin, Day.AddHours(-1), Ct);

        Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Empty(await prices.GetSlotsAsync(Day.AddMinutes(15), Day.AddDays(1), Ct));
    }

    [Fact]
    public async Task Prunes_old_slots_with_the_retention()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        var now = DateTimeOffset.UtcNow;
        var old = Price(now.AddDays(-40), now.AddDays(-40).AddMinutes(15), 1m);
        var recent = Price(now.AddDays(-1), now.AddDays(-1).AddMinutes(15), 1m);
        await prices.UpsertAsync([old, recent], Origin, now.AddDays(-41), Ct);

        var removed = await prices.PruneAsync(TimeSpan.FromDays(30), Ct);

        Assert.Equal(1, removed);
        var left = Assert.Single(await prices.GetSlotsAsync(now.AddDays(-50), now, Ct));
        Assert.Equal(recent.Start, left.Start);
    }

    [Fact]
    public async Task Version_2_file_upgrades_keeping_export_prices()
    {
        await WriteVersion2FileAsync();

        using var store = NewStore();
        await store.InitializeAsync(Ct);

        var read = await ((IGridPriceStore)store).GetSlotsAsync(Day, Day.AddDays(1), Ct);
        Assert.Equal(
            [
                new GridPrice(Day.AddHours(12), Day.AddHours(12).AddMinutes(15), "CZK", null, new GridSlotPrice(null, 1.25m)),
                new GridPrice(Day.AddHours(12).AddMinutes(15), Day.AddHours(12).AddMinutes(30), "CZK", null, new GridSlotPrice(null, -0.4m)),
            ],
            read);
        Assert.Equal(3, await UserVersionAsync());
    }

    [Fact]
    public async Task Version_2_file_initialized_twice_at_once_migrates_once()
    {
        // The energy monitor initializes the store directly while an early reader initializes it through its
        // own path: on the first start after an upgrade both may find version 2. Holding the write lock while
        // both start makes them both read version 2 before either can migrate.
        await WriteVersion2FileAsync();
        using var first = NewStore();
        using var second = NewStore();
        Task both;

        await using (var holder = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            await holder.OpenAsync(Ct);
            await using (var begin = holder.CreateCommand())
            {
                begin.CommandText = "BEGIN IMMEDIATE;";
                await begin.ExecuteNonQueryAsync(Ct);
            }

            both = Task.WhenAll(Task.Run(() => first.InitializeAsync(Ct)), Task.Run(() => second.InitializeAsync(Ct)));
            await Task.Delay(500, Ct);

            await using var commit = holder.CreateCommand();
            commit.CommandText = "COMMIT;";
            await commit.ExecuteNonQueryAsync(Ct);
        }

        await both;
        Assert.Equal(2, (await ((IGridPriceStore)first).GetSlotsAsync(Day, Day.AddDays(1), Ct)).Count);
    }

    [Fact]
    public async Task Version_2_table_is_kept_for_a_rollback()
    {
        await WriteVersion2FileAsync();

        using (var store = NewStore())
        {
            await store.InitializeAsync(Ct);
        }

        // A v2 build started on this file reads user_version 3, skips its migrations and expects its own table.
        Assert.True(await TableExistsAsync("export_prices"));
    }

    [Fact]
    public async Task Round_trips_import_and_export_spot_and_final()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        var slot = new GridPrice(Day.AddHours(12), Day.AddHours(12).AddMinutes(15), "CZK", new GridSlotPrice(2.0m, 2.4m), new GridSlotPrice(1.5m, 1.2m));

        await prices.UpsertAsync([slot], Origin, Day.AddHours(10), Ct);

        Assert.Equal(slot, Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct)));
    }

    [Fact]
    public async Task Newer_publish_replaces_both_directions_of_an_open_slot()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        var start = Day.AddHours(12);
        await prices.UpsertAsync(
            [new GridPrice(start, start.AddMinutes(15), "CZK", new GridSlotPrice(2m, 2.4m), new GridSlotPrice(2m, 1.7m))],
            Origin, Day.AddHours(10), Ct);

        await prices.UpsertAsync([new GridPrice(start, start.AddMinutes(15), "CZK", new GridSlotPrice(3m, 3.4m), null)], Origin, Day.AddHours(10), Ct);

        var read = Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(new GridSlotPrice(3m, 3.4m), read.Import);
        Assert.Null(read.Export);
    }

    [Fact]
    public async Task Ended_slot_stays_frozen_in_both_directions()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        var start = Day.AddHours(9);
        var stored = new GridPrice(start, start.AddMinutes(15), "CZK", new GridSlotPrice(2m, 2.4m), new GridSlotPrice(2m, 1.7m));
        await prices.UpsertAsync([stored], Origin, Day.AddHours(9), Ct);

        var written = await prices.UpsertAsync([stored with { Import = new GridSlotPrice(9m, 9m), Export = null }], Origin, Day.AddHours(10), Ct);

        Assert.Equal(0, written);
        Assert.Equal(stored, Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct)));
    }

    [Fact]
    public async Task GetExportSlotsAsync_projects_export_final()
    {
        using var store = await OpenAsync();
        var prices = (IGridPriceStore)store;
        var start = Day.AddHours(12);
        await prices.UpsertAsync(
            [
                new GridPrice(start, start.AddMinutes(15), "CZK", new GridSlotPrice(2m, 2.4m), null),
                new GridPrice(start.AddMinutes(15), start.AddMinutes(30), "CZK", new GridSlotPrice(2m, 2.4m), new GridSlotPrice(2m, 1.7m)),
            ],
            Origin, Day.AddHours(10), Ct);

        Assert.Equal(
            [new ExportPrice(start.AddMinutes(15), start.AddMinutes(30), 1.7m, "CZK")],
            await prices.GetExportSlotsAsync(Day, Day.AddDays(1), Ct));
    }

    // What a version 2 build left: the export_prices table with two slots, user_version 2.
    private async Task WriteVersion2FileAsync()
    {
        Directory.CreateDirectory(_directory);
        await using (var raw = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            await raw.OpenAsync(Ct);
            await using var command = raw.CreateCommand();
            command.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE export_prices (
                    slot_start TEXT PRIMARY KEY, slot_end TEXT NOT NULL, price_per_kwh REAL NOT NULL,
                    currency TEXT NOT NULL, provider_id TEXT NOT NULL, issued_at TEXT NOT NULL, stored_at TEXT NOT NULL);
                CREATE INDEX ix_export_prices_end ON export_prices (slot_end);
                INSERT INTO export_prices VALUES
                    ('2026-12-05T12:00:00.0000000+00:00', '2026-12-05T12:15:00.0000000+00:00', 1.25, 'CZK', 'spotovky', '2026-12-05T00:00:00.0000000+00:00', '2026-12-05T00:00:00.0000000+00:00'),
                    ('2026-12-05T12:15:00.0000000+00:00', '2026-12-05T12:30:00.0000000+00:00', -0.4, 'CZK', 'spotovky', '2026-12-05T00:00:00.0000000+00:00', '2026-12-05T00:00:00.0000000+00:00');
                PRAGMA user_version = 2;
                """;
            await command.ExecuteNonQueryAsync(Ct);
        }

    }

    private async Task<bool> TableExistsAsync(string name)
    {
        await using var raw = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        await raw.OpenAsync(Ct);
        await using var command = raw.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", name);
        return await command.ExecuteScalarAsync(Ct) is not null;
    }

    private async Task<SqliteEnergyIntervalStore> OpenAsync()
    {
        var store = NewStore();
        await store.InitializeAsync(Ct);
        return store;
    }

    private async Task<long> UserVersionAsync()
    {
        await using var raw = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        await raw.OpenAsync(Ct);
        await using var command = raw.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static GridPrice Slot(int hour, int startMinute, int endMinute, decimal price) =>
        Price(Day.AddHours(hour).AddMinutes(startMinute), Day.AddHours(hour).AddMinutes(endMinute), price);

    private static GridPrice Price(DateTimeOffset start, DateTimeOffset end, decimal price) =>
        new(start, end, "CZK", null, new GridSlotPrice(price, price));

    private static EnergyInterval Interval(DateTimeOffset start) => new(
        PeriodStart: start,
        PeriodEnd: start.AddMinutes(15),
        TimeZoneId: "Europe/Prague",
        LocalDate: DateOnly.FromDateTime(start.UtcDateTime),
        SolarKwh: 1.0,
        ForecastSolarKwh: 0.9,
        GridImportKwh: 0.1,
        GridExportKwh: 0.2,
        EvKwh: 0.5,
        BatteryChargeKwh: 0.2,
        BatteryDischargeKwh: 0.0,
        SocStartPercent: 60,
        SocEndPercent: 62,
        SocMinPercent: 60,
        SocMaxPercent: 62,
        SocMeanPercent: 61,
        Covered: TimeSpan.FromMinutes(15),
        SampleCount: 180);
}
