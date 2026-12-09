namespace Gleanvolt.Core.Models;

/// <summary>
/// The <c>Pv</c> keys the web UI may edit (issue #204): the installation as <c>/pv-system</c> shows it,
/// and nothing else. Secrets, the charging and battery settings and Home Assistant stay out — they can
/// follow on the same mechanism, but this list is where that decision is made, and the editor refuses
/// a key that is not on it.
///
/// <para>Configuration paths rather than property names, because that is what the overrides file,
/// the environment variables and the source of each value are all keyed by. The charger isn't here: since
/// 1.4 (#445) it is set up on its plugin's own page, and since 1.5 the inverter is too. What stays of
/// <c>Pv:Inverter</c> is the grid meter's blind phase, which Gleanvolt's own estimate uses.</para>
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
        InverterUnmeteredGridPhase,
    ];

    /// <summary>Whether <paramref name="key"/> is one the web UI may edit. Case-insensitive, as configuration is.</summary>
    public static bool IsEditable(string key) => All.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The environment variable that sets <paramref name="key"/> — <c>Pv__Latitude</c> for
    /// <c>Pv:Latitude</c> — which is what an operator will look for in <c>.env</c>.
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

