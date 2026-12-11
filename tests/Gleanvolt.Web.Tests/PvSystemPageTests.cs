using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components;
using Gleanvolt.Web.Components.Pages;
using Gleanvolt.Web.Resources;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// Settings, the installation (issue #111). What it has to get right is what a configuration page is
/// for: showing what the controller talks through -- MQTT and the API -- and saying plainly when
/// something is not configured. The edit form at its top (issue #204) has its own tests in
/// PvSystemEditorFormTests.
/// </summary>
public class PvSystemPageTests : BunitContext
{
    private static PvDeviceInfo Device(string id, string name, string model, string host, int port = 502) =>
        new(id, name, model, new DeviceConfig { Host = host, Port = port });

    private static PvSystemInfo Site(
        string id = "home-roof",
        string name = "Home Roof",
        string address = "Krásného 12, Praha",
        double? latitude = 50.0755,
        double? longitude = 14.4378,
        double? azimuth = 172,
        double? tilt = 35,
        double? peakPowerWatts = 9_200,
        double? inverterCapacityWatts = 8_000,
        double? lossFactor = 0.9,
        DateOnly? installDate = null) =>
        new(
            id,
            name,
            address,
            latitude,
            longitude,
            azimuth,
            tilt,
            peakPowerWatts,
            inverterCapacityWatts,
            lossFactor,
            installDate ?? new DateOnly(2024, 5, 1),
            Device("Inverter", string.Empty, "SolaX X3-HYB-G4 PRO", "192.168.2.10"));

    /// <summary>An ID.4 Pro: 77 kWh usable, three phases, 6–16 A.</summary>
    private static EvInfo Car(int? phases = 3, int? minAmps = 6, int? maxAmps = 16) => new(
        "id4", "The ID.4", "Volkswagen", "ID.4 Pro", 77_000, 0.9, phases, minAmps, maxAmps);

    /// <summary>
    /// A configured MQTT link, as the host composes one. <paramref name="password"/> is what the host
    /// decides: null stands for "a password is set and this page may not print it", which is what an
    /// unauthenticated UI is handed.
    /// </summary>
    private static MqttConnectionDisplay Link(
        string host = "mosquitto",
        int port = 1883,
        string username = "solax",
        string? password = null,
        bool hasPassword = true,
        string clientId = "gleanvolt-controller-home-roof") =>
        new(Enabled: true, host, port, username, password, hasPassword, clientId);

    private static MqttDisplayOptions Mqtt(
        MqttConnectionDisplay? homeAssistant = null,
        string topicPrefix = "gleanvolt/home-roof",
        bool batteryHold = false,
        IReadOnlyList<string>? retiredDeviceIds = null)
    {
        // The same shape HaDiscovery.WellKnownTopics() produces, battery hold included only when the
        // feature is on -- which is the one thing about the list that varies.
        List<MqttTopicDisplay> topics =
        [
            new("Availability", $"{topicPrefix}/availability", false, Phrase.Of("Topic.Availability")),
            new("Status, as one JSON payload", $"{topicPrefix}/state", false, Phrase.Of("Topic.State")),
        ];

        if (batteryHold)
        {
            topics.Add(new("Battery hold", $"{topicPrefix}/battery_hold/state", false, Phrase.Of("Topic.BatteryHold")));
            topics.Add(new("Battery hold, set", $"{topicPrefix}/battery_hold/set", true, Phrase.Of("Topic.BatteryHoldSet")));
        }

        topics.Add(new("Start a targeted charge", $"{topicPrefix}/activate_target/set", true, Phrase.Of("Topic.ActivateTarget")));
        topics.Add(new("Stop the controller", $"{topicPrefix}/stop_service/set", true, Phrase.Of("Topic.StopService")));

        return new MqttDisplayOptions(
            new HomeAssistantMqttDisplay(
                homeAssistant ?? MqttConnectionDisplay.Off,
                DiscoveryPrefix: "homeassistant",
                DeviceId: "solax_controller",
                TopicPrefix: topicPrefix,
                Topics: homeAssistant is null ? [] : topics,
                StatusInterval: TimeSpan.FromSeconds(15),
                RetiredDeviceIds: retiredDeviceIds));
    }

    /// <summary>The API as the host composes it once it is switched on, with the keys it was given.</summary>
    private static ApiDisplayOptions Api(params ApiKeyDisplay[] keys) =>
        new(Enabled: true, "/api/v1", "/api/v1/openapi.json", 8090, keys);

