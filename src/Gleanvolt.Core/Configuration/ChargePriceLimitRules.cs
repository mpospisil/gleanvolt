using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Configuration;

/// <summary>The answer to switching a price limit, or changing one.</summary>
public enum PriceLimitSetResult
{
    /// <summary>Taken.</summary>
    Accepted,

    /// <summary>On, but with no limit.</summary>
    RefusedNoLimit,

    /// <summary>A limit outside −100…100 per kWh.</summary>
    RefusedLimitOutOfRange,

    /// <summary>On with no tariff selected: no import price can ever be known.</summary>
    RefusedNoPriceSource,
}

/// <summary>What a <see cref="ChargePriceLimit"/> needs, shared by the per-mode settings, Targeted requests and the
/// API's and Home Assistant's low-tariff-only aliases.</summary>
public static class ChargePriceLimitRules
{
    /// <summary>The highest limit accepted, and the negative of the lowest: the export minimum's range.</summary>
    public const decimal MaxAbsolutePerKwh = 100m;

    /// <summary>Whether <paramref name="limit"/> can be set while the tariff is <paramref name="tariff"/>. Off always can.</summary>
    public static PriceLimitSetResult Check(ChargePriceLimit limit, TariffSettings tariff)
    {
        ArgumentNullException.ThrowIfNull(limit);
        ArgumentNullException.ThrowIfNull(tariff);
        if (!limit.Enabled)
        {
            return PriceLimitSetResult.Accepted;
        }

        if (limit.MaxPerKwh is not { } max)
        {
            return PriceLimitSetResult.RefusedNoLimit;
        }

        if (Math.Abs(max) > MaxAbsolutePerKwh)
        {
            return PriceLimitSetResult.RefusedLimitOutOfRange;
        }

        // Import is priced from the tariff (fixed), or the tariff adds distribution to the plugin's price (spot):
        // with no tariff neither gives a final price.
        return tariff.Selects(TariffProviderIds.None) ? PriceLimitSetResult.RefusedNoPriceSource : PriceLimitSetResult.Accepted;
    }

    /// <summary>
    /// What <i>low tariff only</i> becomes: on, at the tariff's low import price. Null when there is no tariff or no
    /// low price entered, since there is then nothing to compare with.
    /// </summary>
    public static ChargePriceLimit? FromLowTariffOnly(TariffSettings tariff)
    {
        ArgumentNullException.ThrowIfNull(tariff);
        return !tariff.Selects(TariffProviderIds.None) && tariff.LowPricePerKwh is { } low ? new ChargePriceLimit(true, low) : null;
    }
}
