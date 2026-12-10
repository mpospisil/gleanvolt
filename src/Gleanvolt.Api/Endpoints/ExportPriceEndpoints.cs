using Gleanvolt.Api.Contracts;
using Gleanvolt.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Api.Endpoints;

/// <summary>What the grid pays for exported energy, slot by slot, as the export-price provider published it.</summary>
internal static class ExportPriceEndpoints
{
    internal static void MapExportPrices(this IEndpointRouteBuilder api)
    {
        api.MapGet("/export-prices", async (
            DateTimeOffset? from,
            DateTimeOffset? to,
            IGridPriceStore store,
            IOptions<ApiOptions> options,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            DateTimeOffset start, end;

            if (from is null && to is null)
            {
                (start, end) = TodayAndTomorrow(time);
            }
            // Prices look forward: a lone 'from' runs two days on from it, where the history endpoints'
            // 'to' would default to now and refuse a 'from' in the future.
            else if (!ApiResults.TryResolveRange(
                from, to ?? from!.Value.AddDays(2), TimeSpan.FromDays(2), options.Value.MaxQueryRange, time.GetUtcNow(),
                out start, out end, out var error))
            {
                return error!;
            }

            try
            {
                var slots = await store.GetExportSlotsAsync(start, end, cancellationToken);

                return Results.Ok(new ExportPriceSeriesResponse(
                    start, end, slots.Count, [.. slots.Select(ExportPriceSlotResponse.From)]));
            }
            catch (Exception)
            {
                return ApiResults.StoreUnavailable("export prices");
            }
        })
            .WithName("getExportPrices")
            .WithSummary("The export price slots")
            .WithDescription(
                "What the grid pays per exported kWh, slot by slot, as the export-price provider published "
                + "it: every slot that overlaps [from, to), oldest first, tomorrow's once they are out. "
                + "Defaults to today and tomorrow in the site's own zone; 'from' alone runs two days on from it. Prices are per kWh in each slot's "
                + "currency and may be negative. No slots is an empty list: no provider, or nothing "
                + "published for the range yet. The range is bounded; ask for a long history in several calls.")
            .Produces<ExportPriceSeriesResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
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
