using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Infrastructure.Monitoring;

namespace Gleanvolt.Infrastructure.Tests;

/// <summary>
/// The export-price half of the energy store, against a real SQLite file: the schema 2 migration and
/// the merge rule (history frozen once a slot has ended) are what a fake would fail to check.
/// </summary>
public sealed class SqliteExportPriceStoreTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly DateTimeOffset Day = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly ExportPriceOrigin Origin = new("spotovky", Day);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"gleanvolt-export-prices-{Guid.NewGuid():N}");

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

        // Turn the file back into what a version 1 build left: no export_prices, user_version 1.
        await using (var raw = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            await raw.OpenAsync(Ct);
            await using var command = raw.CreateCommand();
            command.CommandText = "DROP TABLE export_prices; PRAGMA user_version = 1;";
            await command.ExecuteNonQueryAsync(Ct);
        }

        using var store = NewStore();
        await store.InitializeAsync(Ct);

        Assert.Single(await store.GetIntervalsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(2, await UserVersionAsync());
        Assert.Empty(await ((IExportPriceStore)store).GetSlotsAsync(Day, Day.AddDays(1), Ct));
    }

    [Fact]
    public async Task Upsert_before_initialize_creates_the_table()
    {
        using var store = NewStore();
        var prices = (IExportPriceStore)store;

        var written = await prices.UpsertAsync([Slot(12, 0, 15, 1.5m)], Origin, Day.AddHours(10), Ct);

        Assert.Equal(1, written);
        Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
    }

    [Fact]
    public async Task Stores_and_reads_back_slots_in_order()
    {
        using var store = await OpenAsync();
        var prices = (IExportPriceStore)store;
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
        var prices = (IExportPriceStore)store;
        await prices.UpsertAsync([Slot(12, 0, 15, 1.00m)], Origin, Day.AddHours(10), Ct);

        await prices.UpsertAsync([Slot(12, 0, 15, 1.10m)], Origin, Day.AddHours(10), Ct);

        var read = Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(1.10m, read.PricePerKwh);
    }

    [Fact]
    public async Task Never_changes_a_slot_that_has_ended()
    {
        using var store = await OpenAsync();
        var prices = (IExportPriceStore)store;
        await prices.UpsertAsync([Slot(9, 0, 15, 1.00m)], Origin, Day.AddHours(9), Ct);

        var written = await prices.UpsertAsync([Slot(9, 0, 15, 2.00m)], Origin, Day.AddHours(10), Ct);

        Assert.Equal(0, written);
        var read = Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(1.00m, read.PricePerKwh);
    }

    [Fact]
    public async Task Fills_a_past_gap()
    {
        using var store = await OpenAsync();
        var prices = (IExportPriceStore)store;

        var written = await prices.UpsertAsync([Slot(8, 0, 15, 0.75m)], Origin, Day.AddHours(10), Ct);

        Assert.Equal(1, written);
        Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
    }

    [Fact]
    public async Task Hourly_replaces_future_quarters_without_overlap()
    {
        using var store = await OpenAsync();
        var prices = (IExportPriceStore)store;
        await prices.UpsertAsync(
            [Slot(12, 0, 15, 1m), Slot(12, 15, 30, 1m), Slot(12, 30, 45, 1m), Slot(12, 45, 60, 1m)],
            Origin, Day.AddHours(10), Ct);

        await prices.UpsertAsync([Slot(12, 0, 60, 1.5m)], Origin, Day.AddHours(10), Ct);

        var read = Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Equal(Day.AddHours(13), read.End);
        Assert.Equal(1.5m, read.PricePerKwh);
    }

    [Fact]
    public async Task Skips_an_incoming_slot_overlapping_an_ended_one()
    {
        using var store = await OpenAsync();
        var prices = (IExportPriceStore)store;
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
        var prices = (IExportPriceStore)store;
        var slot = new ExportPrice(Day.AddMinutes(-15), Day.AddMinutes(15), 1m, "CZK");
        await prices.UpsertAsync([slot], Origin, Day.AddHours(-1), Ct);

        Assert.Single(await prices.GetSlotsAsync(Day, Day.AddDays(1), Ct));
        Assert.Empty(await prices.GetSlotsAsync(Day.AddMinutes(15), Day.AddDays(1), Ct));
    }

    [Fact]
    public async Task Prunes_old_slots_with_the_retention()
    {
        using var store = await OpenAsync();
        var prices = (IExportPriceStore)store;
        var now = DateTimeOffset.UtcNow;
        var old = new ExportPrice(now.AddDays(-40), now.AddDays(-40).AddMinutes(15), 1m, "CZK");
        var recent = new ExportPrice(now.AddDays(-1), now.AddDays(-1).AddMinutes(15), 1m, "CZK");
        await prices.UpsertAsync([old, recent], Origin, now.AddDays(-41), Ct);

        var removed = await prices.PruneAsync(TimeSpan.FromDays(30), Ct);

        Assert.Equal(1, removed);
        var left = Assert.Single(await prices.GetSlotsAsync(now.AddDays(-50), now, Ct));
        Assert.Equal(recent.Start, left.Start);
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

    private static ExportPrice Slot(int hour, int startMinute, int endMinute, decimal price) =>
        new(Day.AddHours(hour).AddMinutes(startMinute), Day.AddHours(hour).AddMinutes(endMinute), price, "CZK");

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
