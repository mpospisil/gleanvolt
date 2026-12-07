using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// The runtime settings of grid export control, which the API, the web UI and MQTT change and the
/// coordinator reads. Each change names its <c>source</c> for the log.
/// </summary>
public interface IGridExportSettings
{
    /// <summary>
    /// Whether grid export control is on: while false nothing is written and an API client cannot command export.
    /// Configuration only seeds it; the Grid export tab and the API change it.
    /// </summary>
    bool Enabled { get; }

    /// <summary>Whether decisions are only logged and reported, not written. Configuration only seeds it.</summary>
    bool DryRun { get; }

    /// <summary>Who decides whether the inverter exports.</summary>
    GridExportController Controller { get; }

    /// <summary>The lowest export price, per kWh in the site currency, at which export is on under price control.</summary>
    decimal MinimumPricePerKwh { get; }

    /// <summary>The state an API client commanded, or null under <see cref="GridExportController.Api"/> to keep the last one set.</summary>
    bool? ApiCommand { get; }

    /// <summary>
    /// Turns price control on, or, when <paramref name="on"/> is false, moves control to
    /// <see cref="GridExportController.Api"/> and leaves export as price control last set it (possibly off)
    /// until a command or a <see cref="Release"/>. Switching it on is refused while export control is off
    /// (<see cref="GridExportCommandResult.RefusedNotAvailable"/>); switching it off is always allowed, as the way out
    /// of price control left on.
    /// </summary>
    GridExportCommandResult SetPriceControl(bool on, string source);

    /// <summary>
    /// The export limit, in watts, written when export is switched on. Null until the owner sets it or the first
    /// poll that applies export control takes it from the inverter's own limit.
    /// </summary>
    int? MaximumExportWatts { get; }

    /// <summary>
    /// The highest maximum export power <see cref="SetMaximum"/> accepts now, in watts: the inverter's capacity
    /// (<c>Pv:InverterCapacityKw</c>) when it is set, else 655 350 W. The lowest is 100 W.
    /// </summary>
    int MaximumExportWattsLimit { get; }

    /// <summary>
    /// Sets the maximum export power, from 100 W up to the inverter's capacity (<c>Pv:InverterCapacityKw</c>) when it
    /// is set, else 655 350 W (the register's maximum); outside that it is
    /// <see cref="GridExportCommandResult.RefusedOutOfRange"/>. Allowed while export control is off.
    /// </summary>
    GridExportCommandResult SetMaximum(int watts, string source);

    /// <summary>Sets the minimum export price.</summary>
    GridExportCommandResult SetMinimum(decimal perKwh, string source);

    /// <summary>Switches grid export control on or off; takes effect at the next poll. Always accepted.</summary>
    GridExportCommandResult SetEnabled(bool on, string source);

    /// <summary>Switches dry run on or off; takes effect at the next poll. Always accepted.</summary>
    GridExportCommandResult SetDryRun(bool on, string source);

    /// <summary>Commands export on or off; refused under price control and while export control is off.</summary>
    GridExportCommandResult Command(bool exportOn, string source);

    /// <summary>
    /// Writes the inverter's original export setting back and stops controlling export
    /// (<see cref="GridExportController.Inverter"/>); refused while price control is on and while export control is off.
    /// </summary>
    GridExportCommandResult Release(string source);
}
