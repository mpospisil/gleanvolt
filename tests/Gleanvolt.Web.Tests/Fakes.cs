using Gleanvolt.Core.Configuration;
using Gleanvolt.Devices;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// A clock that does not move, in a zone that is not the build agent's. Both halves matter: the
/// pages format timestamps in the app's configured zone, and CI must not be able to pass a test that
/// would fail in Prague.
/// </summary>
internal sealed class FixedTimeProvider(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone { get; } = zone;
}

internal static class Statuses
{
    /// <summary>
    /// A status with every field filled in plausibly, so a test can name only what it is about.
    /// </summary>
    public static ChargeControlStatus Sample(
        DateTimeOffset timestamp,
        ChargeControlMode mode = ChargeControlMode.Off) =>
        new(
            Mode: mode,
            DryRun: false,
            HoldingControl: false,
            State: ChargeControlState.Idle,
            SurplusWatts: null,
            TargetCurrentAmps: null,
            ActiveCurrentAmps: 6,
            BatterySocPercent: 64,
            ChargerStatus: EvChargerStatus.Available,
            CarConnected: false,
            SolarPowerWatts: 1200,
            ForecastSolarPowerWatts: 6100,
            EvChargerPowerWatts: 0,
            EvChargingCurrentAmps: 0,
            BatteryPowerWatts: 400,
            GridPowerWatts: -150,
            BatteryHoldEnabled: false,
            BatteryHoldRequested: false,
            BatteryHoldActive: false,
            BatteryHoldTargetWatts: null,
            Plan: null,
            LoanPowerWatts: 0,
            SessionEnergyWh: 0,
            LoanedTodayWh: 0,
            TomorrowForecastWh: null,
            Timestamp: timestamp);
}

/// <summary>
/// A minimal stand-in for <c>ChargeControlModeSelector</c> (which lives in Gleanvolt.Worker and
/// so isn't reachable from here): records every <see cref="Set"/> call and raises
/// <see cref="Changed"/> exactly like the real thing, which is what the dashboard's mode line depends
/// on to notice a mode changing underneath it (e.g. FastNoBattery ending its own session).
/// </summary>
internal sealed class FakeChargeControlModeSelector(ChargeControlMode initialMode = ChargeControlMode.Off)
    : IChargeControlModeSelector
{
    public ChargeControlMode Mode { get; private set; } = initialMode;

    public List<(ChargeControlMode Mode, string Source)> Sets { get; } = [];

    public event Action<ChargeControlMode>? Changed;

    public void Set(ChargeControlMode mode, string source)
    {
        Sets.Add((mode, source));

        if (Mode == mode)
        {
            return;
        }

        Mode = mode;
        Changed?.Invoke(mode);
    }
}

/// <summary>
/// A stand-in for <c>ChargeActions</c> (which lives in the hosting assembly, and writes to a charger):
/// records every press and moves the mode selector the way the real one does, so a page test sees the
/// same state change a press really causes. Set <see cref="Failure"/> to make the charger refuse the
/// use-mode write — a start then leaves the mode alone, exactly as the real action does.
/// </summary>
internal sealed class FakeChargeActions(FakeChargeControlModeSelector selector) : IChargeActions
{
    public List<(ChargeControlMode Mode, string Source)> Starts { get; } = [];

    public List<string> Stops { get; } = [];

    /// <summary>The message a failed use-mode write reports, or null while the charger answers.</summary>
    public string? Failure { get; set; }

    public Task<ChargeActionResult> StartAsync(
        ChargeControlMode mode, string source, CancellationToken cancellationToken = default)
    {
        if (mode == ChargeControlMode.Off)
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Off is not a strategy to start.");
        }

        Starts.Add((mode, source));

        if (Failure is { } failure)
        {
            return Task.FromResult(ChargeActionResult.Failed(failure));
        }

        selector.Set(mode, source);
        return Task.FromResult(ChargeActionResult.Success);
    }

    public Task<ChargeActionResult> StopAsync(string source, CancellationToken cancellationToken = default)
    {
        Stops.Add(source);

        // Off is released whether or not the write landed, like the real action.
        selector.Set(ChargeControlMode.Off, source);

        return Task.FromResult(Failure is { } failure
            ? ChargeActionResult.Failed(failure)
            : ChargeActionResult.Success);
    }
}

/// <summary>A minimal stand-in for <c>BatteryHoldSelector</c>; see <see cref="FakeChargeControlModeSelector"/>.</summary>
internal sealed class FakeBatteryHoldSelector(bool initialHold = false) : IBatteryHoldSelector
{
    public bool Hold { get; private set; } = initialHold;

    public List<(bool Hold, string Source)> Sets { get; } = [];

    public event Action<bool>? Changed;

    public void Set(bool hold, string source)
    {
        Sets.Add((hold, source));

        if (Hold == hold)
        {
            return;
        }

        Hold = hold;
        Changed?.Invoke(hold);
    }
}

/// <summary>
/// A stand-in for <c>HostShutdown</c> (which lives in Gleanvolt.Worker and owns the real host): records
/// who asked to stop, and — crucially for a test — does not actually stop anything.
/// </summary>
internal sealed class FakeServiceShutdown : IServiceShutdown
{
    public List<string> Requests { get; } = [];

    public List<string> Restarts { get; } = [];

    public void RequestStop(string source) => Requests.Add(source);

    public void RequestRestart(string source) => Restarts.Add(source);

    /// <summary>What runs the service; the Health page's start-again line depends on it.</summary>
    public ServiceSupervisor Supervisor { get; set; } = ServiceSupervisor.Container;
}

/// <summary>A minimal stand-in for <c>ForecastRuntimeSettings</c>; see <see cref="FakeChargeControlModeSelector"/>.</summary>
internal sealed class FakeSolarGridSettings : ISolarGridSettings
{
    public double MinSurplusWatts { get; private set; } = 2000;

    public List<(double Watts, string Source)> Sets { get; } = [];

    public void SetMinSurplusWatts(double watts, string source)
    {
        MinSurplusWatts = Math.Max(0, watts);
        Sets.Add((MinSurplusWatts, source));
    }
}

internal sealed class FakeForecastRuntimeSettings : IForecastRuntimeSettings
{
    public double MinBatterySocFloorPercent { get; private set; } = 50;

    public double FloorResumeMarginPercent { get; private set; } = 5;

    public List<(string Setting, double Value, string Source)> Sets { get; } = [];

    public void SetMinBatterySocFloorPercent(double percent, string source)
    {
        MinBatterySocFloorPercent = Math.Clamp(percent, 0, 100);
        Sets.Add((nameof(MinBatterySocFloorPercent), MinBatterySocFloorPercent, source));
    }

    public void SetFloorResumeMarginPercent(double percent, string source)
    {
        FloorResumeMarginPercent = Math.Clamp(percent, 0, 100);
        Sets.Add((nameof(FloorResumeMarginPercent), FloorResumeMarginPercent, source));
    }
}

