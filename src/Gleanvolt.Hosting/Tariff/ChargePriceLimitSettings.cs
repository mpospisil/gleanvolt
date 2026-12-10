using Microsoft.Extensions.Options;
using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Resume;

namespace Gleanvolt.Hosting.Tariff;

/// <summary>
/// Thread-safe runtime price limits (see <see cref="IChargePriceLimitSettings"/>). A limit somebody set is kept in
/// <see cref="ChargeSettingsFile"/>; until then a mode follows its low-tariff-only flag, saved by an earlier build or
/// configured, turned into the tariff's low price. Every save also writes the old flag (true while on), so an older
/// build started on the same file keeps waiting through high tariff.
/// </summary>
public sealed class ChargePriceLimitSettings : IChargePriceLimitSettings
{
    private readonly ITariffEditor _tariff;
    private readonly ILogger<ChargePriceLimitSettings> _logger;
    private readonly ChargeSettingsFile? _file;
    private readonly Lock _gate = new();
    private readonly Dictionary<ChargeControlMode, ChargePriceLimit> _limits = [];
    private readonly HashSet<ChargeControlMode> _withoutPrices = [];

    /// <param name="fast">The configured low-tariff-only flag for FastNoBattery, used until somebody sets a limit.</param>
    /// <param name="solarGrid">The configured flag for SolarGrid, likewise.</param>
    /// <param name="tariff">The tariff: its low price is what low tariff only becomes, and it decides whether a limit can be on.</param>
    /// <param name="logger">Where changes are recorded.</param>
    /// <param name="file">Where changes are kept across restarts; null keeps them in memory only.</param>
    public ChargePriceLimitSettings(
        IOptions<FastChargeOptions> fast,
        IOptions<SolarGridChargeOptions> solarGrid,
        ITariffEditor tariff,
        ILogger<ChargePriceLimitSettings> logger,
        ChargeSettingsFile? file = null)
    {
        _tariff = tariff;
        _logger = logger;
        _file = file;
        var saved = file?.Saved ?? new SavedChargeSettings();

        Seed(ChargeControlMode.FastNoBattery, saved.FastNoBatteryPriceLimit, saved.FastNoBatteryLowTariffOnly ?? fast.Value.LowTariffOnly);
        Seed(ChargeControlMode.SolarGrid, saved.SolarGridPriceLimit, saved.SolarGridLowTariffOnly ?? solarGrid.Value.LowTariffOnly);
    }

    public ChargePriceLimit LimitFor(ChargeControlMode mode)
    {
        lock (_gate)
        {
            return _limits.GetValueOrDefault(mode, ChargePriceLimit.Off);
        }
    }

    public bool LowTariffOnlyWithoutPrices(ChargeControlMode mode)
    {
        lock (_gate)
        {
            return _withoutPrices.Contains(mode);
        }
    }

    public PriceLimitSetResult Set(ChargeControlMode mode, ChargePriceLimit limit, string source)
    {
        ArgumentNullException.ThrowIfNull(limit);
        if (!PriceLimitModes.Has(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Only Fast and SolarGrid have a price limit.");
        }

        var check = ChargePriceLimitRules.Check(limit, _tariff.Read());
        if (check != PriceLimitSetResult.Accepted)
        {
            return check;
        }

        lock (_gate)
        {
            _withoutPrices.Remove(mode);
            if (_limits.GetValueOrDefault(mode, ChargePriceLimit.Off) == limit)
            {
                return PriceLimitSetResult.Accepted;
            }

            _limits[mode] = limit;
            Save(mode, limit);
        }

        _logger.LogInformation(
            "Price limit for {Mode} turned {State} at {Limit} per kWh by {Source}.", mode, limit.Enabled ? "on" : "off", limit.MaxPerKwh, source);
        return PriceLimitSetResult.Accepted;
    }

    private void Save(ChargeControlMode mode, ChargePriceLimit limit) =>
        _file?.Update(saved => mode == ChargeControlMode.FastNoBattery
            ? saved with { FastNoBatteryPriceLimit = limit, FastNoBatteryLowTariffOnly = limit.Enabled }
            : saved with { SolarGridPriceLimit = limit, SolarGridLowTariffOnly = limit.Enabled });

    private void Seed(ChargeControlMode mode, ChargePriceLimit? saved, bool lowTariffOnly)
    {
        if (saved is not null)
        {
            _limits[mode] = saved;
            return;
        }

        if (!lowTariffOnly)
        {
            return;
        }

        if (ChargePriceLimitRules.FromLowTariffOnly(_tariff.Read()) is { } limit)
        {
            // Kept as a number from now on: a low price edited later does not move the limit.
            _limits[mode] = limit;
            Save(mode, limit);
            _logger.LogInformation("Low tariff only for {Mode} is now a price limit at the tariff's low price, {Limit} per kWh.", mode, limit.MaxPerKwh);
        }
        else
        {
            // Saved off, so prices entered later never turn it on by themselves at some later restart: the note says
            // what happened until the owner sets a limit or the next restart.
            _limits[mode] = ChargePriceLimit.Off;
            _file?.Update(saved => mode == ChargeControlMode.FastNoBattery
                ? saved with { FastNoBatteryPriceLimit = ChargePriceLimit.Off }
                : saved with { SolarGridPriceLimit = ChargePriceLimit.Off });
            _withoutPrices.Add(mode);
            _logger.LogWarning(
                "Low tariff only for {Mode} is now a price limit, but the tariff gives no low price to use (both prices are needed, with import priced by the tariff): the limit is off; set one on the Charging plan.",
                mode);
        }
    }
}
