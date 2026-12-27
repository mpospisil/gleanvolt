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

    /// <summary>The value cleared while a mode has its limit on.</summary>
    RefusedInUse,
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
        ArgumentNullException.ThrowIfNull(tariff);

        // Import is priced from the tariff (fixed), or the tariff adds distribution to the plugin's price (spot):
        // with no tariff neither gives a final price.
        return Check(limit, hasTariff: !tariff.Selects(TariffProviderIds.None));
    }

    /// <summary>The same, for a caller that knows only whether a tariff is selected.</summary>
    public static PriceLimitSetResult Check(ChargePriceLimit limit, bool hasTariff)
    {
        ArgumentNullException.ThrowIfNull(limit);

        // A limit kept while off is the one turning on uses, so it is checked either way.
        if (limit.MaxPerKwh is { } max && Math.Abs(max) > MaxAbsolutePerKwh)
        {
            return PriceLimitSetResult.RefusedLimitOutOfRange;
        }

        if (!limit.Enabled)
        {
            return PriceLimitSetResult.Accepted;
        }

        if (limit.MaxPerKwh is null)
        {
            return PriceLimitSetResult.RefusedNoLimit;
        }

        return hasTariff ? PriceLimitSetResult.Accepted : PriceLimitSetResult.RefusedNoPriceSource;
    }

    /// <summary>
    /// What <i>low tariff only</i> becomes: on, at the tariff's low import price. Null when there is no tariff or no
    /// low price entered, since there is then nothing to compare with.
    /// </summary>
    public static ChargePriceLimit? FromLowTariffOnly(TariffSettings tariff)
    {
        ArgumentNullException.ThrowIfNull(tariff);
        // The one definition of "the low tariff's price" as a limit. Both prices are needed: with one, the tariff prices
        // nothing (PricesIn), and a limit would find no price ever. Under spot import the tariff's prices are only
        // distribution, which the final price always exceeds, so they mean nothing as a limit.
        return !tariff.Selects(TariffProviderIds.None)
            && tariff.ImportPricing == GridPricing.Fixed
            && tariff.PricesIn(string.Empty) is { } prices
                ? new ChargePriceLimit(true, prices.LowPerKwh)
                : null;
    }

    /// <summary>
    /// Whether a Targeted request's limit that is on has something to compare with: its own value, the one every mode
    /// shares, or the tariff's low price. A request without one is refused, not started unlimited (#583).
    /// </summary>
    /// <param name="limit">The request's limit; null for none.</param>
    /// <param name="shared">The value every mode shares; null while none is set.</param>
    /// <param name="lowPrice">The tariff's low price as a limit (<see cref="FromLowTariffOnly"/>); null when it is none.</param>
    public static bool HasSomethingToCompareWith(ChargePriceLimit? limit, decimal? shared, decimal? lowPrice) =>
        limit is not { Enabled: true } || (limit.MaxPerKwh ?? shared ?? lowPrice) is not null;
}
