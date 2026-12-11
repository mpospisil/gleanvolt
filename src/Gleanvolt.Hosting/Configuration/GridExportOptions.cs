namespace Gleanvolt.Hosting.Configuration;

/// <summary>
/// Configuration for grid export control. Bound from the <c>"GridExport"</c> section. Like the battery hold,
/// the feature writes to the inverter, so it is off by default and starts as a dry run. Both values only seed
/// the runtime switches in <c>GridExportSettings</c>: once somebody changes one on the Grid export page or
/// through the API, the kept value wins over this.
/// </summary>
public sealed class GridExportOptions
{
    public const string SectionName = "GridExport";

    /// <summary>
    /// The first default of the switch: while it is on, Gleanvolt switches export by the export price; while it is
    /// off, it does not switch export, a saved maximum export power is still written, and a zero Gleanvolt set is
    /// written back.
    /// </summary>
    public bool Enabled { get; init; }

    /// <summary>The first default of dry run: while on, every export write (a decision or a saved maximum) is logged, not made.</summary>
    public bool DryRun { get; init; } = true;
}
