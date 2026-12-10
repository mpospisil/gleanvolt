using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// What grid energy costs when (issue #265), from whichever strategy is selected on Settings.
/// Consumers ask for a rate at an instant and when it next changes; which strategy answered is not
/// their business.
/// </summary>
public interface ITariffSchedule
{
    /// <summary>
    /// The low and high stretches from now as far as the selected strategy knows (Table: to the end of
    /// tomorrow), local time, half-open. Null for <i>no tariff restriction</i>, never for <i>always
    /// low</i>: when the selection is <see cref="TariffProviderIds.None"/>, and when the selected
    /// strategy cannot answer, which <see cref="Unavailable"/> then says.
    /// </summary>
    TariffTimeline? Timeline { get; }

    /// <summary>
    /// Why a strategy other than <see cref="TariffProviderIds.None"/> is selected and there is still no
    /// timeline — a strategy this build does not have, one that failed, one with nothing fetched yet —
    /// or null when nothing is wrong.
    /// </summary>
    string? Unavailable { get; }

    /// <summary><see cref="Unavailable"/> for the web UI to say in the viewer's language (#290).</summary>
    Phrase? UnavailablePhrase => null;

    /// <summary>
    /// What every price on the timeline is in, <c>Tariff:Currency</c>: also a window's own price, which
    /// a strategy may set when the owner has entered no shared prices.
    /// </summary>
    string Currency { get; }

    /// <summary>
    /// The selected strategy expanded as if <paramref name="day"/> were today, for a day outside
    /// <see cref="Timeline"/> (a past day on the Energy page): Table expands any day; an external provider answers
    /// what it still holds. Null without a tariff, or when the strategy has nothing for that day. Not cached.
    /// </summary>
    TariffTimeline? TimelineFor(DateOnly day) => null;
}
