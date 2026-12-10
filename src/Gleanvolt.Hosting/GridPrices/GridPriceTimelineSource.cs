using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;

namespace Gleanvolt.Hosting.GridPrices;

/// <summary>
/// Puts together what <see cref="GridPriceResolver"/> needs for a range. The plugin's slots are read while a direction
/// is priced by it, whether or not a plugin is paired now: stored prices are history, and the Energy page's earnings
/// must survive a plugin being forgotten. Grid export control decides apart that a forgotten plugin is no price. The tariff is taken per local day: from the schedule's timeline for any day it reaches
/// into (today and tomorrow, or part of them), otherwise expanded for that day, so a past day on the Energy page is priced at
/// today's fixed prices on that day's low and high times.
/// </summary>
public sealed class GridPriceTimelineSource(
    IGridPriceStore store,
    ITariffSchedule schedule,
    ITariffEditor editor,
    TimeProvider time,
    ILogger<GridPriceTimelineSource> logger) : IGridPriceTimelineSource
{
    public async Task<GridPriceTimeline> GetAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        if (to <= from)
        {
            return GridPriceTimeline.Empty;
        }

        var settings = editor.Read();
        var slots = await SlotsAsync(settings, from, to, cancellationToken).ConfigureAwait(false);
        return GridPriceResolver.Resolve(slots, TariffOver(from, to), settings, editor.Currency, from, to);
    }

    private async Task<IReadOnlyList<GridPrice>> SlotsAsync(
        TariffSettings settings, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var usesPlugin = settings.ImportPricing == GridPricing.Spot || settings.ExportPricing == GridPricing.Spot;
        if (!usesPlugin)
        {
            return [];
        }

        try
        {
            return await store.GetSlotsAsync(from, to, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("The grid prices could not be read ({Reason}); the plugin's prices are treated as unknown.", ex.Message);
            return [];
        }
    }

    private TariffTimeline? TariffOver(DateTimeOffset from, DateTimeOffset to)
    {
        var zone = time.LocalTimeZone;
        var current = schedule.Timeline;
        var windows = new List<TariffWindow>();
        TariffPrices? prices = current?.Prices;

        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, zone).DateTime);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(to.AddTicks(-1), zone).DateTime);
        for (; day <= last; day = day.AddDays(1))
        {
            var dayStart = Midnight(day, zone);
            var dayEnd = Midnight(day.AddDays(1), zone);
            var overlaps = current?.Windows.Any(window => window.Window.End > dayStart && window.Window.Start < dayEnd) == true;
            var timeline = overlaps ? current : schedule.TimelineFor(day);
            prices ??= timeline?.Prices;

            foreach (var window in timeline?.Windows ?? [])
            {
                var start = window.Window.Start > dayStart ? window.Window.Start : dayStart;
                var end = window.Window.End < dayEnd ? window.Window.End : dayEnd;
                if (end > start)
                {
                    windows.Add(window with { Window = new TimeWindow(start, end) });
                }
            }
        }

        return windows.Count == 0 ? null : new TariffTimeline(windows, prices);
    }

    private static DateTimeOffset Midnight(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }
}
