using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// The runtime settings of grid export control, which the Grid export page and the API change and the
/// coordinator reads. Each change names its <c>source</c> for the log.
/// </summary>
public interface IGridExportSettings
{
    /// <summary>
    /// Whether export control is on: while true Gleanvolt switches export by the export price (0 below the minimum
    /// or with no price for now, the maximum export power at or above it). While false it does not switch export, a
    /// saved maximum is written and a zero Gleanvolt set is written back to the maximum. Configuration only seeds
    /// it; the Grid export page and the API change it.
    /// </summary>
    bool Enabled { get; }

    /// <summary>
    /// Whether decisions and a saved maximum are only logged and reported, not written: the only thing that stops a
    /// write. Configuration only seeds it.
    /// </summary>
    bool DryRun { get; }

    /// <summary>The lowest export price, per kWh in the site currency, at which export is on while export control is on.</summary>
    decimal MinimumPricePerKwh { get; }

    /// <summary>
    /// The maximum export power, in watts: the inverter's export limit. A <see cref="SetMaximum"/> writes it; a
    /// different non-zero limit read from the inverter with no save pending (set in the SolaX app) becomes it.
    /// Export control switches between 0 and this value. Null until saved or read from the inverter.
    /// </summary>
    int? MaximumExportWatts { get; }

    /// <summary>
    /// Whether a saved maximum is still to be written to the inverter (it waits through dry run, and while
    /// Gleanvolt holds export off); kept across a restart.
    /// </summary>
    bool MaximumPending { get; }

    /// <summary>
    /// The highest maximum export power <see cref="SetMaximum"/> accepts now, in watts: the inverter's capacity
    /// (<c>Pv:InverterCapacityKw</c>) when it is set, else 655 350 W. The lowest is 100 W.
    /// </summary>
    int MaximumExportWattsLimit { get; }

    /// <summary>
    /// Saves the maximum export power, from 100 W up to the inverter's capacity (<c>Pv:InverterCapacityKw</c>) when it
    /// is set, else 655 350 W (the register's maximum); outside that it is
    /// <see cref="GridExportCommandResult.RefusedOutOfRange"/>. Only while export control is off: while it is on it is
    /// <see cref="GridExportCommandResult.RefusedWhileEnabled"/>. It is written to the inverter at the next poll,
    /// like setting it in the SolaX app; only dry run stops it. The save is kept across a restart until written.
    /// </summary>
    GridExportCommandResult SetMaximum(int watts, string source);

    /// <summary>Sets the minimum export price.</summary>
    GridExportCommandResult SetMinimum(decimal perKwh, string source);

    /// <summary>Which export price the minimum is compared with: final (the default) or spot.</summary>
    PriceBasis PriceBasis { get; }

    /// <summary>
    /// Sets <see cref="PriceBasis"/>; spot is refused while the tariff prices export itself (fixed), which has no spot price.
    /// </summary>
    GridExportCommandResult SetPriceBasis(PriceBasis basis, string source);

    /// <summary>Whether the tariff prices export itself (fixed export prices), which have no spot price.</summary>
    bool FixedExport { get; }

    /// <summary>
    /// Switches export control on or off; takes effect at the next poll. Switching it on needs an export price, a
    /// paired plugin or fixed export prices on the tariff
    /// (<see cref="GridExportCommandResult.RefusedNoPriceFeed"/> without one); switching it off is always accepted.
    /// </summary>
    GridExportCommandResult SetEnabled(bool on, string source);

    /// <summary>Switches dry run on or off; takes effect at the next poll. Always accepted.</summary>
    GridExportCommandResult SetDryRun(bool on, string source);
}
