using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.GridPrices;
using GridPriceContract = Gleanvolt.Providers.Contracts.GridPrice.GridPriceContract;
using Gleanvolt.Providers.Server;

namespace Gleanvolt.Hosting.Tests;

/// <summary>Where the resolved prices come from: the store while a grid price plugin is paired, the tariff per local day.</summary>
public sealed class GridPriceTimelineSourceTests
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    // Noon on 10 December in Prague.
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 11, 0, 0, TimeSpan.Zero));
    private readonly Store _store = new();
    private readonly Schedule _schedule = new();
    private readonly Editor _editor = new();
    private readonly Feeds _feeds = new();

    public GridPriceTimelineSourceTests() => _time.SetLocalTimeZone(Prague);

    private GridPriceTimelineSource Source() =>
        new(_store, _schedule, _editor, _feeds, _time, NullLogger<GridPriceTimelineSource>.Instance);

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
        _feeds.Configured = false;
        _editor.Settings = Fixed;
        _schedule.Timeline = Day(10);

        var timeline = await Source().GetAsync(Local(10, 12), Local(10, 13), default);

        Assert.Equal(1.1m, Assert.Single(timeline.Slots).ExportFinal);
    }

    [Fact]
    public async Task SpotExportWithoutFeedIsNoPrice()
    {
        _feeds.Configured = false;
        _store.Slots = [ExportSlot(Local(10, 12), 2m)];

        var timeline = await Source().GetAsync(Local(10, 12), Local(10, 13), default);

        Assert.Empty(timeline.Slots);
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

    internal sealed class Feeds : IExternalProviders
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
