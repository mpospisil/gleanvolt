using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Contracts;

/// <summary>The state of grid export control: who decides whether the inverter exports, and what it decided.</summary>
/// <param name="Enabled">Whether grid export control is enabled, on the Grid export tab or through <c>PUT /grid-export/settings</c>.</param>
/// <param name="Supported">Whether the inverter supports it.</param>
/// <param name="DryRun">True when decisions are made and reported but nothing is written to the inverter.</param>
/// <param name="PriceFeedConfigured">Whether an export price feed is set up, which price control needs.</param>
/// <param name="Controller">Who decides: <c>inverter</c> (Gleanvolt leaves it alone), <c>api</c> (a client commands it) or <c>price</c> (the export spot price).</param>
/// <param name="ExportOn">Whether export is on, or null when unknown or not controlled.</param>
/// <param name="Reason">Why export is on or off, or why Gleanvolt is not deciding.</param>
/// <param name="PricePerKwh">The export price now, or null when none covers now. May be negative.</param>
/// <param name="MinimumPricePerKwh">The lowest price at which export is on under price control.</param>
/// <param name="Currency">ISO 4217 code of the site currency.</param>
/// <param name="Since">When <c>exportOn</c> last changed, or null when not known.</param>
/// <param name="LastWriteError">The last failure to write to the inverter, or null.</param>
/// <param name="Timestamp">When this status was made.</param>
/// <param name="MaximumExportPowerKw">The maximum export power, in kW: the inverter's export limit as saved here or on the Grid export tab, or as read from the inverter (a limit changed in the SolaX app is taken over). Gleanvolt switches export between 0 and this value. Null until it is saved or read from the inverter.</param>
/// <param name="InverterLimitKw">The inverter's real export limit as read at the last poll, in kW, also in dry run (where nothing is written); read also while export control is off. Null when it could not be read.</param>
public sealed record GridExportResponse(
    bool Enabled,
    bool Supported,
    bool DryRun,
    bool PriceFeedConfigured,
    GridExportController Controller,
    bool? ExportOn,
    GridExportReason Reason,
    decimal? PricePerKwh,
    decimal MinimumPricePerKwh,
    string Currency,
    DateTimeOffset? Since,
    string? LastWriteError,
    DateTimeOffset Timestamp,
    decimal? MaximumExportPowerKw,
    decimal? InverterLimitKw)
{
    internal static GridExportResponse From(GridExportStatus s) => new(
        s.Enabled, s.Supported, s.DryRun, s.PriceFeedConfigured, s.Controller, s.ExportOn, s.Reason,
        s.PricePerKwh, s.MinimumPricePerKwh, s.Currency, s.Since, s.LastWriteError, s.Timestamp,
        s.MaximumExportWatts / 1000m, s.InverterLimitWatts / 1000m);
}

/// <summary>
/// Changes to grid export control: its two switches, the minimum price, the maximum export power and price control. A field left out is left as it is. Each
/// takes effect at the next poll; the configuration's <c>GridExport:Enabled</c>/<c>DryRun</c> only seed the switches.
/// </summary>
/// <param name="PriceControl">True to let the export spot price switch export, false to move control to API clients, leaving export as price control last set it until a command or a release.</param>
/// <param name="MinimumPricePerKwh">The lowest export price, per kWh in the site currency, at which export is on. Between -100 and 100.</param>
/// <param name="Enabled">True to let Gleanvolt switch grid export on the inverter; false stops it switching, and if export is off then, the maximum export power is written back at the next poll (unless dry run is on).</param>
/// <param name="DryRun">True to decide and report without writing anything to the inverter (a saved maximum export power included), false to write.</param>
/// <param name="MaximumExportPowerKw">The maximum export power, in kW: the inverter's export limit. It is written to the inverter at the next poll, like setting it in the SolaX app, whoever controls export and also while export control is disabled; only dry run stops it (then it is written once dry run is off). While Gleanvolt has export off it is written when export is switched on. From 0.1 up to the inverter's capacity (<c>Pv:InverterCapacityKw</c>) when it is set, else 655.35.</param>
public sealed record GridExportSettingsRequest(
    bool? PriceControl,
    decimal? MinimumPricePerKwh,
    bool? Enabled = null,
    bool? DryRun = null,
    decimal? MaximumExportPowerKw = null);