/// <summary>
/// A minimal stand-in for <c>SqliteChargingSessionStore</c>
/// (which lives in Gleanvolt.Infrastructure and pulls in SQLite, neither appropriate for a Blazor
/// component test): an in-memory list queried the same way the real store is, plus a way to make it
/// fail like an unopened or disabled store would.
/// </summary>
internal sealed class FakeChargingSessionStore : IChargingSessionStore
{
    public List<ChargingSession> Sessions { get; } = [];

    public Dictionary<Guid, ChargingSessionDocument> Documents { get; } = [];

    /// <summary>Makes every query throw, the way browsing does when SessionStore:Enabled is false.</summary>
    public bool Unavailable { get; set; }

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
        ThrowIfUnavailable();

        IReadOnlyList<ChargingSession> result = Sessions
            .Where(s => s.StartedAt >= from && s.StartedAt < to)
            .OrderByDescending(s => s.StartedAt)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<ChargingSessionDocument?> ExportAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();

        return Task.FromResult(Documents.GetValueOrDefault(sessionId));
    }

    public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => Task.FromResult(0);

    private void ThrowIfUnavailable()
    {
        if (Unavailable)
        {
            throw new InvalidOperationException("The session store is unavailable (test double).");
        }
    }
}

/// <summary>Plausible <see cref="ChargingSession"/>/<see cref="ChargingSessionSample"/> values for tests.</summary>
internal static class TestSessions
{
    public static ChargingSession Sample(
        DateTimeOffset startedAt,
        DateTimeOffset? endedAt = null,
        ChargeControlMode startMode = ChargeControlMode.Solar,
        ChargeControlMode? endMode = null,
        double energyDeliveredWh = 5_000,
        double fromSolarWh = 3_000,
        double fromGridWh = 1_500,
        double fromBatteryWh = 500,
        double loanedWh = 0) =>
        new(
            Id: Guid.NewGuid(),
            StartedAt: startedAt,
            EndedAt: endedAt,
            TimeZoneId: "Europe/Prague",
            StartMode: startMode,
            EndMode: endMode ?? startMode,
            EndReason: endedAt is null ? null : ChargingSessionEndReason.ModeOff,
            StartBatterySocPercent: 60,
            EndBatterySocPercent: endedAt is null ? null : 75,
            EnergyDeliveredWh: energyDeliveredWh,
            FromSolarWh: fromSolarWh,
            FromGridWh: fromGridWh,
            FromBatteryWh: fromBatteryWh,
            LoanedWh: loanedWh,
            PeakChargingPowerWatts: 3_000,
            StartPlan: null,
            ForecastRemainingAtStartWh: null,
            DayForecast: null,
            WeatherAtStart: null,
            WeatherAtEnd: null,
            Sunrise: null,
            Sunset: null,
            Controlled: true);

    public static ChargingSessionSample Sample(
        Guid sessionId,
        DateTimeOffset timestamp,
        double batterySocPercent,
        double solarPowerWatts = 2_000,
        double gridPowerWatts = 0,
        double batteryPowerWatts = 0,
        double evChargerPowerWatts = 2_000,
        double? forecastPowerWatts = null,
        double? vehicleSocPercent = null,
        DateTimeOffset? vehicleSocCapturedAt = null,
        bool batteryHoldActive = false,
        double? surplusWatts = 2_000,
        double loanPowerWatts = 0,
        double? planRequiredSocFloorPercent = null) =>
        new(
            SessionId: sessionId,
            Timestamp: timestamp,
            Mode: ChargeControlMode.Solar,
            State: ChargeControlState.Charging,
            ChargerStatus: EvChargerStatus.Charging,
            BatterySocPercent: batterySocPercent,
            SolarPowerWatts: solarPowerWatts,
            GridPowerWatts: gridPowerWatts,
            BatteryPowerWatts: batteryPowerWatts,
            EvChargerPowerWatts: evChargerPowerWatts,
            EvChargingCurrentAmps: 8,
            ActiveCurrentAmps: 8,
            TargetCurrentAmps: 8,
            FromSolarWatts: 2_000,
            FromGridWatts: 0,
            FromBatteryWatts: 0,
            EnergyDeliveredWh: 0,
            FromSolarWh: 0,
            FromGridWh: 0,
            FromBatteryWh: 0,
            LoanedWh: 0,
            SolarWh: 0,
            ForecastSolarWh: null,
            GridImportWh: 0,
            VehicleSocPercent: vehicleSocPercent,
            VehicleSocCapturedAt: vehicleSocCapturedAt,
            VehicleChargeTimeRemaining: TimeSpan.Zero,
            VehicleChargeTimeRemainingReported: false,
            SurplusWatts: surplusWatts,
            LoanPowerWatts: loanPowerWatts,
            BatteryHoldActive: batteryHoldActive,
            ForecastPowerWatts: forecastPowerWatts,
            PlanRemainingPvWh: null,
            PlanFeasibleEvEnergyWh: null,
            PlanRequiredSocFloorPercent: planRequiredSocFloorPercent);
}

/// <summary>Plausible <see cref="SolarDayPlan"/> values for tests, standing in for <c>SolarDayPlanner</c>'s output.</summary>
internal static class TestPlans
{
    public static SolarDayPlan Usable(
        DateTimeOffset now,
        (DateTimeOffset Start, DateTimeOffset End)? window = null,
        IReadOnlyList<SolarDayPlanTimelinePoint>? timeline = null) => new(
            RemainingPvWh: 9_000,
            ShoulderEnergyWh: 2_000,
            PlateauEnergyWh: 7_000,
            PlateauClaimedByBatteryWh: 500,
            ExpectedHouseWh: 1_500,
            BatteryToFullWh: 2_500,
            EvBudgetWh: 5_000,
            FeasibleEvEnergyWh: 4_500,
            NextFeasibleWindow: window ?? (now.AddHours(1), now.AddHours(3)),
            RequiredSocFloorPercent: 62,
            TrajectorySocFloorPercent: 62,
            SpillWh: 1500,
            LoanableWh: 2700,
            ShortfallWh: 1_000,
            BiasFactor: 0.97,
            Deadline: now.AddHours(6),
            ForecastAsOf: now.AddHours(-1),
            IsUsable: true,
            Reason: "Tight day: 4.5kWh for the car, window 1h from now, SOC floor 62%.",
            Timeline: timeline ?? DefaultTimeline(now));

    public static SolarDayPlan Unavailable(DateTimeOffset now) =>
        SolarDayPlan.Unavailable(now.AddHours(6), "no forecast fetched yet");

    private static IReadOnlyList<SolarDayPlanTimelinePoint> DefaultTimeline(DateTimeOffset now) =>
    [
        new(now, now.AddMinutes(30), 500, false, 70),
        new(now.AddMinutes(30), now.AddHours(1), 5_500, true, 65),
        new(now.AddHours(1), now.AddHours(1.5), 5_500, true, 62),
    ];
}

