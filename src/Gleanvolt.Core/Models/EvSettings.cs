namespace Gleanvolt.Core.Models;

/// <summary>
/// The keys the Car settings tab may edit (issue #214): what the car is and what it will accept.
/// <see cref="PvSystemSettingKeys"/>'s arrangement, applied to the other side of the cable, and the editor
/// refuses a key that is not on this list for the same reason.
///
/// <para>Which program reads the car is not a setting: a car plugin the owner has accepted is the car's feed
/// (#477, #486), and <c>Vehicle:External:Enabled</c> is ignored.</para>
///
/// <para><b>Out of scope on purpose:</b> a second car (<c>Ev:Vehicles:1</c> and beyond — see
/// <c>EvRules.SupportedVehicleCount</c>) and <c>Vehicle:MaxAge</c>.</para>
/// </summary>
public static class EvSettingKeys
{
    /// <summary>The one car. The index is a constant here, because the page edits one and only one.</summary>
    private const string Vehicle = "Ev:Vehicles:0";

    public const string Id = Vehicle + ":Id";
    public const string Name = Vehicle + ":Name";
    public const string Make = Vehicle + ":Make";
    public const string Model = Vehicle + ":Model";
    public const string BatteryCapacityKWh = Vehicle + ":BatteryCapacityKWh";
    public const string ChargeEfficiency = Vehicle + ":ChargeEfficiency";
    public const string Phases = Vehicle + ":Phases";
    public const string MinChargingCurrentAmps = Vehicle + ":MinChargingCurrentAmps";
    public const string MaxChargingCurrentAmps = Vehicle + ":MaxChargingCurrentAmps";

    /// <summary>The car's own fields, which are worth setting whether or not a car plugin reads it.</summary>
    public static IReadOnlyList<string> Car { get; } =
    [
        Id, Name, Make, Model,
        BatteryCapacityKWh, ChargeEfficiency,
        Phases, MinChargingCurrentAmps, MaxChargingCurrentAmps,
    ];

    /// <summary>Every editable key, in the order the page shows them.</summary>
    public static IReadOnlyList<string> All => Car;

    /// <summary>Whether <paramref name="key"/> is one the web UI may edit. Case-insensitive, as configuration is.</summary>
    public static bool IsEditable(string key) => All.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>The key as <see cref="All"/> spells it, or null when it is not editable.</summary>
    public static string? Canonical(string key) =>
        All.FirstOrDefault(candidate => string.Equals(candidate, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The environment variable that sets <paramref name="key"/> — <c>Ev__Vehicles__0__Phases</c> for
    /// <c>Ev:Vehicles:0:Phases</c> — which is what an operator will look for in <c>.env</c>.
    /// </summary>
    public static string EnvironmentVariable(string key) => key.Replace(":", "__", StringComparison.Ordinal);
}

/// <summary>Every editable key of the car, read afresh.</summary>
/// <param name="OverridesPath">The absolute path of the overrides file, whether or not it exists yet.</param>
/// <param name="Settings">One entry per key in <see cref="EvSettingKeys.All"/>, in that order.</param>
/// <param name="ChargerMinAmps">The installation's floor, shown beside the car's so the narrower-of-the-two rule is visible.</param>
/// <param name="ChargerMaxAmps">The installation's ceiling, for the same reason.</param>
/// <param name="Unavailable">
/// Why this host cannot take edits at all, or null when it can: the overrides file is not among its
/// configuration sources, so anything written there would never be read.
/// </param>
public sealed record EvSettings(
    string OverridesPath,
    IReadOnlyList<ConfiguredSetting> Settings,
    int ChargerMinAmps,
    int ChargerMaxAmps,
    string? Unavailable = null)
{
    public ConfiguredSetting this[string key] =>
        Settings.First(setting => string.Equals(setting.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The keys whose saved value the running process is not using yet.</summary>
    public IEnumerable<ConfiguredSetting> Pending => Settings.Where(setting => setting.IsPending);
}
