using Gleanvolt.Api.Contracts;
using Gleanvolt.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Api.Endpoints;

/// <summary>
/// What the grid pays for exported energy, slot by slot: the grid prices' export final price. Deprecated for
/// <see cref="GridPriceEndpoints"/>; kept for one release so a client built on it keeps working.
/// </summary>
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
            if (!PriceRange.TryResolve(from, to, options.Value, time, out var start, out var end, out var error))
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
                "Deprecated: use /grid-prices; removed in the release after 1.5. "
                + "What the grid pays per exported kWh, slot by slot: the export final price the grid-price provider "
                + "published, slots without an export price left out. Every slot that overlaps [from, to), oldest first, tomorrow's once they are out. "
                + "Defaults to today and tomorrow in the site's own zone; 'from' alone runs two days on from it. Prices are per kWh in each slot's "
                + "currency and may be negative. No slots is an empty list: no provider, or nothing "
                + "published for the range yet. The range is bounded; ask for a long history in several calls.")
            .AddOpenApiOperationTransformer((operation, context, cancellationToken) =>
            {
                operation.Deprecated = true;
                return Task.CompletedTask;
            })
            .Produces<ExportPriceSeriesResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }
}