/// <summary>
/// An in-memory <see cref="IEnergyIntervalStore"/> for the energy viewer, filtering on the same
/// half-open window the SQLite store does so a page test can prove it asked for the right day.
/// </summary>
internal sealed class FakeEnergyIntervalStore : IEnergyIntervalStore
{
    public List<EnergyInterval> Intervals { get; } = [];

    /// <summary>Makes every query throw, the way browsing does when EnergyMonitor:Enabled is false.</summary>
    public bool Unavailable { get; set; }

    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task AppendAsync(IReadOnlyList<EnergyInterval> intervals, CancellationToken cancellationToken)
    {
        Intervals.AddRange(intervals);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<EnergyInterval>> GetIntervalsAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        if (Unavailable)
        {
            throw new InvalidOperationException("The energy interval store is unavailable (test double).");
        }

        IReadOnlyList<EnergyInterval> result = Intervals
            .Where(i => i.PeriodStart >= from && i.PeriodStart < to)
            .OrderBy(i => i.PeriodStart)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => Task.FromResult(0);
}

/// <summary>Plausible <see cref="EnergyInterval"/> values for tests.</summary>
internal static class TestIntervals
{
    public static EnergyInterval Sample(
        DateTimeOffset periodStart,
        double solarKwh = 1.0,
        double? forecastSolarKwh = 0.9,
        double gridImportKwh = 0.1,
        double gridExportKwh = 0.2,
        double evKwh = 0.5,
        double batteryChargeKwh = 0.2,
        double batteryDischargeKwh = 0,
        double socStartPercent = 60,
        double socEndPercent = 62,
        TimeSpan? covered = null) =>
        new(
            PeriodStart: periodStart,
            PeriodEnd: periodStart.AddMinutes(15),
            TimeZoneId: "Europe/Prague",
            LocalDate: DateOnly.FromDateTime(periodStart.UtcDateTime),
            SolarKwh: solarKwh,
            ForecastSolarKwh: forecastSolarKwh,
            GridImportKwh: gridImportKwh,
            GridExportKwh: gridExportKwh,
            EvKwh: evKwh,
            BatteryChargeKwh: batteryChargeKwh,
            BatteryDischargeKwh: batteryDischargeKwh,
            SocStartPercent: socStartPercent,
            SocEndPercent: socEndPercent,
            SocMinPercent: Math.Min(socStartPercent, socEndPercent),
            SocMaxPercent: Math.Max(socStartPercent, socEndPercent),
            SocMeanPercent: (socStartPercent + socEndPercent) / 2,
            Covered: covered ?? TimeSpan.FromMinutes(15),
            SampleCount: 180);
}

/// <summary>
/// A minimal stand-in for <c>TargetedChargeSelector</c> (which lives in the hosting assembly): records
/// every call and raises <see cref="Changed"/> exactly like the real thing, which is what the targeted
/// page depends on to notice a request being made or dropped from somewhere else.
/// </summary>
/// <summary>The fast charge's limit (#119), recording what was set and by whom.</summary>
internal sealed class FakeFastChargeSelector(FastChargeLimit? initial = null) : IFastChargeSelector
{
    public FastChargeLimit? Limit { get; private set; } = initial;

    public List<(FastChargeLimit Limit, string Source)> Sets { get; } = [];

    public List<string> Clears { get; } = [];

    public event Action<FastChargeLimit?>? Changed;

    public void Set(FastChargeLimit limit, string source)
    {
        Sets.Add((limit, source));
        Limit = limit;
        Changed?.Invoke(limit);
    }

    public void Clear(string source)
    {
        Clears.Add(source);
        Limit = null;
        Changed?.Invoke(null);
    }
}

internal sealed class FakeTargetedChargeSelector(TargetedChargeRequest? initial = null) : ITargetedChargeSelector
{
    public TargetedChargeRequest? Request { get; private set; } = initial;

    public List<(TargetedChargeRequest Request, string Source)> Sets { get; } = [];

    public List<string> Clears { get; } = [];

    public event Action<TargetedChargeRequest?>? Changed;

    public void Set(TargetedChargeRequest request, string source)
    {
        Sets.Add((request, source));
        Request = request;
        Changed?.Invoke(request);
    }

    public void Clear(string source)
    {
        Clears.Add(source);

        if (Request is null)
        {
            return;
        }

        Request = null;
        Changed?.Invoke(null);
    }
}

/// <summary>
/// A stand-in for <c>TargetedChargeProvider</c>'s read-only side: records what it was asked to price
/// and hands back whatever the test has decided the planner would say. Null by default, which is what
/// a service that has not completed a poll answers — and the case the tab has to render in words.
/// </summary>
internal sealed class FakeTargetedChargePreview(TargetedChargePlan? plan = null) : ITargetedChargePreview
{
    /// <summary>The plan every call returns. Null means "nothing to plan from yet".</summary>
    public TargetedChargePlan? Plan { get; set; } = plan;

    /// <summary>Every request priced, in order — the proof that a preview never became a request.</summary>
    public List<TargetedChargeRequest> Requests { get; } = [];

    public TargetedChargePlan? Preview(TargetedChargeRequest request)
    {
        Requests.Add(request);
        return Plan;
    }
}

/// <summary>Targeted plans with every field filled in plausibly, so a test can name only what it is about.</summary>
internal static class TestTargetedPlans
{
    public static TargetedChargePlan SolarPlusGrid(DateTimeOffset now) => Plan(
        now,
        TargetedChargeStrategy.SolarPlusGrid,
        solarWh: 14_600,
        gridWh: 7_400,
        gridStart: now.AddHours(6.5));

    public static TargetedChargePlan Solar(DateTimeOffset now) => Plan(
        now,
        TargetedChargeStrategy.Solar,
        solarWh: 22_000,
        gridWh: 0,
        gridStart: null);

    public static TargetedChargePlan Maximum(DateTimeOffset now) => Plan(
        now,
        TargetedChargeStrategy.Maximum,
        solarWh: 0,
        gridWh: 8_300,
        gridStart: now,
        departBy: now.AddHours(2).AddMinutes(10),
        requiredWh: 12_000,
        expectedWh: 8_300,
        shortfallWh: 3_700,
        feasibleDeparture: now.AddHours(3).AddMinutes(5));

    /// <summary>
    /// The weak-sun day: real forecast surplus in the window, none of it clearing the charger's floor,
    /// so the whole need falls to the grid — placed over the best of that sun. Solar share zero,
    /// forecast surplus emphatically not.
    /// </summary>
    public static TargetedChargePlan WeakSun(DateTimeOffset now) => Plan(
        now,
        TargetedChargeStrategy.SolarPlusGrid,
        solarWh: 0,
        gridWh: 14_000,
        gridStart: now.AddHours(2),
        forecastSurplusWh: 6_400);

    /// <summary>The genuinely dark window: no surplus forecast at all, so the import starts at once.</summary>
    public static TargetedChargePlan DarkWindow(DateTimeOffset now) => Plan(
        now,
        TargetedChargeStrategy.SolarPlusGrid,
        solarWh: 0,
        gridWh: 14_000,
        gridStart: now,
        forecastSurplusWh: 0);