    /// <summary>
    /// Renders the page into a given context. Static and context-taking because bUnit registers
    /// services once per context, so a test that compares two configurations needs two of them.
    /// </summary>
    private static IRenderedComponent<TPage> RenderIn<TPage>(
        BunitContext context,
        PvSystemInfo? site = null,
        EvInfo? car = null,
        MqttDisplayOptions? mqtt = null,
        ApiDisplayOptions? api = null,
        IExternalProviders? providers = null,
        FakeIntegrationsEditor? integrations = null,
        bool signedIn = false,
        string? at = null)
        where TPage : Microsoft.AspNetCore.Components.IComponent
    {
        context.Services.AddSingleton(site ?? Site());

        var ev = car ?? EvInfo.Unknown;
        context.Services.AddSingleton(ev);

        // Composed exactly as the host composes it: the reference install's 6-16 A on three phases,
        // narrowed by whatever the car says.
        context.Services.AddSingleton(ChargingLimits.Intersect(6, 16, 3, ev));

        // Off is the default for every one of the three control surfaces.
        context.Services.AddSingleton(mqtt ?? MqttDisplayOptions.None);
        context.Services.AddSingleton(api ?? ApiDisplayOptions.Off);

        // The edit form's dependencies, in the UI's default state: no login, so the form is read-only.
        context.Services.AddSingleton<IPvSystemEditor>(new FakePvSystemEditor());
        context.Services.AddSingleton(Options.Create(signedIn ? new WebOptions { PasswordHash = "hash" } : new WebOptions()));
        context.Services.AddSingleton(new Gleanvolt.Web.Auth.WebPasswordState(signedIn ? "hash" : null));
        context.Services.AddSingleton<IServiceShutdown>(new FakeServiceShutdown());
        context.Services.AddSingleton<ISetupState>(new NoSetupState());
        context.Services.AddSingleton(provider => new Gleanvolt.Web.Auth.WebPasswordService(
            provider.GetRequiredService<Gleanvolt.Web.Auth.WebPasswordState>(),
            new FakePasswordStore(),
            new Gleanvolt.Web.Auth.PasswordResetOptions(Path.Combine(Path.GetTempPath(), "gleanvolt-test-reset-code.txt")),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Gleanvolt.Web.Auth.WebPasswordService>.Instance));

        // The Solcast account's, with none configured.
        context.Services.AddSingleton<ISolcastAccountEditor>(new FakeSolcastAccountEditor());
        context.Services.AddSingleton(providers ?? new FakeExternalProviders());
        context.Services.AddSingleton<IIntegrationsEditor>(integrations ?? new FakeIntegrationsEditor());

        // The tariff form's, with no tariff set up.
        context.Services.AddSingleton<ITariffEditor>(new FakeTariffEditor());
        context.Services.AddSingleton(new TariffPanelRegistration(TariffProviderIds.Table, typeof(TariffTablePanel)));
        context.Services.AddSingleton<TimeProvider>(
            new FixedTimeProvider(new DateTimeOffset(2026, 10, 21, 10, 0, 0, TimeSpan.Zero), TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague")));

        if (at is not null)
        {
            context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo(at);
        }

        return context.Render<TPage>();
    }

    private IRenderedComponent<PvSystem> Render(
        PvSystemInfo? site = null,
        EvInfo? car = null,
        MqttDisplayOptions? mqtt = null,
        ApiDisplayOptions? api = null) =>
        RenderIn<PvSystem>(this, site, car, mqtt, api);

    // The MQTT and API sections live on Settings → Integrations since the 2026-11-27 reorganization.
    private IRenderedComponent<Integrations> RenderIntegrations(
        MqttDisplayOptions? mqtt = null,
        ApiDisplayOptions? api = null) =>
        RenderIn<Integrations>(this, mqtt: mqtt, api: api);

    [Fact]
    public void The_installation_tab_holds_only_the_installation()
    {
        var page = Render();

        // The charger section shows with a charger kind registered: see the test below.
        Assert.NotEmpty(page.FindAll("#pv-editor"));
        foreach (var moved in new[] { "#solcast-editor", "#weather-editor", "#tariff-editor", "#mqtt-editor", "#api-editor" })
        {
            Assert.Empty(page.FindAll(moved));
        }
    }

    [Fact]
    public void Forecast_and_prices_holds_the_forecast_the_weather_and_the_tariff()
    {
        var page = RenderIn<ForecastPrices>(this);

        Assert.NotEmpty(page.FindAll("#solcast-editor"));
        Assert.NotEmpty(page.FindAll("#weather-editor"));
        Assert.NotEmpty(page.FindAll("#tariff-editor"));
        // The price limit first, the highest priority on the page (2026-12-11).
        Assert.InRange(page.Markup.IndexOf("id=\"price-limit-editor\"", StringComparison.Ordinal), 0, page.Markup.IndexOf("id=\"solcast-editor\"", StringComparison.Ordinal));
        // The export price moved on to Grid export (2026-12-09).
        Assert.Empty(page.FindAll("#export-price-editor"));
        Assert.Empty(page.FindAll("#export-price"));
        Assert.Empty(page.FindAll("#pv-editor"));
    }

    [Fact]
    public void Integrations_has_one_restart_banner_for_both_forms()
    {
        var editor = new FakeIntegrationsEditor();
        editor.Stored[IntegrationSettingKeys.MqttBrokerHost] = "192.168.1.5";
        editor.Keys.Add(new ApiKeyEntry("claude", "abc", SettingSource.SecretStore, IsPending: true));

        var page = RenderIn<Integrations>(this, integrations: editor);

        Assert.Contains("2", page.Find("#integrations-pending").TextContent);
        Assert.Empty(page.FindAll("#mqtt-pending"));
        Assert.Empty(page.FindAll("#api-pending"));
    }

    [Fact]
    public void A_change_saved_in_a_form_shows_in_the_banner_at_once()
    {
        var editor = new FakeIntegrationsEditor();
        editor.Keys.Add(new ApiKeyEntry("claude", "abc", SettingSource.SecretStore, IsPending: true));
        var page = RenderIn<Integrations>(this, integrations: editor, signedIn: true);
        Assert.Contains("1", page.Find("#integrations-pending").TextContent);

        editor.Stored[IntegrationSettingKeys.MqttBrokerHost] = "192.168.1.5";
        page.Find("#api-enabled").Change(true);

        Assert.Contains("3", page.Find("#integrations-pending").TextContent);
    }

    [Fact]
    public void Removing_the_broker_password_shows_in_the_banner_at_once()
    {
        // The fake counts a set password as waiting for a restart, so removing it takes the banner's one
        // change away -- and the banner has to notice without a reload.
        var editor = new FakeIntegrationsEditor { Password = "s3cret" };
        var page = RenderIn<Integrations>(this, integrations: editor, signedIn: true);
        Assert.Contains("1", page.Find("#integrations-pending").TextContent);

        page.Find("#mqtt-password-remove").Click();

        Assert.Empty(page.FindAll("#integrations-pending"));
    }

    [Theory]
    [InlineData("solcast-editor", "/settings/forecast-prices#solcast-editor")]
    [InlineData("weather-editor", "/settings/forecast-prices#weather-editor")]
    [InlineData("tariff-editor", "/settings/forecast-prices#tariff-editor")]
    [InlineData("mqtt-editor", "/settings/integrations#mqtt-editor")]
    [InlineData("api-editor", "/settings/integrations#api-editor")]
    [InlineData("password", "/settings/system#password")]
    public void An_old_bookmark_to_a_moved_section_goes_to_its_tab(string fragment, string where)
    {
        RenderIn<PvSystem>(this, at: "/settings#" + fragment);

        Assert.Equal("http://localhost" + where, Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri);
    }

    [Fact]
    public void A_bookmark_to_a_section_still_here_stays()
    {
        RenderIn<PvSystem>(this, at: "/settings#charger-editor");

        Assert.Equal("http://localhost/settings#charger-editor", Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri);
    }

    [Fact]
    public void The_example_call_uses_a_key_the_running_api_accepts()
    {
        var editor = new FakeIntegrationsEditor();
        editor.Keys.Add(new ApiKeyEntry("new", "not-yet-running", SettingSource.SecretStore, IsPending: true));
        editor.Keys.Add(new ApiKeyEntry("client", "a-real-key", SettingSource.SecretStore, IsPending: false));
        var page = RenderIn<Integrations>(this, api: Api(), integrations: editor, signedIn: true);

        page.Find("#api-example").QuerySelectorAll("button").First(button => button.TextContent == "Reveal").Click();

        var example = page.Find("#api-example").TextContent;
        Assert.Contains("a-real-key", example);
        Assert.DoesNotContain("not-yet-running", example);
    }

    [Fact]
    public void The_api_comes_first_then_home_assistant()
    {
        var markup = RenderIntegrations().Markup;

        var api = markup.IndexOf("id=\"api-editor\"", StringComparison.Ordinal);
        var mqtt = markup.IndexOf("id=\"mqtt-editor\"", StringComparison.Ordinal);

        Assert.True(api >= 0 && api < mqtt, $"api {api}, mqtt {mqtt}");
    }

    [Fact]
    public void Integrations_holds_home_assistant_and_the_api()
    {
        var page = RenderIntegrations();

        Assert.NotEmpty(page.FindAll("#mqtt-editor"));
        Assert.NotEmpty(page.FindAll("#api-editor"));
        Assert.Empty(page.FindAll("#pv-editor"));
    }

    [Fact]
    public void External_providers_are_a_tab_of_their_own_and_the_charger_has_its_own_section()
    {
        // The plugins moved from the top of the page to their own tab; the charger, a plugin's since
        // #445, keeps its section here.
        var providers = new FakeExternalProviders();
        providers.Set(new ExternalProviderStatus("charger", "Charger", "/providers/charger", HasToken: true, ExternalProviderState.Connected,
            ProviderId: "shelly-topac", ProviderName: "Shelly TopAC", ProviderVersion: "1.0",
            Since: new DateTimeOffset(2026, 10, 21, 8, 0, 0, TimeSpan.Zero), PageUrl: new Uri("http://localhost:8097/")));

        var page = RenderIn<PvSystem>(this, providers: providers);

        Assert.Empty(page.FindAll("#external-providers"));

        var charger = page.Find("#charger-editor");
        Assert.Contains("Shelly TopAC", charger.QuerySelector("#external-charger-state")!.TextContent);
        Assert.Equal("/external/charger/page", charger.QuerySelector("#external-charger-frame")!.GetAttribute("src"));
        Assert.Equal("/external/charger/page", charger.QuerySelector("#external-charger-page-link")!.GetAttribute("href"));
        Assert.Empty(page.FindAll("#charger-source-choice"));
    }

    [Fact]
    public void The_inverter_has_its_own_section_with_the_connected_plugin()
    {
        var providers = new FakeExternalProviders();
        providers.Set(new ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", HasToken: true, ExternalProviderState.Connected,
            ProviderId: "solax-inverter", ProviderName: "SolaX inverter", ProviderVersion: "1.0",
            Since: new DateTimeOffset(2026, 10, 21, 8, 0, 0, TimeSpan.Zero), PageUrl: new Uri("http://localhost:8107/")));

        var page = RenderIn<PvSystem>(this, providers: providers);

        var inverter = page.Find("#inverter-editor");
        Assert.Contains("SolaX inverter", inverter.QuerySelector("#external-inverter-state")!.TextContent);
        Assert.Equal("/external/inverter/page", inverter.QuerySelector("#external-inverter-page-link")!.GetAttribute("href"));
        Assert.Empty(inverter.QuerySelectorAll("#inverter-none"));
    }

    [Fact]
    public void Without_an_inverter_plugin_the_section_says_how_to_add_one()
    {
        var providers = new FakeExternalProviders();
        providers.Set(new ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", HasToken: true, ExternalProviderState.Waiting));

        var page = RenderIn<PvSystem>(this, providers: providers);

        var none = page.Find("#inverter-editor #inverter-none");
        Assert.Contains(SettingsText.NoInverterPlugin, none.TextContent);
        // One visible link to the manual: the panel's; the tip's own copy is folded away.
        Assert.Single(page.FindAll("#inverter-editor a[href*='setting-up/inverter']:not(.plugin-help-tip-link)"));
    }

    [Fact]
    public void Without_a_plugin_state_to_show_the_warning_links_the_manual_itself()
    {
        var page = RenderIn<PvSystem>(this, providers: new FakeExternalProviders());

        Assert.Empty(page.FindAll("#external-inverter"));
        var none = page.Find("#inverter-editor #inverter-none");
        Assert.Contains("setting-up/inverter", none.QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public void The_installation_has_no_inverter_address_and_no_snapshot_only_the_grid_meter()
    {
        var page = Render();

        foreach (var gone in new[] { "Driver", "Topology", "Model", "Host", "Port", "UnitId" })
        {
            Assert.Empty(page.FindAll($"#pv-Pv-Inverter-{gone}"));
        }

        Assert.Empty(page.FindAll(".pv-snapshot"));
        Assert.Empty(page.FindAll("#pv-probes"));
        Assert.NotEmpty(page.FindAll("#pv-advanced #pv-Pv-Inverter-UnmeteredGridPhase"));
    }

    [Fact]
    public void A_group_whose_every_field_is_folded_under_advanced_shows_no_heading()
    {
        // On Settings the unmetered phase is the grid meter group's only field, and it is folded: an empty heading would remain.
        var page = Render();

        Assert.DoesNotContain(page.FindAll("#pv-editor h3"), heading => heading.TextContent == SettingsText.GroupGridMeter);
    }

    [Fact]
    public void The_car_has_a_tab_of_its_own_rather_than_a_line_of_text()
    {
        // The running facts the page used to repeat -- the site, the devices, the car and its limits --
        // are in the form above or on the Car page (#255).
        var page = Render(car: Car());

        Assert.Empty(page.FindAll(".car-link"));
        Assert.Contains("/settings/car", page.FindAll("a.tab").Select(tab => tab.GetAttribute("href")));
        Assert.Empty(page.FindAll("table.grid"));
    }

    [Fact]
    public void Without_a_login_offers_nothing_that_edits()
    {
        // Device addresses decide where Modbus writes go, so an open UI shows the form and lets nobody
        // use it (#204); the running view below was never editable at all.
        var page = Render();

        Assert.All(page.FindAll("input"), input => Assert.True(input.HasAttribute("disabled")));
        Assert.Empty(page.FindAll("button"));
        Assert.All(page.FindAll("select"), select => Assert.True(select.HasAttribute("disabled")));
        Assert.Contains("no login", page.Find("#pv-readonly").TextContent);
    }

    // -- MQTT (#143).

    [Fact]
    public void Says_plainly_when_neither_link_is_configured()
    {
        // Off is the default. Home Assistant's own form says it with its checkbox. The car's telemetry section is
        // gone (#486).
        var page = RenderIntegrations();

        Assert.Empty(page.FindAll("#ha-mqtt-off"));
        Assert.Empty(page.FindAll("#vehicle-telemetry"));
        Assert.Empty(page.FindAll("table.topics"));
    }

    [Fact]
    public void No_tab_tells_the_owner_to_edit_env_for_what_the_forms_do()
    {
        var off = RenderIntegrations().Markup;

        Assert.DoesNotContain("HomeAssistant__Enabled", off);
    }

    [Fact]
    public void The_broker_is_shown_once()
    {
        // The form edits the broker; the running details no longer repeat it.
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link()));

        Assert.DoesNotContain("mosquitto:1883", page.Find("#mqtt-editor").TextContent);
    }

    [Fact]
    public void Topics_are_folded_until_asked_for()
    {
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link()));

        var topics = page.Find("#ha-topics");
        Assert.Equal("details", topics.TagName, ignoreCase: true);
        Assert.False(topics.HasAttribute("open"));
        Assert.NotNull(topics.QuerySelector("table.topics"));
        Assert.NotNull(topics.Closest("#mqtt-editor"));
    }

