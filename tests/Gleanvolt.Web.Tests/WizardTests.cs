using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Auth;
using Gleanvolt.Web.Components;
using Gleanvolt.Web.Components.Pages;
using Gleanvolt.Web.Resources;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// #302: the setup wizard is Settings in a guided order. It reuses the forms and ends by starting the controller.
/// Since #442 it sets up only Gleanvolt itself: Inverter, Site, Finish, and Finish says how to add a charger plugin.
/// Since 1.5 the Inverter step connects the inverter's plugin.
/// </summary>
public class WizardTests : PageTest
{
    private readonly FakePvSystemEditor _pv = new();
    private readonly FakeServiceShutdown _shutdown = new();
    private readonly SwitchableSetup _setup = new();
    private readonly FakeExternalProviders _providers = new();

    public WizardTests()
    {
        Services.AddSingleton<IPvSystemEditor>(_pv);
        Services.AddSingleton<IServiceShutdown>(_shutdown);
        Services.AddSingleton<ISetupState>(_setup);
        Services.AddSingleton<IExternalProviders>(_providers);
        _providers.Set(new ExternalProviderStatus("charger", "Charger", "/providers/charger", false, ExternalProviderState.Waiting));
        Services.AddSingleton<IEvEditor>(new FakeEvEditor());
        Services.AddSingleton<ISolcastAccountEditor>(new FakeSolcastAccountEditor());
        Services.AddSingleton<IWeatherSourceSelection>(new FakeWeatherSourceSelection());
        Services.AddSingleton<IIntegrationsEditor>(new FakeIntegrationsEditor());
        Services.AddSingleton<ITariffEditor>(new FakeTariffEditor());
        Services.AddSingleton(new TariffPanelRegistration(TariffProviderIds.Table, typeof(TariffTablePanel)));
        Services.AddSingleton<TimeProvider>(TimeProvider.System);
        Services.AddSingleton(Options.Create(new WebOptions { PasswordHash = "hash" }));
        Services.AddSingleton(new WebPasswordState("hash"));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<Wizard> Step(string step) =>
        Render<Wizard>(parameters => parameters.Add(page => page.Step, step));

    private static string Field(string key) => "#pv-" + key.Replace(':', '-');

    [Fact]
    public void The_wizard_is_inverter_site_and_finish()
    {
        var steps = Step("inverter").FindAll(".wizard-steps a").Select(link => link.GetAttribute("href"));

        Assert.Equal(["/wizard/inverter", "/wizard/site", "/wizard/finish"], steps);
    }

    [Fact]
    public void The_inverter_step_connects_the_plugin_and_has_no_address_fields()
    {
        _providers.Set(new ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", false, ExternalProviderState.Waiting));
        _providers.Waiting.Add(new PairingRequestView("r1", "inverter", "solax-inverter", "SolaX inverter", "1.0", "127.0.0.1", true, "4821", DateTimeOffset.UnixEpoch, PairingBlock.None));

        var page = Step("inverter");
        var inverter = page.Find("#wizard-inverter");

        Assert.Contains(SetupText.InverterIntro, inverter.TextContent);
        Assert.Contains("setting-up/inverter", inverter.QuerySelector("a[href*='setting-up/inverter']")!.GetAttribute("href"));
        Assert.Contains("SolaX inverter", inverter.QuerySelector("#pairing-r1")!.TextContent);
        Assert.NotNull(inverter.QuerySelector("details#wizard-inverter-by-hand"));
        Assert.Empty(page.FindAll("[id^='pv-Pv-Inverter-Host']"));
        Assert.Empty(page.FindAll("#discovery"));
        Assert.NotNull(page.Find(Field(PvSystemSettingKeys.InverterUnmeteredGridPhase)));
        Assert.Empty(page.FindAll(Field(PvSystemSettingKeys.Latitude)));
    }

    [Fact]
    public void The_inverter_step_makes_the_token_a_plugin_connects_with_by_hand()
    {
        var page = Step("inverter");

        page.Find("#wizard-inverter-make-token").Click();

        Assert.Equal(1, _providers.TokensMade);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#wizard-inverter-token")));
    }

    [Theory]
    [InlineData("", "solax-inverter")]
    [InlineData("huawei", "huawei-inverter")]
    public void After_an_upgrade_the_inverter_step_says_where_the_inverter_was(string driver, string plugin)
    {
        Services.AddSingleton(new Gleanvolt.Core.Configuration.PreviousInverter(
            "192.168.2.10", Gleanvolt.Core.Configuration.InverterPlugins.Replacing(driver, "192.168.2.10")!));

        var previous = Step("inverter").Find("#wizard-inverter-previous");

        Assert.Contains("192.168.2.10", previous.TextContent);
        Assert.Contains(plugin, previous.TextContent);
    }

    [Fact]
    public void With_the_plugin_connected_the_inverter_step_shows_it_instead_of_the_pairing()
    {
        _providers.Set(new ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", true, ExternalProviderState.Connected,
            ProviderId: "solax-inverter", ProviderName: "SolaX inverter", ProviderVersion: "1.0",
            Since: DateTimeOffset.UnixEpoch, PageUrl: new Uri("http://localhost:8107/")));

        var inverter = Step("inverter").Find("#wizard-inverter");

        Assert.Contains("SolaX inverter", inverter.QuerySelector("#external-inverter-state")!.TextContent);
        Assert.Null(inverter.QuerySelector("details#wizard-inverter-by-hand"));
    }

    [Fact]
    public void With_the_plugin_connected_the_inverter_step_shows_its_page_for_the_address()
    {
        // The manual sends the owner here to enter the inverter's address: the plugin's page has to be in the step.
        _providers.Set(new ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", true, ExternalProviderState.Connected,
            ProviderId: "solax-inverter", ProviderName: "SolaX inverter", ProviderVersion: "1.0",
            Since: DateTimeOffset.UnixEpoch, PageUrl: new Uri("http://localhost:8107/")));

        var inverter = Step("inverter").Find("#wizard-inverter");

        Assert.NotNull(inverter.QuerySelector("iframe#external-inverter-frame"));
        Assert.NotNull(inverter.QuerySelector("a#external-inverter-page-link"));
    }

