using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Fast;
using Gleanvolt.Hosting.Forecasting;
using Gleanvolt.Hosting.Targeting;
using Gleanvolt.Devices;
using Gleanvolt.Tests;

namespace Gleanvolt.Hosting.Tests;

/// <summary>Records both kinds of write and reflects them back as the new settings, like hardware.</summary>
internal sealed class FakeEvChargerControl : IEvChargerControl
{
    public EvChargerSettings CurrentSettings { get; set; } = SolaxMode.Fast.At(0);

    /// <summary>Every SetCurrentAsync call, in order.</summary>
    public List<(int Active, int Target, string Reason)> CurrentWrites { get; } = [];

    /// <summary>
    /// Every SetChargingAllowedAsync call, in order, as the use-mode the SolaX driver writes for it: Fast to
    /// start, Stop to stop.
    /// </summary>
    public List<(SolaxMode Mode, string Reason)> ModeWrites { get; } = [];

    /// <summary>Makes every use-mode write fail, the way a charger that has stopped answering does.</summary>
    public string? ModeWriteFailure { get; set; }

    /// <summary>The same for the current setpoint, which fails independently of the use-mode.</summary>
    public string? CurrentWriteFailure { get; set; }

    /// <summary>The target amps of the last write, or null if none.</summary>
    public int? LastTarget => CurrentWrites.Count == 0 ? null : CurrentWrites[^1].Target;

    /// <summary>Makes every settings read fail with this exception: a charger with no plugin attached, say.</summary>
    public Exception? ReadFailure { get; set; }

    // Both honour their token the way the real drivers do, so a caller that hands them a spent one
    // finds out here rather than only on the hardware.
    public Task<EvChargerSettings> ReadSettingsAsync(CancellationToken cancellationToken = default) =>
        cancellationToken.IsCancellationRequested ? Task.FromCanceled<EvChargerSettings>(cancellationToken)
        : ReadFailure is { } failure ? Task.FromException<EvChargerSettings>(failure)
        : Task.FromResult(CurrentSettings);

    public Task SetCurrentAsync(int activeAmps, int targetAmps, string reason, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        if (CurrentWriteFailure is { } failure)
        {
            return Task.FromException(new InvalidOperationException(failure));
        }

        CurrentWrites.Add((activeAmps, targetAmps, reason));
        CurrentSettings = CurrentSettings with { ChargeCurrentAmps = targetAmps };
        return Task.CompletedTask;
    }

    public Task SetChargingAllowedAsync(bool allowed, string reason, CancellationToken cancellationToken = default)
    {
        if (ModeWriteFailure is { } failure)
        {
            return Task.FromException(new InvalidOperationException(failure));
        }

        var mode = SolaxModeSettings.Written(allowed);
        ModeWrites.Add((mode, reason));
        CurrentSettings = mode.At(CurrentSettings.ChargeCurrentAmps);
        return Task.CompletedTask;
    }
}

/// <summary>Returns a canned decision and captures the last input the coordinator built.</summary>
internal sealed class StubChargingController : IChargingController
{
    public ChargingControlDecision NextDecision { get; set; } =
        new(ChargingControlAction.None, null, "stub");

    public ChargingControlInput? LastInput { get; private set; }

    public ChargingControlDecision Decide(ChargingControlInput input)
    {
        LastInput = input;
        return NextDecision;
    }
}

/// <summary>
/// A <see cref="TargetedChargeProvider"/> built the way the host builds it. Every poll-loop test needs
/// one whether or not it exercises the targeted mode, so the assembly lives in one place.
/// </summary>
internal static class TargetedCharge
{
    public static TargetedChargeProvider Provider(
        ISolarForecastService forecast,
        DayPlanProvider dayPlan,
        ChargePowerConverter power,
        ChargeControlOptions chargeControl,
        IOptions<ForecastChargeOptions> forecastOptions,
        ITargetedChargeSelector? selector = null,
        TargetedChargeOptions? options = null,
        ITariffSchedule? tariff = null,
        ITariffEditor? tariffEditor = null,
        IChargePriceLimitSettings? priceLimits = null) =>
        new(
            selector ?? new TargetedChargeSelector(NullLogger<TargetedChargeSelector>.Instance),
            forecast,
            dayPlan,
            power,
            Options.Create(chargeControl),
            forecastOptions,
            Options.Create(options ?? new TargetedChargeOptions()),
            NullLogger<TargetedChargeProvider>.Instance,
            tariff: tariff,
            tariffEditor: tariffEditor,
            priceLimits: priceLimits);
}

