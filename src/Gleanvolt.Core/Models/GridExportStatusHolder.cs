namespace Gleanvolt.Core.Models;

/// <summary>
/// Holds the latest <see cref="GridExportStatus"/> so the API, the web UI and MQTT can report it
/// without being coupled to the coordinator that makes it. Singleton; same shape as
/// <see cref="ChargeControlStatusHolder"/>.
/// </summary>
public sealed class GridExportStatusHolder
{
    private volatile GridExportStatus? _current;

    /// <summary>The most recent status, or null before the first one.</summary>
    public GridExportStatus? Current => _current;

    /// <summary>Raised whenever a new status is set.</summary>
    public event Action<GridExportStatus>? Updated;

    public void Set(GridExportStatus status)
    {
        _current = status;
        Updated?.Invoke(status);
    }
}