    [Fact]
    public void Without_an_inverter_plugin_finish_recommends_one_and_still_starts()
    {
        _providers.Set(new ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", false, ExternalProviderState.Waiting));

        var finish = Step("finish").Find("#wizard-finish");

        var recommended = finish.QuerySelector("#wizard-recommended")!;
        Assert.Contains(SetupText.NoInverterPlugin, recommended.TextContent);
        Assert.NotNull(recommended.QuerySelector("a[href='/wizard/inverter']"));
        Assert.NotNull(finish.QuerySelector("#restart"));
    }

    [Fact]
    public void With_the_inverter_plugin_connected_finish_recommends_nothing_about_it()
    {
        _providers.Set(new ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", true, ExternalProviderState.Connected,
            ProviderId: "solax-inverter", ProviderName: "SolaX inverter"));

        Assert.Empty(Step("finish").FindAll("#wizard-recommended"));
    }

    [Fact]
    public void The_site_step_has_the_location_the_time_zone_and_the_home_battery()
    {
        var page = Step("site");

        Assert.NotNull(page.Find(Field(PvSystemSettingKeys.Latitude)));
        Assert.NotNull(page.Find(Field(PvSystemSettingKeys.TimeZone)));
        Assert.NotNull(page.Find(Field(PvSystemSettingKeys.HomeBatteryCapacityKWh)));
        Assert.Empty(page.FindAll(Field(PvSystemSettingKeys.InverterUnmeteredGridPhase)));
    }

    [Fact]
    public void An_unknown_step_starts_at_the_inverter()
    {
        Assert.NotNull(Step("nonsense").Find("#wizard-inverter"));
    }

    [Theory]
    [InlineData("devices", "#wizard-inverter")]
    [InlineData("solcast", "#wizard-finish")]
    [InlineData("car", "#wizard-finish")]
    [InlineData("extras", "#wizard-finish")]
    public void An_address_from_before_442_lands_on_the_step_that_took_it_over(string step, string expected)
    {
        Assert.NotNull(Step(step).Find(expected));
    }

    [Fact]
    public void Once_running_the_finish_step_sends_the_restart_to_the_system_tab()
    {
        _setup.SetupMode = false;

        var finish = Step("finish").Find("#wizard-finish");

        Assert.NotNull(finish.QuerySelector("a[href='/settings/system']"));
        Assert.Null(finish.QuerySelector("a[href='/settings/health']"));
    }

    [Fact]
    public void The_finish_step_lists_what_is_missing_with_the_step_that_sets_it()
    {
        _setup.Status = new SetupStatus(
            [new SetupProblem(SetupArea.TimeZone, "Controller:TimeZone ('Mars') is not a time zone this host knows.", Phrase.Of("Config.SetupBadTimeZone", new PhraseArg.Text("Mars")))],
            [OptionalSetting.Solcast]);

        var finish = Step("finish").Find("#wizard-finish");

        Assert.Contains("Mars", finish.TextContent);
        Assert.NotNull(finish.QuerySelector("a[href='/wizard/site']"));
        Assert.Contains("Solar forecast", finish.TextContent);
        Assert.Null(finish.QuerySelector("#restart"));
    }

    [Fact]
    public void What_left_the_wizard_is_listed_on_finish_with_links_to_where_it_lives()
    {
        _setup.Status = new SetupStatus([], [OptionalSetting.Solcast, OptionalSetting.Ev, OptionalSetting.Tariff, OptionalSetting.Mqtt, OptionalSetting.Weather]);

        var links = Step("finish").FindAll(".optional-checklist a").Select(link => link.GetAttribute("href")).ToList();

        Assert.Equal(
            ["/settings/forecast-prices#solcast-editor", "/settings/car#car-editor", "/settings/forecast-prices#tariff-editor", "/settings/integrations#mqtt-editor", "/settings/forecast-prices#weather-editor"],
            links);
    }

