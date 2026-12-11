using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// Stand-ins for the seams the API reads and drives. They record what was asked of them and answer
/// from memory: these tests are about the surface — what it accepts, what it refuses, what it maps and
/// who it says asked — and the control logic behind each seam has its own suite.
/// </summary>
internal sealed class FakeChargeActions : IChargeActions
{
    internal List<(ChargeControlMode Mode, string Source)> Starts { get; } = [];

    internal List<string> Stops { get; } = [];

    /// <summary>What the next start returns. A refused write is a case this surface has to report.</summary>
    internal ChargeActionResult NextResult { get; set; } = ChargeActionResult.Success;

    public Task<ChargeActionResult> StartAsync(ChargeControlMode mode, string source, CancellationToken cancellationToken = default)
    {
        Starts.Add((mode, source));
        return Task.FromResult(NextResult);
    }

    public Task<ChargeActionResult> StopAsync(string source, CancellationToken cancellationToken = default)
    {
        Stops.Add(source);
        return Task.FromResult(ChargeActionResult.Success);
    }
}

internal sealed class FakeTargetedChargeSelector : ITargetedChargeSelector
{
    public TargetedChargeRequest? Request { get; private set; }

    internal List<string> Sets { get; } = [];

    internal List<string> Clears { get; } = [];

    public void Set(TargetedChargeRequest request, string source)
    {
        Request = request;
        Sets.Add(source);
        Changed?.Invoke(request);
    }

    public void Clear(string source)
    {
        Request = null;
        Clears.Add(source);
        Changed?.Invoke(null);
    }

    public event Action<TargetedChargeRequest?>? Changed;
}

/// <summary>The fast charge's limit (#119), recording who set and cleared it.</summary>
internal sealed class FakeFastChargeSelector : IFastChargeSelector
{
    public FastChargeLimit? Limit { get; private set; }

    internal List<string> Sets { get; } = [];

    internal List<string> Clears { get; } = [];

    public void Set(FastChargeLimit limit, string source)
    {
        Limit = limit;
        Sets.Add(source);
        Changed?.Invoke(limit);
    }

    public void Clear(string source)
    {
        Limit = null;
        Clears.Add(source);
        Changed?.Invoke(null);
    }

    public event Action<FastChargeLimit?>? Changed;
}

internal sealed class FakeBatteryHoldSelector : IBatteryHoldSelector
{
    public bool Hold { get; private set; }

    internal List<(bool Hold, string Source)> Sets { get; } = [];

    public void Set(bool hold, string source)
    {
        Hold = hold;
        Sets.Add((hold, source));
        Changed?.Invoke(hold);
    }

    public event Action<bool>? Changed;
}

/// <summary>
/// A preview that answers with a canned plan, and remembers the request it was handed — which is the
/// part these tests are actually asserting on, because composing the request is the API's job and
/// planning is not.
/// </summary>
internal sealed class FakeTargetedChargePreview : ITargetedChargePreview
{
    internal List<TargetedChargeRequest> Requests { get; } = [];

    /// <summary>Null stands for "no poll has completed yet", which the endpoint has to report as such.</summary>
    internal bool HasTelemetry { get; set; } = true;

    /// <summary>
    /// A window with no room in it: limits that leave the charger no time at all to run (#128). The
    /// planner decides that for real; here it is a knob, because what this suite tests is what the
    /// endpoint does with the answer rather than how the answer was reached.
    /// </summary>
    internal bool WindowIsEmpty { get; set; }

    public TargetedChargePlan? Preview(TargetedChargeRequest request)
    {
        Requests.Add(request);

        if (!HasTelemetry)
        {
            return null;
        }

        var plan = Fixtures.Plan(request);

        return WindowIsEmpty
            ? plan with { CeilingEnergyWh = 0, ExpectedEnergyWh = 0, ShortfallWh = plan.RequiredEnergyWh }
            : plan;
    }
}

/// <summary>
/// A forecast source with the <b>two</b> stores a real one has: the live cache, which is the last thing
/// the provider said, and the retained history, which is every period a refresh has ever carried.
///
/// <para>It used to have one, answering the same object to all three accessors — and that is precisely
/// why issue #221 went unnoticed. A provider answers only <i>what is still to come</i>, so the two
/// diverge the moment a second refresh lands, and a fake that cannot express that cannot catch an
/// endpoint reading the wrong one.</para>
///
/// <para>The history is the real <see cref="SolarForecastHistory"/> rather than a stand-in for it, so
/// "what a refresh retains" is not re-implemented here with a different set of bugs. Setting
/// <see cref="Forecast"/> is one refresh: do it twice for a morning the live cache no longer reports.</para>
/// </summary>
internal sealed class FakeSolarForecastService : ISolarForecastService
{
    private readonly SolarForecastHistory _history = new();

