namespace Gleanvolt.Core.Models;

/// <summary>Why a price limit holds charging back.</summary>
public enum PriceGateReason
{
    /// <summary>The import price is above the limit.</summary>
    AboveLimit,

    /// <summary>No import price is known for now.</summary>
    NoPrice,

    /// <summary>The limit is on with nothing to compare with: no limit is set, and the tariff has no low price.</summary>
    NoLimit,
}

/// <summary>
/// What a <see cref="ChargePriceLimit"/> says at one instant: whether charging may run, and until when that holds.
/// </summary>
/// <param name="Allowed">Whether the import price now is known and at or under the limit.</param>
/// <param name="NextChange">
/// When that changes: for an allowed instant, where the allowed stretch ends; for a held one, where the next allowed
/// stretch starts. Null when the known prices end first (see <paramref name="KnownUntil"/>) or none is coming.
/// </param>
/// <param name="Reason">Why charging is held back; null when allowed.</param>
/// <param name="PricePerKwh">The import final price now, when known.</param>
/// <param name="LimitPerKwh">The limit; null when it is on with nothing to compare with.</param>
/// <param name="KnownUntil">Where the known prices end, or null with none known.</param>
public sealed record PriceGate(
    bool Allowed,
    DateTimeOffset? NextChange,
    PriceGateReason? Reason,
    decimal? PricePerKwh,
    decimal? LimitPerKwh,
    DateTimeOffset? KnownUntil)
{
    /// <summary>The gate at <paramref name="now"/>, or null when <paramref name="limit"/> does not apply.</summary>
    public static PriceGate? For(ChargePriceLimit limit, GridPriceTimeline prices, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(limit);
        ArgumentNullException.ThrowIfNull(prices);
        if (!limit.Applies)
        {
            return null;
        }

        var knownUntil = prices.Slots.Where(slot => slot.ImportFinal is not null).Select(slot => (DateTimeOffset?)slot.End).Max();
        var current = prices.At(now)?.ImportFinal;
        if (limit.MaxPerKwh is not { } max)
        {
            return new PriceGate(false, null, PriceGateReason.NoLimit, current, null, knownUntil);
        }

        var allowed = AllowedStretches(prices, max);
        var inside = allowed.FirstOrDefault(window => window.Covers(now));

        if (inside is not null)
        {
            return new PriceGate(true, inside.End, null, current, max, knownUntil);
        }

        var next = allowed.FirstOrDefault(window => window.Start > now)?.Start;
        return current is null
            ? new PriceGate(false, next, PriceGateReason.NoPrice, null, max, knownUntil)
            : new PriceGate(false, next, PriceGateReason.AboveLimit, current, max, knownUntil);
    }

    /// <summary>
    /// The stretches of [<paramref name="from"/>, <paramref name="to"/>) where charging must stay idle: above the limit,
    /// or with no known price; all of it when there is no limit to compare with. Empty when <paramref name="limit"/> does not apply.
    /// </summary>
    public static IReadOnlyList<TimeWindow> Forbidden(ChargePriceLimit limit, GridPriceTimeline prices, DateTimeOffset from, DateTimeOffset to)
    {
        ArgumentNullException.ThrowIfNull(limit);
        ArgumentNullException.ThrowIfNull(prices);
        if (!limit.Applies || to <= from)
        {
            return [];
        }

        var forbidden = new List<TimeWindow>();
        var cursor = from;
        foreach (var window in AllowedStretches(prices, limit.MaxPerKwh))
        {
            if (window.End <= cursor || window.Start >= to)
            {
                continue;
            }

            if (window.Start > cursor)
            {
                forbidden.Add(new TimeWindow(cursor, window.Start));
            }

            cursor = window.End;
        }

        if (cursor < to)
        {
            forbidden.Add(new TimeWindow(cursor, to));
        }

        return forbidden;
    }

    // The allowed slots, joined where they touch, in time order. None without a limit to compare with.
    private static List<TimeWindow> AllowedStretches(GridPriceTimeline prices, decimal? max)
    {
        var stretches = new List<TimeWindow>();
        foreach (var slot in prices.Slots.Where(slot => slot.ImportFinal <= max).OrderBy(slot => slot.Start))
        {
            if (stretches.Count > 0 && stretches[^1].End == slot.Start)
            {
                stretches[^1] = stretches[^1] with { End = slot.End };
            }
            else
            {
                stretches.Add(new TimeWindow(slot.Start, slot.End));
            }
        }

        return stretches;
    }
}
