namespace Gleanvolt.Devices;

/// <summary>Where the controller wants grid export to be.</summary>
public enum ExportTarget
{
    /// <summary>Leave it as it is; read only.</summary>
    Unchanged,

    /// <summary>
    /// Export allowed: a limit of 0 is raised to the maximum given (with none, nothing can be written and the
    /// result says <see cref="ExportControlState.InverterAtZero"/>). A non-zero limit is left as it is: export is
    /// already on, and a value that differs from the maximum is somebody else's (the SolaX app's), not to be fought.
    /// </summary>
    On,

    /// <summary>Export blocked: the limit is written as 0, after the driver marks that it set the zero.</summary>
    Off,

    /// <summary>
    /// Stop controlling: if the driver holds export off (it wrote the 0), the maximum given is written and the
    /// marker cleared, so the inverter is not left at 0. Otherwise read only.
    /// </summary>
    Release,

    /// <summary>
    /// The owner saved a maximum: it is written whatever the limit reads now (0 included), as setting it in the
    /// SolaX app would, and the marker is cleared. Nothing is written when it reads the maximum already.
    /// </summary>
    Maximum,
}

/// <summary>What <see cref="IExportControl.ApplyAsync"/> found and did.</summary>
/// <param name="ExportOn">Whether export is allowed after this call; null when the inverter could not be read.</param>
/// <param name="Wrote">Whether a write was made (in dry-run, would have been made).</param>
/// <param name="InverterAtZero">Export was asked for, but the inverter reads 0 and no maximum was given to write.</param>
/// <param name="Error">What went wrong, when something did; the call does not throw for it.</param>
/// <param name="LimitWatts">
/// The export limit in watts after this call (in dry-run, as simulated); null when the inverter could not be read.
/// </param>
/// <param name="ReadWatts">
/// The export limit in watts as read at the start of this call, before any write (in dry-run, as simulated); null
/// when the inverter could not be read. A value that is neither 0 nor the maximum was set by somebody else.
/// </param>
/// <param name="RegisterWatts">
/// The inverter's real export limit in watts after this call: what the register holds, also in dry-run (where
/// nothing is written, so it is the register as read, not the simulated limit); null when it could not be read.
/// </param>
public sealed record ExportControlState(
    bool? ExportOn, bool Wrote, bool InverterAtZero, string? Error, int? LimitWatts = null, int? ReadWatts = null,
    int? RegisterWatts = null);

/// <summary>
/// Switching grid export on the inverter. The limit is a lasting setting: the driver keeps no original, but marks
/// (persisted) that it set the limit to 0, so that handing back can write the maximum once instead of leaving the
/// inverter at 0.
/// </summary>
public interface IExportControl
{
    /// <summary>
    /// The persisted marker is set: a live write put the limit at 0 and no non-zero limit has been written since.
    /// Dry run does not affect it either way: a simulated switch-off does not set it, a simulated hand-back does
    /// not clear it.
    /// </summary>
    bool HoldsExportOff { get; }

    /// <summary>
    /// Reads the setting and moves it towards <paramref name="target"/>. Writes only on a change. With
    /// <paramref name="dryRun"/> the write is logged and simulated, not made; it is decided per call, because
    /// the owner switches it at runtime. <paramref name="maximumWatts"/> is the limit that
    /// <see cref="ExportTarget.On"/>, <see cref="ExportTarget.Release"/> and <see cref="ExportTarget.Maximum"/>
    /// write; null when none is known.
    /// </summary>
    Task<ExportControlState> ApplyAsync(
        ExportTarget target, bool dryRun, int? maximumWatts, DateTimeOffset now, CancellationToken cancellationToken = default);
}
