using Microsoft.Extensions.Options;
using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Resume;

namespace Gleanvolt.Hosting.Tariff;

/// <summary>
/// Thread-safe runtime price limit (see <see cref="IChargePriceLimitSettings"/>): one value and an on/off per mode,
/// kept in <see cref="ChargeSettingsFile"/>.
///
/// <para><b>Upgrading.</b> A file with no shared value but a per-mode limit or a low-tariff-only flag (saved by an
/// earlier build, or configured) is migrated once: the value becomes the tariff's low import price, else Fast's saved
/// value, else SolarGrid's; the tariff's price comes first because a per-mode value could have been a rounded copy of
/// it (3.57 under a 3.574 low rate, 2026-12-11). A fresh install has no value until somebody sets one. Every save
/// also writes the value and the on/off into the per-mode entries and the old flags, so an older build started on the
/// same file behaves the same.</para>
/// </summary>
public sealed class ChargePriceLimitSettings : IChargePriceLimitSettings
{
    private readonly ITariffEditor _tariff;
    private readonly ILogger<ChargePriceLimitSettings> _logger;
    private readonly ChargeSettingsFile? _file;
    private readonly Lock _gate = new();
    private readonly HashSet<ChargeControlMode> _on = [];
    private readonly HashSet<ChargeControlMode> _withoutPrices = [];
    private readonly ITargetedChargeSelector? _targeted;
    private readonly IChargeControlModeSelector? _mode;
    private decimal? _max;

    /// <param name="fast">The configured low-tariff-only flag for FastNoBattery, used until somebody sets a limit.</param>
    /// <param name="solarGrid">The configured flag for SolarGrid, likewise.</param>
    /// <param name="tariff">The tariff: its low price is what low tariff only becomes, and it decides whether a limit can be on.</param>
    /// <param name="logger">Where changes are recorded.</param>
    /// <param name="file">Where changes are kept across restarts; null keeps them in memory only.</param>
    /// <param name="targeted">The targeted request, whose own tick holds the value too while it runs.</param>
    /// <param name="mode">The mode running, for whether that request is the one driving.</param>
    public ChargePriceLimitSettings(
        IOptions<FastChargeOptions> fast,
        IOptions<SolarGridChargeOptions> solarGrid,
        ITariffEditor tariff,
        ILogger<ChargePriceLimitSettings> logger,
        ChargeSettingsFile? file = null,
        ITargetedChargeSelector? targeted = null,
        IChargeControlModeSelector? mode = null)
    {
        _targeted = targeted;
        _mode = mode;
        _tariff = tariff;
        _logger = logger;
        _file = file;
        var saved = file?.Saved ?? new SavedChargeSettings();
        var fastFlag = saved.FastNoBatteryLowTariffOnly ?? fast.Value.LowTariffOnly;
        var solarGridFlag = saved.SolarGridLowTariffOnly ?? solarGrid.Value.LowTariffOnly;
        var lowPrice = ChargePriceLimitRules.FromLowTariffOnly(tariff.Read())?.MaxPerKwh;

        _max = saved.PriceLimitPerKwh;
        var migrated = false;
        // Only something an earlier build left migrates: a per-mode value, or a flag with no limit saved beside it. A
        // value cleared since leaves both entries without one and the flags false, so it stays cleared.
        var earlier = saved.FastNoBatteryPriceLimit?.MaxPerKwh is not null || saved.SolarGridPriceLimit?.MaxPerKwh is not null
            || (saved.FastNoBatteryPriceLimit is null && fastFlag) || (saved.SolarGridPriceLimit is null && solarGridFlag);
        if (_max is null && earlier)
        {
            _max = lowPrice ?? saved.FastNoBatteryPriceLimit?.MaxPerKwh ?? saved.SolarGridPriceLimit?.MaxPerKwh;
            migrated = true;
            if (_max is { } seeded)
            {
                var from = lowPrice is not null ? "the tariff's low price" : saved.FastNoBatteryPriceLimit?.MaxPerKwh is not null ? "Fast's limit" : "SolarGrid's limit";
                _logger.LogInformation("The price limit is now one value for every mode: {Limit} per kWh, from {From}.", seeded, from);
            }
        }

        migrated |= Seed(ChargeControlMode.FastNoBattery, saved.FastNoBatteryPriceLimit, fastFlag, lowPrice);
        migrated |= Seed(ChargeControlMode.SolarGrid, saved.SolarGridPriceLimit, solarGridFlag, lowPrice);
        if (migrated)
        {
            Save();
        }
    }

    public event Action? Changed;

    public decimal? MaxPerKwh
    {
        get
        {
            lock (_gate)
            {
                return _max;
            }
        }
    }

    public ChargePriceLimit LimitFor(ChargeControlMode mode)
    {
        if (!PriceLimitModes.Has(mode))
        {
            return ChargePriceLimit.Off;
        }

        lock (_gate)
        {
            return new ChargePriceLimit(_on.Contains(mode), _max);
        }
    }