/// <summary>
/// The fast mode's meter and scheduler (#119, #122), built over a selector the test can set a limit
/// on. The defaults are the reference install's: 16 A on three phases, ready 15 minutes before the
/// stated departure.
/// </summary>
internal static class FastCharge
{
    public static FastChargeProvider Provider(
        IFastChargeSelector? selector = null,
        ChargeControlOptions? chargeControl = null,
        TargetedChargeOptions? targeted = null,
        TimeProvider? timeProvider = null,
        EvInfo? ev = null)
    {
        var options = chargeControl ?? new ChargeControlOptions { Phases = 3, MaxChargingCurrentAmps = 16 };

        // Assembled the way the host assembles it (#124): the effective band is the intersection of the
        // installation's limits and the car's, and the converter is built from the phases they share.
        var limits = ChargingLimits.Intersect(
            options.MinChargingCurrentAmps, options.MaxChargingCurrentAmps, options.Phases, ev ?? EvInfo.Unknown);

        return new FastChargeProvider(
            selector ?? new FastChargeSelector(NullLogger<FastChargeSelector>.Instance),
            new ChargePowerConverter(options.NominalVoltage, limits.Phases),
            limits,
            Options.Create(targeted ?? new TargetedChargeOptions()),
            NullLogger<FastChargeProvider>.Instance,
            timeProvider);
    }
}

/// <summary>
/// Installations to publish about. The id matters more than it looks: it is the topic segment every
/// message this controller sends is namespaced by (issue #111), so a test that uses a realistic one is
/// a test that would notice the segment going missing.
/// </summary>
internal static class Sites
{
    public static PvSystemInfo Home { get; } = At("home-roof", "Home Roof");

    public static PvSystemInfo At(string id, string name) => new(
        Id: id,
        Name: name,
        Address: string.Empty,
        Latitude: null,
        Longitude: null,
        AzimuthDegrees: null,
        TiltDegrees: null,
        PeakPowerWatts: null,
        InverterCapacityWatts: null,
        LossFactor: null,
        InstallDate: null,
        Inverter: new PvDeviceInfo("Inverter", string.Empty, string.Empty, new DeviceConfig { Host = "127.0.0.1" }));
}

/// <summary>A tariff schedule that says what the test tells it to, at every instant.</summary>
internal sealed class FixedTariffSchedule(TariffTimeline? timeline) : ITariffSchedule
{
    public TariffTimeline? Timeline { get; set; } = timeline;

    public string? Unavailable { get; set; }

    public string Currency => "CZK";
}

/// <summary>
/// Import prices read straight off a tariff schedule's windows, as the resolver does for a tariff with prices:
/// enough for the poll loop's price limit without a price store.
/// </summary>
internal sealed class TariffPriceSource(ITariffSchedule tariff) : IGridPriceTimelineSource
{
    public static readonly TariffPrices LowHigh = new(2.10m, 4.80m, "CZK");

    public Task<GridPriceTimeline> GetAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken) =>
        Task.FromResult(tariff.Timeline is { } timeline
            ? new GridPriceTimeline([.. timeline.Windows.Select(window => new ResolvedGridPrice(
                window.Window.Start, window.Window.End, "CZK",
                window.PricePerKwh ?? timeline.Prices?.For(window.Rate), null, null, null))]) { UsesTariffPrices = true }
            : GridPriceTimeline.Empty);

    /// <summary>The price limit settings a poll-loop test drives: on at the low tariff's price for each mode asked.</summary>
    public static Gleanvolt.Hosting.Tariff.ChargePriceLimitSettings Limits(bool fast = false, bool solarGrid = false) => new(
        Options.Create(new FastChargeOptions { LowTariffOnly = fast }),
        Options.Create(new SolarGridChargeOptions { LowTariffOnly = solarGrid }),
        new GridPriceTimelineSourceTests.Editor
        {
            Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m },
        },
        NullLogger<Gleanvolt.Hosting.Tariff.ChargePriceLimitSettings>.Instance);
}
