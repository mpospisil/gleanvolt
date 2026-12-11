using System.Text.Json;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;

namespace Gleanvolt.Hosting.HomeAssistant;

/// <summary>
/// Builds the MQTT topics and payloads for the Home Assistant integration: the retained discovery
/// configs that make HA auto-create the entities and the JSON state payload the sensors read from.
/// Pure — no I/O — so it can be unit-tested.
/// </summary>
public sealed class HaDiscovery
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private readonly HomeAssistantOptions _options;
    private readonly bool _batteryHoldEnabled;
    private readonly bool _vehicleFeedConfigured;
    private readonly IReadOnlyDictionary<string, object?> _device;

    // The PV system's id, which is what the topics are namespaced by: two installations on one broker
    // are two prefixes, not one prefix racing itself.
    private readonly string _systemId;

    // The unique-id root and the discovery node id, which are deliberately *not* the system id -- see
    // HomeAssistantOptions.DeviceId for what changing this costs. Empty there means "the system id",
    // which is what a fresh installation wants and what an existing one must not silently adopt.
    private readonly string _deviceId;

    private readonly string _tariffCurrency;

    /// <param name="site">
    /// The installation (issue #111). Its id namespaces every topic and its name is what Home Assistant
    /// shows on the device page — the system is the thing being controlled, so it is the thing the
    /// device is named after.
    /// </param>
    /// <param name="batteryHoldEnabled">
    /// Whether <c>BatteryHold:Enabled</c> is on. When it is off the feature is inert, so the switch is
    /// not published at all rather than published as a control that would do nothing.
    /// </param>
    /// <param name="vehicleFeedConfigured">
    /// Whether the car has a feed (issue #140): a car plugin remembered at the start. With none there is no
    /// feed whose health could be reported, so <b>Car feed</b> is not published at all rather than
    /// published as an entity that would say nothing — the same rule the battery-hold switch follows.
    /// </param>
    /// <param name="tariffCurrency">
    /// <c>Tariff:Currency</c> (issue #265): the <b>Grid price</b> sensor's unit is this per kWh, which is
    /// the form Home Assistant's energy dashboard takes a live price in.
    /// </param>
    public HaDiscovery(
        HomeAssistantOptions options,
        PvSystemInfo site,
        bool batteryHoldEnabled = false,
        bool vehicleFeedConfigured = false,
        string tariffCurrency = "CZK")
    {
        _options = options;
        _tariffCurrency = tariffCurrency;
        _batteryHoldEnabled = batteryHoldEnabled;
        _vehicleFeedConfigured = vehicleFeedConfigured;
        _systemId = site.Id;
        _deviceId = string.IsNullOrWhiteSpace(options.DeviceId) ? site.Id : options.DeviceId.Trim();
        _device = new Dictionary<string, object?>
        {
            // The device identity stays the unique-id root rather than following the system id: an
            // entity that moves between devices keeps its history, but only because its unique_id did
            // not move, and keeping the two together is what makes that easy to reason about.
            ["identifiers"] = new[] { _deviceId },
            ["name"] = site.Name,
            ["manufacturer"] = "gleanvolt-controller",
            ["model"] = "Live-solar charge control",
            // Shown on the device page in HA, so "which build is on the Pi?" is answerable without
            // an ssh session. Device metadata, not an entity -- it adds no row to any dashboard.
            ["sw_version"] = BuildInfo.Describe(),
        };
    }

    /// <summary>The PV system's id, which every topic this controller publishes is namespaced by.</summary>
    public string SystemId => _systemId;

    /// <summary>
    /// The client id the worker connects to the broker with. One per system, not per unique-id root:
    /// two installations on one broker must not fight over a session, and the topic prefix is what
    /// already tells them apart.
    ///
    /// <para>It lives here rather than in the worker because it is the name the broker's connection
    /// log and its ACL file know this controller by, which makes it something a configuration page has
    /// to be able to show (issue #143) — and there should be exactly one place that decides it.</para>
    /// </summary>
    public string ClientId => $"gleanvolt-controller-{_systemId}";

    /// <summary>
    /// The unique-id root actually in force: <c>HomeAssistant:DeviceId</c>, or the system's id when
    /// that is empty. The page shows this rather than the blank that produced it (issue #143), and the
    /// rule for reading it lives here, where the entities are built from it.
    /// </summary>
    public string DeviceId => _deviceId;

    /// <summary>Everything this controller publishes hangs off here: <c>{BaseTopic}/{Pv:Id}</c>.</summary>
    public string TopicPrefix => $"{_options.BaseTopic}/{_systemId}";

    public string AvailabilityTopic => $"{TopicPrefix}/availability";
    public string StateTopic => $"{TopicPrefix}/state";
    public string BatteryHoldCommandTopic => $"{TopicPrefix}/battery_hold/set";
    public string BatteryHoldStateTopic => $"{TopicPrefix}/battery_hold/state";
    public string StopServiceCommandTopic => $"{TopicPrefix}/stop_service/set";

    /// <summary>Object ids of the settable numbers, so the worker can subscribe and publish generically.</summary>
    public const string MinBatterySocNumber = "min_battery_soc";
    public const string ResumeMarginNumber = "resume_margin";
    public const string TargetEnergyNumber = "target_energy";
    public const string TargetRestSocNumber = "target_rest_soc";
    public const string FastEnergyNumber = "fast_energy";
    public const string FastTargetSocNumber = "fast_target_soc";
    public const string MinSolarSurplusNumber = "min_solar_surplus";
    /// <summary>Deprecated alias of <see cref="PriceLimitNumber"/>, removed in the release after next.</summary>
    public const string TargetPriceLimitNumber = "target_price_limit_max";

    /// <summary>
    /// The <b>price limit</b>: one value for every mode (2026-12-11), per kWh in the site currency. Each mode's switch
    /// turns it on or off; the per-mode numbers in <see cref="PriceLimitControls"/> and <see cref="TargetPriceLimitNumber"/>
    /// are deprecated aliases that show and set this same value.
    /// </summary>
    public const string PriceLimitNumber = "price_limit_max";

    /// <summary>A number's state: up to four decimals, so a price of 3.574 is not shown as 3.57.</summary>
    public static string NumberState(double value) => value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The <b>price limit</b> of each mode that buys from the grid: a switch (on or off) and a number (the limit,
    /// per kWh in the site currency), with the mode they belong to.
    /// Declared before <see cref="NumberObjectIds"/>, which reads it: static fields initialise in order.
    /// </summary>
    public static readonly IReadOnlyList<(string SwitchId, string NumberId, ChargeControlMode Mode, string Name)> PriceLimitControls =
    [
        ("fast_price_limit", "fast_price_limit_max", ChargeControlMode.FastNoBattery, "Fast price limit"),
        ("solar_grid_price_limit", "solar_grid_price_limit_max", ChargeControlMode.SolarGrid, "SolarGrid price limit"),
    ];

    public static readonly IReadOnlyList<string> NumberObjectIds =
        [MinBatterySocNumber, ResumeMarginNumber, TargetEnergyNumber,
         TargetRestSocNumber, FastEnergyNumber, FastTargetSocNumber, MinSolarSurplusNumber,
         PriceLimitNumber, .. PriceLimitControls.Select(control => control.NumberId), TargetPriceLimitNumber];

    /// <summary>
    /// The charging-priority select. Its own platform rather than a switch, because "Cheapest" and
    /// "Just in time" are two named choices rather than one thing being on or off — and a switch would
    /// have to decide which of them counted as off.
    /// </summary>
    public const string TargetPrioritySelect = "target_priority";

    /// <summary>
    /// What a fast charge is aiming at (#119): Full, Energy or Soc. A select for the same reason the
    /// priority is one — three named choices, none of which is the "off" a switch would need.
    /// </summary>
    public const string FastBasisSelect = "fast_basis";

    public static readonly IReadOnlyList<string> SelectObjectIds = [TargetPrioritySelect, FastBasisSelect];

    /// <summary>Object id of the departure-time text entity, which the worker subscribes to like a number.</summary>
    public const string TargetDepartureText = "target_departure";

    /// <summary>
    /// The fast charge's departure (#122). A text entity for the same reason the targeted one is:
    /// MQTT discovery has no datetime platform.
    /// </summary>
    public const string FastDepartureText = "fast_departure";

    public static readonly IReadOnlyList<string> TextObjectIds = [TargetDepartureText, FastDepartureText];

    /// <summary>
    /// Deprecated aliases of the price limit, removed in the release after next: the <b>low tariff only</b> switches
    /// (#274). On turns the mode's price limit on at the tariff's low price; off turns it off; they read on while the
    /// limit is on.
    /// </summary>
    public static readonly IReadOnlyList<(string ObjectId, ChargeControlMode Mode, string Name)> LowTariffSwitches =
    [
        ("fast_low_tariff_only", ChargeControlMode.FastNoBattery, "Fast low tariff only"),
        ("solar_grid_low_tariff_only", ChargeControlMode.SolarGrid, "SolarGrid low tariff only"),
    ];

    /// <summary>
    /// Forecasted's <b>until full</b> switch (#279): one session over several days. A switch on the same
    /// terms as the low-tariff ones: it changes how a mode a button started ends, and starts nothing.
    /// </summary>
    public const string UntilFullSwitch = "forecasted_until_full";

    /// <summary>
    /// <b>Sun only</b> on a targeted charge (#251): nothing bought from the grid. Held like the other
    /// target entities until <c>Activate target</c> applies it, and not kept across a restart.
    /// </summary>
    public const string TargetSunOnlySwitch = "target_sun_only";

    /// <summary>
    /// The <b>price limit</b> on a targeted charge: the car waits while the import price is above the limit, and the
    /// plan counts only on stretches under it. Held like <see cref="TargetSunOnlySwitch"/> until <c>Activate
    /// target</c> applies it; with sun only also on, sun only wins. Its limit is <see cref="TargetPriceLimitNumber"/>.
    /// </summary>
    public const string TargetPriceLimitSwitch = "target_price_limit";

    /// <summary>
    /// Deprecated alias, removed in the release after next: <b>low tariff only</b> on a targeted charge (#382), a
    /// price limit at the tariff's low price.
    /// </summary>
    public const string TargetLowTariffOnlySwitch = "target_low_tariff_only";

    public string SwitchCommandTopic(string objectId) => NumberCommandTopic(objectId);
    public string SwitchStateTopic(string objectId) => NumberStateTopic(objectId);

    /// <summary>
    /// The strategy buttons, in the order they are published: object id -> the mode each one starts.
    /// <c>Targeted</c> is deliberately absent — it needs an amount and a departure, so its action stays
    /// on <see cref="ActivateTargetCommandTopic"/>, next to the entities that carry them.
    ///
    /// <para><c>FastNoBattery</c> <b>is</b> here, and keeps its object id, even though #119 gave it an
    /// amount too. The difference from the targeted case is that its amount is optional: the press means
    /// something on its own, and with the basis left at Full it does exactly what it always did. Moving
    /// it to an activate-style topic would break every dashboard and automation that has this button on
    /// it, to express something the button can express perfectly well as it is.</para>
    /// </summary>
    public static readonly IReadOnlyList<(string ObjectId, ChargeControlMode Mode, string Name, string Icon)> StartButtons =
    [
        ("start_solar", ChargeControlMode.Solar, "Charge solar", "mdi:solar-power"),
        ("start_forecasted", ChargeControlMode.Forecasted, "Charge forecasted", "mdi:weather-partly-cloudy"),
        ("start_fast_no_battery", ChargeControlMode.FastNoBattery, "Charge fast", "mdi:lightning-bolt"),
        ("start_solar_grid", ChargeControlMode.SolarGrid, "Charge solar + grid", "mdi:solar-power-variant"),
    ];

    /// <summary>
    /// The off button. Deliberately not <c>stop_service</c>, which stays what it is: the one-way "take
    /// the controller off the air" button in the config panel. This one only stops the car.
    /// </summary>
    public const string ChargeOffButton = "charge_off";

    public string ButtonCommandTopic(string objectId) => $"{TopicPrefix}/{objectId}/set";

    public string ChargeOffCommandTopic => ButtonCommandTopic(ChargeOffButton);

    public string NumberCommandTopic(string objectId) => $"{TopicPrefix}/{objectId}/set";
    public string NumberStateTopic(string objectId) => $"{TopicPrefix}/{objectId}/state";

    /// <summary>Same shape as the number topics; separate methods only so call sites read as what they are.</summary>
    public string TextCommandTopic(string objectId) => NumberCommandTopic(objectId);
    public string TextStateTopic(string objectId) => NumberStateTopic(objectId);

    /// <summary>Same shape again; a select round-trips exactly as a number does.</summary>
    public string SelectCommandTopic(string objectId) => NumberCommandTopic(objectId);
    public string SelectStateTopic(string objectId) => NumberStateTopic(objectId);

    public string ActivateTargetCommandTopic => $"{TopicPrefix}/activate_target/set";

    /// <summary>
    /// The topics worth naming on a configuration page (issue #143): the ones that are not derived
    /// from an object id, and are therefore not guessable from the pattern the page states beside
    /// them. Everything else — every number, select, text and button — is
    /// <c>{TopicPrefix}/{object_id}/state</c> and <c>{TopicPrefix}/{object_id}/set</c>, and listing all
    /// forty of them would turn a reference into a dump.
    ///
    /// <para>Battery hold appears only when the feature is on, for the same reason its discovery config
    /// does: when it is off the switch is not published at all, so a page that listed its topics would
    /// be describing an entity that does not exist.</para>
    /// </summary>
    /// <returns>
    /// What each topic carries, the topic itself, and whether the controller <em>subscribes</em> to it
    /// — which is the difference between a topic that reports and one that can change what the charger
    /// is doing.
    /// </returns>
    public IEnumerable<(string Purpose, string Topic, bool Inbound, Phrase PurposePhrase)> WellKnownTopics()
    {
        yield return ("Availability", AvailabilityTopic, false, Phrase.Of("Topic.Availability"));
        yield return ("Status, as one JSON payload", StateTopic, false, Phrase.Of("Topic.State"));

        if (_batteryHoldEnabled)
        {
            yield return ("Battery hold", BatteryHoldStateTopic, false, Phrase.Of("Topic.BatteryHold"));
            yield return ("Battery hold, set", BatteryHoldCommandTopic, true, Phrase.Of("Topic.BatteryHoldSet"));
        }

        yield return ("Start a targeted charge", ActivateTargetCommandTopic, true, Phrase.Of("Topic.ActivateTarget"));
        yield return ("Stop the controller", StopServiceCommandTopic, true, Phrase.Of("Topic.StopService"));
    }

    public const string PayloadOnline = "online";
    public const string PayloadOffline = "offline";
    public const string PayloadOn = "ON";
    public const string PayloadOff = "OFF";

    /// <summary>
    /// Home Assistant's MQTT payload meaning "no value": it sets the sensor's state to <c>unknown</c>
    /// rather than storing the literal string (<c>PAYLOAD_NONE</c> in HA's mqtt component).
    /// </summary>
    public const string PayloadNone = "None";

    /// <summary>
    /// The <c>value_template</c> for a metric <see cref="StateJson"/> may omit — a nullable field, or
    /// any of the plan block outside the forecast-driven mode.
    /// <para>
    /// Home Assistant renders a sensor's template on <b>every</b> state message, whether or not the
    /// entity is available, so an unguarded <c>value_json.x</c> logs a "'dict object' has no attribute
    /// 'x'" warning on every publish — once per <c>StatusInterval</c>, per missing field, which fills
    /// the log on an idle site. Jinja's <c>default</c> filter short-circuits on an undefined variable
    /// without stringifying it (so nothing is logged), and substitutes
    /// <see cref="PayloadNone"/> — which is exactly the "report nothing" these entities were always
    /// meant to show.
    /// </para>
    /// Keep using a plain <c>value_json.x</c> template for keys that are always present; the
    /// asymmetry is the documentation of which metrics are optional.
    /// </summary>
    private static string Optional(string key) => $"{{{{ value_json.{key} | default('{PayloadNone}') }}}}";

    /// <summary>
    /// What Home Assistant sends when an MQTT button is pressed. Matched exactly on every button topic,
    /// and nothing else is accepted. The rule was written for <c>stop_service</c>, which cannot be
    /// undone from Home Assistant — once the service is down it publishes nothing and listens to
    /// nothing — and it holds for the rest: a stray retained payload or a hand-typed message must not
    /// be able to start the car charging either.
    /// </summary>
    public const string PayloadPress = "PRESS";

    public static bool IsPress(string? payload) =>
        string.Equals(payload, PayloadPress, StringComparison.Ordinal);

    public static string SwitchState(bool on) => on ? PayloadOn : PayloadOff;

    public static bool TryParseSwitch(string? payload, out bool on)
    {
        on = string.Equals(payload, PayloadOn, StringComparison.OrdinalIgnoreCase);
        return on || string.Equals(payload, PayloadOff, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Discovery config topics that older versions published but are no longer used. Publish an empty
    /// retained payload to each so Home Assistant removes the stale entity (e.g. the old switch).
    /// </summary>
    public IEnumerable<string> RetiredDiscoveryTopics()
    {
        yield return $"{_options.DiscoveryPrefix}/switch/{_deviceId}/charge_control/config";

        // The charge-mode select (issue #89). A mode is no longer something to pick: it is what a
        // button did, reported by the charge_mode sensor below. Retiring the config topic is what makes
        // Home Assistant delete the entity on its own, so nobody has to go and remove it by hand.
        yield return $"{_options.DiscoveryPrefix}/select/{_deviceId}/charge_mode/config";

        // The Forecasted mode's daily EV target and the entities that reported against it (issue
        // #217). The mode no longer takes a request for an amount -- an owner who wants to name one
        // wants Targeted -- so the number, the verdict it bought and the expectation it capped all
        // go. Retiring the configs is what makes Home Assistant delete the entities; without it every
        // existing installation keeps three ghosts that nothing will ever write to again.
        yield return $"{_options.DiscoveryPrefix}/number/{_deviceId}/daily_ev_target/config";
        yield return $"{_options.DiscoveryPrefix}/sensor/{_deviceId}/day_outlook/config";
        yield return $"{_options.DiscoveryPrefix}/sensor/{_deviceId}/ev_expected_today/config";

        // The Forecasted mode's session energy target (issue #249), for the same reason: the mode
        // takes no amount at all now. Capping the car is its own charge limit; an amount by a time is
        // Targeted.
        yield return $"{_options.DiscoveryPrefix}/number/{_deviceId}/session_energy_target/config";

        // Also retire the battery-hold entities while the feature is off, so turning it off actually
        // removes the switch from HA rather than leaving a retained config behind that does nothing.
        if (!_batteryHoldEnabled)
        {
            yield return $"{_options.DiscoveryPrefix}/switch/{_deviceId}/battery_hold/config";
            yield return $"{_options.DiscoveryPrefix}/sensor/{_deviceId}/battery_hold_target/config";
        }

        // Every config a former device id left on the broker (issue #111). Retained discovery messages
        // outlive the process that published them, so without this a renamed installation comes back as
        // two devices after the next restart -- the live one, and yesterday's, re-created from the
        // broker and permanently unavailable.
        //
        // Built by swapping the node-id segment of the configs this build publishes, rather than by a
        // second list that would go stale the first time an entity is added: what was published under
        // the old id is, by definition, what is published under the new one.
        foreach (var retired in _options.RetireDeviceIds.Where(id => !string.IsNullOrWhiteSpace(id)))
        {
            foreach (var topic in DiscoveryMessages().Select(message => message.Topic))
            {
                // {prefix}/{component}/{node}/{object}/config -- the node id is third from the end.
                var segments = topic.Split('/');
                segments[^3] = retired.Trim();
                yield return string.Join('/', segments);
            }
        }
    }

    /// <summary>
    /// Retained state topics under a prefix this installation used to publish on, to be cleared on
    /// connect. Nothing reads them once the discovery configs point elsewhere; they are cleared so that
    /// a person reading the broker sees one of everything rather than two.
    /// </summary>
    public IEnumerable<string> RetiredStateTopics()
    {
        foreach (var prefix in _options.RetireTopicPrefixes
            .Where(prefix => !string.IsNullOrWhiteSpace(prefix))
            .Select(prefix => prefix.Trim().TrimEnd('/')))
        {
            yield return $"{prefix}/availability";
            yield return $"{prefix}/state";
            yield return $"{prefix}/battery_hold/state";

            foreach (var objectId in NumberObjectIds.Concat(SelectObjectIds).Concat(TextObjectIds))
            {
                yield return $"{prefix}/{objectId}/state";
            }
        }
    }

    /// <summary>The retained discovery configs. Publish each on connect so HA (re)creates the entities.</summary>
    public IEnumerable<(string Topic, string Payload)> DiscoveryMessages()
    {
        // One button per strategy, plus Off (issue #89). Charging is started by an action and by
        // nothing else: each of these writes the charger's use-mode Fast and then selects its mode, so
        // a press does something on a charger sitting in Green rather than waiting for the wallbox to
        // have been set by hand.
        foreach (var (objectId, _, name, icon) in StartButtons)
        {
            yield return Button(objectId, name, icon, needsCharger: true);
        }

        yield return Button(ChargeOffButton, "Charge off", "mdi:stop-circle-outline");

        // The mode survives as state, read-only: the same string the select used to hold, from the same
        // field of the same payload.
        yield return Sensor("charge_mode", "Charge mode", template: "{{ value_json.mode }}", icon: "mdi:ev-station");
        yield return Sensor("control_state", "Control state", template: "{{ value_json.state }}", icon: "mdi:state-machine");
        yield return Sensor("charger_status", "Charger status", template: "{{ value_json.charger_status }}", icon: "mdi:ev-station");
        yield return Sensor("solar_power", "Solar power", template: "{{ value_json.solar_w }}", unit: "W", deviceClass: "power", stateClass: "measurement");
        // Deliberately next to the measured figure and published in every mode: the pair is the point,
        // and a comparison that only exists while the Forecasted mode is driving would be useless for
        // deciding whether to select it in the first place.
        yield return Sensor("forecast_power", "Forecast solar power", template: "{{ value_json.forecast_solar_w }}", unit: "W", deviceClass: "power", stateClass: "measurement");
        yield return Sensor("surplus", "Solar surplus", template: Optional("surplus_w"), unit: "W", deviceClass: "power", stateClass: "measurement");
        yield return Sensor("ev_power", "EV charging power", template: "{{ value_json.ev_power_w }}", unit: "W", deviceClass: "power", stateClass: "measurement");
        yield return Sensor("ev_current", "EV charging current", template: "{{ value_json.ev_current_a }}", unit: "A", deviceClass: "current", stateClass: "measurement");
        yield return Sensor("target_current", "Target charging current", template: Optional("target_a"), unit: "A", deviceClass: "current");
        yield return Sensor("active_current", "Active charging current", template: Optional("active_a"), unit: "A", deviceClass: "current");
        yield return Sensor("battery_soc", "Battery SOC", template: "{{ value_json.soc }}", unit: "%", deviceClass: "battery", stateClass: "measurement");
        yield return Sensor("battery_power", "Battery power", template: "{{ value_json.battery_w }}", unit: "W", deviceClass: "power", stateClass: "measurement");
        yield return Sensor("grid_power", "Grid power", template: "{{ value_json.grid_w }}", unit: "W", deviceClass: "power", stateClass: "measurement");

        if (_batteryHoldEnabled)
        {
            // The switch reports our own armed state, not a device read-back: the power-control block
            // is write-only (reading it returns the firmware version). A failed write therefore shows
            // up as the switch falling back to OFF, rather than as a success we assumed.
            yield return Config("switch", "battery_hold", new Dictionary<string, object?>
            {
                ["name"] = "Battery discharge hold",
                ["command_topic"] = BatteryHoldCommandTopic,
                ["state_topic"] = BatteryHoldStateTopic,
                ["payload_on"] = PayloadOn,
                ["payload_off"] = PayloadOff,
                ["icon"] = "mdi:battery-lock",
            });

            yield return Sensor(
                "battery_hold_target", "Battery hold target", template: Optional("hold_target_w"),
                unit: "W", deviceClass: "power");
        }

        // Forecast-driven mode (issue #22). Published unconditionally: the mode is selectable at
        // runtime, so the entities have to exist before it is picked. They simply report nothing while
        // another mode is active.
        yield return Sensor("plan_state", "Plan state", template: Optional("plan_reason"), icon: "mdi:text-box-outline");
        yield return Sensor("charge_window", "Charge window", template: Optional("window"), icon: "mdi:clock-outline");
        yield return Sensor("ev_budget", "EV energy budget", template: Optional("ev_budget_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("shortfall", "Projected shortfall", template: Optional("shortfall_kwh"), unit: "kWh", deviceClass: "energy");
        // The pair that says why the battery is or is not lending: what the pack has no room for, and
        // how much of that it may actually lend. Without them "paused with a full battery and sun on the
        // roof" took a code read to explain (issue #223).
        yield return Sensor("spill", "Surplus spill", template: Optional("spill_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("loan_headroom", "Loan headroom", template: Optional("loan_headroom_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("soc_floor", "Required SOC floor", template: Optional("soc_floor"), unit: "%", icon: "mdi:battery-arrow-down");
        // The unclamped floor next to the one in force: together they say whether the car is being held
        // back by the forecast or merely by the configured minimum, which is the first thing to look at
        // when a session pauses.
        yield return Sensor("soc_floor_traj", "Trajectory SOC floor", template: Optional("soc_floor_traj"), unit: "%", icon: "mdi:chart-line-variant");
        yield return Sensor("forecast_remaining", "Forecast remaining today", template: Optional("forecast_remaining_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("tomorrow_forecast", "Tomorrow forecast", template: Optional("tomorrow_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("forecast_accuracy", "Forecast accuracy", template: Optional("bias_percent"), unit: "%", icon: "mdi:chart-bell-curve");
        yield return Sensor("session_energy", "Session energy", template: "{{ value_json.session_kwh }}", unit: "kWh", deviceClass: "energy");
        yield return Sensor("loaned_today", "Battery loaned today", template: "{{ value_json.loaned_kwh }}", unit: "kWh", deviceClass: "energy");
        yield return Sensor("loan_power", "Battery loan power", template: "{{ value_json.loan_w }}", unit: "W", deviceClass: "power", stateClass: "measurement");

        yield return Number(MinBatterySocNumber, "Minimum battery SOC", min: RuntimeSettingLimits.MinBatterySocPercentMin, max: RuntimeSettingLimits.MinBatterySocPercentMax, step: 5, unit: "%", icon: "mdi:battery-arrow-down");
        yield return Number(ResumeMarginNumber, "SOC resume margin", min: RuntimeSettingLimits.SocResumeMarginPercentMin, max: RuntimeSettingLimits.SocResumeMarginPercentMax, step: 1, unit: "%", icon: "mdi:battery-arrow-up");
        yield return Config("switch", UntilFullSwitch, new Dictionary<string, object?>
        {
            ["name"] = "Forecasted until full",
            ["command_topic"] = SwitchCommandTopic(UntilFullSwitch),
            ["state_topic"] = SwitchStateTopic(UntilFullSwitch),
            ["payload_on"] = PayloadOn,
            ["payload_off"] = PayloadOff,
            ["icon"] = "mdi:calendar-sync",
        });

        // Targeted charging (issue #80). The mode needs no button of its own in the row above -- it
        // needs an amount, a time, and a press to apply both, which is what these three are. Published
        // unconditionally, like the forecast entities, because the mode can be started at any moment
        // and the controls have to exist before it is.
        yield return Number(TargetEnergyNumber, "Target energy", min: 0, max: 100, step: 0.5, unit: "kWh", icon: "mdi:battery-clock");

        // A text entity rather than a datetime one: MQTT discovery has no datetime platform. "07:00"
        // means the next 07:00, which is what somebody typing it at 22:00 means by it; a full
        // "2026-08-11 07:00" is there for the case where it isn't.
        // The empty alternation is not slack in the validation, it is the state this box spends most of
        // its life in (issue #117): with no target requested there is no departure, and the controller
        // says so by publishing nothing. A pattern that admits only present values made Home Assistant
        // reject that as a broken state and log an error -- on every connect, and every time a targeted
        // session finished. Nothing typed by a person is any more permitted than it was.
        yield return Text(
            TargetDepartureText,
            "Departure time",
            pattern: @"^$|^(\d{4}-\d{2}-\d{2}[ T])?\d{1,2}:\d{2}$",
            icon: "mdi:clock-outline");

        // The priority and its rest point (issue #101). Published beside the two halves they qualify,
        // and before the button that applies all four -- a dashboard laid out in publication order then
        // reads in the order the decision is actually made.
        yield return Select(
            TargetPrioritySelect,
            "Charge priority",
            [nameof(TargetedChargePriority.Cheapest), nameof(TargetedChargePriority.JustInTime)],
            icon: "mdi:timer-sand");

        yield return Number(TargetRestSocNumber, "Target rest SOC", min: 0, max: 100, step: 5, unit: "%", icon: "mdi:battery-80");

        // Sun only (#251), the last of the things the button applies. On the same terms as the priority:
        // held until the press, and a running request outranks it in the state.
        yield return Config("switch", TargetSunOnlySwitch, new Dictionary<string, object?>
        {
            ["name"] = "Target sun only",
            ["command_topic"] = SwitchCommandTopic(TargetSunOnlySwitch),
            ["state_topic"] = SwitchStateTopic(TargetSunOnlySwitch),
            ["payload_on"] = PayloadOn,
            ["payload_off"] = PayloadOff,
            ["icon"] = "mdi:solar-power",
        });

        // The price limit, on the same terms as sun only, which wins when both are on.
        yield return Config("switch", TargetPriceLimitSwitch, new Dictionary<string, object?>
        {
            ["name"] = "Target price limit",
            ["command_topic"] = SwitchCommandTopic(TargetPriceLimitSwitch),
            ["state_topic"] = SwitchStateTopic(TargetPriceLimitSwitch),
            ["payload_on"] = PayloadOn,
            ["payload_off"] = PayloadOff,
            ["icon"] = "mdi:cash-lock",
        });
        yield return Number(TargetPriceLimitNumber, "Target price limit (deprecated)", min: -100, max: 100, step: 0.001, unit: $"{_tariffCurrency}/kWh", icon: "mdi:cash-lock");

        // Deprecated alias of the price limit at the low tariff's price.
        yield return Config("switch", TargetLowTariffOnlySwitch, new Dictionary<string, object?>
        {
            ["name"] = "Target low tariff only",
            ["command_topic"] = SwitchCommandTopic(TargetLowTariffOnlySwitch),
            ["state_topic"] = SwitchStateTopic(TargetLowTariffOnlySwitch),
            ["payload_on"] = PayloadOn,
            ["payload_off"] = PayloadOff,
            ["icon"] = "mdi:clock-time-four-outline",
        });

        // Pressing this is what makes the two above real: it sets the request and then starts the mode,
        // the same order and the same seam the web page uses. The object id is unchanged from #80 on
        // purpose -- existing dashboards and automations keep working across this upgrade.
        yield return Button("activate_target", "Activate target", "mdi:play-circle-outline", needsCharger: true);

        yield return Sensor("target_plan_state", "Target plan state", template: Optional("target_reason"), icon: "mdi:text-box-outline");
        // Alongside target_solar rather than instead of it: the pair is the point. A zero solar share
        // against a non-zero surplus is the weak-sun day -- sun the roof will produce that the charger
        // cannot run on unaided -- and reporting only the share describes it as a dark one.
        yield return Sensor("target_forecast_surplus", "Target forecast surplus", template: Optional("target_forecast_surplus_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("target_solar", "Target solar energy", template: Optional("target_solar_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("target_grid", "Target grid energy", template: Optional("target_grid_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("target_expected", "Target expected", template: Optional("target_expected_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("target_shortfall", "Target shortfall", template: Optional("target_shortfall_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("target_pace", "Target charge pace", template: Optional("target_pace_kw"), unit: "kW", deviceClass: "power");
        yield return Sensor("target_grid_start", "Charging from", template: Optional("target_grid_start"), icon: "mdi:transmission-tower-import");
        yield return Sensor("target_hold_until", "Target hold until", template: Optional("target_hold_until"), icon: "mdi:timer-sand");

        // The fast charge's amount (#119). Published unconditionally, like the targeted entities above
        // and for the same reason: the mode can be started at any moment, so the controls have to exist
        // before it is. The basis comes first -- it decides which of the two boxes below is read -- and
        // the button that applies all three is the existing "Charge fast", which is why none appears here.
        yield return Select(
            FastBasisSelect,
            "Fast basis",
            [nameof(FastChargeBasis.Full), nameof(FastChargeBasis.Energy), nameof(FastChargeBasis.Soc)],
            icon: "mdi:flash-outline");

        yield return Number(FastEnergyNumber, "Fast energy", min: 0, max: 100, step: 0.5, unit: "kWh", icon: "mdi:flash");
        yield return Number(FastTargetSocNumber, "Fast target SOC", min: 0, max: 100, step: 5, unit: "%", icon: "mdi:battery-charging-60");

        // The departure, which defers the charge so it finishes just in time (#122). Same shape and
        // same parser as the targeted one above -- including the empty alternation, which is the state
        // this box spends most of its life in. That was issue #117 on the other entity; repeating it
        // here, having been told once, would be careless.
        yield return Text(
            FastDepartureText,
            "Fast departure",
            pattern: @"^$|^(\d{4}-\d{2}-\d{2}[ T])?\d{1,2}:\d{2}$",
            icon: "mdi:clock-fast");

        // A pair rather than one, on the same reasoning as target_solar and target_forecast_surplus
        // above: delivered on its own is half a story, and "8 kWh" means nothing without the number it
        // is counting towards. Both absent while the mode runs unlimited, which is how a dashboard shows
        // "the car decides" without a sensor saying so.
        yield return Sensor("fast_delivered", "Fast delivered", template: Optional("fast_delivered_kwh"), unit: "kWh", deviceClass: "energy");
        yield return Sensor("fast_target", "Fast target", template: Optional("fast_target_kwh"), unit: "kWh", deviceClass: "energy");

        // When a deferred charge starts, which is the one thing somebody looking at a car that is
        // plugged in and doing nothing at 23:00 actually wants to know.
        yield return Sensor("fast_start", "Fast start", template: Optional("fast_start"), icon: "mdi:clock-start");

        // The solar-grid mode's one number and its one verdict. Published unconditionally, like the
        // other modes' controls, so the minimum can be set before the button is pressed. The sensor is
        // the answer to "when will this switch itself off?" -- absent unless the mode is driving.
        yield return Number(MinSolarSurplusNumber, "Min solar surplus", min: RuntimeSettingLimits.MinSolarSurplusWattsMin, max: RuntimeSettingLimits.MinSolarSurplusWattsMax, step: 100, unit: "W", icon: "mdi:solar-power-variant");

        // The price limit: one value for every mode, and beside the controls of the two modes it narrows, a switch
        // each (and the deprecated per-mode numbers, which show and set the same value).
        yield return Number(PriceLimitNumber, "Price limit", min: -100, max: 100, step: 0.001, unit: $"{_tariffCurrency}/kWh", icon: "mdi:cash-lock");
        foreach (var (switchId, numberId, _, name) in PriceLimitControls)
        {
            yield return Config("switch", switchId, new Dictionary<string, object?>
            {
                ["name"] = name,
                ["command_topic"] = SwitchCommandTopic(switchId),
                ["state_topic"] = SwitchStateTopic(switchId),
                ["payload_on"] = PayloadOn,
                ["payload_off"] = PayloadOff,
                ["icon"] = "mdi:cash-lock",
            });
            yield return Number(numberId, $"{name} (deprecated)", min: -100, max: 100, step: 0.001, unit: $"{_tariffCurrency}/kWh", icon: "mdi:cash-lock");
        }

        // Deprecated aliases (low tariff only, #274): kept for one release so automations keep working.
        foreach (var (objectId, _, name) in LowTariffSwitches)
        {
            yield return Config("switch", objectId, new Dictionary<string, object?>
            {
                ["name"] = name,
                ["command_topic"] = SwitchCommandTopic(objectId),
                ["state_topic"] = SwitchStateTopic(objectId),
                ["payload_on"] = PayloadOn,
                ["payload_off"] = PayloadOff,
                ["icon"] = "mdi:cash-clock",
            });
        }
        yield return Sensor("sun_until", "Sun until", template: Optional("sun_until"), icon: "mdi:weather-sunset-down");

        // The tariff (issue #265). Published whatever the provider: it is switched on Settings at
        // runtime, so the entities have to exist before a tariff does. With none, the fields are
        // absent and all three read unknown -- no tariff, not a tariff that is always high.
        yield return Config("binary_sensor", "low_tariff", new Dictionary<string, object?>
        {
            ["name"] = "Low tariff",
            ["state_topic"] = StateTopic,
            // ON/OFF in the payload itself, so the one guarded template every optional field uses is
            // enough: an absent field is HA's "no value", never OFF.
            ["value_template"] = Optional("low_tariff"),
            ["icon"] = "mdi:cash-clock",
        });
        yield return Sensor("tariff_change", "Tariff change", template: Optional("tariff_change"), deviceClass: "timestamp", icon: "mdi:clock-end");
        // No device class: "monetary" means an amount of money, and this is a rate per kWh. Unit and
        // a measurement state class are what the energy dashboard's "entity with current price" wants.
        yield return Sensor(
            "grid_price", "Grid price", template: Optional("grid_price"),
            unit: $"{_tariffCurrency}/kWh", stateClass: "measurement", icon: "mdi:cash");

        yield return Config("binary_sensor", "car_connected", new Dictionary<string, object?>
        {
            ["name"] = "Car connected",
            ["state_topic"] = StateTopic,
            ["value_template"] = "{{ 'ON' if value_json.car_connected else 'OFF' }}",
            ["device_class"] = "plug",
        });

        // The vehicle feed's health (issue #140). Its whole reason for existing is that "the reading is
        // old" and "the portal wants you in a browser" need different things from the owner, and only
        // the second one is worth a notification at two in the morning -- so the state is the enum,
        // compared by an automation, and the sentence rides along as an attribute for the message body.
        //
        // Published only when a feed exists: an installation with no manufacturer service has nothing
        // to report and gets no entity, rather than one stuck on a value that means nothing.
        if (_vehicleFeedConfigured)
        {
            yield return Config("sensor", "car_feed", new Dictionary<string, object?>
            {
                ["name"] = "Car feed",
                ["state_topic"] = StateTopic,
                ["value_template"] = "{{ value_json.car_feed }}",
                ["json_attributes_topic"] = StateTopic,
                ["json_attributes_template"] = "{{ {'reason': value_json.car_feed_reason} | to_json }}",
                ["icon"] = "mdi:car-connected",
            });
        }

        // Whether Gleanvolt can control the charger (#441), with the reason as an attribute, as the car feed does.
        yield return Config("sensor", "charger", new Dictionary<string, object?>
        {
            ["name"] = "Charger",
            ["state_topic"] = StateTopic,
            ["value_template"] = "{{ value_json.charger }}",
            ["json_attributes_topic"] = StateTopic,
            ["json_attributes_template"] = "{{ {'reason': value_json.charger_reason} | to_json }}",
            ["icon"] = "mdi:ev-plug-type2",
        });

        // The same fact as a problem sensor (#513), for an automation that only asks "is something wrong":
        // ON while Gleanvolt can't control the charger. Named for the problem, as a problem sensor reads.
        yield return Config("binary_sensor", "charger_unavailable", new Dictionary<string, object?>
        {
            ["name"] = "Charger unavailable",
            ["state_topic"] = StateTopic,
            ["value_template"] = "{{ 'OFF' if value_json.charger_available | default(true) else 'ON' }}",
            ["device_class"] = "problem",
        });

        // When the running mode was suspended for the charger (#441, #513); unknown while nothing is.
        yield return Sensor("suspended_since", "Suspended since", template: Optional("suspended_since"), deviceClass: "timestamp", icon: "mdi:pause-circle-outline");

        yield return Config("binary_sensor", "holding_control", new Dictionary<string, object?>
        {
            ["name"] = "Charging now",
            ["state_topic"] = StateTopic,
            ["value_template"] = "{{ 'ON' if value_json.holding else 'OFF' }}",
            ["icon"] = "mdi:transmission-tower",
        });

        // Stops the whole service, gracefully -- the charger paused, the session closed, the store
        // flushed -- and it then stays stopped until somebody starts the container again on the Pi.
        // Home Assistant cannot start it back: the service is what speaks MQTT, so pressing this is
        // the last thing this device does until an ssh session (deploy/README.md, "Stopping and
        // starting the controller").
        //
        // entity_category "config" keeps it off the auto-generated dashboard card and in the device's
        // configuration panel instead, which is the right amount of friction for a one-way control.
        // The shared availability topic does the rest of the work: within a few seconds of the press
        // the button greys out, which is how a dashboard says "it worked".
        yield return Config("button", "stop_service", new Dictionary<string, object?>
        {
            ["name"] = "Stop service",
            ["command_topic"] = StopServiceCommandTopic,
            ["payload_press"] = PayloadPress,
            ["entity_category"] = "config",
            ["icon"] = "mdi:stop-circle-outline",
        });
    }

    /// <summary>The JSON state payload the sensors read from (via value_template). Null metrics are omitted.</summary>
    /// <param name="s">The last completed poll.</param>
    /// <param name="vehicleFeed">
    /// The manufacturer feed's health (issue #140), or null when none is configured. It rides on this
    /// payload rather than on a topic of its own because the <b>Car feed</b> sensor reads its state and
    /// its attribute from one message, and two topics could disagree for a status interval.
    /// </param>
    /// <param name="tariff">
    /// The tariff schedule (issue #265), or null for none, read at the poll's own timestamp so the rate
    /// and the figures beside it describe the same instant.
    /// </param>
    public string StateJson(
        ChargeControlStatus s, VehicleSourceHealth? vehicleFeed = null, TariffTimeline? tariff = null, Func<decimal?>? importPrice = null)
    {
        var payload = new Dictionary<string, object?>
        {
            ["state"] = s.State.ToString(),
            ["mode"] = s.Mode.ToString(),
            ["charger_status"] = s.ChargerStatus.ToString(),
            ["car_connected"] = s.CarConnected,
            ["solar_w"] = Math.Round(s.SolarPowerWatts),
            ["forecast_solar_w"] = Math.Round(s.ForecastSolarPowerWatts),
            ["surplus_w"] = s.SurplusWatts is null ? null : Math.Round(s.SurplusWatts.Value),
            ["ev_power_w"] = Math.Round(s.EvChargerPowerWatts),
            ["ev_current_a"] = s.EvChargingCurrentAmps,
            ["target_a"] = s.TargetCurrentAmps,
            ["active_a"] = s.ActiveCurrentAmps,
            ["soc"] = Math.Round(s.BatterySocPercent),
            ["battery_w"] = Math.Round(s.BatteryPowerWatts),
            // Positive = importing, negative = exporting (this project's convention; the SolaX meter
            // register itself uses the opposite sign and is negated on read).
            ["grid_w"] = Math.Round(s.GridPowerWatts),
            ["holding"] = s.HoldingControl,
            ["dry_run"] = s.DryRun,
            ["hold_target_w"] = s.BatteryHoldTargetWatts is null ? null : Math.Round(s.BatteryHoldTargetWatts.Value),
            ["loan_w"] = Math.Round(s.LoanPowerWatts),
            ["session_kwh"] = Math.Round(s.SessionEnergyWh / 1000, 2),
            ["loaned_kwh"] = Math.Round(s.LoanedTodayWh / 1000, 2),
            ["tomorrow_kwh"] = s.TomorrowForecastWh is null ? null : Math.Round(s.TomorrowForecastWh.Value / 1000, 1),
            ["car_feed"] = vehicleFeed?.State.ToString(),
            ["car_feed_reason"] = vehicleFeed?.Message,
            ["charger"] = (s.Charger?.State ?? ChargerAvailabilityState.Available).ToString(),
            ["charger_reason"] = s.Charger?.Reason,
            ["charger_available"] = s.Charger?.Available ?? true,
            ["suspended_since"] = s.SuspendedSince,
        };

        // The plan block is present only in the forecast-driven mode; in the others the entities go
        // unavailable rather than reporting stale numbers from a plan nothing is acting on.
        if (s.Plan is { } plan)
        {
            payload["plan_reason"] = plan.Reason;
            payload["window"] = plan.NextFeasibleWindow is { } window
                ? $"{window.Start.LocalDateTime:HH:mm}-{window.End.LocalDateTime:HH:mm}"
                : "none";
            payload["ev_budget_kwh"] = Math.Round(plan.FeasibleEvEnergyWh / 1000, 1);
            payload["shortfall_kwh"] = Math.Round(plan.ShortfallWh / 1000, 1);
            payload["spill_kwh"] = Math.Round(plan.SpillWh / 1000, 1);
            payload["loan_headroom_kwh"] = Math.Round(plan.LoanHeadroomWh / 1000, 1);
            payload["soc_floor"] = Math.Round(plan.RequiredSocFloorPercent);
            payload["soc_floor_traj"] = Math.Round(plan.TrajectorySocFloorPercent);
            payload["forecast_remaining_kwh"] = Math.Round(plan.RemainingPvWh / 1000, 1);
            payload["bias_percent"] = Math.Round(plan.BiasFactor * 100);
        }

        // The target block follows the same rule the plan block does: present only while the mode that
        // owns it is driving, so no dashboard can show a target nothing is working towards.
        if (s.TargetedPlan is { } target)
        {
            payload["target_reason"] = target.Reason;
            payload["target_forecast_surplus_kwh"] = Math.Round(target.ForecastSurplusWh / 1000, 1);
            payload["target_solar_kwh"] = Math.Round(target.SolarEnergyWh / 1000, 1);
            payload["target_grid_kwh"] = Math.Round(target.GridEnergyWh / 1000, 1);
            payload["target_expected_kwh"] = Math.Round(target.ExpectedEnergyWh / 1000, 1);
            payload["target_shortfall_kwh"] = Math.Round(target.ShortfallWh / 1000, 1);
            payload["target_pace_kw"] = Math.Round(target.RequiredPaceWatts / 1000, 2);
            payload["target_grid_start"] = target.GridStart is { } start
                ? $"{start.LocalDateTime:HH:mm}"
                : "none";

            // "none" rather than absent, so a dashboard shows that nothing is being held rather than
            // an unavailable entity that reads the same as a broken feed.
            payload["target_hold_until"] = target.HoldUntil is { } release
                ? $"{release.LocalDateTime:HH:mm}"
                : "none";
        }

        // Absent, not zero, while the fast mode runs unlimited or another mode is driving: nothing was
        // asked for, and "0.0 kWh delivered of 0.0" is a sentence about nothing. The status only carries
        // this while FastNoBattery is the mode driving, so there is nothing here to scope again.
        if (s.FastCharge is { } fast)
        {
            payload["fast_delivered_kwh"] = Math.Round(fast.DeliveredWh / 1000, 2);
            payload["fast_target_kwh"] = Math.Round(fast.Limit.RequiredEnergyWh / 1000, 2);

            // "none" rather than absent once a charge is running, so a dashboard shows that this one
            // starts immediately rather than an unavailable entity that reads like a broken feed. The
            // same choice target_grid_start makes just above.
            payload["fast_start"] = fast.Plan is { } schedule
                ? $"{schedule.StartNoLaterThan.LocalDateTime:HH:mm}"
                : "none";
        }

        // "none" once the forecast has spoken and has no sun left -- the mode is about to end itself --
        // and absent while there is no usable forecast, which is a different fact: nobody knows.
        if (s.SolarGrid is { ForecastUsable: true } solarGrid)
        {
            payload["sun_until"] = solarGrid.SunUntil is { } until
                ? $"{until.LocalDateTime:HH:mm}"
                : "none";
        }

        // Absent with no tariff, and absent where the schedule says nothing (a change beyond what the
        // provider knows, a window with no price): unknown in Home Assistant, never a made-up value.
        if (tariff?.WindowAt(s.Timestamp) is { } rate)
        {
            payload["low_tariff"] = SwitchState(rate.Rate == TariffRate.Low);
            payload["tariff_change"] = tariff.NextChangeAfter(s.Timestamp)?.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            // What a grid kWh costs: under spot import the tariff's own price is only the distribution, so the
            // resolved price is passed in when there is one (#544).
            payload["grid_price"] = (importPrice is null ? tariff.PriceAt(s.Timestamp) : importPrice()) is { } price
                ? Math.Round(price, 4)
                : null;
        }

        // Dictionary null values are serialised as JSON null regardless of the ignore condition, so
        // drop them explicitly to keep the payload clean.
        var present = payload.Where(kvp => kvp.Value is not null).ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
        return JsonSerializer.Serialize(present, Json);
    }

    /// <summary>
    /// Parses a departure the way somebody types it: a bare <c>HH:mm</c> means the <b>next</b>
    /// occurrence of that time — which is what "07:00" typed at 22:00 means — and a full
    /// <c>yyyy-MM-dd HH:mm</c> means exactly itself. Anything else is refused, so a stray payload on
    /// the topic cannot silently become a departure.
    ///
    /// <para>Composed through <paramref name="zone"/> rather than the machine's local time, so the
    /// answer is the site's clock and a DST boundary between now and then cannot move it by an hour.</para>
    /// </summary>
    public static bool TryParseDeparture(string? payload, DateTimeOffset now, TimeZoneInfo zone, out DateTimeOffset departure)
    {
        departure = default;

        var text = payload?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var styles = System.Globalization.DateTimeStyles.None;
        var localNow = TimeZoneInfo.ConvertTime(now, zone);

        if (DateTime.TryParseExact(text, ["HH:mm", "H:mm"], culture, styles, out var timeOnly))
        {
            var candidate = localNow.Date + timeOnly.TimeOfDay;
            departure = Compose(candidate, zone);

            // Today's 07:00 is in the past at 22:00, and the request that matters is tomorrow's.
            if (departure <= now)
            {
                departure = Compose(candidate.AddDays(1), zone);
            }

            return true;
        }

        string[] stampFormats = ["yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss"];
        if (DateTime.TryParseExact(text, stampFormats, culture, styles, out var stamp))
        {
            departure = Compose(stamp, zone);
            return true;
        }

        return false;
    }

    private static DateTimeOffset Compose(DateTime local, TimeZoneInfo zone) =>
        new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone.GetUtcOffset(local));

    // A press and nothing else: an MQTT button has no state topic, so what a dashboard shows after a
    // press is whatever the entities it acted on report next.
    // A start button is also unavailable while the charger is (#441): Home Assistant greys it out rather than
    // offering a press that is refused. Both conditions must hold, the service online and the charger available.
    private (string Topic, string Payload) Button(string objectId, string name, string icon, bool needsCharger = false)
    {
        var config = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["command_topic"] = ButtonCommandTopic(objectId),
            ["payload_press"] = PayloadPress,
            ["icon"] = icon,
        };

        if (needsCharger)
        {
            config["availability"] = new object[]
            {
                new Dictionary<string, string> { ["topic"] = AvailabilityTopic },
                new Dictionary<string, string>
                {
                    ["topic"] = StateTopic,
                    ["value_template"] = "{{ '" + PayloadOnline + "' if value_json.charger_available | default(true) else '" + PayloadOffline + "' }}",
                },
            };
            config["availability_mode"] = "all";
        }

        return Config("button", objectId, config);
    }

    // A free-text control. Home Assistant has no datetime platform over MQTT discovery, so the
    // departure arrives as text and is parsed here; the pattern only keeps the obvious typos out of
    // the round trip, and TryParseDeparture is what actually decides.
    private (string Topic, string Payload) Text(string objectId, string name, string pattern, string icon) =>
        Config("text", objectId, new Dictionary<string, object?>
        {
            ["name"] = name,
            ["command_topic"] = TextCommandTopic(objectId),
            ["state_topic"] = TextStateTopic(objectId),
            ["pattern"] = pattern,
            ["max"] = 16,
            ["icon"] = icon,
        });

    // A settable number. Unlike the sensors it has its own state topic rather than reading the shared
    // JSON payload, so Home Assistant's optimistic update and our echo agree on one value.
    private (string Topic, string Payload) Number(
        string objectId, string name, double min, double max, double step, string unit, string icon) =>
        Config("number", objectId, new Dictionary<string, object?>
        {
            ["name"] = name,
            ["command_topic"] = NumberCommandTopic(objectId),
            ["state_topic"] = NumberStateTopic(objectId),
            ["min"] = min,
            ["max"] = max,
            ["step"] = step,
            ["unit_of_measurement"] = unit,
            ["mode"] = "box",
            ["icon"] = icon,
        });

    // A named choice. Like Number it carries its own state topic rather than reading the shared JSON
    // payload, so Home Assistant's optimistic update and our echo agree on one value.
    private (string Topic, string Payload) Select(string objectId, string name, string[] options, string icon) =>
        Config("select", objectId, new Dictionary<string, object?>
        {
            ["name"] = name,
            ["command_topic"] = SelectCommandTopic(objectId),
            ["state_topic"] = SelectStateTopic(objectId),
            ["options"] = options,
            ["icon"] = icon,
        });

    private (string, string) Sensor(string objectId, string name, string template, string? unit = null, string? deviceClass = null, string? stateClass = null, string? icon = null)
    {
        var config = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["state_topic"] = StateTopic,
            ["value_template"] = template,
            ["unit_of_measurement"] = unit,
            ["device_class"] = deviceClass,
            ["state_class"] = stateClass,
            ["icon"] = icon,
        };
        return Config("sensor", objectId, config);
    }

    private (string Topic, string Payload) Config(string component, string objectId, Dictionary<string, object?> config)
    {
        config["unique_id"] = $"{_deviceId}_{objectId}";

        // An entity with its own list of conditions (#441) carries it instead: Home Assistant takes one or the other.
        if (!config.ContainsKey("availability"))
        {
            config["availability_topic"] = AvailabilityTopic;
        }

        config["payload_available"] = PayloadOnline;
        config["payload_not_available"] = PayloadOffline;
        config["device"] = _device;

        // Dictionary null values are serialised as JSON null regardless of the ignore condition, and
        // Home Assistant rejects the whole config on a null field (e.g. "icon": null). Drop them.
        var present = config.Where(kvp => kvp.Value is not null).ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

        var topic = $"{_options.DiscoveryPrefix}/{component}/{_deviceId}/{objectId}/config";
        return (topic, JsonSerializer.Serialize(present, Json));
    }
}