    [Fact]
    public void Finish_says_how_to_add_a_charger_and_makes_the_token_it_connects_with()
    {
        var page = Step("finish");
        var charger = page.Find("#wizard-charger");

        Assert.Contains("through a plugin", charger.TextContent);
        Assert.Contains("setting-up/charger", charger.QuerySelector("a")!.GetAttribute("href"));
        Assert.Empty(page.FindAll("#wizard-charger-token"));

        page.Find("#wizard-charger-make-token").Click();

        Assert.Equal(1, _providers.TokensMade);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#wizard-charger-token")));
        Assert.Empty(page.FindAll("#wizard-charger-make-token"));
    }

    [Fact]
    public void Finish_shows_a_token_that_exists()
    {
        _providers.Token = "gvp_" + new string('x', 43);

        var page = Step("finish");

        Assert.NotNull(page.Find("#wizard-charger-token"));
        Assert.Empty(page.FindAll("#wizard-charger-make-token"));
    }

    [Fact]
    public void The_wizard_lists_waiting_plugins()
    {
        _providers.Waiting.Add(new PairingRequestView("r1", "charger", "acme", "Acme Wallbox", "1.0", "127.0.0.1", true, "4821", DateTimeOffset.UnixEpoch, PairingBlock.None));

        var page = Step("finish");

        Assert.Contains("Acme Wallbox", page.Find("#wizard-charger #pairing-r1").TextContent);
    }

    [Fact]
    public void The_wizard_keeps_the_token_for_connecting_by_hand()
    {
        _providers.Token = "gvp_" + new string('x', 43);

        var page = Step("finish");

        Assert.NotNull(page.Find("details#wizard-charger-by-hand #wizard-charger-token"));
    }

    [Fact]
    public void Once_everything_required_is_set_the_finish_starts_gleanvolt()
    {
        var page = Step("finish");

        page.Find("#restart").Click();
        page.Find("#restart-confirm").Click();

        Assert.Single(_shutdown.Restarts);
    }

    [Fact]
    public void Starting_from_the_finish_lands_on_the_overview()
    {
        var page = Step("finish");

        page.Find("#restart").Click();
        page.Find("#restart-confirm").Click();

        var reload = Assert.Single(JSInterop.Invocations, call => call.Identifier == "gleanvolt.reloadAfterRestart");
        Assert.Equal("/", Assert.Single(reload.Arguments));
    }

    [Fact]
    public void A_missing_location_or_time_zone_is_recommended_but_does_not_hold_the_start_back()
    {
        _setup.Status = new SetupStatus(
            [],
            [],
            [
                new SetupProblem(SetupArea.Location, "The site's location is not set. Set Pv:Latitude and Pv:Longitude.", Phrase.Of("Config.SetupNoLocation")),
                new SetupProblem(SetupArea.TimeZone, "The site's time zone is not set. Set Controller:TimeZone (e.g. Europe/Prague).", Phrase.Of("Config.SetupNoTimeZone")),
            ]);

        var finish = Step("finish").Find("#wizard-finish");

        var recommended = finish.QuerySelector("#wizard-recommended");
        Assert.NotNull(recommended);
        Assert.Contains("location is not set", recommended.TextContent);
        Assert.Contains("time zone is not set", recommended.TextContent);
        Assert.NotNull(recommended.QuerySelector("a[href='/wizard/site']"));
        Assert.NotNull(finish.QuerySelector("#restart"));
    }

    [Fact]
    public void Every_step_but_the_last_says_next()
    {
        Assert.Equal("/wizard/site", Step("inverter").Find("#wizard-next").GetAttribute("href"));
        Assert.Equal("/wizard/finish", Step("site").Find("#wizard-next").GetAttribute("href"));
        Assert.Empty(Step("finish").FindAll("#wizard-next"));
    }

    [Theory]
    [InlineData("inverter")]
    [InlineData("site")]
    [InlineData("finish")]
    public void Every_string_comes_from_a_resource(string step)
    {
        Services.AddSingleton(new Gleanvolt.Core.Configuration.PreviousInverter(
            "192.168.1.10", Gleanvolt.Core.Configuration.InverterPlugins.All[0]));
        _setup.Status = new SetupStatus([], [OptionalSetting.Mqtt]);

        var page = PseudoLocale.Render(() => Step(step));

        // The fixture's own data: addresses, models, file names.
        PseudoLocale.AssertTranslated(
            page.Markup, "192.168.1.10", "solax-inverter", ".env", "README", "SolaX Acme", "SolaX Wallco",
            "502", "Home Roof", "home-roof", "SolaX X3-HYB-G4 PRO", "wallbox", "Home Assistant", "CZK EUR PLN",
            "America/New_York UTC-05:00 Asia/Kolkata UTC+05:30 Europe/Prague UTC+01:00");
    }

    private sealed class SwitchableSetup : ISetupState
    {
        public SetupStatus Status { get; set; } = new([], []);

        public bool SetupMode { get; set; } = true;

        public SetupStatus AtStartup => Status;

        public SetupStatus Current() => Status;
    }
}