    [Fact]
    public void The_retiring_notice_stays_visible()
    {
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link(), retiredDeviceIds: ["old_controller"]));

        Assert.Null(page.Find("#ha-mqtt-retiring").Closest("details"));
    }

    [Fact]
    public void Shows_the_prefix_every_topic_hangs_off()
    {
        // The one string nothing else prints: it is composed at startup from BaseTopic and Pv:Id, so it
        // is not guessable from either setting on its own.
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link()));

        Assert.Contains("gleanvolt/home-roof", page.Markup);
        Assert.Contains("gleanvolt/home-roof/availability", page.Markup);
        Assert.Contains("gleanvolt/home-roof/activate_target/set", page.Markup);

        // And the pattern for everything it does not list, or the table would read as the whole surface.
        Assert.Contains("{object_id}", page.Markup);
    }

    [Fact]
    public void Marks_the_topics_that_can_change_what_the_charger_is_doing()
    {
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link()));

        var rows = page.FindAll("table.topics tbody tr");
        var state = rows.Single(row => row.TextContent.Contains("gleanvolt/home-roof/state"));
        var activate = rows.Single(row => row.TextContent.Contains("activate_target/set"));

        Assert.Contains("out", state.TextContent);
        Assert.Contains("in", activate.TextContent);
    }

    [Fact]
    public void Lists_the_battery_hold_topics_only_when_the_feature_is_on()
    {
        Assert.DoesNotContain("battery_hold", RenderIntegrations(mqtt: Mqtt(homeAssistant: Link())).Markup);

        // A fresh context per render: bUnit registers services once.
        using var withHold = new BunitContext();
        var withHoldPage = RenderIn<Integrations>(withHold, mqtt: Mqtt(homeAssistant: Link(), batteryHold: true));

        Assert.Contains("gleanvolt/home-roof/battery_hold/set", withHoldPage.Markup);
    }

    [Fact]
    public void Warns_what_changing_the_device_id_costs()
    {
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link()));

        Assert.Contains("solax_controller", page.Markup);
        Assert.Contains("every graph starts again", page.Markup);
    }

    [Fact]
    public void Names_the_client_id_the_broker_knows_this_controller_by()
    {
        // What the broker's connection log and its ACL file call us -- the string to search for when
        // the broker is the suspect.
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link()));

        Assert.Contains("gleanvolt-controller-home-roof", page.Markup);
    }

    [Fact]
    public void Shows_the_retirement_lists_only_when_an_installation_carries_one()
    {
        Assert.Empty(RenderIntegrations(mqtt: Mqtt(homeAssistant: Link())).FindAll("#ha-mqtt-retiring"));

        using var retiring = new BunitContext();
        var retiringPage = RenderIn<Integrations>(retiring, mqtt: Mqtt(homeAssistant: Link(), retiredDeviceIds: ["old_controller"]));

        Assert.Contains("old_controller", retiringPage.Find("#ha-mqtt-retiring").TextContent);
    }

    [Fact]
    public void No_broker_password_reaches_an_unauthenticated_page()
    {
        // The structural half of the guarantee is the host's: with no login enforced it hands over a
        // null. This is the other half -- that a null renders as an explanation rather than as blank,
        // and that nothing secret is in the markup to be revealed by a view-source.
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link(password: null)));

        Assert.DoesNotContain("broker-secret", page.Markup);
        Assert.Contains("Web__PasswordHash", page.Markup);
        Assert.Empty(page.FindAll("button"));
    }

    [Fact]
    public void Does_not_claim_that_a_configured_link_is_a_working_one()
    {
        // The folded details were read at startup; the form's Test connection is what checks the broker.
        var page = RenderIntegrations(mqtt: Mqtt(homeAssistant: Link()));

        Assert.Contains("As the running controller uses them", page.Find("#ha-topics").TextContent);
    }

    // -- The API (#142).

    /// <summary>The form's editor with the given keys, as saved here.</summary>
    private static FakeIntegrationsEditor WithKeys(params (string Name, string Key)[] keys)
    {
        var editor = new FakeIntegrationsEditor();
        editor.Keys.AddRange(keys.Select(key => new ApiKeyEntry(key.Name, key.Key, SettingSource.SecretStore, IsPending: false)));
        return editor;
    }

    [Fact]
    public void With_the_api_off_shows_no_address_and_no_example()
    {
        // The form's checkbox says it is off; nothing describes a surface that is not there, and nothing
        // tells the owner to edit .env for what the checkbox does.
        var page = RenderIntegrations();

        Assert.Empty(page.FindAll("#api-example"));
        Assert.Empty(page.FindAll("#api-off"));
        Assert.DoesNotContain("openapi.json", page.Markup);
        Assert.DoesNotContain("Api__Enabled", page.Markup);
    }

    [Fact]
    public void Shows_where_the_api_is_and_links_to_what_answers_without_a_key()
    {
        var page = RenderIntegrations(api: Api());

        var form = page.Find("#api-editor");

        // Absolute, built from the address the browser used -- bUnit's is http://localhost/.
        Assert.Contains("http://localhost/api/v1", form.TextContent);

        var links = form.QuerySelectorAll("a").Select(link => link.GetAttribute("href")).ToList();
        Assert.Contains("http://localhost/api/v1", links);
        Assert.Contains("http://localhost/api/v1/openapi.json", links);
    }

    [Fact]
    public void States_the_configured_port_when_the_address_it_arrived_on_carries_none()
    {
        // A proxy answering on 80 leaves no port in the URL, and the direct LAN address is still
        // host:8090. bUnit's base URI has no port, which is exactly that case.
        var page = RenderIntegrations(api: Api());

        Assert.Contains("host:8090", page.Find("#api-editor").TextContent);
    }

    [Fact]
    public void One_keys_table()
    {
        var page = RenderIn<Integrations>(this, api: Api(), integrations: WithKeys(("claude-mcp", "k1"), ("dashboard", "k2")));

        var table = Assert.Single(page.FindAll("table"), table => table.QuerySelector("th")?.TextContent == "Name"
            && table.TextContent.Contains("claude-mcp"));
        Assert.Contains("dashboard", table.TextContent);
        Assert.NotNull(table.Closest("#api-editor"));
    }

    [Fact]
    public void No_api_key_reaches_an_unauthenticated_page()
    {
        // Signed out, nothing secret may be in the markup at all -- not masked, not in an attribute, not
        // in the example call.
        var page = RenderIn<Integrations>(this, api: Api(), integrations: WithKeys(("client", "a-real-key")));

        Assert.DoesNotContain("a-real-key", page.Markup);
        Assert.Contains("Web__PasswordHash", page.Find("#api-readonly").TextContent);

        // The example call still has to be useful, so the key is a placeholder rather than absent.
        Assert.Contains("Bearer &lt;key&gt;", page.Find("#api-example").InnerHtml);
    }

    [Fact]
    public void An_api_key_renders_masked_until_it_is_asked_for()
    {
        var page = RenderIn<Integrations>(this, api: Api(), integrations: WithKeys(("client", "a-real-key")), signedIn: true);

        Assert.DoesNotContain("a-real-key", page.Markup);

        page.Find("#api-keys").QuerySelectorAll("button").First(button => button.TextContent == "Reveal").Click();

        Assert.Contains("a-real-key", page.Find("#api-keys").TextContent);
    }

    [Fact]
    public void The_example_call_carries_this_installations_own_address()
    {
        // A line that can be pasted into a terminal on another machine and work, folded until wanted.
        var page = RenderIn<Integrations>(this, api: Api(), integrations: WithKeys(("client", "a-real-key")), signedIn: true);

        var example = page.Find("#api-example");
        Assert.Equal("details", example.TagName, ignoreCase: true);
        Assert.False(example.HasAttribute("open"));

        var call = example.QuerySelector("p.code-line")!.TextContent;
        Assert.Contains("curl -H \"Authorization: Bearer", call);
        Assert.Contains("http://localhost/api/v1/status", call);

        // Masked in the line, whole when copied -- so the command stays a command.
        Assert.DoesNotContain("a-real-key", call);
    }

    [Fact]
    public void Every_string_on_the_installation_page_comes_from_a_resource()
    {
        var page = PseudoLocale.Render(() => Render());

        PseudoLocale.AssertTranslated(
            page.Markup,
            "SolaX Acme", "SolaX Wallco", // the brands in the inverter and charger drop-downs: names, never translated
            "CZK EUR PLN", // the currencies: ISO codes, never translated
            "America/New_York UTC-05:00 Asia/Kolkata UTC+05:30 Europe/Prague UTC+01:00"); // the zones: tzdata names and offsets
    }

    [Fact]
    public void Every_string_on_the_forecast_and_prices_page_comes_from_a_resource()
    {
        var page = PseudoLocale.Render(() => RenderIn<ForecastPrices>(this));

        PseudoLocale.AssertTranslated(page.Markup);
    }

    [Fact]
    public void Every_string_on_the_integrations_page_comes_from_a_resource()
    {
        var page = PseudoLocale.Render(() => RenderIntegrations(
            mqtt: Mqtt(homeAssistant: Link(), batteryHold: true, retiredDeviceIds: ["solax_old"]),
            api: Api()));

        // Only the configuration's own values: host names, ids, topic paths and the example command.
        PseudoLocale.AssertTranslated(
            page.Markup,
            "mosquitto solax gleanvolt controller home roof homeassistant solax_controller solax_old vehicle id4 state",
            "curl Authorization Bearer http localhost status api openapi json home assistant availability set");
    }
}
