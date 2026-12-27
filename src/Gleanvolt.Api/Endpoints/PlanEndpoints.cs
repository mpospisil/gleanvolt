using Gleanvolt.Api.Contracts;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Gleanvolt.Api.Endpoints;

/// <summary>
/// Quoting a targeted charge without starting one — the endpoint that makes this API worth having for
/// something that reasons rather than something that displays.
/// </summary>
internal static class PlanEndpoints
{
    internal static void MapPlans(this IEndpointRouteBuilder api)
    {
        api.MapPost("/plans/targeted/preview", (
            TargetedChargeRequestBody body,
            ITargetedChargePreview preview,
            IVehicleTelemetry vehicle,
            TargetedChargeRequestLimits limits,
            TimeProvider time,
            ApiHostInfo host,
            IChargePriceLimitSettings priceLimits,
            ITariffEditor tariff) =>
        {
            if (!TargetedRequests.TryCompose(
                    body, vehicle, limits, time, host.VehicleMaxAge, priceLimits, tariff, out var request, out var error))
            {
                return error!;
            }

            // Null when no poll has landed since startup: there is no battery SOC, no house load and no
            // instant to anchor to, and a plan built on zeroes is worse than no plan.
            var plan = preview.Preview(request);
            if (plan is null)
            {
                return ApiResults.NotPolled();
            }

            // What the same energy by the same time would have cost without the hold. Only when a hold
            // was actually planned: with nothing above the rest point the two plans are the same plan.
            var cheapest = request.HoldsTail
                ? preview.Preview(request with { Priority = TargetedChargePriority.Cheapest, TailEnergyWh = 0 })
                : null;

            return Results.Ok(new TargetedPreviewResponse(
                TargetedRequestResponse.From(request),
                TargetedPlanResponse.From(plan),
                cheapest is null ? null : TargetedPlanResponse.From(cheapest),
                EditablePlanBody.From(plan, request.Constraints)));
        })
            .WithName("previewTargetedPlan")
            .WithSummary("Quote a targeted charge without starting it")
            .WithDescription(
                "What would happen if this request were started now: the strategy, the pace the charger "
                + "would have to hold, how much comes from the sun and how much from the grid, when the "
                + "import would run, and — when it cannot be met — how short it falls and the departure "
                + "that would have covered it.\n\n"
                + "Writes to nothing. It sets no request, selects no mode, touches no device and does "
                + "not disturb a plan already running, so it is safe to call repeatedly: 'what does 80% "
                + "by seven cost, and would leaving at eight make it free?' is three calls and no "
                + "hardware writes.\n\n"
                + "Under justInTime the response also carries the same request priced as cheaply as "
                + "possible, so the cost of holding the last stretch back can be read off the difference "
                + "in gridEnergyWh.")
            .Produces<TargetedPreviewResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }
}

/// <summary>
/// Turning the request body into a <see cref="TargetedChargeRequest"/>, in one place, because the
/// preview and the start must never disagree about what is valid — the quote has to be the promise.
/// </summary>
internal static class TargetedRequests
{
    /// <summary>
    /// A started request's price limit value (deprecated in a request), sent with the limit on, becomes the one every mode shares: a request
    /// carries only its on/off now. Called only once the charge has started, so a preview or a refusal sets nothing.
    /// </summary>
    internal static void AdoptPriceLimitValue(TargetedChargeRequestBody body, IChargePriceLimitSettings limits, string source)
    {
        if (body.Editable?.PriceLimit is { Enabled: true, MaxPricePerKwh: { } value })
        {
            limits.SetMax(value, source);
        }
    }

    internal static bool TryCompose(
        TargetedChargeRequestBody body,
        IVehicleTelemetry vehicle,
        TargetedChargeRequestLimits limits,
        TimeProvider time,
        TimeSpan vehicleMaxAge,
        IChargePriceLimitSettings priceLimits,
        ITariffEditor tariff,
        out TargetedChargeRequest request,
        out IResult? error)
    {
        var now = time.GetUtcNow();

        // A limit that is on with none of its own is the one every mode shares, else the tariff's low price, read when
        // the plan is built. With neither there is nothing to compare with, and the request is refused (#583). Taken from
        // the constraints, where sun only has already won over it.
        var constraints = body.Editable?.ToConstraints();
        if (!Gleanvolt.Core.Configuration.ChargePriceLimitRules.HasSomethingToCompareWith(
                constraints?.PriceLimit,
                priceLimits.MaxPerKwh,
                Gleanvolt.Core.Configuration.ChargePriceLimitRules.FromLowTariffOnly(tariff.Read())?.MaxPerKwh))
        {
            request = default!;
            error = ApiResults.BadRequest(
                "editable.priceLimit: no price limit is set, and the tariff has no low price to use instead. "
                + "Set one with PUT /charging/price-limit, or send maxPricePerKwh.");
            return false;
        }

        if (body.Editable?.PriceLimit?.ToLimit() is { } limit
            && Gleanvolt.Core.Configuration.ChargePriceLimitRules.Check(limit, hasTariff: true)
                == Gleanvolt.Core.Configuration.PriceLimitSetResult.RefusedLimitOutOfRange)
        {
            request = default!;
            error = ApiResults.BadRequest(
                $"editable.priceLimit: maxPricePerKwh must be within -{Gleanvolt.Core.Configuration.ChargePriceLimitRules.MaxAbsolutePerKwh} to {Gleanvolt.Core.Configuration.ChargePriceLimitRules.MaxAbsolutePerKwh}.");
            return false;
        }

        // The same factory the web UI's form goes through: the SOC to energy conversion, the
        // just-in-time split, the horizon and the "car is already there" refusal all live there.
        var composed = TargetedChargeRequestFactory.Create(
            departBy: body.DepartBy,
            energyWh: body.EnergyWh,
            targetSocPercent: body.TargetSocPercent,
            priority: body.Priority,
            restSocPercent: body.RestSocPercent,
            vehicleSoc: VehicleSocBasis.From(vehicle.GetCurrentState(), vehicleMaxAge, now),
            limits: limits,
            now: now,
            constraints: constraints);

        if (composed.Request is not { } composedRequest)
        {
            request = default!;
            error = ApiResults.BadRequest(composed.Error!);

            return false;
        }

        // The limits rode in through the factory above, so a plan quoted under them and a charge started
        // under them cannot be built two different ways (#128).
        request = composedRequest;
        error = null;

        return true;
    }
}
