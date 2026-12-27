namespace Gleanvolt.Core.Models;

/// <summary>
/// <b>Charge only when the price is at or under the limit</b> (the grid-price design, 2026-12-10, as changed before
/// PR 4): a mode that buys from the grid waits through every stretch whose import final price is above
/// <paramref name="MaxPerKwh"/>, or unknown. What <i>low tariff only</i> was is this with the tariff's low price as
/// the limit: low stretches pass, high ones wait.
/// </summary>
/// <param name="Enabled">Whether the limit applies.</param>
/// <param name="MaxPerKwh">The highest import final price charged at, in the site currency; null while none is set.</param>
public sealed record ChargePriceLimit(bool Enabled, decimal? MaxPerKwh)
{
    /// <summary>No limit.</summary>
    public static ChargePriceLimit Off { get; } = new(false, null);

    /// <summary>
    /// Whether this narrows anything: whether it is on. On with nothing to compare with holds every hour back; it must
    /// never read as no limit, or a car told to wait for a cheap price charges at any price (#583).
    /// </summary>
    public bool Applies => Enabled;
}
