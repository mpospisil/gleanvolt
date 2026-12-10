using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Contracts;

/// <summary>The state of grid export control: whether Gleanvolt switches export by price, and what it decided.</summary>
/// <param name="Enabled">Whether export control is enabled (on the Grid export page or through <c>PUT /grid-export/settings</c>): Gleanvolt then switches export by the export price.</param>
/// <param name="Supported">Whether the inverter supports it.</param>
/// <param name="DryRun">True when decisions are made and reported but nothing is written to the inverter.</param>
/// <param name="PriceFeedConfigured">Whether export has a price source, which export control needs: a paired grid price plugin, or fixed export prices in the tariff.</param>
/// <param name="ExportOn">Whether export is on, or null when unknown or export control is disabled.</param>
/// <param name="Reason">Why export is on or off, or <c>disabled</c> (<c>mayStillBeOff</c> while the limit Gleanvolt set to 0 is not written back yet).</param>
/// <param name="PricePerKwh">The export price now, or null when none covers now. May be negative.</param>
/// <param name="MinimumPricePerKwh">The lowest price at which export is on while export control is enabled.</param>
/// <param name="Currency">ISO 4217 code of the site currency.</param>
/// <param name="Since">When <c>exportOn</c> last changed, or null when not known.</param>
/// <param name="LastWriteError">The last failure to write to the inverter, or null.</param>
/// <param name="Timestamp">When this status was made.</param>
/// <param name="MaximumExportPowerKw">The maximum export power, in kW: the inverter's export limit as saved here or on the Grid export page, or as read from the inverter (a limit changed in the SolaX app is taken over). While export control is enabled Gleanvolt switches export between 0 and this value. Null until it is saved or read from the inverter.</param>
/// <param name="InverterLimitKw">The inverter's real export limit as read at the last poll, in kW, also in dry run (where nothing is written); read also while export control is off. Null when it could not be read.</param>
/// <param name="PriceBasis">Which export price <c>pricePerKwh</c> is and the minimum is compared with: <c>final</c> (what a kWh sold earns) or <c>spot</c>. Fixed export prices are always final.</param>
public sealed record GridExportResponse(
    bool Enabled,
    bool Supported,
    bool DryRun,
    bool PriceFeedConfigured,
    bool? ExportOn,
    GridExportReason Reason,
    decimal? PricePerKwh,
    decimal MinimumPricePerKwh,
    string Currency,
    DateTimeOffset? Since,
    string? LastWriteError,
    DateTimeOffset Timestamp,
    decimal? MaximumExportPowerKw,
    decimal? InverterLimitKw,
    PriceBasis PriceBasis = PriceBasis.Final)
{
    internal static GridExportResponse From(GridExportStatus s) => new(
        s.Enabled, s.Supported, s.DryRun, s.PriceFeedConfigured, s.ExportOn, s.Reason,
        s.PricePerKwh, s.MinimumPricePerKwh, s.Currency, s.Since, s.LastWriteError, s.Timestamp,
        s.MaximumExportWatts / 1000m, s.InverterLimitWatts / 1000m, s.PriceBasis);
}

/// <summary>
/// Changes to grid export control, the same as on the Grid export page: its two switches, the minimum price and the
/// maximum export power. A field left out is left as it is. Each takes effect at the next poll; the configuration's
/// <c>GridExport:Enabled</c>/<c>DryRun</c> only seed the switches.
/// </summary>
/// <param name="MinimumPricePerKwh">The lowest export price, per kWh in the site currency, at which export is on. Between -100 and 100.</param>
/// <param name="Enabled">True to let Gleanvolt switch export by the export price (needs an export price: a grid price plugin, or fixed export prices on the tariff); false stops it, and if export is off then, the maximum export power is written back at the next poll (unless dry run is on).</param>
/// <param name="DryRun">True to decide and report without writing anything to the inverter (a saved maximum export power included), false to write.</param>
/// <param name="MaximumExportPowerKw">The maximum export power, in kW: the inverter's export limit. Only while export control is disabled (409 while it is enabled): it is written to the inverter at the next poll, like setting it in the SolaX app; only dry run stops the write (then it is written once dry run is off). From 0.1 up to the inverter's capacity (<c>Pv:InverterCapacityKw</c>) when it is set, else 655.35.</param>
/// <param name="PriceBasis">Which export price the minimum is compared with: <c>final</c> (the default) or <c>spot</c>. Spot is 400 while the tariff prices export itself (fixed export prices have no spot price).</param>
public sealed record GridExportSettingsRequest(
    decimal? MinimumPricePerKwh = null,
    bool? Enabled = null,
    bool? DryRun = null,
    decimal? MaximumExportPowerKw = null,
    PriceBasis? PriceBasis = null);
