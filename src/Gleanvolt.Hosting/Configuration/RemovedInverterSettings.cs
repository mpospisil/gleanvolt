using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gleanvolt.Core.Configuration;
using Microsoft.Extensions.Configuration;

namespace Gleanvolt.Hosting.Configuration;

/// <summary>
/// What chose, addressed and tuned a built-in inverter driver until 1.5: <c>Pv:Inverter</c>'s device keys and three
/// of <c>BatteryHold</c>'s. Those drivers are gone and the inverter is behind a plugin, so they are ignored. Not
/// refused, as <see cref="RetiredConfigurationKeys"/> are, for the reason <see cref="RemovedChargerSettings"/> gives:
/// an upgraded installation still has <c>INVERTER_HOST</c> in its <c>.env</c>, which the plugin's container reads, and
/// none of them can point Gleanvolt at the wrong device. Warnings at startup say what replaced them.
/// </summary>
public static class RemovedInverterSettings
{
    /// <summary>The section.</summary>
    public const string Section = "Pv:Inverter";

    // UnmeteredGridPhase is not one: it describes the grid meter's wiring, and Gleanvolt's estimate uses it.
    private static readonly string[] DeviceKeys = ["Driver", "Topology", "Model", "Host", "Port", "UnitId"];

    // The Huawei driver's crash record (#323): the battery's maximum discharging power from before a hold set it to 0.
    private const string HuaweiOriginalKey = "huawei:maxDischargePowerOriginal";

    private const string DefaultStatePath = "data/inverter-state.json";

    /// <summary>Whether <paramref name="key"/> is one of the section's device keys: <c>Pv:Inverter:Host</c>.</summary>
    public static bool IsInverterDeviceKey(string key) =>
        DeviceKeys.Any(name => string.Equals(key, $"{Section}:{name}", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The warnings for <paramref name="configuration"/>, none when nothing removed is set. A model alone is a label,
    /// and the shipped configuration had one. <paramref name="contentRoot"/> resolves a relative state path.
    /// </summary>
    public static IReadOnlyList<string> Warnings(IConfiguration configuration, string contentRoot)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var warnings = new List<string>();
        var inverter = configuration.GetSection(Section);
        var driver = inverter["Driver"]?.Trim() ?? string.Empty;
        var host = inverter["Host"]?.Trim() ?? string.Empty;
        var addressed = new[] { driver, host, inverter["Topology"], inverter["Port"], inverter["UnitId"] }
            .Any(value => !string.IsNullOrWhiteSpace(value));

        if (addressed)
        {
            var ignored = "Pv:Inverter is ignored: Gleanvolt 1.5 has no built-in inverter drivers, and the inverter is "
                + "read and controlled through an inverter plugin. Remove Pv:Inverter's driver, topology, model, host, "
                + "port and unit id (Pv__Inverter__* in .env; one saved on Settings goes with the next save of Settings → "
                + "Installation).";

            warnings.Add(InverterPlugins.Replacing(driver, host) is { } plugin
                ? $"{ignored} The {plugin.Name} inverter plugin ({plugin.Profile}) replaced the built-in driver this "
                    + $"configuration names. Install the {plugin.Name} inverter plugin as your setup guide says (with the "
                    + $"deploy scripts: add {plugin.Profile} to GLEANVOLT_PLUGINS in .env and deploy again); see {plugin.Url}"
                    + (host.Length > 0 ? $"; enter {host} on its page." : ".")
                    + " Until it connects, no mode starts."
                : $"{ignored} Until an inverter plugin connects, no mode starts.");
        }

        var hold = configuration.GetSection(BatteryHoldOptions.SectionName);
        Moved(hold["Duration"], "BatteryHold:Duration", "holdCommandDuration");
        Moved(hold["TargetChangeThresholdWatts"], "BatteryHold:TargetChangeThresholdWatts", "holdRetargetThreshold");

        // Still read, never warned about: it is where the 1.4 Huawei driver kept the original it must put back, and the
        // .deb's unit sets it on every install.
        var statePath = hold["StatePath"];

        var stateFile = Resolve(string.IsNullOrWhiteSpace(statePath) ? DefaultStatePath : statePath, contentRoot);
        if (HuaweiOriginal(stateFile) is { } watts)
        {
            warnings.Add($"A battery hold was still on when Gleanvolt before 1.5 stopped: the Huawei battery's maximum "
                + $"discharge power may still be 0 W. The inverter plugin cannot see what it was, so set the maximum "
                + $"discharge power back to {watts.ToString(CultureInfo.InvariantCulture)} W in the FusionSolar app, "
                + $"then delete the state file, {stateFile}.");
        }

        return warnings;

        void Moved(string? value, string key, string pluginSetting)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                warnings.Add($"{key} is ignored: the hold's tuning is the inverter plugin's now. Set {pluginSetting} on "
                    + "the plugin's page if the default does not suit.");
            }
        }
    }

    private static string Resolve(string path, string contentRoot) =>
        Path.IsPathRooted(path) ? path : Path.Combine(contentRoot, path);

    // The stored original, or null: no file, no original, or a file that cannot be read (said nothing about, as the
    // driver did: a guess is worse than silence, and the battery's setting is visible in the app).
    private static uint? HuaweiOriginal(string path)
    {
        try
        {
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject values)
            {
                return null;
            }

            return values[HuaweiOriginalKey] is JsonValue stored
                && stored.TryGetValue<string>(out var text)
                && uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var watts)
                && watts != 0
                    ? watts
                    : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