    private IReadOnlyDictionary<DateOnly, SolarDayForecastSummary> _summaries =
        new Dictionary<DateOnly, SolarDayForecastSummary>();

    private SolarForecast? _cached;

    /// <summary>The zone days are reckoned in — the host's own, so the fake and the endpoint agree.</summary>
    internal TimeZoneInfo Zone { get; set; } = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    /// <summary>
    /// The live cache. Assigning is a refresh: the forecast replaces the cache <i>and</i> is merged into
    /// the history, exactly as <c>SolarForecastStore.Publish</c> does.
    /// </summary>
    internal SolarForecast? Forecast
    {
        get => _cached;
        set
        {
            _cached = value;
            if (value is null)
            {
                return;
            }

            _history.Merge(value);
            _summaries = _history.DailySummaries(Zone);
        }
    }

    public SolarForecast? GetForecastForToday() => _cached;

    public SolarForecast? GetForecast(DateTimeOffset from, DateTimeOffset to) => _cached is null
        ? null
        : new SolarForecast(_cached.RetrievedAt, [.. _cached.Periods.Where(p => p.PeriodEnd > from && p.PeriodEnd <= to)]);

    public SolarForecast? GetDayForecast(DateOnly localDate) => _history.ForDate(localDate, Zone);

    public SolarDayForecastSummary? GetDaySummary(DateOnly localDate) =>
        _summaries.TryGetValue(localDate, out var summary) ? summary : null;

    public double? GetDayEnergyWattHours(DateOnly localDate) => GetDaySummary(localDate)?.ExpectedWh;

    /// <summary>Where the forecast came from (#388); null unless a test sets it.</summary>
    public SolarForecastSnapshot? Current { get; set; }
}

internal sealed class FakeWeatherService : IWeatherService
{
    public bool IsConfigured { get; set; }

    internal WeatherReading? Reading { get; set; }

    internal int Calls { get; private set; }

    public Task<WeatherReading?> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(Reading);
    }
}

/// <summary>An in-memory interval store. <see cref="Fails"/> is the "feature disabled" case.</summary>
internal sealed class FakeEnergyIntervalStore : IEnergyIntervalStore
{
    internal List<EnergyInterval> Intervals { get; } = [];

    internal bool Fails { get; set; }

    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task AppendAsync(IReadOnlyList<EnergyInterval> intervals, CancellationToken cancellationToken)
    {
        Intervals.AddRange(intervals);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<EnergyInterval>> GetIntervalsAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        if (Fails)
        {
            throw new InvalidOperationException("store unavailable");
        }

        return Task.FromResult<IReadOnlyList<EnergyInterval>>(
            [.. Intervals.Where(i => i.PeriodStart >= from && i.PeriodStart < to).OrderBy(i => i.PeriodStart)]);
    }

    public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => Task.FromResult(0);
}

/// <summary>An in-memory export price store. <see cref="Fails"/> is a store that cannot be read.</summary>
/// <summary>Grid prices in memory: <see cref="Slots"/> are export-only slots; <see cref="GridSlots"/> are stored as they are.</summary>
internal sealed class FakeGridPriceStore : IGridPriceStore
{
    internal List<ExportPrice> Slots { get; } = [];

    internal List<GridPrice> GridSlots { get; } = [];

    internal bool Fails { get; set; }

    /// <summary>The store gives up on its own (a timeout inside it) while the request is still alive.</summary>
    internal bool TimesOut { get; set; }

    public Task<int> UpsertAsync(
        IReadOnlyList<GridPrice> slots, GridPriceOrigin origin, DateTimeOffset now, CancellationToken cancellationToken)
    {
        GridSlots.AddRange(slots);
        return Task.FromResult(slots.Count);
    }

    public Task<IReadOnlyList<GridPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        if (Fails)
        {
            throw new InvalidOperationException("price store unavailable");
        }

        if (TimesOut)
        {
            throw new OperationCanceledException("price store timed out");
        }

