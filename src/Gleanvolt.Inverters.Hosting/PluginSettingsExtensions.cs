namespace Gleanvolt.Inverters;

/// <summary>The inverter's own settings on the shared <see cref="PluginSettings"/>.</summary>
public static class PluginSettingsExtensions
{
    extension(PluginSettings settings)
    {
        /// <summary>The inverter's address: <c>&lt;Section&gt;:Host</c>, or what the page saved.</summary>
        public SavedSetting Address => settings.Get("host");

        /// <summary>The inverter's Modbus unit id: <c>&lt;Section&gt;:UnitId</c>, or what the page saved.</summary>
        public SavedSetting UnitId => settings.Get("unitId");
    }
}