    public static TargetedChargePlan Complete(DateTimeOffset now) => Plan(
        now,
        TargetedChargeStrategy.Complete,
        solarWh: 0,
        gridWh: 0,
        gridStart: null,
        deliveredWh: 22_000,
        remainingWh: 0,
        expectedWh: 0);

    private static TargetedChargePlan Plan(
        DateTimeOffset now,
        TargetedChargeStrategy strategy,
        double solarWh,
        double gridWh,
        DateTimeOffset? gridStart,
        DateTimeOffset? departBy = null,
        double requiredWh = 22_000,
        double deliveredWh = 0,
        double? remainingWh = null,
        double? expectedWh = null,
        double shortfallWh = 0,
        DateTimeOffset? feasibleDeparture = null,
        bool isUsable = true,
        double tailWh = 0,
        DateTimeOffset? holdUntil = null,
        double? forecastSurplusWh = null,
        double? paceWatts = null)
    {
        var depart = departBy ?? now.AddHours(9);
        var blocks = new List<TargetedChargeBlock>();

        if (solarWh > 0)
        {
            blocks.Add(new TargetedChargeBlock(
                now.AddHours(12), now.AddHours(16), TargetedChargeSource.Solar, 3_650, solarWh));
        }

        if (gridWh > 0 && gridStart is { } start)
        {
            blocks.Add(new TargetedChargeBlock(start, depart, TargetedChargeSource.Grid, 11_040, gridWh));
        }

        return new TargetedChargePlan(
            Strategy: strategy,
            Now: now,
            DepartBy: depart,
            Deadline: depart.AddMinutes(-15),
            RequiredEnergyWh: requiredWh,
            DeliveredEnergyWh: deliveredWh,
            RemainingEnergyWh: remainingWh ?? requiredWh - deliveredWh,
            SolarEnergyWh: solarWh,
            ForecastSurplusWh: forecastSurplusWh ?? solarWh,
            RequiredPaceWatts: paceWatts ?? 3_000,
            GridEnergyWh: gridWh,
            CeilingEnergyWh: 90_000,
            ExpectedEnergyWh: expectedWh ?? solarWh + gridWh,
            ShortfallWh: shortfallWh,
            GridStart: gridStart,
            FeasibleDeparture: feasibleDeparture,
            SocFloorPercent: 55,
            BatteryToFullWh: 2_000,
            Blocks: blocks,
            ForecastAsOf: now.AddHours(-1),
            IsUsable: isUsable,
            TailEnergyWh: tailWh,
            HoldUntil: holdUntil,
            Reason: "test plan");
    }
}

/// <summary>
/// A forecast source that holds per-day summaries and nothing else.
///
/// <para>The periods throw on purpose: a page showing a day's figures must read the summary the source
/// worked out when its forecast landed, and a render that summed the periods itself would be doing on
/// every poll what the real source does once per refresh.</para>
/// </summary>
internal sealed class FakeSolarForecastService : ISolarForecastService
{
    public Dictionary<DateOnly, SolarDayForecastSummary> Days { get; } = [];

    public SolarForecast? GetForecastForToday() =>
        throw new NotSupportedException("A render must read the day total, not the periods.");

    public SolarForecast? GetForecast(DateTimeOffset from, DateTimeOffset to) =>
        throw new NotSupportedException("A render must read the day total, not the periods.");

    public SolarForecast? GetDayForecast(DateOnly localDate) =>
        throw new NotSupportedException("A render must read the day total, not the periods.");

    public SolarDayForecastSummary? GetDaySummary(DateOnly localDate) =>
        Days.TryGetValue(localDate, out var day) ? day : null;

    public double? GetDayEnergyWattHours(DateOnly localDate) => GetDaySummary(localDate)?.ExpectedWh;

    /// <summary>Where the forecast came from (#388); null for none held.</summary>
    public SolarForecastSnapshot? Current { get; set; }
}

/// <summary>
/// A refresh that answers whatever the test says, and counts how often it was asked (issue #168).
///
/// <para>The counting is the point in on-demand mode: the page's contract is that it fetches when a
/// person asks and at no other time, and only a count can hold it to that.</para>
/// </summary>
internal sealed class FakeVehicleStateRefresh(
    VehicleState? answer = null, string? failure = null, bool canRefresh = true) : IVehicleStateRefresh
{
    public int Asks { get; private set; }

    public bool CanRefresh => canRefresh;

    public Task<VehicleRefreshResult> RefreshAsync(CancellationToken cancellationToken = default)
    {
        Asks++;

        if (failure is not null)
        {
            return Task.FromResult(VehicleRefreshResult.Failed(failure, answer));
        }

        return Task.FromResult(answer is null
            ? VehicleRefreshResult.NoFeed
            : VehicleRefreshResult.Fresh(answer, answer.SourceId));
    }
}

/// <summary>The notice about a removed built-in car feed (#477), as a test sets it.</summary>
internal sealed class FakeRetiredCarFeed : IRetiredCarFeed
{
    public CarFeedPlugin? Notice { get; private set; }

    public event Action? Changed;

    public FakeRetiredCarFeed(CarFeedPlugin? notice = null) => Notice = notice;

    /// <summary>This installation used the built-in <paramref name="plugin"/> replaces.</summary>
    public void Moved(CarFeedPlugin plugin) => Notice = plugin;

    /// <summary>A car plugin connected.</summary>
    public void Connect()
    {
        Notice = null;
        Changed?.Invoke();
    }
}

/// <summary>
/// A stand-in for the host's <c>PvSystemEditor</c> (issue #204): the file is a dictionary, every key not
/// in it comes from "the environment" with its running value, and a save is refused on request rather
/// than by the real resolver, which has its own tests in Gleanvolt.Hosting.Tests.
/// </summary>
internal sealed class FakePvSystemEditor : IPvSystemEditor
{
    public Dictionary<string, string?> Running { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [PvSystemSettingKeys.Id] = "home-roof",
        [PvSystemSettingKeys.Name] = "Home Roof",
        [PvSystemSettingKeys.Latitude] = "50.0755",
        [PvSystemSettingKeys.Longitude] = "14.4378",
        [PvSystemSettingKeys.TimeZone] = "Europe/Prague",
        [PvSystemSettingKeys.TiltDegrees] = "35",
    };