        return Task.FromResult<IReadOnlyList<GridPrice>>(
            [.. Slots
                .Select(s => new GridPrice(s.Start, s.End, s.Currency, null, new GridSlotPrice(null, s.PricePerKwh)))
                .Concat(GridSlots)
                .Where(s => s.End > from && s.Start < to)
                .OrderBy(s => s.Start)]);
    }

    public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => Task.FromResult(0);
}

internal sealed class FakeChargingSessionStore : IChargingSessionStore
{
    internal List<ChargingSession> Sessions { get; } = [];

    internal Dictionary<Guid, ChargingSessionDocument> Documents { get; } = [];

    internal bool Fails { get; set; }

    public Task<int> InitializeAsync(CancellationToken cancellationToken) => Task.FromResult(0);

    public Task StartSessionAsync(ChargingSession session, CancellationToken cancellationToken)
    {
        Sessions.Add(session);
        return Task.CompletedTask;
    }

    public Task AppendAsync(
        IReadOnlyList<ChargingSessionSample> samples,
        IReadOnlyList<ChargingSessionEvent> events,
        CancellationToken cancellationToken) => Task.CompletedTask;

    public Task CompleteSessionAsync(ChargingSession session, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<ChargingSession>> GetSessionsAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        if (Fails)
        {
            throw new InvalidOperationException("store unavailable");
        }

        return Task.FromResult<IReadOnlyList<ChargingSession>>(
            [.. Sessions.Where(s => s.StartedAt >= from && s.StartedAt < to).OrderByDescending(s => s.StartedAt)]);
    }

    public Task<ChargingSessionDocument?> ExportAsync(Guid sessionId, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.TryGetValue(sessionId, out var document) ? document : null);

    public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => Task.FromResult(0);
}

/// <summary>
/// A secret store in memory. <c>/health</c> only ever asks it what protects the secrets, so what this
/// answers is the thing under test: the sentence, not the bytes.
/// </summary>
internal sealed class FakeSecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _secrets = [];

    internal string Protection { get; set; } = "owner-only files (0600) in the data directory";

    public string? Read(string name) => _secrets.GetValueOrDefault(name);

    public bool Write(string name, string value)
    {
        _secrets[name] = value;
        return true;
    }

    public bool Delete(string name) => _secrets.Remove(name) || true;

    public string Describe() => Protection;
}

/// <summary>
/// The tariff settings in memory, checked by the real strategies and the real price rules — what
/// <c>TariffSettingsFile</c> does, without the file — so a test cannot store what the controller would refuse.
/// </summary>
internal sealed class FakeTariffEditor : ITariffEditor
{
    public IReadOnlyList<ITariffProvider> Providers { get; } =
        [new Gleanvolt.Core.Strategies.NoTariffProvider(), new Gleanvolt.Core.Strategies.TableTariffProvider()];

    public TariffSettings Stored { get; set; } = TariffSettings.None;

    public int Saves { get; private set; }

    public string Currency => "CZK";

    public event Action? Saved;

    public TariffSettings Read() => Stored;

    public IReadOnlyList<TariffProblem> Check(TariffSettings settings)
    {
        if (settings.Selects(TariffProviderIds.None))
        {
            return [];
        }

        if (Providers.FirstOrDefault(provider => settings.Selects(provider.Id)) is not { } selected)
        {
            return [new TariffProblem(TariffFields.Provider, null, $"There is no tariff provider called {settings.Provider} in this build.")];
        }

        return
        [
            .. Gleanvolt.Core.Configuration.TariffRules.CheckPrices(settings.LowPricePerKwh, settings.HighPricePerKwh),
            .. selected.Check(settings.SectionFor(selected.Id)),
        ];
    }

    public TariffSaveResult Save(TariffSettings settings)
    {
        var problems = Check(settings);

        if (problems.Any(problem => !problem.IsWarning))
        {
            return new TariffSaveResult(false, problems);
        }

        var selected = Providers.First(provider => settings.Selects(provider.Id));
        Stored = settings.WithSection(selected.Id, selected.Normalize(settings.SectionFor(selected.Id))) with { Provider = selected.Id };
        Saves++;
        Saved?.Invoke();
        return new TariffSaveResult(true, problems);
    }
}

/// <summary>The schedule the editor's settings expand into for the test clock's day, as TariffSchedule would.</summary>
internal sealed class FakeTariffSchedule(FakeTariffEditor editor, TimeProvider time) : ITariffSchedule
{
    public TariffTimeline? Timeline
    {
        get
        {
            var settings = editor.Read();
            var provider = editor.Providers.FirstOrDefault(candidate => settings.Selects(candidate.Id));
            var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
            return provider?.Expand(new TariffContext(
                time.GetUtcNow(), today, time.LocalTimeZone, settings.PricesIn(Currency), settings.SectionFor(provider.Id)));
        }
    }

