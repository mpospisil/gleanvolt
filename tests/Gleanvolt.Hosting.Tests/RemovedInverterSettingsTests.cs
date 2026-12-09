using Gleanvolt.Hosting.Configuration;
using Microsoft.Extensions.Configuration;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// <c>Pv:Inverter</c>'s device keys and the hold's tuning after the built-in inverter drivers left (1.5): ignored,
/// with a warning that names what replaced them.
/// </summary>
public sealed class RemovedInverterSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("gleanvolt-removed-inverter-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static IConfiguration Configuration(params (string Key, string? Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build();

    [Theory]
    [InlineData("Pv:Inverter:Driver")]
    [InlineData("pv:inverter:topology")]
    [InlineData("Pv:Inverter:Model")]
    [InlineData("Pv:Inverter:Host")]
    [InlineData("PV:INVERTER:PORT")]
    [InlineData("Pv:Inverter:UnitId")]
    public void The_device_keys_are_the_inverters(string key) =>
        Assert.True(RemovedInverterSettings.IsInverterDeviceKey(key));

    [Theory]
    [InlineData("Pv:Inverter:UnmeteredGridPhase")]
    [InlineData("Pv:InverterCapacityKw")]
    [InlineData("Pv:Inverter")]
    public void The_grid_meter_and_the_capacity_are_not(string key) =>
        Assert.False(RemovedInverterSettings.IsInverterDeviceKey(key));

    [Fact]
    public void An_empty_configuration_has_no_warning() =>
        Assert.Empty(RemovedInverterSettings.Warnings(Configuration(), _root));

    [Fact]
    public void A_label_alone_has_no_warning() =>
        Assert.Empty(RemovedInverterSettings.Warnings(
            Configuration(("Pv:Inverter:Model", "SolaX X3-HYB-G4 PRO"), ("Pv:Inverter:UnmeteredGridPhase", "T")), _root));

    [Fact]
    public void An_address_is_ignored_and_the_warning_names_the_solax_plugin()
    {
        var warning = Assert.Single(RemovedInverterSettings.Warnings(Configuration(("Pv:Inverter:Host", "192.168.2.10")), _root));

        Assert.Contains("Pv:Inverter is ignored", warning);
        Assert.Contains("solax-inverter", warning);
        Assert.Contains("GLEANVOLT_PLUGINS", warning);
    }

    [Fact]
    public void The_warning_says_how_to_install_the_plugin_anywhere_not_only_with_the_deploy_scripts()
    {
        // It fires from a .deb's gleanvolt.env or a Windows install too, where GLEANVOLT_PLUGINS means nothing.
        var warning = Assert.Single(RemovedInverterSettings.Warnings(Configuration(("Pv:Inverter:Host", "192.168.2.10")), _root));

        Assert.Contains("Install the SolaX inverter plugin", warning);
        Assert.Contains("with the deploy scripts", warning);
    }

    [Fact]
    public void A_huawei_driver_names_the_huawei_plugin()
    {
        var warning = Assert.Single(RemovedInverterSettings.Warnings(Configuration(("Pv:Inverter:Driver", "huawei")), _root));

        Assert.Contains("huawei-inverter", warning);
    }

    [Theory]
    [InlineData("BatteryHold:Duration", "00:02:00", "holdCommandDuration")]
    [InlineData("BatteryHold:TargetChangeThresholdWatts", "200", "holdRetargetThreshold")]
    public void The_holds_tuning_moved_to_the_plugin(string key, string value, string said)
    {
        var warning = Assert.Single(RemovedInverterSettings.Warnings(Configuration((key, value)), _root));

        Assert.Contains(key, warning);
        Assert.Contains(said, warning);
    }

    [Fact]
    public void The_holds_old_tuning_is_not_bound_so_any_leftover_value_is_ignored()
    {
        // Ignored with a warning, never a binder failure at startup: a value nothing reads must not stop the start.
        var options = Configuration(("BatteryHold:Duration", "a minute"), ("BatteryHold:TargetChangeThresholdWatts", "lots"))
            .GetSection(BatteryHoldOptions.SectionName).Get<BatteryHoldOptions>();

        Assert.NotNull(options);
    }

    [Theory]
    [InlineData("/var/lib/gleanvolt/inverter-state.json")]
    [InlineData("data/inverter-state.json")]
    public void The_state_path_is_still_read_for_the_crash_check_and_draws_no_warning(string path)
    {
        // The .deb's unit sets it on every install: a warning here would fire on every start, and be false.
        Assert.Empty(RemovedInverterSettings.Warnings(Configuration(("BatteryHold:StatePath", path)), _root));
    }

    [Fact]
    public void A_huawei_original_left_by_a_crash_is_said_with_the_value_to_set_back()
    {
        Directory.CreateDirectory(Path.Combine(_root, "data"));
        File.WriteAllText(
            Path.Combine(_root, "data", "inverter-state.json"),
            """{ "huawei:maxDischargePowerOriginal": "5000" }""");

        var warning = Assert.Single(RemovedInverterSettings.Warnings(Configuration(), _root));

        Assert.Contains("5000 W", warning);
        Assert.Contains("set the maximum discharge power back", warning);
        Assert.Contains(Path.Combine(_root, "data", "inverter-state.json"), warning);
    }

    [Fact]
    public void A_state_file_at_the_configured_path_is_read()
    {
        var path = Path.Combine(_root, "held.json");
        File.WriteAllText(path, """{ "huawei:maxDischargePowerOriginal": "3000" }""");

        var warnings = RemovedInverterSettings.Warnings(Configuration(("BatteryHold:StatePath", path)), _root);

        Assert.Contains(warnings, warning => warning.Contains("3000 W", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{ }""")]
    [InlineData("""{ "other": "1" }""")]
    [InlineData("""not json""")]
    public void A_state_file_without_an_original_has_no_warning(string content)
    {
        Directory.CreateDirectory(Path.Combine(_root, "data"));
        File.WriteAllText(Path.Combine(_root, "data", "inverter-state.json"), content);

        Assert.Empty(RemovedInverterSettings.Warnings(Configuration(), _root));
    }
}
