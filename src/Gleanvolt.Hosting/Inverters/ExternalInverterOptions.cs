namespace Gleanvolt.Hosting.Inverters;

/// <summary>
/// The inverter behind its plugin, bound from the <c>"ExternalInverter"</c> section. Nothing here is set by an owner:
/// the timings suit a plugin on the same machine or LAN.
/// </summary>
public sealed class ExternalInverterOptions
{
    public const string SectionName = "ExternalInverter";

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