    public string? Unavailable { get; set; }

    public string Currency => editor.Currency;
}

internal sealed class FakeChargePriceLimitSettings : IChargePriceLimitSettings
{
    public HashSet<Gleanvolt.Core.Enums.ChargeControlMode> On { get; } = [];

    public List<(Gleanvolt.Core.Enums.ChargeControlMode? Mode, ChargePriceLimit Limit, string Source)> Sets { get; } = [];

    public HashSet<Gleanvolt.Core.Enums.ChargeControlMode> WithoutPrices { get; } = [];

    /// <summary>Whether a tariff is selected, for the rules a set is checked against.</summary>
    public bool HasTariff { get; set; } = true;

    public decimal? MaxPerKwh { get; set; }

    public event Action? Changed;

    public ChargePriceLimit LimitFor(Gleanvolt.Core.Enums.ChargeControlMode mode) =>
        Gleanvolt.Core.Interfaces.PriceLimitModes.Has(mode) ? new(On.Contains(mode), MaxPerKwh) : ChargePriceLimit.Off;

    public bool LowTariffOnlyWithoutPrices(Gleanvolt.Core.Enums.ChargeControlMode mode) => WithoutPrices.Contains(mode);

    public PriceLimitSetResult SetMax(decimal? maxPerKwh, string source)
    {
        if (maxPerKwh is { } max && Math.Abs(max) > Gleanvolt.Core.Configuration.ChargePriceLimitRules.MaxAbsolutePerKwh)
        {
            return PriceLimitSetResult.RefusedLimitOutOfRange;
        }

        if (maxPerKwh is null && On.Count > 0)
        {
            return PriceLimitSetResult.RefusedInUse;
        }

        Sets.Add((null, new ChargePriceLimit(false, maxPerKwh), source));
        MaxPerKwh = maxPerKwh;
        Changed?.Invoke();
        return PriceLimitSetResult.Accepted;
    }

    public PriceLimitSetResult SetEnabled(Gleanvolt.Core.Enums.ChargeControlMode mode, bool enabled, string source)
    {
        var result = Gleanvolt.Core.Configuration.ChargePriceLimitRules.Check(new ChargePriceLimit(enabled, MaxPerKwh), HasTariff);
        if (result == PriceLimitSetResult.Accepted)
        {
            Sets.Add((mode, new ChargePriceLimit(enabled, MaxPerKwh), source));
            _ = enabled ? On.Add(mode) : On.Remove(mode);
            WithoutPrices.Remove(mode);
            Changed?.Invoke();
        }

        return result;
    }

    public PriceLimitSetResult Set(Gleanvolt.Core.Enums.ChargeControlMode mode, ChargePriceLimit limit, string source)
    {
        var result = Gleanvolt.Core.Configuration.ChargePriceLimitRules.Check(new ChargePriceLimit(limit.Enabled, limit.MaxPerKwh ?? MaxPerKwh), HasTariff);
        if (result != PriceLimitSetResult.Accepted)
        {
            return result;
        }

        if (limit.MaxPerKwh is { } max)
        {
            MaxPerKwh = max;
        }

        return SetEnabled(mode, limit.Enabled, source);
    }

    /// <summary>Sets a mode's limit directly, for a test's starting state.</summary>
    public void Seed(Gleanvolt.Core.Enums.ChargeControlMode mode, ChargePriceLimit limit)
    {
        MaxPerKwh = limit.MaxPerKwh ?? MaxPerKwh;
        _ = limit.Enabled ? On.Add(mode) : On.Remove(mode);
    }
}

internal sealed class FakeUntilFullSettings : IUntilFullSettings
{
    public List<string> Sources { get; } = [];

    public bool UntilFull { get; private set; }

    public void SetUntilFull(bool on, string source)
    {
        Sources.Add(source);
        UntilFull = on;
    }
}

internal sealed class FakeExternalProviders : IExternalProviders
{
    public List<ExternalProviderStatus> Statuses { get; } = [];

    public IReadOnlyList<ExternalProviderStatus> All => Statuses;

    public bool HasToken => false;

    public Task<string> CreateTokenAsync() => Task.FromResult("gvp_test");

    public string? ReadToken() => null;

