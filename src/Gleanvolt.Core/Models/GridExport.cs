namespace Gleanvolt.Core.Models;

/// <summary>Who decides whether the inverter exports to the grid.</summary>
public enum GridExportController
{
    /// <summary>Gleanvolt leaves the inverter's own export setting alone.</summary>
    Inverter,

    /// <summary>An API client switches export on and off.</summary>
    Api,

    /// <summary>Gleanvolt switches export by the export spot price.</summary>
    Price,
}

/// <summary>Why export is on or off, or why Gleanvolt is not deciding.</summary>
public enum GridExportReason
{
    /// <summary>Gleanvolt is not controlling export.</summary>
    Released,

    /// <summary>An API client commanded the state.</summary>
    ApiCommand,

    /// <summary>No command has been given since start, so the last value written is kept.</summary>
    KeptAsLastSet,

    /// <summary>The export price is at or above the minimum.</summary>
    PriceAtOrAboveMinimum,

    /// <summary>The export price is below the minimum.</summary>
    PriceBelowMinimum,

    /// <summary>No export price covers now, so export is switched off.</summary>
    NoPrice,

    /// <summary>The inverter's export limit is zero, so export cannot be switched on.</summary>
    InverterAtZero,

    /// <summary>Export may still be off from an earlier write that could not be confirmed.</summary>
    MayStillBeOff,
}

/// <summary>What the controller wants export to be right now.</summary>
/// <param name="ExportOn">True to export, false to stop exporting.</param>
/// <param name="Reason">Why.</param>
public sealed record GridExportDecision(bool ExportOn, GridExportReason Reason);

/// <summary>The state of grid export control, as the API, the web UI and MQTT report it.</summary>
/// <param name="Enabled">Whether grid export control is switched on in the settings.</param>
/// <param name="Supported">Whether the inverter supports it.</param>
/// <param name="DryRun">True when decisions are made and reported but nothing is written.</param>
/// <param name="PriceFeedConfigured">Whether an export price feed is set up.</param>
/// <param name="Controller">Who decides.</param>
/// <param name="ExportOn">Whether export is on, or null when unknown or not controlled.</param>
/// <param name="Reason">Why.</param>
/// <param name="PricePerKwh">The export price now, or null when none covers now.</param>
/// <param name="MinimumPricePerKwh">The lowest price at which export is on under price control.</param>
/// <param name="Currency">ISO 4217 code of the site currency.</param>
/// <param name="Since">When <paramref name="ExportOn"/> last changed, or null when not known.</param>
/// <param name="LastWriteError">The last failure to write to the inverter, or null.</param>
/// <param name="Timestamp">When this status was made.</param>
/// <param name="MaximumExportWatts">
/// The export limit, in watts, written when export is switched on; null until set or taken from the inverter.
/// </param>
public sealed record GridExportStatus(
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
    int? MaximumExportWatts = null);

/// <summary>The outcome of a request to change grid export control.</summary>
public enum GridExportCommandResult
{
    /// <summary>Done.</summary>
    Accepted,

    /// <summary>Price control decides, so an API command is refused.</summary>
    RefusedPriceControl,

    /// <summary>Grid export control is not available on this inverter or is switched off.</summary>
    RefusedNotAvailable,

    /// <summary>The inverter's export limit is zero, so export cannot be switched on.</summary>
    RefusedInverterAtZero,

    /// <summary>Price control was asked for but there is no export price feed.</summary>
    RefusedNoPriceFeed,

    /// <summary>The value is outside its allowed range.</summary>
    RefusedOutOfRange,
}
