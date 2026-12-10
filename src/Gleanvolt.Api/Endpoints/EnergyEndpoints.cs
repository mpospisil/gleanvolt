using Gleanvolt.Api.Contracts;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Api.Endpoints;

/// <summary>
/// The site's energy history: what the roof made, what crossed the meter each way, what the car took
/// and where the home battery sat — for every quarter hour of every day, charging or not.
/// </summary>
internal static class EnergyEndpoints
{
    internal static void MapEnergy(this IEndpointRouteBuilder api)
    {
        api.MapGet("/energy/intervals", async (
            DateTimeOffset? from,
            DateTimeOffset? to,
            IEnergyIntervalStore store,
            IGridPriceTimelineSource prices,
            ILoggerFactory loggers,
            IOptions<ApiOptions> options,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (!ApiResults.TryResolveRange(
                from, to, TimeSpan.FromDays(1), options.Value.MaxQueryRange, time.GetUtcNow(),
                out var start, out var end, out var error))
            {
                return error!;
            }

            try
            {
                var intervals = await store.GetIntervalsAsync(start, end, cancellationToken);
                var slots = await SlotsOrNoneAsync(prices, start, end, loggers, cancellationToken);

                return Results.Ok(new EnergySeriesResponse(
                    start, end, intervals.Count, [.. intervals.Select(i => EnergyIntervalResponse.From(i, slots))]));
            }
            catch (Exception)
            {
                return ApiResults.StoreUnavailable("energy history");
            }
        })
            .WithName("getEnergyIntervals")
            .WithSummary("The energy series at recording resolution")
            .WithDescription(
                "Every recorded window that starts inside [from, to), oldest first — a quarter hour "
                + "each by default. Defaults to the last 24 hours. Read each row's 'coverage' before "
                + "trusting it: a window the service was not running for all of is short by the same "
                + "fraction, and a restart is not the sun going out. Each row carries the export price "
                + "and what its export earned, null where no price covers the whole window. The range is "
                + "bounded; ask for a long history in several calls.")
            .Produces<EnergySeriesResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        api.MapGet("/energy/days/{date}", async (
            DateOnly date,
            IEnergyIntervalStore store,
            IGridPriceTimelineSource prices,
            ILoggerFactory loggers,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            var zone = time.LocalTimeZone;

            // Built from the zone's offset at each end rather than from a fixed 24 hours, so the
            // clocks-change days are the 23 and 25 hours they really are.
            var startLocal = date.ToDateTime(TimeOnly.MinValue);
            var endLocal = startLocal.AddDays(1);
            var start = new DateTimeOffset(startLocal, zone.GetUtcOffset(startLocal));
            var end = new DateTimeOffset(endLocal, zone.GetUtcOffset(endLocal));

            try
            {
                var intervals = await store.GetIntervalsAsync(start, end, cancellationToken);
                var slots = await SlotsOrNoneAsync(prices, start, end, loggers, cancellationToken);

                return Results.Ok(EnergyDayResponse.Aggregate(date, zone.Id, start, end, intervals, slots));
            }
            catch (Exception)
            {
                return ApiResults.StoreUnavailable("energy history");
            }
        })
            .WithName("getEnergyDay")
            .WithSummary("A whole local day, added up")
            .WithDescription(
                "The same columns as an interval, summed over one local day in the site's own zone — "
                + "so 'how was Tuesday?' is one call rather than ninety-six rows to add up. A day with "
                + "nothing recorded comes back with zeroes and an interval count of 0, which is the "
                + "answer, not an error. 'exportEarnings' sums the windows that have an export price; "
                + "'unpricedExportIntervals' counts the exporting windows it had to leave out.")
            .Produces<EnergyDayResponse>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>
    /// The export prices over the range as the owner's pricing makes them (the grid price plugin's, or the tariff's
    /// fixed ones), or none when they cannot be had: the energy figures are still right without prices, so the
    /// request answers and only the export fields are null.
    /// </summary>
    private static async Task<IReadOnlyList<ExportPrice>> SlotsOrNoneAsync(
        IGridPriceTimelineSource prices, DateTimeOffset from, DateTimeOffset to, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        try
        {
            return (await prices.GetAsync(from, to, cancellationToken)).ExportFinal();
        }
        // Only the caller's own cancellation passes: a source that gives up by itself (a timeout inside it) is
        // a failing one like any other, and must not turn the energy answer into a 503.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            loggers.CreateLogger("Gleanvolt.Api.Energy").LogWarning(
                "Could not read the export prices ({Reason}); answering without them.", ex.Message);
            return [];
        }
    }

}
