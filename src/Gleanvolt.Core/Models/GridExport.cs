namespace Gleanvolt.Core.Models;

/// <summary>Why export is on or off, or why Gleanvolt is not deciding.</summary>
public enum GridExportReason
{
    /// <summary>Export control is switched off: Gleanvolt does not switch export.</summary>
    Disabled,

    /// <summary>The export price is at or above the minimum.</summary>
    PriceAtOrAboveMinimum,

    /// <summary>The export price is below the minimum.</summary>
    PriceBelowMinimum,

    /// <summary>No export price covers now, so export is switched off.</summary>
    NoPrice,

    /// <summary>The inverter's export limit is zero and no maximum export power is known, so export cannot be switched on.</summary>
    InverterAtZero,

    /// <summary>
    /// Export control is switched off, but the limit Gleanvolt set to 0 has not been written back to the maximum
    /// (dry run is on, or the write failed), so export may still be off.
    /// </summary>
    MayStillBeOff,
}

/// <summary>What price control wants export to be right now.</summary>
/// <param name="ExportOn">True to export, false to stop exporting.</param>
/// <param name="Reason">Why.</param>
public sealed record GridExportDecision(bool ExportOn, GridExportReason Reason);

/// <summary>The state of grid export control, as the API, the web UI and MQTT report it.</summary>
/// <param name="Enabled">Whether grid export control is switched on in the settings.</param>
/// <param name="Supported">Whether the inverter supports it.</param>
/// <param name="DryRun">True when decisions are made and reported but nothing is written.</param>
/// <param name="PriceFeedConfigured">Whether export has a price source, which export control needs: a paired grid price plugin, or fixed export prices in the tariff.</param>
/// <param name="ExportOn">Whether export is on, or null when unknown or export control is switched off.</param>
/// <param name="Reason">Why.</param>
/// <param name="PricePerKwh">The export price now, or null when none covers now.</param>
/// <param name="MinimumPricePerKwh">The lowest price at which export is on while export control is switched on.</param>
/// <param name="PriceBasis">
/// Which export price <paramref name="PricePerKwh"/> is and the minimum is compared with: the final price (what a kWh
/// sold earns) or the spot price. Fixed export prices are always final.
/// </param>
/// <param name="Currency">ISO 4217 code of the site currency.</param>
/// <param name="Since">When <paramref name="ExportOn"/> last changed, or null when not known.</param>
/// <param name="LastWriteError">The last failure to write to the inverter, or null.</param>
/// <param name="Timestamp">When this status was made.</param>
/// <param name="MaximumExportWatts">
/// The maximum export power, in watts: the inverter's export limit as the owner saved it or as it was read; the
/// value written when export is switched on. Null until saved or read from the inverter.
/// </param>
/// <param name="InverterLimitWatts">
/// The inverter's real export limit this poll, in watts: the register, also in dry run (nothing is written then);
/// null when it could not be read.
/// </param>
/// <param name="DryRunLimitWatts">
/// In dry run, the limit Gleanvolt would have set (simulated), in watts; null out of dry run or when not read.
/// </param>
/// <param name="HoldsExportOff">
/// Whether the inverter's export limit is at 0 because Gleanvolt set it there (a live write), and has not been set
/// back since: the tab must stay reachable then, feed or not.
/// </param>
public sealed record GridExportStatus(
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
    int? MaximumExportWatts = null,
    int? InverterLimitWatts = null,
    int? DryRunLimitWatts = null,
    bool HoldsExportOff = false,
    PriceBasis PriceBasis = PriceBasis.Final);

/// <summary>The outcome of a request to change grid export control.</summary>
public enum GridExportCommandResult
{
    /// <summary>Done.</summary>
    Accepted,

    /// <summary>Export control was asked to switch on, but export has no price (no paired grid price plugin, and no fixed export prices).</summary>
    RefusedNoPriceFeed,

    /// <summary>
    /// The maximum export power cannot be changed while export control is switched on: Gleanvolt switches export
    /// between 0 and it then. Switch export control off first.
    /// </summary>
    RefusedWhileEnabled,

    /// <summary>The value is outside its allowed range.</summary>
    RefusedOutOfRange,

    /// <summary>Refused: the spot basis needs a spot export price, and fixed export prices have none.</summary>
    RefusedSpotBasisWithFixedExport,
}
