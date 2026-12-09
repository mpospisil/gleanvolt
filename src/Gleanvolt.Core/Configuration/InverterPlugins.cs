namespace Gleanvolt.Core.Configuration;

/// <summary>An inverter plugin from gleanvolt-inverters, which replaced a built-in inverter driver in 1.5.</summary>
/// <param name="Name">What the plugin is called, e.g. "SolaX".</param>
/// <param name="Profile">
/// Its name in GLEANVOLT_PLUGINS, its compose profile, its folder and its image: <c>solax-inverter</c>.
/// </param>
public sealed record InverterPlugin(string Name, string Profile)
{
    /// <summary>Where it is described and how it is run: its folder's README in gleanvolt-inverters.</summary>
    public string Url => $"https://github.com/mpospisil/gleanvolt-inverters/tree/main/{Profile}";

    /// <summary>Its image.</summary>
    public string Image => $"ghcr.io/mpospisil/gleanvolt-plugin-{Profile}";
}

/// <summary>
/// The inverter plugins that replaced the built-in inverter drivers, which were removed in 1.5. A configuration still
/// naming one of those drivers, or an inverter address, is ignored, and the log names the plugin that took its place.
/// </summary>
public static class InverterPlugins
{
    /// <summary>Every inverter plugin, in the order the docs list them.</summary>
    public static IReadOnlyList<InverterPlugin> All { get; } =
    [
        new("SolaX", "solax-inverter"),
        new("Huawei", "huawei-inverter"),
    ];

    /// <summary>
    /// The plugin that replaced the built-in driver a pre-1.5 <c>Pv:Inverter</c> ran on, or null when it named none.
    /// An empty <paramref name="driverId"/> with a <paramref name="host"/> was the SolaX driver, the default.
    /// </summary>
    public static InverterPlugin? Replacing(string? driverId, string? host) => driverId?.Trim().ToLowerInvariant() switch
    {
        null or "" => string.IsNullOrWhiteSpace(host) ? null : All[0],
        "solax" => All[0],
        "huawei" => All[1],
        _ => null,
    };
}

/// <summary>
/// Where an installation upgraded from before 1.5 had its inverter, and the plugin that replaced its driver: the
/// wizard shows it as help for the plugin's page. Gleanvolt never sends it to the plugin.
/// </summary>
/// <param name="Host">The old <c>Pv:Inverter:Host</c>.</param>
/// <param name="Plugin">The plugin that replaced the driver <c>Pv:Inverter:Driver</c> named.</param>
public sealed record PreviousInverter(string Host, InverterPlugin Plugin)
{
    /// <summary>The previous inverter, or null when there was no address or the driver was none a plugin replaced.</summary>
    public static PreviousInverter? From(string? driverId, string? host) =>
        !string.IsNullOrWhiteSpace(host) && InverterPlugins.Replacing(driverId, host) is { } plugin
            ? new PreviousInverter(host.Trim(), plugin)
            : null;
}
