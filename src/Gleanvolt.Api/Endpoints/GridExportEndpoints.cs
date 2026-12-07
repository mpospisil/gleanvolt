using Gleanvolt.Api.Contracts;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Gleanvolt.Api.Endpoints;

/// <summary>
/// Whether the inverter exports to the grid: read who decides and what was decided, enable export control and
/// its dry run, switch price control, or command export on and off as an API client.
/// </summary>
internal static class GridExportEndpoints
{
    private const decimal MinimumLimit = 100m;

    private const string Applied =
        "The change is applied at the next poll, within one poll interval. If Gleanvolt is stopped or "
        + "uninstalled while it has export off, the inverter's export limit stays at 0.";

    internal static void MapGridExport(this IEndpointRouteBuilder api)
    {
        api.MapGet("/grid-export", (GridExportStatusHolder holder) =>
            holder.Current is { } status
                ? Results.Ok(GridExportResponse.From(status))
                : ApiResults.NotPolled())
            .WithName("getGridExport")
            .WithSummary("Grid export control status")
            .WithDescription(
                "Who decides whether the inverter exports to the grid (controller: inverter, api or price), "
                + "whether export is on and why, the export price now, the minimum price under price "
                + "control, the maximum export power (the inverter's export limit Gleanvolt switches export on to; "
                + "null until it is saved or read from the inverter) and the inverter's export limit as read at "
                + "the last poll (inverterLimitKw, the real register, also while export control is disabled and in dry run). 503 until the "
                + "first poll completes.")
            .Produces<GridExportResponse>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        api.MapPut("/grid-export/settings", (
            GridExportSettingsRequest body,
            HttpContext http,
            IGridExportSettings settings,
            GridExportStatusHolder holder) =>
        {
            if (body.Enabled is null && body.DryRun is null && body.PriceControl is null && body.MinimumPricePerKwh is null
                && body.MaximumExportPowerKw is null)
            {
                return ApiResults.BadRequest(
                    "Give at least one of enabled, dryRun, minimumPricePerKwh, maximumExportPowerKw and priceControl.");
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

            // The switches first, then the minimum, then the maximum, then price control, so one request can set it
            // all up. The switches are always accepted.
            if (body.Enabled is { } enabled)
            {
                settings.SetEnabled(enabled, source);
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

            if (body.PriceControl is { } on
                && Refusal(settings.SetPriceControl(on, source)) is { } refusedControl)
            {
                return refusedControl;
            }

            return Current(holder);
        })
            .WithName("setGridExportSettings")
            .WithSummary("Set up grid export control")
            .WithDescription(
                "Enable or disable grid export control, switch its dry run, set the minimum export price and the "
                + "maximum export power, and switch price control on or off; a field left out is left as it is, and "
                + "a body with none is 400. They are applied in that order (enabled, dryRun, the minimum, the "
                + "maximum, priceControl), so one request can do all of them. A refused field stops the request with a 400, and the fields "
                + "applied before it are kept. The configuration's GridExport:Enabled and GridExport:DryRun only seed the "
                + "two switches; once set here or on the Grid export tab, the setting is kept. Disabling export "
                + "control while Gleanvolt has export off writes the maximum export power back at the next poll; "
                + "in dry run it is not written and the status reports reason mayStillBeOff until dry run is off. "
                + "maximumExportPowerKw is the inverter's export limit: it is written to the inverter at the next "
                + "poll, like setting it in the SolaX app, whoever controls export and also while export control "
                + "is disabled. Only dry run stops the write; the value is then kept and written once dry run is "
                + "off. While Gleanvolt has export off, it is written when export is switched on. Under "
                + "Gleanvolt's control export switches between 0 and this value, and a limit changed in the SolaX "
                + "app is taken over as the new maximum. It is 0.1 kW up to the inverter's capacity "
                + "(Pv:InverterCapacityKw) when set, else 655.35 kW: outside that it is 400. "
                + "Switching price control on needs export control enabled and an export price feed (400 "
                + "without either); switching it off is always allowed. It is also refused with 400 once "
                + "Gleanvolt, switching export on, found the inverter's export limit at 0 with no maximum export "
                + "power known (the status then reports reason inverterAtZero): set maximumExportPowerKw first. "
                + "Switching price control off moves control "
                + "to API clients and leaves export as price control last set it (possibly off) until a client "
                + "sends a command or releases control. "
                + Applied)
            .Produces<GridExportResponse>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        MapCommand(api, "/grid-export/on", "gridExportOn", "Switch grid export on",
            "Commands the inverter to export, as an API client. Refused with 409 while price control is on: "
            + "switch it off first. " + Applied,
            (settings, source) => settings.Command(true, source));

        MapCommand(api, "/grid-export/off", "gridExportOff", "Switch grid export off",
            "Commands the inverter to stop exporting, as an API client. Refused with 409 while price control "
            + "is on: switch it off first. " + Applied,
            (settings, source) => settings.Command(false, source));

        MapCommand(api, "/grid-export/release", "gridExportRelease", "Stop controlling grid export",
            "Stops Gleanvolt controlling export; if it has export off, the maximum export power is written back "
            + "as the inverter's export limit (not in dry run). Refused with 409 while price control is on: switch "
            + "it off first. Refused with 400 while export control is disabled, since it is not controlling then. "
            + Applied,
            (settings, source) => settings.Release(source));
    }

    private static void MapCommand(
        IEndpointRouteBuilder api,
        string route,
        string name,
        string summary,
        string description,
        Func<IGridExportSettings, string, GridExportCommandResult> act) =>
        api.MapPost(route, (HttpContext http, IGridExportSettings settings, GridExportStatusHolder holder) =>
            Refusal(act(settings, http.Source())) ?? Current(holder))
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description)
            .Produces<GridExportResponse>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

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
        GridExportCommandResult.RefusedPriceControl => ApiResults.Conflict(
            "Export is controlled by price; switch price control off first."),
        GridExportCommandResult.RefusedNotAvailable => ApiResults.BadRequest(
            "Grid export control is not available: this inverter does not support it, or export control is switched off."),
        GridExportCommandResult.RefusedInverterAtZero => ApiResults.BadRequest(
            "The inverter's export limit is 0 and no maximum export power is known, so export cannot be switched "
            + "on: set maximumExportPowerKw first."),
        GridExportCommandResult.RefusedNoPriceFeed => ApiResults.BadRequest(
            "Price control needs an export price feed, and none is set up."),
        _ => ApiResults.BadRequest("The change was refused."),
    };
}