    public Dictionary<string, string> Stored { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> Refuse { get; set; } = [];

    public string? Unavailable { get; set; }

    public List<IReadOnlyDictionary<string, string>> Saves { get; } = [];

    public List<string> Reverts { get; } = [];

    public IReadOnlyList<string> Currencies { get; set; } = ["CZK", "EUR", "PLN"];

    public IReadOnlyList<TimeZoneChoice> TimeZones { get; set; } =
        [new("America/New_York", TimeSpan.FromHours(-5)), new("Asia/Kolkata", new TimeSpan(5, 30, 0)), new("Europe/Prague", TimeSpan.FromHours(1))];

    // Prague suggests CZK, anything else EUR: enough for the form to show it follows the zone being edited.
    public string SuggestCurrency(string? timeZone) => timeZone?.Trim() == "Europe/Prague" ? "CZK" : "EUR";

    public PvSystemSettings Read() => new(
        "/app/data/pv-system.json",
        [.. PvSystemSettingKeys.All.Select(key =>
        {
            var running = Running.GetValueOrDefault(key);
            return Stored.TryGetValue(key, out var saved)
                ? new ConfiguredSetting(key, saved, running, SettingSource.WebUi, "/app/data/pv-system.json", running)
                : new ConfiguredSetting(key, running, running, SettingSource.Environment, PvSystemSettingKeys.EnvironmentVariable(key), running);
        })],
        Unavailable);

    public SettingsSaveResult Save(IReadOnlyDictionary<string, string> values)
    {
        Saves.Add(values);

        if (Refuse.Count > 0)
        {
            return SettingsSaveResult.Refused(Refuse);
        }

        foreach (var (key, value) in values)
        {
            if (value == (Running.GetValueOrDefault(key) ?? string.Empty))
            {
                Stored.Remove(key);
            }
            else
            {
                Stored[key] = value;
            }
        }

        return SettingsSaveResult.Success;
    }

    public SettingsSaveResult Revert(string key)
    {
        Reverts.Add(key);
        Stored.Remove(key);
        return SettingsSaveResult.Success;
    }

}

/// <summary>
/// The car's editor as the page sees it (issue #214): the overrides file and the secret store kept in
/// two dictionaries, so a test can assert what a form submitted without going near a disk.
///
/// <para>Deliberately not a second implementation of the rules. <c>Refuse</c> stands in for every
/// refusal the real editor can produce, which is what the form has to render; what makes those
/// refusals correct is <c>EvEditorTests</c>.</para>
/// </summary>
internal sealed class FakeEvEditor : IEvEditor
{
    public Dictionary<string, string?> Running { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [EvSettingKeys.Id] = "id4",
        [EvSettingKeys.Name] = "The ID.4",
        [EvSettingKeys.Make] = "Volkswagen",
        [EvSettingKeys.Model] = "ID.4 Pro",
        [EvSettingKeys.BatteryCapacityKWh] = "77",
        [EvSettingKeys.ChargeEfficiency] = "0.9",
        [EvSettingKeys.Phases] = "3",
        [EvSettingKeys.MinChargingCurrentAmps] = "6",
        [EvSettingKeys.MaxChargingCurrentAmps] = "16",
    };

    public Dictionary<string, string> Stored { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> Refuse { get; set; } = [];

    public string? Unavailable { get; set; }

    public List<IReadOnlyDictionary<string, string>> Saves { get; } = [];

    public List<string> Reverts { get; } = [];

    public EvSettings Read() => new(
        "/app/data/pv-system.json",
        [
            .. EvSettingKeys.All.Select(key =>
            {
                var running = Running.GetValueOrDefault(key);
                return Stored.TryGetValue(key, out var saved)
                    ? new ConfiguredSetting(key, saved, running, SettingSource.WebUi, "/app/data/pv-system.json", running)
                    : new ConfiguredSetting(key, running, running, SettingSource.Environment, EvSettingKeys.EnvironmentVariable(key), running);
            }),
        ],
        6,
        16,
        Unavailable);

    public SettingsSaveResult Save(IReadOnlyDictionary<string, string> values) => Apply(values);

    public SettingsSaveResult Revert(string key)
    {
        Reverts.Add(key);
        Stored.Remove(key);
        return SettingsSaveResult.Success;
    }

    private SettingsSaveResult Apply(IReadOnlyDictionary<string, string> values)
    {
        Saves.Add(values);

        if (Refuse.Count > 0)
        {
            return SettingsSaveResult.Refused(Refuse);
        }

        foreach (var (key, value) in values)
        {
            if (value == (Running.GetValueOrDefault(key) ?? string.Empty))
            {
                Stored.Remove(key);
            }
            else
            {
                Stored[key] = value;
            }
        }

        return SettingsSaveResult.Success;
    }
}

/// <summary>
/// A secret store that holds nothing and answers the one question a page asks it (issue #215).
///
/// <para>It gives a Windows answer whatever the test run's platform is, on purpose: the page has to
/// print what the store says rather than deciding for itself what the platform implies. Writing and
/// deleting throw, because a render that reaches a secret is a bug this should catch.</para>
/// </summary>
internal sealed class FakeSecretStore : ISecretStore
{
    internal string Protection { get; set; } = "Windows DPAPI, this user";

    public string? Read(string name) => null;

    public bool Write(string name, string value) => throw new NotSupportedException("A render must never write a secret.");

    public bool Delete(string name) => throw new NotSupportedException("A render must never delete a secret.");

    public string Describe() => Protection;

    // As the real DPAPI store says it; a test that sets its own words gets them back untranslated.
    public Phrase? DescribePhrase() => Protection == "Windows DPAPI, this user" ? Phrase.Of("Secrets.Dpapi") : null;
}

/// <summary>
/// A forecast source that holds whole days of periods, as the retained history does (#219).
///
/// <para>Deliberately not <see cref="FakeSolarForecastService"/>, which throws for the periods: the
/// dashboard's contract is that it reads the day totals and never the periods, and this page's is the
/// opposite — the periods <i>are</i> what it is for. Both surfaces keep their own fake so neither
/// contract can quietly be relaxed by a test of the other.</para>
///
/// <para>The live accessors still throw. <c>/forecast</c> must read the history, not the live cache:
/// a provider only ever answers what is still to come, so the cache cannot say what this morning was
/// forecast to bring.</para>
/// </summary>
internal sealed class FakeSolarDayForecasts : ISolarForecastService
{
    public Dictionary<DateOnly, SolarForecast> Days { get; } = [];

    /// <summary>
    /// Day figures the source worked out when its forecast landed. A day absent here is summarised
    /// from its periods, which is what the real source's own summaries amount to — a test that cares
    /// which of the two a render read sets this one and not the other.
    /// </summary>
    public Dictionary<DateOnly, SolarDayForecastSummary> Summaries { get; } = [];

    public SolarForecast? GetForecastForToday() =>
        throw new NotSupportedException("The forecast page reads whole days from the history, not the live cache.");

    public SolarForecast? GetForecast(DateTimeOffset from, DateTimeOffset to) =>
        throw new NotSupportedException("The forecast page reads whole days from the history, not the live cache.");

    public SolarForecast? GetDayForecast(DateOnly localDate) =>
        Days.TryGetValue(localDate, out var day) ? day : null;

    public SolarDayForecastSummary? GetDaySummary(DateOnly localDate) =>
        Summaries.TryGetValue(localDate, out var summary) ? summary
            : Days.TryGetValue(localDate, out var day) ? SolarDayForecastSummary.Of(day)
            : null;

