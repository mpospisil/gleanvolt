using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The installation edited from the web UI (issue #204), against real configuration providers: an
/// in-memory stand-in for appsettings.json, real environment variables, and the overrides file on disk.
/// What these guard: the file wins over the environment and loses to the command line, it holds only
/// real differences, a save the startup resolver would refuse writes nothing, and the running values
/// never move.
/// </summary>
public sealed class PvSystemEditorTests : IDisposable
{
    // Environment variables are process-wide, so each test gets a prefix nobody else uses.
    private readonly string _prefix = $"GLEANVOLT_TEST_{Guid.NewGuid():N}_";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gleanvolt-pv-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _variables = [];

    private static readonly Dictionary<string, string?> AppSettings = new()
    {
        ["Pv:Name"] = "Home Roof",
        ["Pv:TiltDegrees"] = "35",
    };

    public PvSystemEditorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var variable in _variables)
        {
            Environment.SetEnvironmentVariable(variable, null);
        }

        Directory.Delete(_root, recursive: true);
    }

    private string OverridesPath => Path.Combine(_root, "data", "pv-system.json");

    private void SetEnvironment(string key, string value)
    {
        var variable = _prefix + PvSystemSettingKeys.EnvironmentVariable(key);
        _variables.Add(variable);
        Environment.SetEnvironmentVariable(variable, value);
    }

    private void WriteFile(params (string Key, string Value)[] values) =>
        PvSystemOverrides.Write(OverridesPath, values.ToDictionary(value => value.Key, value => value.Value));

    // Composed in the host's order: appsettings, environment, [the overrides file], command line.
    private ConfigurationManager Configuration(params string[] commandLine)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(AppSettings);
        configuration.AddEnvironmentVariables(_prefix);

        if (commandLine.Length > 0)
        {
            configuration.AddCommandLine(commandLine);
        }

        configuration.AddPvSystemOverrides(_root);
        return configuration;
    }

    private static PvSystemEditor Editor(IConfiguration configuration) =>
        new(configuration, PvSystemEditor.Snapshot(configuration), NullLogger<PvSystemEditor>.Instance);

    // -- Precedence: where the file sits among the sources.

    [Fact]
    public void The_file_wins_over_the_environment()
    {
        // The case the order exists for: compose sets the site from .env.
        SetEnvironment(PvSystemSettingKeys.TiltDegrees, "25");
        WriteFile((PvSystemSettingKeys.TiltDegrees, "30"));

        var configuration = Configuration();

        Assert.Equal(30, PvSystemResolver.Resolve(configuration).TiltDegrees);
    }

    [Fact]
    public void The_command_line_wins_over_the_file()
    {
        WriteFile((PvSystemSettingKeys.TiltDegrees, "30"));

        var configuration = Configuration("--Pv:TiltDegrees=40");

        Assert.Equal("40", configuration[PvSystemSettingKeys.TiltDegrees]);
    }

    [Fact]
    public void The_file_is_where_the_setting_says()
    {
        var elsewhere = Path.Combine(_root, "var", "lib", "gleanvolt", "pv-system.json");
        PvSystemOverrides.Write(elsewhere, new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "20" });

        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(AppSettings);
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [PvSystemOverrides.PathKey] = elsewhere });

        Assert.Equal(elsewhere, configuration.AddPvSystemOverrides("/opt/gleanvolt"));
        Assert.Equal("20", configuration[PvSystemSettingKeys.TiltDegrees]);
    }

    [Fact]
    public void A_relative_path_is_under_the_content_root()
    {
        var configuration = new ConfigurationManager();

        Assert.Equal(OverridesPath, configuration.AddPvSystemOverrides(_root));
    }

    [Fact]
    public void A_file_that_is_not_json_stops_the_start_naming_itself()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OverridesPath)!);
        File.WriteAllText(OverridesPath, "{ not json");

        var error = Assert.Throws<InvalidOperationException>(() => Configuration());

        Assert.Contains(OverridesPath, error.Message);
    }

    [Fact]
    public void The_startup_line_names_what_the_file_overrode()
    {
        WriteFile((PvSystemSettingKeys.TiltDegrees, "30"));

        var described = PvSystemOverrides.DescribeLoaded(Configuration());

        Assert.Contains(OverridesPath, described);
        Assert.Contains(PvSystemSettingKeys.TiltDegrees, described);
        Assert.Equal(string.Empty, PvSystemOverrides.DescribeLoaded(new ConfigurationManager()));
    }

    // -- Reading: saved against running, and where each value comes from.

    [Fact]
    public void Each_value_says_where_it_comes_from()
    {
        SetEnvironment(PvSystemSettingKeys.Address, "Krásného 12");
        WriteFile((PvSystemSettingKeys.TiltDegrees, "30"));

        var settings = Editor(Configuration()).Read();

        Assert.Equal(SettingSource.WebUi, settings[PvSystemSettingKeys.TiltDegrees].Source);
        Assert.Equal("35", settings[PvSystemSettingKeys.TiltDegrees].Underlying);
        Assert.Equal(SettingSource.Environment, settings[PvSystemSettingKeys.Address].Source);
        Assert.Equal(SettingSource.AppSettings, settings[PvSystemSettingKeys.Name].Source);
        Assert.Equal(SettingSource.Default, settings[PvSystemSettingKeys.Latitude].Source);
        Assert.Equal(OverridesPath, settings.OverridesPath);
        Assert.Null(settings.Unavailable);
    }

    [Fact]
    public void A_save_is_pending_until_the_next_start_and_the_running_value_does_not_move()
    {
        var configuration = Configuration();
        var editor = Editor(configuration);

        Assert.True(editor.Save(new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "30" }).Saved);

        var tilt = editor.Read()[PvSystemSettingKeys.TiltDegrees];
        Assert.Equal("30", tilt.Saved);
        Assert.Equal("35", tilt.Running);
        Assert.True(tilt.IsPending);
        Assert.Equal("35", configuration[PvSystemSettingKeys.TiltDegrees]);

        // And the next start reads it, which is what makes the banner go away.
        var restarted = Editor(Configuration()).Read();
        Assert.Empty(restarted.Pending);
        Assert.Equal("30", restarted[PvSystemSettingKeys.TiltDegrees].Running);
    }

    // -- Saving.

    [Fact]
    public void The_file_holds_only_the_keys_that_were_edited()
    {
        var editor = Editor(Configuration());

        editor.Save(new Dictionary<string, string>
        {
            [PvSystemSettingKeys.TiltDegrees] = "30",
            // Unchanged from appsettings.json: not an edit, so not written.
            [PvSystemSettingKeys.Name] = "Home Roof",
        });

        Assert.Equal(
            new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "30" },
            PvSystemOverrides.Read(OverridesPath));
    }

    [Fact]
    public void A_charger_saved_before_1_4_leaves_the_file_with_the_next_save()
    {
        // #445: Settings no longer edits the charger, so a brand or an address saved there would otherwise stay
        // in the file for good, ignored, with its warning at every start.
        PvSystemOverrides.Write(OverridesPath, new Dictionary<string, string>
        {
            ["Pv:Chargers:0:Driver"] = "goe",
            ["Pv:Chargers:0:Host"] = "192.168.2.6",
            [PvSystemSettingKeys.Name] = "Home",
        });
        var editor = Editor(Configuration());

        Assert.True(editor.Save(new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "30" }).Saved);

        Assert.Equal(
            new Dictionary<string, string> { [PvSystemSettingKeys.Name] = "Home", [PvSystemSettingKeys.TiltDegrees] = "30" },
            PvSystemOverrides.Read(OverridesPath));
    }

    [Fact]
    public void An_inverter_saved_before_1_5_leaves_the_file_with_the_next_save_and_the_grid_meter_stays()
    {
        // 1.5: the inverter's address, driver and topology are its plugin's; its blind phase is the grid meter's.
        PvSystemOverrides.Write(OverridesPath, new Dictionary<string, string>
        {
            ["Pv:Inverter:Host"] = "192.168.2.10",
            ["Pv:Inverter:Driver"] = "huawei",
            ["Pv:Inverter:Topology"] = "emma",
            [PvSystemSettingKeys.InverterUnmeteredGridPhase] = "T",
        });
        var editor = Editor(Configuration());

        Assert.True(editor.Save(new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "30" }).Saved);

        Assert.Equal(
            new Dictionary<string, string> { [PvSystemSettingKeys.InverterUnmeteredGridPhase] = "T", [PvSystemSettingKeys.TiltDegrees] = "30" },
            PvSystemOverrides.Read(OverridesPath));
    }

    [Fact]
    public void An_inverter_address_is_not_editable_any_more()
    {
        var result = Editor(Configuration()).Save(new Dictionary<string, string> { ["Pv:Inverter:Host"] = "192.168.2.10" });

        Assert.False(result.Saved);
        Assert.False(File.Exists(OverridesPath));
    }

    [Fact]
    public void A_save_the_resolver_refuses_writes_nothing_and_says_why()
    {
        var editor = Editor(Configuration());

        var result = editor.Save(new Dictionary<string, string>
        {
            [PvSystemSettingKeys.LossFactor] = "2",
            [PvSystemSettingKeys.InverterUnmeteredGridPhase] = "L4",
        });

        Assert.False(result.Saved);
        Assert.Contains(result.Problems, problem => problem.Contains("Pv:LossFactor", StringComparison.Ordinal));
        Assert.Contains(result.Problems, problem => problem.Contains("Pv:Inverter:UnmeteredGridPhase", StringComparison.Ordinal));
        Assert.False(File.Exists(OverridesPath));
    }

    [Fact]
    public void A_value_that_is_not_a_number_is_refused_rather_than_thrown()
    {
        var result = Editor(Configuration()).Save(
            new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "steep" });

        Assert.False(result.Saved);
        Assert.Contains(result.Problems, problem => problem.Contains("TiltDegrees", StringComparison.Ordinal));
        Assert.False(File.Exists(OverridesPath));
    }

    [Fact]
    public void A_key_outside_the_installation_is_refused()
    {
        var result = Editor(Configuration()).Save(
            new Dictionary<string, string> { ["Solcast:ApiKey"] = "secret" });

        Assert.False(result.Saved);
        Assert.False(File.Exists(OverridesPath));
    }

    // -- Reverting.

    [Fact]
    public void Revert_goes_back_to_the_environment()
    {
        SetEnvironment(PvSystemSettingKeys.Address, "Krásného 12");
        WriteFile((PvSystemSettingKeys.Address, "Krásného 14"), (PvSystemSettingKeys.TiltDegrees, "30"));
        var editor = Editor(Configuration());

        Assert.True(editor.Revert(PvSystemSettingKeys.Address).Saved);

        var address = editor.Read()[PvSystemSettingKeys.Address];
        Assert.Equal("Krásného 12", address.Saved);
        Assert.Equal(SettingSource.Environment, address.Source);
        Assert.True(File.Exists(OverridesPath));
    }

    [Fact]
    public void Reverting_the_last_key_deletes_the_file()
    {
        WriteFile((PvSystemSettingKeys.TiltDegrees, "30"));
        var editor = Editor(Configuration());

        editor.Revert(PvSystemSettingKeys.TiltDegrees);

        Assert.False(File.Exists(OverridesPath));
    }

    [Fact]
    public void Saving_the_underlying_value_takes_the_key_out_of_the_file()
    {
        WriteFile((PvSystemSettingKeys.TiltDegrees, "30"));
        var editor = Editor(Configuration());

        editor.Save(new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "35" });

        Assert.False(File.Exists(OverridesPath));
    }

    // -- A host that does not read the file.

    [Fact]
    public void A_host_without_the_file_among_its_sources_takes_no_edits()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(AppSettings).Build();
        var editor = Editor(configuration);

        Assert.NotNull(editor.Read().Unavailable);
        Assert.False(editor.Save(new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "30" }).Saved);
    }

    // -- The site's keys outside the Pv section: time zone and home battery (#301).

    [Fact]
    public void The_home_battery_and_the_time_zone_are_saved_like_any_other_field()
    {
        var editor = Editor(Configuration());

        var result = editor.Save(new Dictionary<string, string>
        {
            [PvSystemSettingKeys.HomeBatteryCapacityKWh] = "9",
            [PvSystemSettingKeys.HomeBatteryChargeEfficiency] = "0.93",
            [PvSystemSettingKeys.TimeZone] = "Europe/Prague",
        });

        Assert.True(result.Saved, string.Join("; ", result.Problems));

        var stored = PvSystemOverrides.Read(OverridesPath);
        Assert.Equal("9", stored[PvSystemSettingKeys.HomeBatteryCapacityKWh]);
        Assert.Equal("0.93", stored[PvSystemSettingKeys.HomeBatteryChargeEfficiency]);
        Assert.Equal("Europe/Prague", stored[PvSystemSettingKeys.TimeZone]);

        var settings = editor.Read();
        Assert.Equal(SettingSource.WebUi, settings[PvSystemSettingKeys.HomeBatteryCapacityKWh].Source);

        // Read by the next start where the forecast modes read it.
        Assert.Equal(9, Configuration().GetSection("ChargeControl:Forecast").Get<ForecastChargeOptions>()!.BatteryCapacityKWh);
    }

    [Theory]
    [InlineData(PvSystemSettingKeys.HomeBatteryCapacityKWh, "0", "BatteryCapacityKWh")]
    [InlineData(PvSystemSettingKeys.HomeBatteryCapacityKWh, "nine", "BatteryCapacityKWh")]
    [InlineData(PvSystemSettingKeys.HomeBatteryChargeEfficiency, "1.2", "ChargeEfficiency")]
    [InlineData(PvSystemSettingKeys.TimeZone, "Europe/Atlantis", "Europe/Atlantis")]
    [InlineData(PvSystemSettingKeys.Currency, "CKZ", "Tariff:Currency ('CKZ') is not a currency code (ISO 4217, such as EUR or CZK).")]
    public void A_wrong_site_value_is_refused_and_nothing_is_written(string key, string value, string named)
    {
        var result = Editor(Configuration()).Save(new Dictionary<string, string> { [key] = value });

        Assert.False(result.Saved);
        Assert.Contains(result.Problems, problem => problem.Contains(named, StringComparison.Ordinal));
        Assert.False(File.Exists(OverridesPath));
    }

    // A code from outside the page (the environment, which accepted it at startup) is not the page's to judge: it
    // must not block a save of something else.
    [Fact]
    public void A_currency_from_the_environment_does_not_block_other_saves()
    {
        SetEnvironment(PvSystemSettingKeys.Currency, "Kč");

        var result = Editor(Configuration()).Save(new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "30" });

        Assert.True(result.Saved, string.Join("; ", result.Problems));
    }

    [Fact]
    public void The_currency_is_saved_like_the_time_zone()
    {
        var editor = Editor(Configuration());

        var result = editor.Save(new Dictionary<string, string> { [PvSystemSettingKeys.Currency] = "eur" });

        Assert.True(result.Saved, string.Join("; ", result.Problems));
        Assert.Equal("eur", PvSystemOverrides.Read(OverridesPath)[PvSystemSettingKeys.Currency]);
        Assert.Equal("eur", editor.Read()[PvSystemSettingKeys.Currency].Saved);
    }

    [Theory]
    [InlineData("Europe/Prague", "CZK")]
    [InlineData("Europe/Prag", "EUR")]
    [InlineData("Europe/", "EUR")]
    [InlineData("not a zone at all", "EUR")]
    public void The_currency_suggestion_follows_the_zone_and_never_throws(string zone, string expected) =>
        Assert.Equal(expected, Editor(Configuration()).SuggestCurrency(zone));

    [Fact]
    public void Every_currency_icu_knows_is_offered() =>
        Assert.Equal(SiteCurrency.Known, Editor(Configuration()).Currencies);

    [Fact]
    public void Every_zone_the_host_knows_is_offered() =>
        Assert.Equal(SiteTimeZones.Known, Editor(Configuration()).TimeZones);

    [Fact]
    public void Emptying_the_capacity_is_allowed_it_is_what_unset_means()
    {
        WriteFile((PvSystemSettingKeys.HomeBatteryCapacityKWh, "9"));

        var result = Editor(Configuration()).Save(new Dictionary<string, string> { [PvSystemSettingKeys.HomeBatteryCapacityKWh] = "" });

        Assert.True(result.Saved, string.Join("; ", result.Problems));
    }
}

