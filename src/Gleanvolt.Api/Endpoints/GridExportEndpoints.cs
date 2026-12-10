using Gleanvolt.Api.Contracts;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Gleanvolt.Api.Endpoints;

/// <summary>
/// Whether the inverter exports to the grid: read the status, and change what the Grid export page changes -- export
/// control and its dry run, the minimum price and the maximum export power. Nothing more: there is no command to
/// switch export on or off, since export control on is price control.
/// </summary>
internal static class GridExportEndpoints
{
    private const decimal MinimumLimit = 100m;

    private const string Applied =
        "The change is applied at the next poll, within one poll interval. If Gleanvolt is stopped or "
        + "uninstalled while it has export off, the inverter's export limit stays at 0: disable export control "
        + "first and wait for the next poll.";

    internal static void MapGridExport(this IEndpointRouteBuilder api)
    {
        api.MapGet("/grid-export", (GridExportStatusHolder holder) =>
            holder.Current is { } status
                ? Results.Ok(GridExportResponse.From(status))
                : ApiResults.NotPolled())
            .WithName("getGridExport")
            .WithSummary("Grid export control status")
            .WithDescription(
                "Whether export control is enabled (Gleanvolt then switches export by the export price), "
                + "whether export is on and why, the export price now, the minimum price, the maximum export power "
                + "(the inverter's export limit Gleanvolt switches export on to; null until it is saved or read "
                + "from the inverter) and the inverter's export limit as read at the last poll (inverterLimitKw, the "
                + "real register, also while export control is disabled and in dry run). 503 until the first poll "
                + "completes.")
            .Produces<GridExportResponse>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        api.MapPut("/grid-export/settings", (
            GridExportSettingsRequest body,
            HttpContext http,
            IGridExportSettings settings,
            GridExportStatusHolder holder) =>
        {
            if (body.Enabled is null && body.DryRun is null && body.MinimumPricePerKwh is null
                && body.MaximumExportPowerKw is null && body.PriceBasis is null)
            {
                return ApiResults.BadRequest(
                    "Give at least one of enabled, dryRun, minimumPricePerKwh, priceBasis and maximumExportPowerKw.");
            }

            if (body.MinimumPricePerKwh is { } minimum && Math.Abs(minimum) > MinimumLimit)
            {
                return ApiResults.BadRequest(
                    $"minimumPricePerKwh must be between -{MinimumLimit} and {MinimumLimit} per kWh.");
            }

            // A value too large for watts is out of range before anything is applied.
            if (body.MaximumExportPowerKw is { } kw && Math.Abs(kw) > int.MaxValue / 1000m)
            {
                return MaximumOutOfRange(settings);
            }

            var source = http.Source();

            // Switching off first and switching on last, so that one request can switch off and save the maximum,
            // or save the maximum and switch on: the maximum is saved only while export control is off.
            if (body.Enabled is false)
            {
                settings.SetEnabled(false, source);
            }

            if (body.DryRun is { } dryRun)
            {
                settings.SetDryRun(dryRun, source);
            }

            if (body.MinimumPricePerKwh is { } value
                && Refusal(settings.SetMinimum(value, source)) is { } refused)
            {
                return refused;
            }

            if (body.PriceBasis is { } basis
                && Refusal(settings.SetPriceBasis(basis, source)) is { } refusedBasis)
            {
                return refusedBasis;
            }

            if (body.MaximumExportPowerKw is { } maximumKw)
            {
                var result = settings.SetMaximum((int)Math.Round(maximumKw * 1000m, MidpointRounding.AwayFromZero), source);
                if (result == GridExportCommandResult.RefusedOutOfRange)
                {
                    return MaximumOutOfRange(settings);
                }

                if (Refusal(result) is { } refusedMaximum)
                {
                    return refusedMaximum;
                }
            }

            if (body.Enabled is true
                && Refusal(settings.SetEnabled(true, source)) is { } refusedEnable)
            {
                return refusedEnable;
            }

            return Current(holder);
        })
            .WithName("setGridExportSettings")
            .WithSummary("Set up grid export control")
            .WithDescription(
                "The same settings as the Grid export page: enable or disable export control, switch its dry run, "
                + "and set the minimum export price and the maximum export power; a field left out is left as it "
                + "is, and a body with none is 400. Enabled, Gleanvolt switches export by the export price: the "
                + "inverter's export limit is set to 0 while the price is below the minimum or there is no price "
                + "for now, and to the maximum export power at or above it. Enabling needs an export price, a "
                + "grid price plugin or fixed export prices on the tariff (400 without one). Disabling stops that; if Gleanvolt has export off then, the maximum export "
                + "power is written back at the next poll (in dry run it is not written, and the status reports "
                + "reason mayStillBeOff until dry run is off). "
                + "maximumExportPowerKw is the inverter's export limit and can be changed only while export control "
                + "is disabled (409 while it is enabled): it is written to the inverter at the next poll, like "
                + "setting it in the SolaX app. Only dry run stops the write; the value is then kept and written "
                + "once dry run is off. A limit changed in the SolaX app is taken over as the new maximum. It is "
                + "0.1 kW up to the inverter's capacity (Pv:InverterCapacityKw) when set, else 655.35 kW: outside "
                + "that it is 400. "
                + "priceBasis says which export price the minimum is compared with: final (the default) or spot; "
                + "spot is 400 while the tariff prices export itself (fixed). "
                + "The fields are applied in this order: enabled = false, dryRun, the minimum, priceBasis, the maximum, "
                + "enabled = true; so one request can disable and set the maximum, or set the maximum and enable. "
                + "A refused field stops the request, and the fields applied before it are kept. The "
                + "configuration's GridExport:Enabled and GridExport:DryRun only seed the two switches; once set "
                + "here or on the Grid export page, the setting is kept. "
                + Applied)
            .Produces<GridExportResponse>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static IResult MaximumOutOfRange(IGridExportSettings settings) => ApiResults.BadRequest(
        FormattableString.Invariant(
            $"maximumExportPowerKw must be between 0.1 and {settings.MaximumExportWattsLimit / 1000m:0.###} kW."));

    // The status as it stands: the change itself lands at the next poll. Nothing published yet is 204.
    private static IResult Current(GridExportStatusHolder holder) =>
        holder.Current is { } status
            ? Results.Ok(GridExportResponse.From(status))
            : Results.NoContent();

    private static IResult? Refusal(GridExportCommandResult result) => result switch
    {
        GridExportCommandResult.Accepted => null,
        GridExportCommandResult.RefusedNoPriceFeed => ApiResults.BadRequest(
            "Export has no price: pair a grid price plugin, or enter fixed export prices on the tariff."),
        GridExportCommandResult.RefusedWhileEnabled => ApiResults.Conflict(
            "maximumExportPowerKw cannot be changed while export control is enabled: send enabled = false first "
            + "(it may go in the same request)."),
        GridExportCommandResult.RefusedSpotBasisWithFixedExport => ApiResults.BadRequest(
            "priceBasis spot needs a spot export price: the tariff's fixed export prices have none. Use final."),
        _ => ApiResults.BadRequest("The change was refused."),
    };
}