    public double? GetDayEnergyWattHours(DateOnly localDate) => GetDaySummary(localDate)?.ExpectedWh;
}

/// <summary>Plausible <see cref="SolarForecastPeriod"/> values for tests.</summary>
internal static class TestForecasts
{
    /// <summary>The provider's half hour.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(30);

    /// <summary>
    /// One period, named by the instant it <b>ends</b> at — which is how providers identify one, and
    /// how a day's periods are attributed to their day.
    /// </summary>
    public static SolarForecastPeriod At(
        DateTimeOffset periodEnd,
        double watts,
        double? p10 = null,
        double? p90 = null) =>
        new(periodEnd, Period, watts, p10, p90);

    /// <summary>
    /// A run of consecutive half hours ending at <paramref name="firstPeriodEnd"/> and after, each
    /// carrying a band 20% either side of its median so a test that is not about the band can ignore it.
    /// </summary>
    public static SolarForecast Run(DateTimeOffset retrievedAt, DateTimeOffset firstPeriodEnd, params double[] watts) =>
        new(retrievedAt, [.. watts.Select((w, i) =>
            At(firstPeriodEnd.AddMinutes(30 * i), w, w * 0.8, w * 1.2))]);
}

/// <summary>
/// The Solcast account on Settings, held in memory. A save records what it was given and applies
/// <see cref="NextStatus"/>, as the real editor's fetch would.
/// </summary>
internal sealed class FakeIntegrationsEditor : IIntegrationsEditor
{
    public Dictionary<string, string> Stored { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Password { get; set; }

    public List<ApiKeyEntry> Keys { get; } = [];

    public List<(IReadOnlyDictionary<string, string> Values, string? Password)> Saves { get; } = [];

    public List<(string Host, int Port, string? Username, string? Password)> Tests { get; } = [];

    public SettingsSaveResult NextResult { get; set; } = SettingsSaveResult.Success;

    public MqttTestResult NextTest { get; set; } = new(true, "Connected to 192.168.1.5:1883.");

    public IntegrationSettings Read() => new(
        "data/pv-system.json",
        [.. IntegrationSettingKeys.Plain.Select(key => new ConfiguredSetting(
            key,
            Stored.GetValueOrDefault(key),
            Running.GetValueOrDefault(key),
            Stored.ContainsKey(key) ? SettingSource.WebUi : SettingSource.Default,
            string.Empty,
            null))],
        new SecretSettingState(Password is not null, Password is null ? SettingSource.Default : SettingSource.SecretStore, Password is not null),
        [.. Keys],
        "an owner-only file");

    public SettingsSaveResult Save(IReadOnlyDictionary<string, string> values, string? mqttPassword = null)
    {
        Saves.Add((new Dictionary<string, string>(values), mqttPassword));
        if (!NextResult.Saved)
        {
            return NextResult;
        }

        foreach (var (key, value) in values)
        {
            Stored[key] = value;
        }

        if (mqttPassword is not null)
        {
            Password = mqttPassword.Length == 0 ? null : mqttPassword;
        }

        return NextResult;
    }

    public SettingsSaveResult Revert(string key)
    {
        Stored.Remove(key);
        return SettingsSaveResult.Success;
    }

    public Task<MqttTestResult> TestMqttAsync(string host, int port, string? username, string? password, CancellationToken cancellationToken = default)
    {
        Tests.Add((host, port, username, password));
        return Task.FromResult(NextTest);
    }

    public ApiKeyCreateResult CreateApiKey(string name)
    {
        Keys.Add(new ApiKeyEntry(name, "0123456789abcdef", SettingSource.SecretStore, true));
        return new ApiKeyCreateResult(SettingsSaveResult.Success, "0123456789abcdef");
    }

    public SettingsSaveResult RemoveApiKey(string name)
    {
        Keys.RemoveAll(key => key.Name == name);
        return SettingsSaveResult.Success;
    }
}

internal sealed class FakeSolcastAccountEditor : ISolcastAccountEditor
{
    public SolcastAccountSettings Settings { get; set; } = new(
        SolcastAccountSource.None, string.Empty, string.Empty, false, "an owner-only file", SolcastFetchStatus.Never);

    /// <summary>What the fetch after a save comes to.</summary>
    public SolcastFetchStatus NextStatus { get; set; } = SolcastFetchStatus.Never;

    public List<(string ApiKey, string ResourceId)> Saves { get; } = [];

    public int Removes { get; private set; }

    public event Action? Changed;

    public SolcastAccountSettings Read() => Settings;

    public Task<SolcastAccountSaveResult> SaveAsync(string apiKey, string resourceId, CancellationToken cancellationToken = default)
    {
        Saves.Add((apiKey, resourceId));
        var key = apiKey.Trim().Length > 0 ? apiKey.Trim() : Settings.ApiKey;

        if (key.Length == 0 || resourceId.Trim().Length == 0)
        {
            return Task.FromResult(new SolcastAccountSaveResult(["Enter both."], Persisted: false));
        }

        Settings = Settings with
        {
            Source = SolcastAccountSource.Page, ApiKey = key, ResourceId = resourceId.Trim(), Status = NextStatus,
        };
        return Task.FromResult(new SolcastAccountSaveResult([], Persisted: true));
    }

    public void Remove()
    {
        Removes++;
        Settings = Settings with
        {
            Source = SolcastAccountSource.None, ApiKey = string.Empty, ResourceId = string.Empty, Status = SolcastFetchStatus.Never,
        };
    }

    /// <summary>A fetch by the worker, as the page would hear of it.</summary>
    public void Fetched(SolcastFetchStatus status)
    {
        Settings = Settings with { Status = status };
        Changed?.Invoke();
    }
}

internal sealed class FakeTariffEditor : ITariffEditor
{
    public FakeTariffEditor(params ITariffProvider[] extra) =>
        Providers = [new Gleanvolt.Core.Strategies.NoTariffProvider(), new Gleanvolt.Core.Strategies.TableTariffProvider(), .. extra];

    public TariffSettings Stored { get; set; } = TariffSettings.None;

    public List<TariffSettings> Saves { get; } = [];

    public IReadOnlyList<ITariffProvider> Providers { get; }

    public string Currency { get; set; } = "CZK";

    public event Action? Saved;

    public TariffSettings Read() => Stored;

    // The real service's rules, so a test cannot pass settings the controller would refuse.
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
            .. Gleanvolt.Core.Configuration.TariffRules.CheckPricing(settings),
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
        Saves.Add(settings);
        Stored = settings.WithSection(selected.Id, selected.Normalize(settings.SectionFor(selected.Id))) with { Provider = selected.Id };
        Saved?.Invoke();
        return new TariffSaveResult(true, problems);
    }
}

/// <summary>Tariff settings with the Table strategy selected and a table as its section, and the way back.</summary>
internal static class TestTariffs
{
    public static TariffSettings Table(TariffTable table, decimal? low = 2.10m, decimal? high = 4.80m) =>
        (TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = low, HighPricePerKwh = high })
            .WithSection(TariffProviderIds.Table, Gleanvolt.Core.Strategies.TableTariffProvider.Write(table));

