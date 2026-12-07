using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// The runtime settings of grid export control, which the API, the web UI and MQTT change and the
/// coordinator reads. Each change names its <c>source</c> for the log.
/// </summary>
public interface IGridExportSettings
{
    /// <summary>Who decides whether the inverter exports.</summary>
    GridExportController Controller { get; }

    /// <summary>The lowest export price, per kWh in the site currency, at which export is on under price control.</summary>
    decimal MinimumPricePerKwh { get; }

    /// <summary>The state an API client commanded, or null under <see cref="GridExportController.Api"/> to keep the last one set.</summary>
    bool? ApiCommand { get; }

    /// <summary>
    /// Turns price control on, or, when <paramref name="on"/> is false, moves control to
    /// <see cref="GridExportController.Api"/> and leaves export as price control last set it (possibly off)
    /// until a command or a <see cref="Release"/>.
    /// </summary>
    GridExportCommandResult SetPriceControl(bool on, string source);

    /// <summary>Sets the minimum export price.</summary>
    GridExportCommandResult SetMinimum(decimal perKwh, string source);

    /// <summary>Commands export on or off; refused under price control.</summary>
    GridExportCommandResult Command(bool exportOn, string source);

    /// <summary>
    /// Writes the inverter's original export setting back and stops controlling export
    /// (<see cref="GridExportController.Inverter"/>); refused while price control is on.
    /// </summary>
    GridExportCommandResult Release(string source);
}
