using Microsoft.Extensions.Configuration;

namespace Gleanvolt.Hosting.Inverters;

/// <summary>
/// The inverter behind a plugin, bound from the <c>"ExternalInverter"</c> section. Only <see cref="UsePlugin"/> is
/// ever set by an owner; the timings suit a plugin on the same machine or LAN.
/// </summary>
public sealed class ExternalInverterOptions
{
    public const string SectionName = "ExternalInverter";

    /// <summary>Whether <paramref name="configuration"/> puts the inverter behind a plugin, read before anything is bound.</summary>
    public static bool UsePluginIn(IConfiguration configuration) =>
        configuration.GetValue<bool>(SectionName + ":" + nameof(UsePlugin));

    /// <summary>
    /// Read and control the inverter through a plugin instead of the built-in driver <c>Pv:Inverter:Driver</c>
    /// names. Off by default while the built-in drivers remain; with it on, Gleanvolt opens no connection to the
    /// inverter itself, and no inverter address is required.
    /// </summary>
    public bool UsePlugin { get; init; }

    /// <summary>How long a read waits for the plugin's answer. One that runs out is an inverter Gleanvolt could not read.</summary>
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a command waits for the plugin's answer. One that runs out failed.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>A reading received this recently is used as it is rather than asked for again. A command since makes it stale.</summary>
    public TimeSpan ReadingMaxAge { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long the inverter may be unreadable before a running mode is suspended.</summary>
    public TimeSpan UnavailableAfter { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Where the device the plugin last described is kept, relative to the content root, so it is known before the plugin reconnects.</summary>
    public string DescriptionPath { get; init; } = "data/inverter-plugin.json";
}
