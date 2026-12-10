using Gleanvolt.Api.Contracts;
using Gleanvolt.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Api.Endpoints;

/// <summary>What grid energy costs and earns, slot by slot, as the grid-price provider published it.</summary>
internal static class GridPriceEndpoints
{
    internal static void MapGridPrices(this IEndpointRouteBuilder api)
    {
        api.MapGet("/grid-prices", async (
            DateTimeOffset? from,
            DateTimeOffset? to,
            IGridPriceStore store,
            IOptions<ApiOptions> options,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (!PriceRange.TryResolve(from, to, options.Value, time, out var start, out var end, out var error))
            {
                return error!;
            }

            try
            {
                var slots = await store.GetSlotsAsync(start, end, cancellationToken);

                return Results.Ok(new GridPriceSeriesResponse(
                    start, end, slots.Count, [.. slots.Select(GridPriceSlotResponse.From)]));
            }
            catch (Exception)
            {
                return ApiResults.StoreUnavailable("grid prices");
            }
        })
            .WithName("getGridPrices")
            .WithSummary("The grid price slots")
            .WithDescription(
                "What a kWh bought from the grid costs and what a kWh sold to it earns, slot by slot, as the "
                + "grid-price provider published it: every slot that overlaps [from, to), oldest first, tomorrow's "
                + "once they are out. Each direction is null when the provider does not price it, and carries the "
                + "spot price (null for history stored before grid prices) and the final price on the owner's "
                + "terms; the import final price is before distribution. Defaults to today and tomorrow in the "
                + "site's own zone; 'from' alone runs two days on from it. Prices are per kWh in the slot's "
                + "currency and may be negative. No slots is an empty list: no provider, or nothing published "
                + "for the range yet. The range is bounded; ask for a long history in several calls.")
            .Produces<GridPriceSeriesResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        api.MapGet("/grid-prices/timeline", async (
            DateTimeOffset? from,
            DateTimeOffset? to,
            IGridPriceTimelineSource prices,
            ITariffEditor tariff,
            IOptions<ApiOptions> options,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (!PriceRange.TryResolve(from, to, options.Value, time, out var start, out var end, out var error))
            {
                return error!;
            }

            var timeline = await prices.GetAsync(start, end, cancellationToken);

            return Results.Ok(new GridPriceTimelineResponse(
                start, end, tariff.Currency, [.. timeline.Slots.Select(ResolvedGridPriceResponse.From)]));
        })
            .WithName("getGridPriceTimeline")
            .WithSummary("The resolved import and export prices")
            .WithDescription(
                "What a kWh bought from the grid costs and what a kWh sold to it earns, as the owner's pricing on the "
                + "tariff makes them: import fixed is the tariff's price; import spot is the grid-price provider's "
                + "price plus the tariff's price as distribution; export fixed is the tariff's export price; export "
                + "spot is the provider's. Each final and spot price is null when not known; a stretch where nothing "
                + "is known is left out. Stretches split wherever a provider slot or a tariff window does. Defaults "
                + "to today and tomorrow in the site's own zone; 'from' alone runs two days on from it. A day outside "
                + "today and tomorrow is priced at today's fixed prices.")
            .Produces<GridPriceTimelineResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
    }
}

/// <summary>The range a price query covers: shared by the grid and export price endpoints.</summary>
internal static class PriceRange
{
    /// <summary>
    /// Today and tomorrow in the site's zone with neither bound; a lone 'from' runs two days on from it (prices look
    /// forward, where the history endpoints' 'to' would default to now and refuse a 'from' in the future).
    /// </summary>
    internal static bool TryResolve(
        DateTimeOffset? from, DateTimeOffset? to, ApiOptions options, TimeProvider time,
        out DateTimeOffset start, out DateTimeOffset end, out IResult? error)
    {
        if (from is null && to is null)
        {
            (start, end) = TodayAndTomorrow(time);
            error = null;
            return true;
        }

        return ApiResults.TryResolveRange(
            from, to ?? from!.Value.AddDays(2), TimeSpan.FromDays(2), options.MaxQueryRange, time.GetUtcNow(),
            out start, out end, out error);
    }

    // Local midnight today to local midnight the day after tomorrow, each from the zone's own offset, so
    // a clocks-change day inside it counts its 23 or 25 hours.
    private static (DateTimeOffset Start, DateTimeOffset End) TodayAndTomorrow(TimeProvider time)
    {
        var zone = time.LocalTimeZone;
        var today = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).Date;
        var afterTomorrow = today.AddDays(2);

        return (new DateTimeOffset(today, zone.GetUtcOffset(today)),
            new DateTimeOffset(afterTomorrow, zone.GetUtcOffset(afterTomorrow)));
    }
}
