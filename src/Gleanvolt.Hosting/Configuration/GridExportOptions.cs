namespace Gleanvolt.Hosting.Configuration;

/// <summary>
/// Configuration for grid export control. Bound from the <c>"GridExport"</c> section. Like the battery hold,
/// the feature writes to the inverter, so it is off by default and starts as a dry run.
/// </summary>
public sealed class GridExportOptions
{
    public const string SectionName = "GridExport";

    /// <summary>Master switch: while false, nothing is written to the inverter and an API client cannot command export.</summary>
    public bool Enabled { get; init; }

    /// <summary>When true (and <see cref="Enabled"/>), the decision is logged but no inverter write is made.</summary>
    public bool DryRun { get; init; } = true;
}
