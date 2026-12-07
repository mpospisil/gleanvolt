namespace Gleanvolt.Core.Models;

/// <summary>
/// The <c>Pv</c> keys the web UI may edit (issue #204): the installation as <c>/pv-system</c> shows it,
/// and nothing else. Secrets, the charging and battery settings and Home Assistant stay out — they can
/// follow on the same mechanism, but this list is where that decision is made, and the editor refuses
/// a key that is not on it.
///
/// <para>Configuration paths rather than property names, because that is what the overrides file,
/// the environment variables and the source of each value are all keyed by. The charger isn't here: since
/// 1.4 (#445) it is set up on its plugin's own page.</para>
/// </summary>
public static class PvSystemSettingKeys
{
    public const string Id = "Pv:Id";
    public const string Name = "Pv:Name";
    public const string Address = "Pv:Address";
    public const string InstallDate = "Pv:InstallDate";
    public const string Latitude = "Pv:Latitude";
    public const string Longitude = "Pv:Longitude";
    public const string AzimuthDegrees = "Pv:AzimuthDegrees";
    public const string TiltDegrees = "Pv:TiltDegrees";
    public const string CapacityKwp = "Pv:CapacityKwp";
    public const string InverterCapacityKw = "Pv:InverterCapacityKw";
    public const string LossFactor = "Pv:LossFactor";
    public const string InverterDriver = "Pv:Inverter:Driver";
    public const string InverterTopology = "Pv:Inverter:Topology";
    public const string InverterModel = "Pv:Inverter:Model";
    public const string InverterHost = "Pv:Inverter:Host";
    public const string InverterPort = "Pv:Inverter:Port";
    public const string InverterUnitId = "Pv:Inverter:UnitId";
    public const string InverterUnmeteredGridPhase = "Pv:Inverter:UnmeteredGridPhase";

    // Outside the Pv section, but facts about the same installation (#301): where its day begins and
    // ends, and the battery the forecast modes plan around. Setup needs both, and an owner who cannot
    // set them on Settings has nowhere but .env to go.
    public const string TimeZone = "Controller:TimeZone";
    public const string HomeBatteryCapacityKWh = "ChargeControl:Forecast:BatteryCapacityKWh";
    public const string HomeBatteryChargeEfficiency = "ChargeControl:Forecast:ChargeEfficiency";

    // What every price is in, an ISO 4217 code: a site fact like its zone, chosen by the owner and suggested from
    // the zone when unset. It only labels prices; a restart applies it.
    public const string Currency = "Tariff:Currency";

    // Whether Gleanvolt may switch grid export on the inverter, and whether it only decides and logs. Booleans,
    // "true" or "false"; a restart applies them, as it does every key here.
    public const string GridExportEnabled = "GridExport:Enabled";
    public const string GridExportDryRun = "GridExport:DryRun";

    /// <summary>The keys that hold a switch, "true" or "false", rather than text.</summary>
    public static IReadOnlyList<string> Switches { get; } = [GridExportEnabled, GridExportDryRun];

    /// <summary>
    /// The keys outside the <c>Pv</c> section (#301). The resolver does not judge them, so the editor
    /// does.
    /// </summary>
    public static IReadOnlyList<string> Site { get; } = [TimeZone, Currency, HomeBatteryCapacityKWh, HomeBatteryChargeEfficiency];

    /// <summary>Every editable key, in the order the page shows them.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Id, Name, Address, InstallDate,
        Latitude, Longitude, TimeZone, Currency, AzimuthDegrees, TiltDegrees,
        CapacityKwp, InverterCapacityKw, LossFactor,
        HomeBatteryCapacityKWh, HomeBatteryChargeEfficiency,
        InverterDriver, InverterTopology, InverterModel, InverterHost, InverterPort, InverterUnitId, InverterUnmeteredGridPhase,
        GridExportEnabled, GridExportDryRun,
    ];

    /// <summary>Whether <paramref name="key"/> is one the web UI may edit. Case-insensitive, as configuration is.</summary>
    public static bool IsEditable(string key) => All.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The environment variable that sets <paramref name="key"/> — <c>Pv__Inverter__Host</c> for
    /// <c>Pv:Inverter:Host</c> — which is what an operator will look for in <c>.env</c>.
    /// </summary>
    public static string EnvironmentVariable(string key) => key.Replace(":", "__", StringComparison.Ordinal);
}

/// <summary>Every editable key, read afresh, and where the web UI keeps its edits.</summary>
/// <param name="OverridesPath">The absolute path of the overrides file, whether or not it exists yet.</param>
/// <param name="Settings">One entry per key in <see cref="PvSystemSettingKeys.All"/>, in that order.</param>
/// <param name="Unavailable">
/// Why this host cannot take edits at all, or null when it can: the overrides file is not among its
/// configuration sources, so anything written there would never be read.
/// </param>
public sealed record PvSystemSettings(
    string OverridesPath,
    IReadOnlyList<ConfiguredSetting> Settings,
    string? Unavailable = null)
{
    public ConfiguredSetting this[string key] =>
        Settings.First(setting => string.Equals(setting.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The keys whose saved value the running process is not using yet.</summary>
    public IEnumerable<ConfiguredSetting> Pending => Settings.Where(setting => setting.IsPending);
}

/// <summary>
/// Which device an address is supposed to reach: since 1.4 (#445) only the inverter, because the charger is its
/// plugin's to find and reach. Kept as a role so a scan result still says what it found.
/// </summary>
public enum PvDeviceRole
{
    Inverter,
}

/// <summary>
/// What one read against an address found. Advisory only: a charger that is switched off answers
/// nothing and is still the right address.
/// </summary>
/// <param name="Answered">Something replied to the read at all.</param>
/// <param name="Plausible">What replied looks like the device it was meant to be.</param>
/// <param name="Message">What to tell the operator.</param>
/// <param name="MessagePhrase">The same, for the web UI to say in the viewer's language (#290).</param>
public sealed record DeviceProbeResult(bool Answered, bool Plausible, string Message, Phrase? MessagePhrase = null);