    public IReadOnlyList<PairingRequestView> Pairing => [];

    public Task<bool> AcceptPairingAsync(string id) => Task.FromResult(false);

    public void RejectPairing(string id)
    {
    }

    public event Action? Changed
    {
        add { }
        remove { }
    }
}

/// <summary>Both runtime-settings seams in one fake, recording who changed what.</summary>
internal sealed class FakeChargingSettings : IForecastRuntimeSettings, ISolarGridSettings
{
    public List<(string Setting, double Value, string Source)> Changes { get; } = [];

    public double MinBatterySocFloorPercent { get; private set; } = 20;

    public double FloorResumeMarginPercent { get; private set; } = 5;

    public double MinSurplusWatts { get; private set; } = 1400;

    public void SetMinBatterySocFloorPercent(double percent, string source)
    {
        Changes.Add((nameof(MinBatterySocFloorPercent), percent, source));
        MinBatterySocFloorPercent = percent;
    }

    public void SetFloorResumeMarginPercent(double percent, string source)
    {
        Changes.Add((nameof(FloorResumeMarginPercent), percent, source));
        FloorResumeMarginPercent = percent;
    }

    public void SetMinSurplusWatts(double watts, string source)
    {
        Changes.Add((nameof(MinSurplusWatts), watts, source));
        MinSurplusWatts = watts;
    }
}

/// <summary>
/// A stand-in for <c>GridExportSettings</c> that keeps its two rules: switching on needs a feed, and the maximum is
/// changed only while switched off. <see cref="Result"/> overrides any other answer.
/// </summary>
internal sealed class FakeGridExportSettings : IGridExportSettings
{
    public PriceBasis PriceBasis { get; set; }

    /// <summary>Whether the tariff prices export itself, which refuses the spot basis.</summary>
    public bool FixedExport { get; set; }

    public GridExportCommandResult SetPriceBasis(PriceBasis basis, string source)
    {
        if (basis == PriceBasis.Spot && FixedExport)
        {
            return GridExportCommandResult.RefusedSpotBasisWithFixedExport;
        }

        PriceBasis = basis;
        return GridExportCommandResult.Accepted;
    }

    public List<string> Calls { get; } = [];

    public GridExportCommandResult Result { get; set; } = GridExportCommandResult.Accepted;

    public bool PriceFeed { get; set; } = true;

    public decimal MinimumPricePerKwh { get; set; }

    public bool Enabled { get; set; }

    public bool DryRun { get; set; } = true;

    public GridExportCommandResult SetEnabled(bool on, string source)
    {
        Calls.Add($"enabled:{on}:{source}");
        if (on && !PriceFeed)
        {
            return GridExportCommandResult.RefusedNoPriceFeed;
        }

        Enabled = on;
        return GridExportCommandResult.Accepted;
    }

    public GridExportCommandResult SetDryRun(bool on, string source)
    {
        Calls.Add($"dryRun:{on}:{source}");
        DryRun = on;
        return GridExportCommandResult.Accepted;
    }

    public GridExportCommandResult SetMinimum(decimal perKwh, string source)
    {
        Calls.Add($"minimum:{perKwh}:{source}");
        MinimumPricePerKwh = perKwh;
        return Result;
    }

    public int? MaximumExportWatts { get; set; }

    public bool MaximumPending { get; set; }

    public int MaximumExportWattsLimit { get; set; } = 655_350;

    public GridExportCommandResult SetMaximum(int watts, string source)
    {
        Calls.Add($"maximum:{watts}:{source}");
        if (Enabled)
        {
            return GridExportCommandResult.RefusedWhileEnabled;
        }

        if (Result == GridExportCommandResult.Accepted)
        {
            MaximumExportWatts = watts;
        }

        return Result;
    }
}

/// <summary>
/// The resolved prices as the real source makes them: the store's slots (none when it fails), the schedule's timeline
/// and the tariff editor's pricing, through the real resolver.
/// </summary>
internal sealed class FakeGridPriceTimelineSource(IGridPriceStore store, ITariffSchedule schedule, ITariffEditor editor) : IGridPriceTimelineSource
{
    public async Task<GridPriceTimeline> GetAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        IReadOnlyList<GridPrice> slots;
        try
        {
            slots = await store.GetSlotsAsync(from, to, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            slots = [];
        }

        return Gleanvolt.Core.Strategies.GridPriceResolver.Resolve(slots, schedule.Timeline, editor.Read(), editor.Currency, from, to);
    }
}