    public static TariffTable TableOf(TariffSettings settings) =>
        Gleanvolt.Core.Strategies.TableTariffProvider.Read(settings.SectionFor(TariffProviderIds.Table))!;
}

/// <summary>A tariff schedule the test sets: none by default, which is an installation with no tariff.</summary>
internal sealed class FakeTariffSchedule : ITariffSchedule
{
    public TariffTimeline? Timeline { get; set; }

    public string? Unavailable { get; set; }

    public string Currency { get; set; } = "CZK";

    /// <summary>The Table strategy's timeline for <paramref name="today"/>: low 00:00–06:00 and 22:00–24:00, at 2.10 / 4.80 CZK.</summary>
    public static TariffTimeline Night(DateOnly today, TimeZoneInfo zone) =>
        TariffExpansion.Expand(
            new TariffTable([new("00:00", "06:00"), new("22:00", "24:00")], [new("00:00", "06:00"), new("22:00", "24:00")]),
            zone,
            today,
            new TariffPrices(2.10m, 4.80m, "CZK"));
}

internal sealed class FakeChargePriceLimitSettings : IChargePriceLimitSettings
{
    public HashSet<ChargeControlMode> On { get; } = [];

    public List<(ChargeControlMode? Mode, ChargePriceLimit Limit, string Source)> Sets { get; } = [];

    public HashSet<ChargeControlMode> WithoutPrices { get; } = [];

    /// <summary>Whether a tariff is selected, for the rules a set is checked against.</summary>
    public bool HasTariff { get; set; } = true;

    public decimal? MaxPerKwh { get; set; }

    public event Action? Changed;

    public ChargePriceLimit LimitFor(ChargeControlMode mode) =>
        Gleanvolt.Core.Interfaces.PriceLimitModes.Has(mode) ? new(On.Contains(mode), MaxPerKwh) : ChargePriceLimit.Off;

    public bool LowTariffOnlyWithoutPrices(ChargeControlMode mode) => WithoutPrices.Contains(mode);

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

    public PriceLimitSetResult SetEnabled(ChargeControlMode mode, bool enabled, string source)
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

    public PriceLimitSetResult Set(ChargeControlMode mode, ChargePriceLimit limit, string source)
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
    public void Seed(ChargeControlMode mode, ChargePriceLimit limit)
    {
        MaxPerKwh = limit.MaxPerKwh ?? MaxPerKwh;
        _ = limit.Enabled ? On.Add(mode) : On.Remove(mode);
    }
}

internal sealed class FakeUntilFullSettings : IUntilFullSettings
{
    public bool UntilFull { get; set; }

    public List<(bool On, string Source)> Sets { get; } = [];

    public void SetUntilFull(bool on, string source)
    {
        Sets.Add((on, source));
        UntilFull = on;
    }
}

/// <summary>A password store that keeps what it is given in memory (#301).</summary>
internal sealed class FakePasswordStore : IWebPasswordStore
{
    public string? PasswordHash { get; private set; }

    public string? RecoveryKeyHash { get; private set; }

    public bool Accept { get; set; } = true;

    public bool Save(string passwordHash) => Save(passwordHash, "");

    public bool Save(string passwordHash, string recoveryKeyHash)
    {
        if (!Accept)
        {
            return false;
        }

        PasswordHash = passwordHash;
        RecoveryKeyHash = recoveryKeyHash;
        return true;
    }
}

/// <summary>The external provider kinds (#386) as a test describes them.</summary>
internal sealed class FakeExternalProviders : IExternalProviders
{
    public List<ExternalProviderStatus> Statuses { get; } = [];

    /// <summary>How many tokens were made.</summary>
    public int TokensMade { get; private set; }

    /// <summary>The one token every kind shares (#406), as the secret store would hold it.</summary>
    public string? Token { get; set; }

    public IReadOnlyList<ExternalProviderStatus> All => Statuses;

    public bool HasToken => Token is not null;

    public Task<string> CreateTokenAsync()
    {
        TokensMade++;
        var token = "gvp_" + new string((char)('a' + TokensMade % 26), 43);
        Token = token;

        for (var i = 0; i < Statuses.Count; i++)
        {
            Statuses[i] = Statuses[i] with { HasToken = true };
        }

        Changed?.Invoke();
        return Task.FromResult(token);
    }

    public string? ReadToken() => Token;

    /// <summary>The pairing requests waiting; set it, then call <see cref="RaiseChanged"/> as the registry would.</summary>
    public List<PairingRequestView> Waiting { get; } = [];

    /// <summary>The ids accepted, in order.</summary>
    public List<string> Accepted { get; } = [];

    /// <summary>The ids rejected, in order.</summary>
    public List<string> Rejected { get; } = [];

    public IReadOnlyList<PairingRequestView> Pairing => Waiting.ToList();

    /// <summary>What accepting answers; false is a request that expired or got blocked first.</summary>
    public bool AcceptResult { get; set; } = true;

    /// <summary>Makes accepting throw, as when the token cannot be saved.</summary>
    public bool AcceptFails { get; set; }

    public Task<bool> AcceptPairingAsync(string id)
    {
        Accepted.Add(id);

        return AcceptFails
            ? throw new InvalidOperationException("The secret store is unavailable (test double).")
            : Task.FromResult(AcceptResult);
    }

    public void RejectPairing(string id)
    {
        Rejected.Add(id);
        Waiting.RemoveAll(request => request.Id == id);
    }

    /// <summary>Raises <see cref="Changed"/>.</summary>
    public void RaiseChanged() => Changed?.Invoke();

    /// <summary>The kinds whose remembered provider was forgotten, in order.</summary>
    public List<string> Forgotten { get; } = [];

    public Task ForgetAsync(string kind)
    {
        Forgotten.Add(kind);

        if (Statuses.FindIndex(status => status.Kind == kind) is var i and >= 0)
        {
            Statuses[i] = Statuses[i] with { RememberedProviderId = null };
        }

        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public void Set(ExternalProviderStatus status)
    {
        Statuses.RemoveAll(existing => existing.Kind == status.Kind);
        Statuses.Add(status);
        Changed?.Invoke();
    }

    public event Action? Changed;
}

/// <summary>The solar forecast source choice (#388) as a test describes it.</summary>
internal sealed class FakeSolarForecastSourceSelection : ISolarForecastSourceSelection
{
    public string Selected { get; set; } = SolarForecastSourceIds.Solcast;

    public IReadOnlyList<string> Available { get; set; } = [SolarForecastSourceIds.Solcast, SolarForecastSourceIds.External];

    public List<string> Chosen { get; } = [];

    /// <summary>When set, every choice is refused with it.</summary>
    public SettingsSaveResult? Refusal { get; set; }

    public SettingsSaveResult Select(string sourceId)
    {
        if (Refusal is { } refused)
        {
            return refused;
        }

        Chosen.Add(sourceId);
        Selected = sourceId;
        Changed?.Invoke();
        return SettingsSaveResult.Success;
    }

