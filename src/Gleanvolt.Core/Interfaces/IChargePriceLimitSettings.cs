using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// The owner's <b>price limit</b> for the modes that buy from the grid (it replaced low tariff only, #274): with it on,
/// <see cref="ChargeControlMode.FastNoBattery"/> and <see cref="ChargeControlMode.SolarGrid"/> charge only while the
/// import final price is at or under the limit, and wait otherwise. Seeded from the configured low-tariff-only flags,
/// settable at runtime from the web UI, Home Assistant and the API, and kept across a restart.
/// </summary>
public interface IChargePriceLimitSettings
{
    /// <summary>The limit for <paramref name="mode"/>; <see cref="ChargePriceLimit.Off"/> for a mode without one.</summary>
    ChargePriceLimit LimitFor(ChargeControlMode mode);

    /// <summary>
    /// Sets the limit for <paramref name="mode"/>, one of <see cref="PriceLimitModes.All"/>, after
    /// <see cref="ChargePriceLimitRules.Check"/>. <paramref name="source"/> names who changed it, for logging.
    /// </summary>
    PriceLimitSetResult Set(ChargeControlMode mode, ChargePriceLimit limit, string source);

    /// <summary>
    /// Whether <paramref name="mode"/> had low tariff only on before the upgrade but the tariff has no low price to
    /// turn it into, so the limit is off until the owner enters prices (or sets the limit). Cleared by any set.
    /// </summary>
    bool LowTariffOnlyWithoutPrices(ChargeControlMode mode);
}

/// <summary>The modes that have a price limit, and nothing else does.</summary>
public static class PriceLimitModes
{
    /// <summary>The two modes whose grid share can be bought under a limit.</summary>
    public static IReadOnlyList<ChargeControlMode> All { get; } = [ChargeControlMode.FastNoBattery, ChargeControlMode.SolarGrid];

    /// <summary>Whether <paramref name="mode"/> is one of them.</summary>
    public static bool Has(ChargeControlMode mode) => All.Contains(mode);
}