    public bool LowTariffOnlyWithoutPrices(ChargeControlMode mode)
    {
        lock (_gate)
        {
            return _withoutPrices.Contains(mode);
        }
    }

    public PriceLimitSetResult SetMax(decimal? maxPerKwh, string source)
    {
        if (maxPerKwh is { } max && Math.Abs(max) > ChargePriceLimitRules.MaxAbsolutePerKwh)
        {
            return PriceLimitSetResult.RefusedLimitOutOfRange;
        }

        lock (_gate)
        {
            if (maxPerKwh is null && (_on.Count > 0 || TargetHoldsTheValue))
            {
                return PriceLimitSetResult.RefusedInUse;
            }

            if (_max == maxPerKwh)
            {
                return PriceLimitSetResult.Accepted;
            }

            _max = maxPerKwh;
            Save();
        }

        _logger.LogInformation("Price limit set to {Limit} per kWh by {Source}.", maxPerKwh, source);
        Changed?.Invoke();
        return PriceLimitSetResult.Accepted;
    }

    public PriceLimitSetResult SetEnabled(ChargeControlMode mode, bool enabled, string source)
    {
        ThrowUnlessPriceLimitMode(mode);
        decimal? max;
        lock (_gate)
        {
            max = _max;
            var check = ChargePriceLimitRules.Check(new ChargePriceLimit(enabled, max), _tariff.Read());
            if (check != PriceLimitSetResult.Accepted)
            {
                return check;
            }

            _withoutPrices.Remove(mode);
            if (_on.Contains(mode) == enabled)
            {
                return PriceLimitSetResult.Accepted;
            }

            if (enabled)
            {
                _on.Add(mode);
            }
            else
            {
                _on.Remove(mode);
            }

            Save();
        }

        _logger.LogInformation(
            "Price limit for {Mode} turned {State} at {Limit} per kWh by {Source}.", mode, enabled ? "on" : "off", max, source);
        Changed?.Invoke();
        return PriceLimitSetResult.Accepted;
    }

    public PriceLimitSetResult Set(ChargeControlMode mode, ChargePriceLimit limit, string source)
    {
        ArgumentNullException.ThrowIfNull(limit);
        ThrowUnlessPriceLimitMode(mode);

        var check = ChargePriceLimitRules.Check(new ChargePriceLimit(limit.Enabled, limit.MaxPerKwh ?? MaxPerKwh), _tariff.Read());
        if (check != PriceLimitSetResult.Accepted)
        {
            return check;
        }

        if (limit.MaxPerKwh is { } max && SetMax(max, source) is var set && set != PriceLimitSetResult.Accepted)
        {
            return set;
        }

        return SetEnabled(mode, limit.Enabled, source);
    }

    // A running target with its tick on compares with the value at every replan: clearing it would leave the tick on
    // with nothing behind it (the low rate at best, no limit at worst). A finished target's request stays set, so only
    // a running one counts.
    private bool TargetHoldsTheValue =>
        _mode?.Mode == ChargeControlMode.Targeted && _targeted?.Request?.Constraints?.PriceLimit?.Enabled == true;

    private static void ThrowUnlessPriceLimitMode(ChargeControlMode mode)
    {
        if (!PriceLimitModes.Has(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Only Fast and SolarGrid have a price limit of their own.");
        }
    }

    // Under _gate, or from the constructor.
    private void Save()
    {
        var fast = new ChargePriceLimit(_on.Contains(ChargeControlMode.FastNoBattery), _max);
        var solarGrid = new ChargePriceLimit(_on.Contains(ChargeControlMode.SolarGrid), _max);
        _file?.Update(saved => saved with
        {
            PriceLimitPerKwh = _max,
            FastNoBatteryPriceLimit = fast,
            FastNoBatteryLowTariffOnly = fast.Enabled,
            SolarGridPriceLimit = solarGrid,
            SolarGridLowTariffOnly = solarGrid.Enabled,
        });
    }

    // A mode's on/off at start: its saved limit's, else its low-tariff-only flag turned into the limit at the tariff's
    // low price. True when that conversion happened, so the file needs writing.
    private bool Seed(ChargeControlMode mode, ChargePriceLimit? saved, bool lowTariffOnly, decimal? lowPrice)
    {
        if (saved is not null)
        {
            if (saved.Enabled && _max is not null)
            {
                _on.Add(mode);
            }

            return false;
        }

        if (!lowTariffOnly)
        {
            return false;
        }

        if (lowPrice is not null)
        {
            _on.Add(mode);
            _logger.LogInformation("Low tariff only for {Mode} is now its price limit, on.", mode);
        }
        else
        {
            // Saved off, so prices entered later never turn it on by themselves at some later restart: the note says
            // what happened until the owner sets a limit or the next restart.
            _withoutPrices.Add(mode);
            _logger.LogWarning(
                "Low tariff only for {Mode} is now a price limit, but the tariff gives no low price to use (both prices are needed, with import priced by the tariff): the limit is off; set one on Settings.",
                mode);
        }

        return true;
    }
}
