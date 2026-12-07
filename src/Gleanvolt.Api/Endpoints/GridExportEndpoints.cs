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
        "The change is applied at the next poll, within one poll interval. Stopping Gleanvolt does not "
        + "restore the inverter's own export setting.";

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
                + "whether export is on and why, the export price now and the minimum price under price "
                + "control. 503 until the first poll completes.")
            .Produces<GridExportResponse>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        api.MapPut("/grid-export/settings", (
            GridExportSettingsRequest body,
            HttpContext http,
            IGridExportSettings settings,
            GridExportStatusHolder holder) =>
        {
            if (body.Enabled is null && body.DryRun is null && body.PriceControl is null && body.MinimumPricePerKwh is null)
            {
                return ApiResults.BadRequest("Give at least one of enabled, dryRun, minimumPricePerKwh and priceControl.");
            }

            if (body.MinimumPricePerKwh is { } minimum && Math.Abs(minimum) > MinimumLimit)
            {
                return ApiResults.BadRequest(
                    $"minimumPricePerKwh must be between -{MinimumLimit} and {MinimumLimit} per kWh.");
            }

            var source = http.Source();

            // The switches first, then the minimum, then price control, so one request can set it all up. The
            // switches are always accepted.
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
                "Enable or disable grid export control, switch its dry run, switch price control on or off and "
                + "set the minimum export price; a field left out is left as it is, and a body with none is 400. "
                + "They are applied in that order (enabled, dryRun, the minimum, priceControl), so one request "
                + "can do all of them. A refused field stops the request with a 400, and the fields "
                + "applied before it are kept. The configuration's GridExport:Enabled and GridExport:DryRun only seed the "
                + "two switches; once set here or on the Grid export tab, the setting is kept. Disabling export "
                + "control while Gleanvolt has export off leaves it off (reason mayStillBeOff): hand export back "
                + "first. "
                + "Switching price control on needs export control enabled and an export price feed (400 "
                + "without either); switching it off is always allowed. It is also refused with 400 once "
                + "Gleanvolt has seen the inverter at an export limit of zero with nothing to restore; before that, "
                + "price control is accepted and the status reports reason inverterAtZero when it would switch "
                + "export on. Switching price control off moves control "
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
            "Writes the inverter's original export setting back and stops Gleanvolt controlling export. "
            + "Refused with 409 while price control is on: switch it off first. Refused with 400 while export "
            + "control is disabled, since nothing would write the original back: enable it first. " + Applied,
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
            "The inverter's export limit is zero, so export cannot be switched on. Raise it on the inverter first."),
        GridExportCommandResult.RefusedNoPriceFeed => ApiResults.BadRequest(
            "Price control needs an export price feed, and none is set up."),
        _ => ApiResults.BadRequest("The change was refused."),
    };
}
