namespace Gleanvolt.Devices;

/// <summary>Where the controller wants grid export to be.</summary>
public enum ExportTarget
{
    /// <summary>Leave it as it is; read only.</summary>
    Unchanged,

    /// <summary>
    /// Export allowed: the maximum asked for is written, or, with none, the original limit goes back if Gleanvolt
    /// had switched export off.
    /// </summary>
    On,

    /// <summary>Export blocked: the limit is written as 0, after the original is stored.</summary>
    Off,

    /// <summary>Hand the setting back: the original is written and forgotten.</summary>
    Original,
}

/// <summary>What <see cref="IExportControl.ApplyAsync"/> found and did.</summary>
/// <param name="ExportOn">Whether export is allowed after this call; null when the inverter could not be read.</param>
/// <param name="Wrote">Whether a write was made (in dry-run, would have been made).</param>
/// <param name="InverterAtZero">
/// Export was asked for, but the inverter reads 0 and no original is stored: the zero is not Gleanvolt's, so
/// there is nothing to restore.
/// </param>
/// <param name="Error">What went wrong, when something did; the call does not throw for it.</param>
/// <param name="LimitWatts">
/// The export limit in watts after this call (in dry-run, as simulated); null when the inverter could not be read.
/// </param>
/// <param name="OriginalWatts">The inverter's own limit, in watts, that is held to be given back; null when none is held.</param>
public sealed record ExportControlState(
    bool? ExportOn, bool Wrote, bool InverterAtZero, string? Error, int? LimitWatts = null, int? OriginalWatts = null);

/// <summary>
/// Switching grid export on the inverter. The setting is lasting, so the original is stored before it is
/// changed and written back on request.
/// </summary>
public interface IExportControl
{
    /// <summary>
    /// A real original is persisted, i.e. a live write changed the setting and it has not been given back.
    /// Dry run does not affect it either way: a simulated switch-off does not set it, a simulated hand-back
    /// does not clear it.
    /// </summary>
    bool HoldsOriginal { get; }

    /// <summary>
    /// Reads the setting and moves it towards <paramref name="target"/>. Writes only on a change. With
    /// <paramref name="dryRun"/> the write is logged and simulated, not made; it is decided per call, because
    /// the owner switches it at runtime. <paramref name="maximumWatts"/> is the limit <see cref="ExportTarget.On"/>
    /// writes; null writes the original back instead. Other targets ignore it.
    /// </summary>
    Task<ExportControlState> ApplyAsync(
        ExportTarget target, bool dryRun, int? maximumWatts, DateTimeOffset now, CancellationToken cancellationToken = default);
}
