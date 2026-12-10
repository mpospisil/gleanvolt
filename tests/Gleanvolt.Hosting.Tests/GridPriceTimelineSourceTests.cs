using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.GridPrices;

namespace Gleanvolt.Hosting.Tests;

/// <summary>Where the resolved prices come from: the store while a direction is priced by the plugin, the tariff per local day.</summary>
public sealed class GridPriceTimelineSourceTests
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    // Noon on 10 December in Prague.
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 11, 0, 0, TimeSpan.Zero));
    private readonly Store _store = new();
    private readonly Schedule _schedule = new();
    private readonly Editor _editor = new();

    public GridPriceTimelineSourceTests() => _time.SetLocalTimeZone(Prague);

    private GridPriceTimelineSource Source() =>
        new(_store, _schedule, _editor, _time, NullLogger<GridPriceTimelineSource>.Instance);

    private static DateTimeOffset Local(int day, int hour) => new(2026, 12, day, hour, 0, 0, TimeSpan.FromHours(1));

    private static TariffTimeline Day(int day, decimal? ownLowPrice = null) => new(
        [
            new TariffWindow(new TimeWindow(Local(day, 0), Local(day, 6)), TariffRate.Low, ownLowPrice),
            new TariffWindow(new TimeWindow(Local(day, 6), Local(day + 1, 0)), TariffRate.High),
        ],
        new TariffPrices(2m, 5m, "CZK"));

    private static TariffSettings Fixed => TariffSettings.None with
    {
        Provider = TariffProviderIds.Table,
        ExportPricing = GridPricing.Fixed,
        ExportLowPricePerKwh = 0.9m,
        ExportHighPricePerKwh = 1.1m,
    };

    private static GridPrice ExportSlot(DateTimeOffset start, decimal price) =>
        new(start, start.AddHours(1), "CZK", null, new GridSlotPrice(price + 0.3m, price));

    [Fact]
    public async Task FixedExportIsKnownWithoutPlugin()
    {
        _editor.Settings = Fixed;
        _schedule.Timeline = Day(10);

        var timeline = await Source().GetAsync(Local(10, 12), Local(10, 13), default);

        Assert.Equal(1.1m, Assert.Single(timeline.Slots).ExportFinal);
    }

    [Fact]
    public async Task StoredPricesStillCountForHistoryWithoutAPlugin()
    {
        // The Energy page's earnings must survive the plugin being forgotten; grid export decides that apart.
        _store.Slots = [ExportSlot(Local(10, 12), 2m)];

        var timeline = await Source().GetAsync(Local(10, 12), Local(10, 13), default);

        Assert.Equal(2m, Assert.Single(timeline.Slots).ExportFinal);
    }

    [Fact]
    public async Task FixedPricingAloneReadsNoSlots()
    {
        _editor.Settings = Fixed with { ImportPricing = GridPricing.Fixed };
        _schedule.Timeline = Day(10);

        await Source().GetAsync(Local(10, 12), Local(10, 13), default);

        Assert.Equal(0, _store.Reads);
    }

    [Fact]
    public async Task UpgradedSettingsKeepExportingOnPlugin()
    {
        // tariff.json from before the pricing settings: no tariff, nothing said about export.
        _store.Slots = [ExportSlot(Local(10, 12), 2m)];

        var timeline = await Source().GetAsync(Local(10, 12), Local(10, 13), default);

        Assert.Equal(2m, Assert.Single(timeline.Slots).ExportFinal);
    }

    [Fact]
    public async Task PastDayUsesTheTariffExpandedForThatDay()
    {
        _editor.Settings = Fixed;
        _schedule.Timeline = Day(10);
        _schedule.Days[new DateOnly(2026, 12, 3)] = Day(3, ownLowPrice: 1.5m);

        var timeline = await Source().GetAsync(Local(3, 0), Local(4, 0), default);

        Assert.Equal([new DateOnly(2026, 12, 3)], _schedule.Asked);
        Assert.Equal(1.5m, timeline.At(Local(3, 1))!.ImportFinal);
        Assert.Equal(1.1m, timeline.At(Local(3, 12))!.ExportFinal);
        Assert.Equal(Local(4, 0), timeline.Slots[^1].End);
    }

    [Fact]
    public async Task DayTheCurrentTimelineReachesOnlyPartlyIsFilledFromThatDay()
    {
        // An external tariff pushed yesterday: its low window began at 22:00 yesterday and runs into today.
        _editor.Settings = Fixed;
        _schedule.Timeline = new TariffTimeline(
            [
                new TariffWindow(new TimeWindow(Local(9, 22), Local(10, 6)), TariffRate.Low, 1.5m),
                new TariffWindow(new TimeWindow(Local(10, 6), Local(11, 0)), TariffRate.High),
            ],
            new TariffPrices(2m, 5m, "CZK"));
        _schedule.Days[new DateOnly(2026, 12, 9)] = Day(9);

        var timeline = await Source().GetAsync(Local(9, 0), Local(10, 0), default);

        Assert.Equal(2m, timeline.At(Local(9, 1))!.ImportFinal);
        Assert.Equal(5m, timeline.At(Local(9, 12))!.ImportFinal);
        Assert.Equal(1.5m, timeline.At(Local(9, 23))!.ImportFinal);
        Assert.Equal(Local(9, 0), timeline.Slots[0].Start);
        Assert.Equal(Local(10, 0), timeline.Slots[^1].End);
    }

    [Fact]
    public async Task TodayAndTomorrowComeFromTheCurrentTimeline()
    {
        _editor.Settings = Fixed;
        _schedule.Timeline = new TariffTimeline([.. Day(10).Windows, .. Day(11).Windows], new TariffPrices(2m, 5m, "CZK"));

        var timeline = await Source().GetAsync(Local(10, 0), Local(12, 0), default);

        Assert.Empty(_schedule.Asked);
        Assert.Equal(Local(12, 0), timeline.Slots[^1].End);
    }

    [Fact]
    public async Task StoreFailureResolvesWithoutSlots()
    {
        _store.Throw = true;
        _schedule.Timeline = Day(10);

        var timeline = await Source().GetAsync(Local(10, 12), Local(10, 13), default);

        var slot = Assert.Single(timeline.Slots);
        Assert.Equal(5m, slot.ImportFinal);
        Assert.Null(slot.ExportFinal);
    }

    private sealed class Store : IGridPriceStore
    {
        public IReadOnlyList<GridPrice> Slots { get; set; } = [];

        public bool Throw { get; set; }

        public int Reads { get; private set; }

        public Task<int> UpsertAsync(IReadOnlyList<GridPrice> slots, GridPriceOrigin origin, DateTimeOffset now, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<GridPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
        {
            Reads++;
            return Throw ? throw new InvalidOperationException("db") : Task.FromResult(Slots);
        }

        public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    internal sealed class Schedule : ITariffSchedule
    {
        public TariffTimeline? Timeline { get; set; }

        public Dictionary<DateOnly, TariffTimeline> Days { get; } = [];

        public List<DateOnly> Asked { get; } = [];

        public string? Unavailable => null;

        public string Currency => "CZK";

        public TariffTimeline? TimelineFor(DateOnly day)
        {
            Asked.Add(day);
            return Days.GetValueOrDefault(day);
        }
    }

    internal sealed class Editor : ITariffEditor
    {
        public TariffSettings Settings { get; set; } = TariffSettings.None;

        public IReadOnlyList<ITariffProvider> Providers => [];

        public string Currency => "CZK";

        public event Action? Saved { add { } remove { } }

        public TariffSettings Read() => Settings;

        public TariffSaveResult Save(TariffSettings settings) => throw new NotSupportedException();

        public IReadOnlyList<TariffProblem> Check(TariffSettings settings) => throw new NotSupportedException();
    }
}
