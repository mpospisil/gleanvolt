using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;
using Gleanvolt.Web.Resources;
using Gleanvolt.Web.Auth;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The form that edits the installation from /pv-system (issue #204). What it has to get right: it
/// sends only what changed, shows the startup resolver's refusal instead of saving, probes a changed
/// device address before saving, asks before a change that moves topics, and says what is saved but
/// not yet running, and where the restart is.
/// </summary>
public class PvSystemEditorFormTests : BunitContext
{
    private readonly FakePvSystemEditor _editor = new();

    public PvSystemEditorFormTests()
    {
        Services.AddSingleton<IPvSystemEditor>(_editor);

        // A login, which is what makes the form editable at all.
        Services.AddSingleton(Options.Create(new WebOptions { PasswordHash = "hash" }));
        Services.AddSingleton(new WebPasswordState("hash"));
    }

    private static string Field(string key) => "#pv-" + key.Replace(':', '-');

    // The guide the unmetered-phase tip links to lives in the repository, not in the app.
    private static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Gleanvolt.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Gleanvolt.slnx not found above " + AppContext.BaseDirectory);
    }

    // -- Advanced (2026-11-27): the expert fields folded on Settings, never in the wizard.

    private static readonly string[] AdvancedKeys =
    [
        PvSystemSettingKeys.Id, PvSystemSettingKeys.InstallDate, PvSystemSettingKeys.LossFactor,
        PvSystemSettingKeys.HomeBatteryChargeEfficiency, PvSystemSettingKeys.InverterUnmeteredGridPhase,
    ];

    [Fact]
    public void Advanced_fields_are_folded_on_settings()
    {
        var form = Render<PvSystemEditorForm>();

        var advanced = form.Find("#pv-advanced");
        Assert.Equal("details", advanced.TagName, ignoreCase: true);
        Assert.False(advanced.HasAttribute("open"));
        foreach (var key in AdvancedKeys)
        {
            Assert.NotNull(advanced.QuerySelector(Field(key)));
        }

        Assert.Null(advanced.QuerySelector(Field(PvSystemSettingKeys.Name)));
        Assert.Null(advanced.QuerySelector(Field(PvSystemSettingKeys.InverterHost)));
        Assert.Single(form.FindAll(Field(PvSystemSettingKeys.Id)));
    }

    [Fact]
    public void A_pending_advanced_field_opens_the_fold()
    {
        _editor.Stored[PvSystemSettingKeys.LossFactor] = "0.85";

        Assert.True(Render<PvSystemEditorForm>().Find("#pv-advanced").HasAttribute("open"));
    }

    [Fact]
    public void Once_open_the_fold_stays_open_while_the_owner_works_in_it()
    {
        // Reverting the pending field that opened it must not snap it shut under the cursor.
        _editor.Stored[PvSystemSettingKeys.LossFactor] = "0.85";
        var form = Render<PvSystemEditorForm>();

        form.Find("#pv-advanced .revert").Click();

        Assert.True(form.Find("#pv-advanced").HasAttribute("open"));
    }

    [Fact]
    public void A_refused_save_opens_the_fold()
    {
        _editor.Refuse = ["The loss factor must be between 0 and 1."];
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.Name)).Input("Other roof");
        form.Find("#pv-save").Click();

        Assert.True(form.Find("#pv-advanced").HasAttribute("open"));
    }

    [Fact]
    public void The_wizard_has_no_fold()
    {
        var form = Render<PvSystemEditorForm>(parameters => parameters
            .Add(f => f.Sections, [PvEditorSection.Identity, PvEditorSection.Capacity]));

        Assert.Empty(form.FindAll("#pv-advanced"));
        Assert.NotNull(form.Find(Field(PvSystemSettingKeys.Id)));
        Assert.NotNull(form.Find(Field(PvSystemSettingKeys.LossFactor)));
    }

    [Fact]
    public void Says_where_each_value_comes_from()
    {
        _editor.Stored[PvSystemSettingKeys.TiltDegrees] = "30";

        var form = Render<PvSystemEditorForm>();

        // In the (i) beside each label (#255), where the line under the box used to be.
        var tilt = form.Find(Field(PvSystemSettingKeys.TiltDegrees)).ParentElement!;
        Assert.Contains("comes from this page", tilt.QuerySelector(".info-pop")!.TextContent);
        Assert.Contains("Revert to 35", tilt.QuerySelector(".revert")!.TextContent);

        var host = form.Find(Field(PvSystemSettingKeys.InverterHost)).ParentElement!;
        Assert.Contains("comes from the environment file", host.QuerySelector(".info-pop")!.TextContent);
        Assert.Null(host.QuerySelector(".revert"));
    }

    [Fact]
    public void Every_field_says_what_it_means_before_where_it_comes_from()
    {
        // A driver reached two ways, so the topology field is on the page too.
        _editor.Running[PvSystemSettingKeys.InverterDriver] = "acme";
        var form = Render<PvSystemEditorForm>();

        foreach (var key in PvSystemSettingKeys.All)
        {
            var tip = form.Find(Field(key)).ParentElement!.QuerySelectorAll(".info-pop p");
            Assert.True(tip.Length == 3, $"{key}: expected a meaning and two lines of source, got {tip.Length} paragraphs.");
            Assert.False(string.IsNullOrWhiteSpace(tip[0].TextContent), $"{key} has no explanation.");
            Assert.DoesNotContain("Current value comes from", tip[0].TextContent);
        }

        var phase = form.Find(Field(PvSystemSettingKeys.InverterUnmeteredGridPhase)).ParentElement!;
        var link = phase.QuerySelector(".info-pop p a")!;
        // The manual's page (#329), which exists in the manual's sources; the address itself is ManualLinksTests'.
        Assert.EndsWith("/en/how-it-works/unmetered-phase/", link.GetAttribute("href"));
        Assert.True(File.Exists(Path.Combine(RepoRoot(), "docs", "manual", "src", "content", "docs", "en", "how-it-works", "unmetered-phase.mdx")));
    }

    [Fact]
    public void Saves_only_what_changed()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.TiltDegrees)).Input("30");
        form.Find("#pv-save").Click();

        var saved = Assert.Single(_editor.Saves);
        Assert.Equal(new Dictionary<string, string> { [PvSystemSettingKeys.TiltDegrees] = "30" }, saved);
        Assert.Contains("Restart the controller", form.Find("#pv-message").TextContent);
    }

    [Fact]
    public void Shows_the_resolvers_refusal_and_keeps_what_was_typed()
    {
        _editor.Refuse = ["Pv:LossFactor must be in (0, 1]; got 2."];
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.LossFactor)).Input("2");
        form.Find("#pv-save").Click();

        Assert.Contains("Pv:LossFactor must be in (0, 1]", form.Find("#pv-problems").TextContent);
        Assert.Empty(_editor.Stored);
        Assert.Equal("2", form.Find(Field(PvSystemSettingKeys.LossFactor)).GetAttribute("value"));
    }

    [Fact]
    public void Probes_a_changed_device_address_before_saving_and_saves_whatever_it_finds()
    {
        _editor.ProbeResult = new DeviceProbeResult(false, false, "192.168.2.20:502 did not answer.");
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.InverterHost)).Input("192.168.2.20");
        form.Find("#pv-save").Click();

        var probe = Assert.Single(_editor.Probes);
        Assert.Equal(("192.168.2.20", 502, (byte)1), probe);
        Assert.Contains("did not answer", form.Find("#pv-probes").TextContent);
        Assert.Equal("192.168.2.20", _editor.Stored[PvSystemSettingKeys.InverterHost]);
    }

    // -- The inverter's brand (#318).

    [Fact]
    public void Offers_every_driver_with_the_default_selected_when_none_is_configured()
    {
        var form = Render<PvSystemEditorForm>();

        var select = form.Find(Field(PvSystemSettingKeys.InverterDriver));
        Assert.Equal("SELECT", select.TagName);
        Assert.Equal(["solax", "acme"], select.QuerySelectorAll("option").Select(option => option.GetAttribute("value")));
        Assert.Equal(["SolaX", "Acme"], select.QuerySelectorAll("option").Select(option => option.TextContent));
        Assert.Equal("solax", select.GetAttribute("value"));
    }

    [Fact]
    public void Choosing_a_brand_saves_it_after_probing_the_inverter_with_that_driver()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.InverterDriver)).Change("acme");
        form.Find("#pv-save").Click();

        Assert.Equal(new Dictionary<string, string> { [PvSystemSettingKeys.InverterDriver] = "acme" }, Assert.Single(_editor.Saves));
        Assert.Single(_editor.Probes);
        Assert.Equal("acme", Assert.Single(_editor.ProbeDrivers));
    }

    [Fact]
    public void Settings_has_no_charger_section_since_the_charger_is_its_plugins()
    {
        // #445: no built-in charger drivers are left, so there is nothing about the charger to set here.
        var form = Render<PvSystemEditorForm>();

        Assert.Empty(form.FindAll("[id^='pv-Pv-Chargers']"));
        Assert.DoesNotContain(SettingsText.Charger, form.FindAll("h3").Select(heading => heading.TextContent));
    }

    [Fact]
    public void The_topology_is_offered_only_for_a_driver_reached_more_than_one_way()
    {
        var form = Render<PvSystemEditorForm>();
        Assert.Empty(form.FindAll(Field(PvSystemSettingKeys.InverterTopology)));

        form.Find(Field(PvSystemSettingKeys.InverterDriver)).Change("acme");

        var select = form.Find(Field(PvSystemSettingKeys.InverterTopology));
        Assert.Equal(["Hub", "EMMA"], select.QuerySelectorAll("option").Select(option => option.TextContent));
        Assert.Equal("hub", select.GetAttribute("value"));
        Assert.Empty(form.FindAll("#pv-emma-one-client"));
    }

    [Fact]
    public void Choosing_the_emma_says_it_takes_one_client_and_probes_through_it()
    {
        var form = Render<PvSystemEditorForm>();
        form.Find(Field(PvSystemSettingKeys.InverterDriver)).Change("acme");

        form.Find(Field(PvSystemSettingKeys.InverterTopology)).Change("emma");

        Assert.Contains("one Modbus TCP client", form.Find("#pv-emma-one-client").TextContent);

        form.Find("#pv-save").Click();

        Assert.Equal("emma", Assert.Single(_editor.Saves)[PvSystemSettingKeys.InverterTopology]);
        Assert.Equal("emma", Assert.Single(_editor.ProbeTopologies));
    }

    [Fact]
    public void Leaving_a_driver_takes_its_topology_with_it()
    {
        _editor.Running[PvSystemSettingKeys.InverterDriver] = "acme";
        _editor.Running[PvSystemSettingKeys.InverterTopology] = "emma";
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.InverterDriver)).Change("solax");
        form.Find("#pv-save").Click();

        var save = Assert.Single(_editor.Saves);
        Assert.Equal("solax", save[PvSystemSettingKeys.InverterDriver]);
        Assert.Equal(string.Empty, save[PvSystemSettingKeys.InverterTopology]);
    }

    [Fact]
    public void Choosing_the_brand_already_in_force_is_not_an_edit()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.InverterDriver)).Change("acme");
        form.Find(Field(PvSystemSettingKeys.InverterDriver)).Change("solax");

        Assert.True(form.Find("#pv-save").HasAttribute("disabled"));
    }

    // -- The time zone: free text, with the host's zones suggested as it is typed.

    [Fact]
    public void The_time_zone_field_suggests_the_hosts_zones()
    {
        var form = Render<PvSystemEditorForm>();

        var input = form.Find(Field(PvSystemSettingKeys.TimeZone));
        Assert.Equal("INPUT", input.TagName);
        var options = form.FindAll($"datalist#{input.GetAttribute("list")} option");
        Assert.Equal(["America/New_York", "Asia/Kolkata", "Europe/Prague"], options.Select(option => option.GetAttribute("value")));
        Assert.Equal(["UTC-05:00", "UTC+05:30", "UTC+01:00"], options.Select(option => option.TextContent));
    }

    [Fact]
    public void A_time_zone_not_on_the_list_stays_in_the_field()
    {
        _editor.Stored[PvSystemSettingKeys.TimeZone] = "Central Europe Standard Time";
        var form = Render<PvSystemEditorForm>();

        Assert.Equal("Central Europe Standard Time", form.Find(Field(PvSystemSettingKeys.TimeZone)).GetAttribute("value"));

        form.Find(Field(PvSystemSettingKeys.Latitude)).Input("49.5");
        form.Find("#pv-save").Click();
        Assert.Equal(new Dictionary<string, string> { [PvSystemSettingKeys.Latitude] = "49.5" }, Assert.Single(_editor.Saves));
    }

    // -- The currency: a site setting like the zone, suggested from it, and never converted.

    [Fact]
    public void The_currency_is_a_list_in_the_location_group_after_the_time_zone()
    {
        var form = Render<PvSystemEditorForm>();

        var select = form.Find(Field(PvSystemSettingKeys.Currency));
        Assert.Equal("SELECT", select.TagName);
        Assert.Equal(["CZK", "EUR", "PLN"], select.QuerySelectorAll("option").Select(option => option.GetAttribute("value")));

        var fields = form.FindAll(".pv-field select, .pv-field input").Select(field => field.Id).ToList();
        Assert.Equal(fields.IndexOf("pv-Controller-TimeZone") + 1, fields.IndexOf("pv-Tariff-Currency"));
    }

    [Fact]
    public void An_unset_currency_shows_the_suggestion_for_the_zone_being_edited()
    {
        var form = Render<PvSystemEditorForm>();

        Assert.Equal("CZK", form.Find(Field(PvSystemSettingKeys.Currency)).GetAttribute("value"));

        form.Find(Field(PvSystemSettingKeys.TimeZone)).Input("Europe/Berlin");
        Assert.Equal("EUR", form.Find(Field(PvSystemSettingKeys.Currency)).GetAttribute("value"));
    }

    [Fact]
    public void Choosing_the_suggested_currency_is_not_an_edit()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.Currency)).Change("EUR");
        form.Find(Field(PvSystemSettingKeys.Currency)).Change("CZK");

        Assert.True(form.Find("#pv-save").HasAttribute("disabled"));
    }

    [Fact]
    public void Changing_the_currency_warns_that_prices_are_not_converted()
    {
        var form = Render<PvSystemEditorForm>();
        Assert.Empty(form.FindAll("#pv-currency-not-converted"));

        form.Find(Field(PvSystemSettingKeys.Currency)).Change("EUR");
        Assert.Equal(SettingsText.NoteCurrencyNotConverted, form.Find("#pv-currency-not-converted").TextContent);

        form.Find("#pv-save").Click();
        Assert.Equal(new Dictionary<string, string> { [PvSystemSettingKeys.Currency] = "EUR" }, Assert.Single(_editor.Saves));

        form.Find(Field(PvSystemSettingKeys.Currency)).Change("CZK");
        Assert.Empty(form.FindAll("#pv-currency-not-converted"));
    }

    [Fact]
    public void An_id_this_host_does_not_have_is_shown_as_configured()
    {
        _editor.Running[PvSystemSettingKeys.InverterDriver] = "huawei";

        var form = Render<PvSystemEditorForm>();

        var select = form.Find(Field(PvSystemSettingKeys.InverterDriver));
        Assert.Equal("huawei", select.GetAttribute("value"));
        Assert.Contains("huawei", select.QuerySelectorAll("option").Select(option => option.GetAttribute("value")));
    }

    [Fact]
    public void The_unit_id_placeholder_is_the_selected_drivers_default()
    {
        var form = Render<PvSystemEditorForm>();
        Assert.Equal("1", form.Find(Field(PvSystemSettingKeys.InverterUnitId)).GetAttribute("placeholder"));

        form.Find(Field(PvSystemSettingKeys.InverterDriver)).Change("acme");

        Assert.Equal("0", form.Find(Field(PvSystemSettingKeys.InverterUnitId)).GetAttribute("placeholder"));
    }

    [Theory]
    [InlineData("en", "Inverter brand")]
    [InlineData("cs", "Značka střídače")]
    public void The_brand_field_is_labelled_in_the_viewers_language(string culture, string label)
    {
        var (previous, previousUi) = (System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CultureInfo.CurrentUICulture);
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            var form = Render<PvSystemEditorForm>();

            var field = form.Find(Field(PvSystemSettingKeys.InverterDriver)).ParentElement!;
            Assert.Equal(label, field.QuerySelector("label")!.TextContent);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
            System.Globalization.CultureInfo.CurrentUICulture = previousUi;
        }
    }

    [Fact]
    public void Does_not_probe_when_no_address_changed()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.TiltDegrees)).Input("30");
        form.Find("#pv-save").Click();

        Assert.Empty(_editor.Probes);
    }

    [Fact]
    public void Asks_before_changing_the_id_and_saves_once_confirmed()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.Id)).Input("cottage");
        form.Find("#pv-save").Click();

        Assert.Empty(_editor.Saves);
        Assert.Contains("MQTT topic", form.Find("#pv-warnings").TextContent);

        form.Find("#pv-save-anyway").Click();

        Assert.Equal("cottage", _editor.Stored[PvSystemSettingKeys.Id]);
    }

    [Fact]
    public void Asks_before_clearing_the_coordinates()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.Latitude)).Input(string.Empty);
        form.Find("#pv-save").Click();

        Assert.Empty(_editor.Saves);
        Assert.Contains("weather recording", form.Find("#pv-warnings").TextContent);
    }

    [Fact]
    public void Revert_takes_the_key_out_of_the_file()
    {
        _editor.Stored[PvSystemSettingKeys.TiltDegrees] = "30";
        var form = Render<PvSystemEditorForm>();

        form.Find(".revert").Click();

        Assert.Equal([PvSystemSettingKeys.TiltDegrees], _editor.Reverts);
        Assert.Equal("35", form.Find(Field(PvSystemSettingKeys.TiltDegrees)).GetAttribute("value"));
    }

    [Fact]
    public void Says_what_is_saved_but_not_running_and_where_the_restart_is()
    {
        _editor.Stored[PvSystemSettingKeys.TiltDegrees] = "30";
        _editor.Stored[PvSystemSettingKeys.InverterHost] = "192.168.2.20";

        var form = Render<PvSystemEditorForm>();

        var pending = form.Find("#pv-pending");
        Assert.Contains("2 changes saved", pending.TextContent);
        Assert.Equal("/settings/system", pending.QuerySelector("a")!.GetAttribute("href"));

        // Each field still running something else says so under its box.
        var tilt = form.Find(Field(PvSystemSettingKeys.TiltDegrees)).ParentElement!;
        Assert.Contains("Running: 35", tilt.QuerySelector(".field-pending")!.TextContent);
        var host = form.Find(Field(PvSystemSettingKeys.InverterHost)).ParentElement!;
        Assert.Contains("Running: 192.168.2.10", host.QuerySelector(".field-pending")!.TextContent);
        Assert.Equal(2, form.FindAll(".field-pending").Count);
    }

    [Theory]
    [InlineData("T", "= L3, in SolaX's naming")]
    [InlineData("r", "= L1, in SolaX's naming")]
    public void Spells_out_solaxs_name_for_a_phase(string typed, string expected)
    {
        // R/S/T is what the inverter's display says, and the resolver accepts it; the box should not
        // make it look wrong next to an "L1, L2, L3" hint.
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.InverterUnmeteredGridPhase)).Input(typed);

        var field = form.Find(Field(PvSystemSettingKeys.InverterUnmeteredGridPhase)).ParentElement!;
        Assert.Equal(expected, field.QuerySelector(".field-note")!.TextContent);
    }

    [Theory]
    [InlineData("-180", "= 180°, facing south")]
    [InlineData("172", "facing south")]
    [InlineData("270", "facing west")]
    public void Says_which_way_a_typed_azimuth_faces(string typed, string expected)
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.AzimuthDegrees)).Input(typed);

        var field = form.Find(Field(PvSystemSettingKeys.AzimuthDegrees)).ParentElement!;
        Assert.Equal(expected, field.QuerySelector(".field-note")!.TextContent);
    }

    [Fact]
    public void Nothing_pending_means_no_banner()
    {
        var form = Render<PvSystemEditorForm>();

        Assert.Empty(form.FindAll("#pv-pending"));
    }

    [Fact]
    public void A_host_that_cannot_apply_edits_says_so_and_takes_none()
    {
        _editor.Unavailable = "This host does not read a web UI overrides file.";

        var form = Render<PvSystemEditorForm>();

        Assert.Contains("does not read", form.Find("#pv-unavailable").TextContent);
        Assert.All(form.FindAll("input"), input => Assert.True(input.HasAttribute("disabled")));
        Assert.Empty(form.FindAll("#pv-save"));
    }

    [Fact]
    public void Without_a_login_the_form_is_read_only()
    {
        Services.AddSingleton(Options.Create(new WebOptions()));
        Services.AddSingleton(new WebPasswordState(null));

        var form = Render<PvSystemEditorForm>();

        Assert.Contains("no login", form.Find("#pv-readonly").TextContent);
        Assert.All(form.FindAll("input"), input => Assert.True(input.HasAttribute("disabled")));
        Assert.Empty(form.FindAll("#pv-save"));
    }

    [Fact]
    public void A_password_set_after_startup_makes_the_form_editable_without_a_restart()
    {
        // Issue #254: /setup records the hash in WebPasswordState, never in the startup WebOptions.
        Services.AddSingleton(Options.Create(new WebOptions()));
        var password = new WebPasswordState(null);
        Services.AddSingleton(password);
        password.Set("hash");

        var form = Render<PvSystemEditorForm>();

        Assert.Empty(form.FindAll("#pv-readonly"));
        Assert.NotNull(form.Find("#pv-save"));
    }

    [Fact]
    public void Authentication_switched_off_keeps_the_form_read_only_even_with_a_password()
    {
        Services.AddSingleton(Options.Create(new WebOptions { RequireAuthentication = false, PasswordHash = "hash" }));

        var form = Render<PvSystemEditorForm>();

        Assert.NotNull(form.Find("#pv-readonly"));
        Assert.Empty(form.FindAll("#pv-save"));
    }

    [Fact]
    public void Every_string_on_the_form_comes_from_a_resource()
    {
        var form = PseudoLocale.Render(() => Render<PvSystemEditorForm>());

        // The brands in the drop-down are names, the currencies ISO codes, the zones tzdata names with their offsets:
        // all stay as they are in every language.
        PseudoLocale.AssertTranslated(form.Markup,
            [.. _editor.InverterDrivers.Select(driver => driver.DisplayName), .. _editor.Currencies,
             .. _editor.TimeZones.Select(zone => zone.Id), "UTC-05:00", "UTC+05:30", "UTC+01:00"]);
    }

    [Fact]
    public void A_refused_save_is_said_in_the_viewers_language()
    {
        // What the startup resolver refuses, carried with its phrase (#292) rather than split back out
        // of the startup message.
        _editor.Refuse = new Gleanvolt.Core.Configuration.ConfigurationProblems(
            "Pv:LossFactor (2) must be a fraction in (0, 1].",
            Phrase.Of("Config.Fraction", new PhraseArg.Text("Pv:LossFactor"), new PhraseArg.Text("2")));

        var form = PseudoLocale.Render(() =>
        {
            var rendered = Render<PvSystemEditorForm>();
            rendered.Find(Field(PvSystemSettingKeys.LossFactor)).Input("2");
            rendered.Find("#pv-save").Click();
            return rendered;
        });

        Assert.Contains("Pv:LossFactor (2)", form.Find("#pv-problems").TextContent);
        PseudoLocale.AssertTranslated(form.Find("#pv-problems").OuterHtml, "LossFactor");
    }

    // -- Grid export control: two switches in the Inverter section, applied after a restart.

    [Fact]
    public void Grid_export_switches_are_in_the_inverter_section_with_their_defaults()
    {
        var form = Render<PvSystemEditorForm>();

        var enabled = form.Find(Field(PvSystemSettingKeys.GridExportEnabled));
        var dryRun = form.Find(Field(PvSystemSettingKeys.GridExportDryRun));

        Assert.Equal("checkbox", enabled.GetAttribute("type"));
        Assert.False(enabled.HasAttribute("checked"));

        // Unset, dry run is on, as GridExportOptions defaults it.
        Assert.True(dryRun.HasAttribute("checked"));
    }

    [Fact]
    public void Grid_export_enabled_help_warns_to_hand_back_before_switching_off()
    {
        var form = Render<PvSystemEditorForm>();

        var help = form.Find(Field(PvSystemSettingKeys.GridExportEnabled)).ParentElement!.QuerySelector(".info-pop p")!.TextContent;
        Assert.Contains("hand export back to the inverter", help);
        Assert.Contains("does not restore", help);

        var dryRunHelp = form.Find(Field(PvSystemSettingKeys.GridExportDryRun)).ParentElement!.QuerySelector(".info-pop p")!.TextContent;
        Assert.Contains("writes nothing", dryRunHelp);
    }

    [Fact]
    public void Ticking_grid_export_saves_true_and_unticking_dry_run_saves_false()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.GridExportEnabled)).Change(true);
        form.Find(Field(PvSystemSettingKeys.GridExportDryRun)).Change(false);
        form.Find("#pv-save").Click();

        var saved = Assert.Single(_editor.Saves);
        Assert.Equal(
            new Dictionary<string, string>
            {
                [PvSystemSettingKeys.GridExportEnabled] = "true",
                [PvSystemSettingKeys.GridExportDryRun] = "false",
            },
            saved);
    }

    [Fact]
    public void Ticking_dry_run_back_to_its_default_is_not_an_edit()
    {
        var form = Render<PvSystemEditorForm>();

        form.Find(Field(PvSystemSettingKeys.GridExportDryRun)).Change(false);
        form.Find(Field(PvSystemSettingKeys.GridExportDryRun)).Change(true);

        Assert.True(form.Find("#pv-save").HasAttribute("disabled"));
    }

    [Fact]
    public void Grid_export_switches_are_not_in_the_wizard()
    {
        var form = Render<PvSystemEditorForm>(parameters => parameters
            .Add(f => f.Sections, [PvEditorSection.Inverter]));

        Assert.Empty(form.FindAll(Field(PvSystemSettingKeys.GridExportEnabled)));
        Assert.NotEmpty(form.FindAll(Field(PvSystemSettingKeys.InverterHost)));
    }
}