    public event Action? Changed;
}

internal sealed class FakeWeatherSourceSelection : IWeatherSourceSelection
{
    public WeatherSource Selected { get; set; } = WeatherSource.NotProvided;

    public bool BuiltInRetired { get; set; }

    public List<WeatherSource> Chosen { get; } = [];

    /// <summary>When set, every choice is refused with it.</summary>
    public SettingsSaveResult? Refusal { get; set; }

    public SettingsSaveResult Select(WeatherSource source)
    {
        if (Refusal is { } refused)
        {
            return refused;
        }

        Chosen.Add(source);
        Selected = source;
        Changed?.Invoke();
        return SettingsSaveResult.Success;
    }

    public void RaiseChanged() => Changed?.Invoke();

    public event Action? Changed;
}

/// <summary>
/// The resolved prices as the real source makes them, over <see cref="FakeGridPriceStore"/>: the real resolver, the
/// tariff and pricing set here. A store that throws is no slots, as the real source logs and carries on.
/// </summary>
internal sealed class FakeGridPriceTimelineSource(FakeGridPriceStore store) : IGridPriceTimelineSource
{
    public TariffSettings Settings { get; set; } = TariffSettings.None;

    public TariffTimeline? Tariff { get; set; }

    public string Currency { get; set; } = "CZK";

    public async Task<GridPriceTimeline> GetAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        IReadOnlyList<GridPrice> slots;
        try
        {
            slots = await store.GetSlotsAsync(from, to, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            slots = [];
        }

        return Gleanvolt.Core.Strategies.GridPriceResolver.Resolve(slots, Tariff, Settings, Currency, from, to);
    }
}

/// <summary>
/// An in-memory <see cref="IGridPriceStore"/> for pages that show the export price, with the same
/// overlap rule as the SQLite store. <see cref="Slots"/> are export-only slots; <see cref="GridSlots"/> are stored as they are.
/// </summary>
internal sealed class FakeGridPriceStore : IGridPriceStore
{
    public List<ExportPrice> Slots { get; } = [];

    public List<GridPrice> GridSlots { get; } = [];

    /// <summary>Makes every query throw.</summary>
    public bool Unavailable { get; set; }

    /// <summary>
    /// Held queries: each one dequeues a gate and answers with the slots as they were when it was asked, once
    /// the gate opens. Empty, a query answers at once.
    /// </summary>
    public Queue<TaskCompletionSource> Gates { get; } = new();

    public Task<int> UpsertAsync(IReadOnlyList<GridPrice> slots, GridPriceOrigin origin, DateTimeOffset now, CancellationToken cancellationToken)
    {
        GridSlots.AddRange(slots);
        return Task.FromResult(slots.Count);
    }

    public Task<IReadOnlyList<GridPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        if (Unavailable)
        {
            throw new InvalidOperationException("The export price store is unavailable (test double).");
        }

        IReadOnlyList<GridPrice> result = Slots
            .Select(s => new GridPrice(s.Start, s.End, s.Currency, null, new GridSlotPrice(null, s.PricePerKwh)))
            .Concat(GridSlots)
            .Where(s => s.End > from && s.Start < to)
            .OrderBy(s => s.Start)
            .ToList();
        if (Gates.TryDequeue(out var gate))
        {
            return gate.Task.ContinueWith(_ => result, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        return Task.FromResult(result);
    }

    public Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken) => Task.FromResult(0);
}

/// <summary>
/// A stand-in for <c>GridExportSettings</c> that keeps its two rules -- switching on needs a feed, and the maximum is
/// changed only while switched off -- with every call recorded and a result a test can set, so a page can be seen to
/// call it and to say a refusal.
/// </summary>
internal sealed class FakeGridExportSettings(decimal minimum = 0m) : IGridExportSettings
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

    public decimal MinimumPricePerKwh { get; private set; } = minimum;

    public bool Enabled { get; set; }

    public bool DryRun { get; set; } = true;

    /// <summary>Whether an export price feed is set up, which switching on needs.</summary>
    public bool PriceFeed { get; set; } = true;

    public List<(bool On, string Source)> EnabledChanges { get; } = [];

    public List<(bool On, string Source)> DryRunChanges { get; } = [];

    public GridExportCommandResult SetEnabled(bool on, string source)
    {
        EnabledChanges.Add((on, source));
        if (on && !PriceFeed)
        {
            return GridExportCommandResult.RefusedNoPriceFeed;
        }

        Enabled = on;
        return GridExportCommandResult.Accepted;
    }

    public GridExportCommandResult SetDryRun(bool on, string source)
    {
        DryRunChanges.Add((on, source));
        DryRun = on;
        return GridExportCommandResult.Accepted;
    }

    /// <summary>What a minimum or a maximum answers; <see cref="GridExportCommandResult.Accepted"/> unless a test says otherwise.</summary>
    public GridExportCommandResult Result { get; set; } = GridExportCommandResult.Accepted;

    public List<(decimal PerKwh, string Source)> Minimums { get; } = [];

    public int? MaximumExportWatts { get; set; }

    public bool MaximumPending { get; set; }

    public int MaximumExportWattsLimit { get; set; } = 655_350;

    public List<(int Watts, string Source)> Maximums { get; } = [];

    public GridExportCommandResult SetMaximum(int watts, string source)
    {
        Maximums.Add((watts, source));
        if (Enabled)
        {
            return GridExportCommandResult.RefusedWhileEnabled;
        }

        if (Result == GridExportCommandResult.Accepted)
        {
            MaximumExportWatts = watts;
            MaximumPending = true;
        }

        return Result;
    }

    public GridExportCommandResult SetMinimum(decimal perKwh, string source)
    {
        Minimums.Add((perKwh, source));
        if (Result == GridExportCommandResult.Accepted)
        {
            MinimumPricePerKwh = perKwh;
        }

        return Result;
    }
}

/// <summary>Grid export statuses for a page to show.</summary>
internal static class GridExportStatuses
{
    public static GridExportStatus Make(
        bool? exportOn = true,
        GridExportReason reason = GridExportReason.PriceAtOrAboveMinimum,
        decimal? price = 1.20m,
        decimal minimum = 0.50m,
        bool enabled = true,
        bool supported = true,
        bool dryRun = false,
        bool priceFeed = true,
        DateTimeOffset? since = null,
        string? error = null,
        int? maximumWatts = 7_500,
        int? inverterLimitWatts = 7_500,
        int? dryRunLimitWatts = null,
        bool holdsExportOff = false) =>
        new(enabled, supported, dryRun, priceFeed, exportOn, reason, price, minimum, "CZK",
            since ?? new DateTimeOffset(2026, 8, 12, 11, 15, 0, TimeSpan.Zero), error,
            new DateTimeOffset(2026, 8, 12, 12, 0, 0, TimeSpan.Zero), maximumWatts, inverterLimitWatts, dryRunLimitWatts,
            holdsExportOff);
}
