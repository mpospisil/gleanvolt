namespace Gleanvolt.Web.Components;

/// <summary>
/// Where each plugin kind is set up on Settings: a section of a tab, which also frames the plugin's own page (#410).
/// Shared by the plugins list and the band for a plugin that needs its owner (#488).
/// </summary>
internal static class ProviderSections
{
    /// <summary>The whole path of <paramref name="kind"/>'s section, fragment included.</summary>
    public static string SettingsPath(string kind) => kind switch
    {
        "tariff" => "/settings/forecast-prices#tariff-editor",
        "solar-forecast" => "/settings/forecast-prices#solcast-editor",
        "vehicle" => "/settings/car#car-editor",
        "weather" => "/settings/forecast-prices#weather-editor",
        "export-price" => "/settings/forecast-prices#export-price-editor",
        "charger" => "/settings#charger-editor",
        _ => "/settings/providers",
    };

    /// <summary>The tab <paramref name="kind"/>'s section is on: <see cref="SettingsPath"/> without its fragment.</summary>
    public static string PathOnly(string kind) => SettingsPath(kind).Split('#')[0];
}
