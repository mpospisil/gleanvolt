namespace Gleanvolt.Hosting.Configuration;

/// <summary>
/// Configuration for grid export control. Bound from the <c>"GridExport"</c> section. Like the battery hold,
/// the feature writes to the inverter, so it is off by default and starts as a dry run. Both values only seed
/// the runtime switches in <c>GridExportSettings</c>: once somebody changes one on the Grid export tab or
/// through the API, the kept value wins over this.
/// </summary>
public sealed class GridExportOptions
{
    public const string SectionName = "GridExport";

    /// <summary>The first default of the master switch: while it is off, nothing is written and an API client cannot command export.</summary>
    public bool Enabled { get; init; }

    /// <summary>The first default of dry run: while on (and enabled), the decision is logged but no inverter write is made.</summary>
    public bool DryRun { get; init; } = true;
}
