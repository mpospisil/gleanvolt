namespace Gleanvolt.Core.Models;

/// <summary>Why Gleanvolt can't read the inverter behind its plugin, if it can't.</summary>
public enum InverterAvailabilityState
{
    /// <summary>It is read: or it has been unreadable for less than the grace period.</summary>
    Available,

    /// <summary>No inverter plugin is connected.</summary>
    NoPlugin,

    /// <summary>Only the owner can fix it: a refused plugin, or one that says it needs them.</summary>
    NeedsOwner,

    /// <summary>The plugin is there but its readings fail.</summary>
    Error,
}

/// <summary>
/// Whether Gleanvolt can read the inverter. Unavailable once reads have failed for the grace period: a running mode
/// is then suspended, no mode starts, and the Overview says why.
/// </summary>
/// <param name="Since">When the reads began to fail, while unavailable.</param>
public sealed record InverterAvailability(
    InverterAvailabilityState State,
    string? Reason = null,
    Phrase? ReasonPhrase = null,
    DateTimeOffset? Since = null)
{
    public static InverterAvailability Ready { get; } = new(InverterAvailabilityState.Available);

    public bool Available => State == InverterAvailabilityState.Available;
}
