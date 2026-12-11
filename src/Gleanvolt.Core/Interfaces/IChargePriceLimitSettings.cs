using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// The owner's <b>price limit</b> (it replaced low tariff only, #274): <b>one value</b> for every mode that buys from
/// the grid, set on Settings, and an on/off per mode. With a mode's limit on, <see cref="ChargeControlMode.FastNoBattery"/>
/// and <see cref="ChargeControlMode.SolarGrid"/> charge only while the import final price is at or under the value,
/// and wait otherwise; a Targeted request carries only its on/off and compares with the same value. One value because
/// three could disagree, and did (2026-12-11). Settable at runtime from the web UI, Home Assistant and the API, and kept
/// across a restart.
/// </summary>
public interface IChargePriceLimitSettings
{
    /// <summary>The value, per kWh in the site currency; null while none is set.</summary>
    decimal? MaxPerKwh { get; }

    /// <summary>Raised after any accepted change, of the value or of a mode's on/off.</summary>
    event Action? Changed;

    /// <summary>The limit for <paramref name="mode"/>: its on/off with the one value; <see cref="ChargePriceLimit.Off"/> for a mode without one.</summary>
    ChargePriceLimit LimitFor(ChargeControlMode mode);

    /// <summary>
    /// Sets the value. Null clears it, refused (<see cref="PriceLimitSetResult.RefusedInUse"/>) while any mode has its
    /// limit on, so no limit is ever on with no value behind it. <paramref name="source"/> names who changed it, for logging.
    /// </summary>
    PriceLimitSetResult SetMax(decimal? maxPerKwh, string source);

    /// <summary>Turns <paramref name="mode"/>'s limit on or off; on needs a value and a tariff.</summary>
    PriceLimitSetResult SetEnabled(ChargeControlMode mode, bool enabled, string source);

    /// <summary>
    /// The per-mode form older callers use: a <paramref name="limit"/> with a value sets the one value, then its on/off
    /// is <paramref name="mode"/>'s. Checked whole first, so a refusal writes nothing.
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
