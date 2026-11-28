using Gleanvolt.Core.Interfaces;

namespace Gleanvolt.Core.Models;

/// <summary>
/// The one feed this installation reads its car from, or none (issue #212).
///
/// <para><b>One car, one feed.</b> The feed is the car plugin's (<c>Vehicle:External</c>), or nothing. It is active
/// while a car plugin is remembered: the composition root passes a condition that is evaluated on every read, so
/// choosing or forgetting a plugin in Settings takes effect without a restart. Every surface that quotes the feed's
/// health (the dashboard, the feed band, Health, Home Assistant) is quoting the feed that produced the reading
/// beside it.</para>
/// </summary>
/// <param name="feed">The car plugin's feed, or null when none is available — a supported installation.</param>
/// <param name="isActive">Whether the feed is in use right now; null means always.</param>
public sealed class ConfiguredVehicleFeed(IVehicleUpdateService? feed, Func<bool>? isActive = null)
{
    /// <summary>No feed at all.</summary>
    public static ConfiguredVehicleFeed None { get; } = new(feed: null);

    /// <summary>
    /// The feed while it is active, otherwise null. Evaluated on every read, so it follows the condition live.
    /// </summary>
    public IVehicleUpdateService? Service => isActive is null || isActive() ? feed : null;

    /// <summary>The feed's health, or null when there is no active feed.</summary>
    public VehicleSourceHealth? Health => Service?.Health;
}
