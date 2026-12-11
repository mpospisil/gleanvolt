using System.Globalization;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Resources;

namespace Gleanvolt.Web.Components;

/// <summary>
/// The overview's tariff line (issue #265): the rate now, its price, and when it changes —
/// <i>"Low tariff, 2.10 CZK/kWh, until 06:00"</i>. Pure and separate from the page, like
/// <see cref="OverviewNarrative"/>: the wording is the part worth testing.
/// </summary>
public static class TariffNarrative
{
    /// <summary>
    /// The line, or null when there is nothing to say: no tariff selected, which is not news on a page
    /// that is about the car. A selected tariff that cannot answer is news, and comes back as its reason.
    /// </summary>
    /// <param name="timeline">The schedule, or null for no restriction.</param>
    /// <param name="unavailable">Why a selected strategy has no schedule, or null.</param>
    /// <param name="currency">What prices are in.</param>
    /// <param name="now">The instant the line is about.</param>
    /// <param name="zone">The zone times are shown in — the site's, never the browser's.</param>
    /// <param name="providerDisconnected">
    /// True when the windows came from an external provider (#401) that has since disconnected: they
    /// still count, until the last one ends, and the line says so.
    /// </param>
    /// <param name="importPrice">
    /// What a grid kWh costs now, as the grid prices resolve it, or null for no price; when not given, the tariff's own
    /// price. Under spot import the tariff's price is only the distribution, so the page passes the resolved one (#544).
    /// </param>
    public static string? Describe(
        TariffTimeline? timeline, string? unavailable, string currency, DateTimeOffset now, TimeZoneInfo zone,
        bool providerDisconnected = false, Func<decimal?>? importPrice = null)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (timeline?.WindowAt(now) is not { } window)
        {
            return unavailable;
        }

        var parts = new List<string> { window.Rate == TariffRate.Low ? SharedText.LowTariff : SharedText.HighTariff };

        if ((importPrice is null ? timeline.PriceAt(now) : importPrice()) is { } price)
        {
            parts.Add(Units.PricePerKwh(price, currency));
        }

        var line = string.Join(SharedText.ListSeparator, parts);

        line = timeline.NextChangeAfter(now) is { } change ? Localized.Format(SharedText.TariffUntil, line, When(change, now, zone)) : line;

        // Where an external provider's windows came from, and whether it is still there.
        if (timeline.Origin is { } origin)
        {
            line = providerDisconnected && timeline.Windows.Count > 0
                ? Localized.Format(SharedText.TariffFromDisconnected, line, origin.Name, When(timeline.Windows[^1].Window.End, now, zone))
                : Localized.Format(SharedText.TariffFrom, line, origin.Name);
        }

        return line;
    }

    // Today's change by its time alone; a later one with the day, since "until 06:00" said on a
    // Saturday afternoon would be read as tomorrow morning when it may be Monday's.
    private static string When(DateTimeOffset change, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(change, zone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var day = DateOnly.FromDateTime(local.DateTime);
        var time = local.ToString("HH:mm", CultureInfo.CurrentCulture);

        return day == today ? time
            : day == today.AddDays(1) ? Localized.Format(SharedText.TomorrowAt, time)
            : Localized.Format(SharedText.WeekdayAt, local.ToString("dddd", CultureInfo.CurrentCulture), time);
    }
}
