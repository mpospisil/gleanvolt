using System.Text.Json;
using System.Text.RegularExpressions;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.HomeAssistant;
using Gleanvolt.Devices;

namespace Gleanvolt.Hosting.Tests;

public class HaDiscoveryTests
{
    private static readonly HomeAssistantOptions Options = new()
    {
        BaseTopic = "solax",
        DeviceId = "solax_controller",
        DiscoveryPrefix = "homeassistant",
    };

    private static readonly HaDiscovery Discovery = new(Options, Sites.Home);

    private static readonly HaDiscovery DiscoveryWithBatteryHold = new(Options, Sites.Home, batteryHoldEnabled: true);

    private static readonly HaDiscovery DiscoveryWithVehicleFeed =
        new(Options, Sites.Home, vehicleFeedConfigured: true);

    private static ChargeControlStatus Status(
        ChargeControlMode mode = ChargeControlMode.Solar,
        ChargeControlState state = ChargeControlState.Charging,
        double? surplus = 4180.7,
        int? target = 6,
        int? active = 16,
        bool holdActive = true,
        double? holdTarget = -2450.4,
        SolarDayPlan? plan = null,
        double loanWatts = 0,
        double? tomorrow = 24500) =>
        new(mode, DryRun: true, HoldingControl: true, state, surplus, target, active, BatterySocPercent: 98.6,
            ChargerStatus: EvChargerStatus.Charging, CarConnected: true, SolarPowerWatts: 7010.4,
            ForecastSolarPowerWatts: 6488.6,
            EvChargerPowerWatts: 10784.9, EvChargingCurrentAmps: 16, BatteryPowerWatts: -1250.2,
            GridPowerWatts: 1601.4,
            BatteryHoldEnabled: true, BatteryHoldRequested: true, BatteryHoldActive: holdActive,
            BatteryHoldTargetWatts: holdTarget, Plan: plan, LoanPowerWatts: loanWatts, SessionEnergyWh: 8400,
            LoanedTodayWh: 1800, TomorrowForecastWh: tomorrow, Timestamp: DateTimeOffset.UtcNow);

    /// <summary>Everything nullable actually null — no surplus, no target, no hold, no plan.</summary>
    private static ChargeControlStatus IdleStatus() =>
        Status(mode: ChargeControlMode.Off, state: ChargeControlState.Disabled, surplus: null, target: null,
            active: null, holdActive: false, holdTarget: null, plan: null, tomorrow: null);

    [Fact]
    public void Topics_FollowTheConfiguredPrefixes()
    {
        Assert.Equal("solax/home-roof/availability", Discovery.AvailabilityTopic);
        Assert.Equal("solax/home-roof/state", Discovery.StateTopic);
        Assert.Equal("solax/home-roof/start_solar/set", Discovery.ButtonCommandTopic("start_solar"));
        Assert.Equal("solax/home-roof/charge_off/set", Discovery.ChargeOffCommandTopic);
    }

    [Fact]
    public void DiscoveryMessages_PublishNoModeSelect()
    {
        // #89: charging is started by an action. Nothing offers a *mode* to pick any more.
        //
        // Narrowed from "no select at all" by #101, which adds one -- the charge priority. The two are
        // different in the way that matters here: a mode select was a second way to start charging, in
        // competition with the buttons, whereas the priority only qualifies a target that the activate
        // button still has to apply. Nothing about it can put the charger into a mode.
        //
        // Narrowed again by #274 for the two low-tariff-only switches, on the same terms: each only holds
        // back a mode a button started, and neither can start one. And by #279 for Forecasted until
        // full, which only changes how a Forecasted session a button started ends. And by #251 for
        // target sun only, which like the priority only qualifies a target the activate button applies,
        // and by #382 for target low tariff only, on the same terms -- and the price limits that replaced the
        // low-tariff-only switches, which hold back the same way.
        var messages = Discovery.DiscoveryMessages().ToList();
        var allowedSwitches = HaDiscovery.LowTariffSwitches.Select(entry => $"/switch/solax_controller/{entry.ObjectId}/")
            .Append($"/switch/solax_controller/{HaDiscovery.UntilFullSwitch}/")
            .Append($"/switch/solax_controller/{HaDiscovery.TargetSunOnlySwitch}/")
            .Append($"/switch/solax_controller/{HaDiscovery.TargetLowTariffOnlySwitch}/")
            .Concat(HaDiscovery.PriceLimitControls.Select(control => $"/switch/solax_controller/{control.SwitchId}/"))
            .Append($"/switch/solax_controller/{HaDiscovery.TargetPriceLimitSwitch}/")
            .ToList();

        Assert.DoesNotContain(messages, m => m.Topic.Contains("/select/solax_controller/mode/"));
        Assert.DoesNotContain(messages, m => m.Topic.Contains("/select/solax_controller/charge_mode/"));
        Assert.DoesNotContain(messages, m => m.Topic.Contains("/switch/") && !allowedSwitches.Any(m.Topic.Contains));
        Assert.Contains(messages, m => m.Topic == "homeassistant/select/solax_controller/target_priority/config");
        Assert.Contains(messages, m => m.Topic == "homeassistant/sensor/solax_controller/control_state/config");
        Assert.Contains(messages, m => m.Topic == "homeassistant/binary_sensor/solax_controller/holding_control/config");
    }

    [Theory]
    [InlineData("homeassistant/button/solax_controller/start_solar/config")]
    [InlineData("homeassistant/button/solax_controller/start_forecasted/config")]
    [InlineData("homeassistant/button/solax_controller/start_fast_no_battery/config")]
    [InlineData("homeassistant/button/solax_controller/activate_target/config")]
    [InlineData("homeassistant/button/solax_controller/charge_off/config")]
    public void DiscoveryMessages_IncludeAButtonPerStrategyPlusOff(string topic) =>
        Assert.Contains(Discovery.DiscoveryMessages(), m => m.Topic == topic);

    [Fact]
    public void EveryStrategyButtonTakesOnlyAPressOnItsOwnTopic()
    {
        foreach (var (objectId, _, name, _) in HaDiscovery.StartButtons)
        {
            var message = Discovery.DiscoveryMessages()
                .Single(m => m.Topic == $"homeassistant/button/solax_controller/{objectId}/config");

            using var json = JsonDocument.Parse(message.Payload);
            var config = json.RootElement;

            Assert.Equal(name, config.GetProperty("name").GetString());
            Assert.Equal($"solax/home-roof/{objectId}/set", config.GetProperty("command_topic").GetString());
            Assert.Equal(HaDiscovery.PayloadPress, config.GetProperty("payload_press").GetString());

            // A button has no state; anything that claimed otherwise would give HA a topic nobody
            // publishes to and an entity permanently "unknown".
            Assert.False(config.TryGetProperty("state_topic", out _));
        }
    }

    [Fact]
    public void TheModeSurvivesAsAReadOnlySensor()
    {
        var message = Discovery.DiscoveryMessages()
            .Single(m => m.Topic == "homeassistant/sensor/solax_controller/charge_mode/config");

        using var json = JsonDocument.Parse(message.Payload);
        var config = json.RootElement;

        Assert.Equal("Charge mode", config.GetProperty("name").GetString());
        Assert.Equal(Discovery.StateTopic, config.GetProperty("state_topic").GetString());
        Assert.Equal("{{ value_json.mode }}", config.GetProperty("value_template").GetString());
        Assert.False(config.TryGetProperty("command_topic", out _));
    }

    [Fact]
    public void TheRetiredSelectIsRemovedFromHomeAssistantOnItsOwn()
    {
        // An empty retained payload to the old config topic is what deletes the entity, so an upgrade
        // does not leave a dead select behind for somebody to notice and remove by hand.
        Assert.Contains(
            "homeassistant/select/solax_controller/charge_mode/config",
            Discovery.RetiredDiscoveryTopics());
    }

    [Fact]
    public void NoDiscoveryMessageNamesTheRetiredModeCommandTopic()
    {
        Assert.DoesNotContain(
            Discovery.DiscoveryMessages(),
            m => m.Payload.Contains("charge_mode/set") || m.Payload.Contains("charge_mode/state"));
    }

    [Theory]
    [InlineData("homeassistant/sensor/solax_controller/charger_status/config")]
    [InlineData("homeassistant/sensor/solax_controller/solar_power/config")]
    [InlineData("homeassistant/sensor/solax_controller/ev_power/config")]
    [InlineData("homeassistant/sensor/solax_controller/ev_current/config")]
    [InlineData("homeassistant/binary_sensor/solax_controller/car_connected/config")]
    [InlineData("homeassistant/sensor/solax_controller/grid_power/config")]
    [InlineData("homeassistant/sensor/solax_controller/battery_power/config")]
    public void DiscoveryMessages_IncludeTheTelemetrySensors(string topic) =>
        Assert.Contains(Discovery.DiscoveryMessages(), m => m.Topic == topic);

    [Fact]
    public void StateJson_IncludesTheTelemetryFields()
    {
        using var json = JsonDocument.Parse(Discovery.StateJson(Status()));
        var s = json.RootElement;

        Assert.Equal("Charging", s.GetProperty("charger_status").GetString());
        Assert.True(s.GetProperty("car_connected").GetBoolean());
        Assert.Equal(7010, s.GetProperty("solar_w").GetDouble());
        Assert.Equal(10785, s.GetProperty("ev_power_w").GetDouble());
        Assert.Equal(16, s.GetProperty("ev_current_a").GetInt32());
    }

    [Fact]
    public void BatteryHoldTopics_FollowTheConfiguredPrefixes()
    {
        Assert.Equal("solax/home-roof/battery_hold/set", Discovery.BatteryHoldCommandTopic);
        Assert.Equal("solax/home-roof/battery_hold/state", Discovery.BatteryHoldStateTopic);
    }

    [Fact]
    public void DiscoveryMessages_PublishTheBatteryHoldSwitch_OnlyWhenTheFeatureIsEnabled()
    {
        const string switchTopic = "homeassistant/switch/solax_controller/battery_hold/config";

        // Off: the feature is inert, so publishing a switch would offer a control that does nothing.
        Assert.DoesNotContain(Discovery.DiscoveryMessages(), m => m.Topic == switchTopic);
        Assert.Contains(switchTopic, Discovery.RetiredDiscoveryTopics());

        var messages = DiscoveryWithBatteryHold.DiscoveryMessages().ToList();
        var switchMsg = messages.Single(m => m.Topic == switchTopic);
        using var json = JsonDocument.Parse(switchMsg.Payload);
        var s = json.RootElement;

        Assert.Equal("solax_controller_battery_hold", s.GetProperty("unique_id").GetString());
        Assert.Equal(Discovery.BatteryHoldCommandTopic, s.GetProperty("command_topic").GetString());
        Assert.Equal(Discovery.BatteryHoldStateTopic, s.GetProperty("state_topic").GetString());
        Assert.Equal("ON", s.GetProperty("payload_on").GetString());
        Assert.Equal("OFF", s.GetProperty("payload_off").GetString());

        Assert.Contains(messages, m => m.Topic == "homeassistant/sensor/solax_controller/battery_hold_target/config");
        Assert.DoesNotContain(switchTopic, DiscoveryWithBatteryHold.RetiredDiscoveryTopics());
    }

    [Fact]
    public void DiscoveryMessages_IncludeTheStopServiceButton()
    {
        var messages = Discovery.DiscoveryMessages().ToList();

        var buttonMsg = messages.Single(m => m.Topic == "homeassistant/button/solax_controller/stop_service/config");
        using var json = JsonDocument.Parse(buttonMsg.Payload);
        var s = json.RootElement;

        Assert.Equal("solax_controller_stop_service", s.GetProperty("unique_id").GetString());
        Assert.Equal("solax/home-roof/stop_service/set", Discovery.StopServiceCommandTopic);
        Assert.Equal(Discovery.StopServiceCommandTopic, s.GetProperty("command_topic").GetString());
        Assert.Equal("PRESS", s.GetProperty("payload_press").GetString());

        // Kept out of the auto-generated dashboard card: a control that cannot be undone from Home
        // Assistant belongs in the device's configuration panel, not next to the charge mode.
        Assert.Equal("config", s.GetProperty("entity_category").GetString());

        // The availability topic is what makes the press visible -- the button greys out when the
        // service it stopped goes offline.
        Assert.Equal(Discovery.AvailabilityTopic, s.GetProperty("availability_topic").GetString());
    }

    [Theory]
    [InlineData("PRESS", true)]
    [InlineData("press", false)]
    [InlineData("ON", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsPress_AcceptsOnlyTheExactPayload(string? payload, bool expected) =>
        Assert.Equal(expected, HaDiscovery.IsPress(payload));

    [Theory]
    [InlineData("ON", true)]
    [InlineData("off", false)]
    public void TryParseSwitch_AcceptsThePayloads(string payload, bool expected)
    {
        Assert.True(HaDiscovery.TryParseSwitch(payload, out var on));
        Assert.Equal(expected, on);
    }

    [Fact]
    public void TryParseSwitch_RejectsUnknown() =>
        Assert.False(HaDiscovery.TryParseSwitch("maybe", out _));

    [Fact]
    public void StateJson_CarriesTheBatteryHoldTargetAndPower()
    {
        using var json = JsonDocument.Parse(Discovery.StateJson(Status()));
        var s = json.RootElement;

        Assert.Equal(-1250, s.GetProperty("battery_w").GetDouble());
        Assert.Equal(-2450, s.GetProperty("hold_target_w").GetDouble());
    }

    [Fact]
    public void StateJson_CarriesGridPower_PositiveWhenImporting()
    {
        using var json = JsonDocument.Parse(Discovery.StateJson(Status()));

        Assert.Equal(1601, json.RootElement.GetProperty("grid_w").GetDouble());
    }

    [Fact]
    public void StateJson_OmitsTheHoldTargetWhenNotHeld()
    {
        using var json = JsonDocument.Parse(Discovery.StateJson(Status(holdActive: false, holdTarget: null)));

        Assert.False(json.RootElement.TryGetProperty("hold_target_w", out _));
    }

    [Fact]
    public void DiscoveryMessages_NeverContainNullFields()
    {
        // Home Assistant rejects a whole config on any null field (e.g. "icon": null), which silently
        // drops the entity. So every payload must omit unset keys rather than send null.
        foreach (var (topic, payload) in DiscoveryWithBatteryHold.DiscoveryMessages())
        {
            using var json = JsonDocument.Parse(payload);
            foreach (var property in json.RootElement.EnumerateObject())
            {
                Assert.False(property.Value.ValueKind == JsonValueKind.Null, $"{topic} has null field '{property.Name}'");
            }
        }
    }

    [Fact]
    public void DiscoveryMessages_GuardEverySensorKeyTheStatePayloadCanOmit()
    {
        // Home Assistant renders a sensor's value_template on every state message, whether or not the
        // entity is available. So an unguarded value_json.x on a key StateJson omits logs a
        // "'dict object' has no attribute 'x'" warning once per StatusInterval, per missing field --
        // which fills the log on an idle site. The optional keys are derived from an all-nulls payload
        // rather than listed here, so a new nullable metric cannot quietly reintroduce the noise.
        using var idle = JsonDocument.Parse(DiscoveryWithBatteryHold.StateJson(IdleStatus()));
        var present = idle.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();

        foreach (var (topic, payload) in DiscoveryWithBatteryHold.DiscoveryMessages())
        {
            using var config = JsonDocument.Parse(payload);
            if (!config.RootElement.TryGetProperty("value_template", out var templateNode))
            {
                continue;
            }

            var template = templateNode.GetString()!;
            foreach (var match in Regex.Matches(template, @"value_json\.(\w+)").Cast<Match>())
            {
                var key = match.Groups[1].Value;
                if (present.Contains(key))
                {
                    continue;
                }

                Assert.Contains("| default(", template);
            }
        }
    }

    [Fact]
    public void TheChargerEntityCarriesItsStateAndTheReason()
    {
        var message = Discovery.DiscoveryMessages()
            .Single(m => m.Topic == "homeassistant/sensor/solax_controller/charger/config");

        using var json = JsonDocument.Parse(message.Payload);
        var config = json.RootElement;

        Assert.Equal("Charger", config.GetProperty("name").GetString());
        Assert.Equal("{{ value_json.charger }}", config.GetProperty("value_template").GetString());
        Assert.Contains("charger_reason", config.GetProperty("json_attributes_template").GetString());
    }

    [Fact]
    public void StateJson_SaysWhetherTheChargerCanBeControlled()
    {
        using var available = JsonDocument.Parse(Discovery.StateJson(Status()));
        Assert.Equal("Available", available.RootElement.GetProperty("charger").GetString());
        Assert.True(available.RootElement.GetProperty("charger_available").GetBoolean());

        using var unavailable = JsonDocument.Parse(Discovery.StateJson(Status() with
        {
            Charger = new ChargerAvailability(ChargerAvailabilityState.NoPlugin, "No charger plugin is connected."),
        }));
        Assert.Equal("NoPlugin", unavailable.RootElement.GetProperty("charger").GetString());
        Assert.False(unavailable.RootElement.GetProperty("charger_available").GetBoolean());
        Assert.Equal("No charger plugin is connected.", unavailable.RootElement.GetProperty("charger_reason").GetString());
    }

    [Fact]
    public void TheChargerUnavailableSensorIsAProblemThatIsOnWhileTheChargerCantBeControlled()
    {
        var message = Discovery.DiscoveryMessages()
            .Single(m => m.Topic == "homeassistant/binary_sensor/solax_controller/charger_unavailable/config");

        using var json = JsonDocument.Parse(message.Payload);
        var config = json.RootElement;

        Assert.Equal("Charger unavailable", config.GetProperty("name").GetString());
        Assert.Equal("problem", config.GetProperty("device_class").GetString());
        Assert.Equal(
            "{{ 'OFF' if value_json.charger_available | default(true) else 'ON' }}",
            config.GetProperty("value_template").GetString());
    }

    [Fact]
    public void SuspendedSinceIsATimestampThatIsUnknownWhileNothingIsSuspended()
    {
        var message = Discovery.DiscoveryMessages()
            .Single(m => m.Topic == "homeassistant/sensor/solax_controller/suspended_since/config");

        using var json = JsonDocument.Parse(message.Payload);
        var config = json.RootElement;
        Assert.Equal("Suspended since", config.GetProperty("name").GetString());
        Assert.Equal("timestamp", config.GetProperty("device_class").GetString());
        Assert.Contains("| default(", config.GetProperty("value_template").GetString());

        using var running = JsonDocument.Parse(Discovery.StateJson(Status()));
        Assert.False(running.RootElement.TryGetProperty("suspended_since", out _));

        var since = new DateTimeOffset(2026, 12, 3, 18, 5, 0, TimeSpan.FromHours(1));
        using var suspended = JsonDocument.Parse(Discovery.StateJson(Status() with { SuspendedSince = since }));
        Assert.Equal(since, suspended.RootElement.GetProperty("suspended_since").GetDateTimeOffset());
    }

    [Fact]
    public void TheStartButtonsAreUnavailableWhileTheChargerIs_ButChargeOffIsNot()
    {
        var messages = Discovery.DiscoveryMessages().ToList();

        foreach (var objectId in HaDiscovery.StartButtons.Select(button => button.ObjectId).Append("activate_target"))
        {
            using var json = JsonDocument.Parse(messages.Single(m => m.Topic == $"homeassistant/button/solax_controller/{objectId}/config").Payload);
            var config = json.RootElement;

            Assert.Equal("all", config.GetProperty("availability_mode").GetString());
            Assert.False(config.TryGetProperty("availability_topic", out _));
            var conditions = config.GetProperty("availability").EnumerateArray().ToList();
            Assert.Equal(2, conditions.Count);
            Assert.Contains("charger_available", conditions[1].GetProperty("value_template").GetString());
        }

        using var off = JsonDocument.Parse(messages.Single(m => m.Topic == $"homeassistant/button/solax_controller/{HaDiscovery.ChargeOffButton}/config").Payload);
        Assert.True(off.RootElement.TryGetProperty("availability_topic", out _));
        Assert.False(off.RootElement.TryGetProperty("availability", out _));
    }

    [Fact]
    public void NoVehicleFeed_PublishesNoCarFeedEntity()
    {
        // An installation with no manufacturer update service has nothing to report, and an entity
        // stuck on a value that means nothing is worse than no entity -- the same rule the battery
        // hold switch follows when its feature is off.
        Assert.DoesNotContain(
            Discovery.DiscoveryMessages(),
            m => m.Topic == "homeassistant/sensor/solax_controller/car_feed/config");
    }

    [Fact]
    public void TheCarFeedCarriesTheStateForAnAutomationAndTheSentenceForTheMessage()
    {
        // Issue #140: "stale" and "sign-in required" need different things from the owner, and only
        // the second is worth a notification at two in the morning. So the state is the thing an
        // automation compares, and the sentence rides along as an attribute for the body of it.
        var message = DiscoveryWithVehicleFeed.DiscoveryMessages()
            .Single(m => m.Topic == "homeassistant/sensor/solax_controller/car_feed/config");

        using var json = JsonDocument.Parse(message.Payload);
        var config = json.RootElement;

        Assert.Equal("Car feed", config.GetProperty("name").GetString());
        Assert.Equal("solax/home-roof/state", config.GetProperty("state_topic").GetString());
        Assert.Equal("{{ value_json.car_feed }}", config.GetProperty("value_template").GetString());
        Assert.Equal("solax/home-roof/state", config.GetProperty("json_attributes_topic").GetString());
        Assert.Contains("car_feed_reason", config.GetProperty("json_attributes_template").GetString());
    }

    [Fact]
    public void StateJson_CarriesTheFeedsHealthAndItsSentence()
    {
        using var json = JsonDocument.Parse(DiscoveryWithVehicleFeed.StateJson(
            Status(),
            VehicleSourceHealth.NeedsOwner("The portal is showing a consent screen; open it in a browser.")));

        Assert.Equal("NeedsOwner", json.RootElement.GetProperty("car_feed").GetString());
        Assert.Contains("consent screen", json.RootElement.GetProperty("car_feed_reason").GetString());
    }

    [Fact]
    public void StateJson_OmitsTheFeedEntirelyWhenNoneIsConfigured()
    {
        using var json = JsonDocument.Parse(Discovery.StateJson(Status()));

        Assert.False(json.RootElement.TryGetProperty("car_feed", out _));
        Assert.False(json.RootElement.TryGetProperty("car_feed_reason", out _));
    }

    [Fact]
    public void RetiredDiscoveryTopics_IncludeTheOldSwitch()
    {
        Assert.Contains("homeassistant/switch/solax_controller/charge_control/config", Discovery.RetiredDiscoveryTopics());
    }

    // Issue #217. Dropping them from discovery is not enough: their configs are retained on the
    // broker, so without retiring them every existing installation keeps three entities that nothing
    // will ever write to again.
    [Theory]
    [InlineData("homeassistant/number/solax_controller/daily_ev_target/config")]
    [InlineData("homeassistant/sensor/solax_controller/day_outlook/config")]
    [InlineData("homeassistant/sensor/solax_controller/ev_expected_today/config")]
    public void RetiredDiscoveryTopics_IncludeTheDailyEvTargetAndWhatReportedAgainstIt(string topic)
    {
        Assert.Contains(topic, Discovery.RetiredDiscoveryTopics());
        Assert.DoesNotContain(topic, Discovery.DiscoveryMessages().Select(m => m.Topic));
    }

    // Issue #249: the session energy target goes the same way, and for the same reason.
    [Fact]
    public void RetiredDiscoveryTopics_IncludeTheSessionEnergyTarget()
    {
        const string topic = "homeassistant/number/solax_controller/session_energy_target/config";

        Assert.Contains(topic, Discovery.RetiredDiscoveryTopics());
        Assert.DoesNotContain(topic, Discovery.DiscoveryMessages().Select(m => m.Topic));
    }

    [Fact]
    public void StateJson_SerialisesEveryFieldTheSensorsReference()
    {
        using var json = JsonDocument.Parse(Discovery.StateJson(Status()));
        var s = json.RootElement;

        Assert.Equal("Charging", s.GetProperty("state").GetString());
        Assert.Equal("Solar", s.GetProperty("mode").GetString());
        Assert.Equal(4181, s.GetProperty("surplus_w").GetDouble());
        Assert.Equal(6, s.GetProperty("target_a").GetInt32());
        Assert.Equal(16, s.GetProperty("active_a").GetInt32());
        Assert.Equal(99, s.GetProperty("soc").GetDouble());
        Assert.True(s.GetProperty("holding").GetBoolean());
    }

    [Fact]
    public void StateJson_OmitsNullMetricsWhenIdle()
    {
        var status = Status(mode: ChargeControlMode.Off, state: ChargeControlState.Disabled, surplus: null, target: null, active: null);

        using var json = JsonDocument.Parse(Discovery.StateJson(status));

        Assert.False(json.RootElement.TryGetProperty("target_a", out _));
        Assert.Equal("Disabled", json.RootElement.GetProperty("state").GetString());
    }

    private static SolarDayPlan TestPlan() => new(
        RemainingPvWh: 11_000,
        ShoulderEnergyWh: 3400,
        PlateauEnergyWh: 11_000,
        PlateauClaimedByBatteryWh: 500,
        ExpectedHouseWh: 2300,
        BatteryToFullWh: 3900,
        EvBudgetWh: 10_500,
        FeasibleEvEnergyWh: 10_500,
        // Local-kind instants: the payload renders the window in local time, so a UTC literal would
        // make this test depend on the machine's timezone.
        NextFeasibleWindow: (new DateTimeOffset(new DateTime(2026, 7, 27, 12, 30, 0, DateTimeKind.Local)), new DateTimeOffset(new DateTime(2026, 7, 27, 15, 50, 0, DateTimeKind.Local))),
        RequiredSocFloorPercent: 62,
        // Lower than the floor in force: the 62% is the owner's clamp, not the forecast's own line.
        TrajectorySocFloorPercent: 20,
        SpillWh: 1500,
        LoanableWh: 2700,
        ShortfallWh: 4400,
        BiasFactor: 0.94,
        Deadline: new DateTimeOffset(2026, 7, 27, 19, 0, 0, TimeSpan.Zero),
        ForecastAsOf: new DateTimeOffset(2026, 7, 27, 9, 0, 0, TimeSpan.Zero),
        IsUsable: true,
        Reason: "Tight day: 10.5kWh for the car",
        Timeline: []);

    [Theory]
    [InlineData("homeassistant/sensor/solax_controller/plan_state/config")]
    [InlineData("homeassistant/sensor/solax_controller/charge_window/config")]
    [InlineData("homeassistant/sensor/solax_controller/ev_budget/config")]
    [InlineData("homeassistant/sensor/solax_controller/shortfall/config")]
    [InlineData("homeassistant/sensor/solax_controller/spill/config")]
    [InlineData("homeassistant/sensor/solax_controller/loan_headroom/config")]
    [InlineData("homeassistant/sensor/solax_controller/soc_floor/config")]
    [InlineData("homeassistant/sensor/solax_controller/soc_floor_traj/config")]
    [InlineData("homeassistant/sensor/solax_controller/forecast_power/config")]
    [InlineData("homeassistant/sensor/solax_controller/forecast_remaining/config")]
    [InlineData("homeassistant/sensor/solax_controller/tomorrow_forecast/config")]
    [InlineData("homeassistant/sensor/solax_controller/forecast_accuracy/config")]
    [InlineData("homeassistant/sensor/solax_controller/session_energy/config")]
    [InlineData("homeassistant/sensor/solax_controller/loaned_today/config")]
    [InlineData("homeassistant/sensor/solax_controller/loan_power/config")]
    public void DiscoveryMessages_IncludeTheForecastPlanSensors(string topic) =>
        Assert.Contains(Discovery.DiscoveryMessages(), m => m.Topic == topic);

    [Theory]
    [InlineData("min_battery_soc")]
    [InlineData("resume_margin")]
    [InlineData("min_solar_surplus")]
    public void DiscoveryMessages_IncludeTheSettableNumbers(string objectId)
    {
        var message = Discovery.DiscoveryMessages()
            .Single(m => m.Topic == $"homeassistant/number/solax_controller/{objectId}/config");

        using var json = JsonDocument.Parse(message.Payload);
        var s = json.RootElement;

        Assert.Equal(Discovery.NumberCommandTopic(objectId), s.GetProperty("command_topic").GetString());
        Assert.Equal(Discovery.NumberStateTopic(objectId), s.GetProperty("state_topic").GetString());
        Assert.Equal($"solax_controller_{objectId}", s.GetProperty("unique_id").GetString());
    }

    [Fact]
    public void NumberTopics_FollowTheConfiguredPrefixes()
    {
        Assert.Equal("solax/home-roof/min_battery_soc/set", Discovery.NumberCommandTopic("min_battery_soc"));
        Assert.Equal("solax/home-roof/min_battery_soc/state", Discovery.NumberStateTopic("min_battery_soc"));
    }

    [Fact]
    public void StateJson_CarriesThePlanWhenTheForecastModeIsDriving()
    {
        using var json = JsonDocument.Parse(Discovery.StateJson(Status(mode: ChargeControlMode.Forecasted, plan: TestPlan(), loanWatts: 1140)));
        var s = json.RootElement;

        Assert.Equal("12:30-15:50", s.GetProperty("window").GetString());
        Assert.Equal(10.5, s.GetProperty("ev_budget_kwh").GetDouble());
        Assert.Equal(4.4, s.GetProperty("shortfall_kwh").GetDouble());
        // The pair that says why the pack is or is not lending (#223): 1.5kWh it has no room for, and a
        // headroom bounded by it rather than by the 2.7kWh of room above the floor.
        Assert.Equal(1.5, s.GetProperty("spill_kwh").GetDouble());
        Assert.Equal(1.5, s.GetProperty("loan_headroom_kwh").GetDouble());
        Assert.Equal(62, s.GetProperty("soc_floor").GetDouble());
        Assert.Equal(20, s.GetProperty("soc_floor_traj").GetDouble());
        Assert.Equal(11, s.GetProperty("forecast_remaining_kwh").GetDouble());
        Assert.Equal(94, s.GetProperty("bias_percent").GetDouble());
        Assert.Equal(1140, s.GetProperty("loan_w").GetDouble());
        Assert.Equal(8.4, s.GetProperty("session_kwh").GetDouble());
        Assert.Equal(1.8, s.GetProperty("loaned_kwh").GetDouble());
        Assert.Equal(24.5, s.GetProperty("tomorrow_kwh").GetDouble());
    }

    [Fact]
    public void StateJson_CarriesTheForecastPowerBesideTheMeasuredOneInEveryMode()
    {
        // Off, so the plan block is absent -- the forecast/actual pair must survive that, because it is
        // how you decide whether to select the Forecasted mode in the first place.
        using var json = JsonDocument.Parse(Discovery.StateJson(Status(mode: ChargeControlMode.Off)));
        var s = json.RootElement;

        Assert.Equal(7010, s.GetProperty("solar_w").GetDouble());
        Assert.Equal(6489, s.GetProperty("forecast_solar_w").GetDouble());
        Assert.False(s.TryGetProperty("plan_reason", out _));
    }

    [Fact]
    public void StateJson_OmitsThePlanBlockInTheOtherModes()
    {
        // Reporting a stale plan nothing is acting on would be worse than reporting nothing.
        using var json = JsonDocument.Parse(Discovery.StateJson(Status()));

        Assert.False(json.RootElement.TryGetProperty("plan_reason", out _));
        Assert.False(json.RootElement.TryGetProperty("soc_floor", out _));
    }

    [Fact]
    public void SunUntil_IsPublishedOnlyWhileTheSolarGridModeHasAForecastVerdict()
    {
        Assert.Contains(Discovery.DiscoveryMessages(), m => m.Topic == "homeassistant/sensor/solax_controller/sun_until/config");

        var at = new DateTimeOffset(new DateTime(2026, 9, 12, 12, 0, 0, DateTimeKind.Local));
        var sunny = new SolarGridOutlook(2000, at, ForecastUsable: true, NextSunAt: at, SunUntil: at.AddHours(4.5), "sunny");

        string? SunUntil(ChargeControlStatus status)
        {
            using var json = JsonDocument.Parse(Discovery.StateJson(status));
            return json.RootElement.TryGetProperty("sun_until", out var value) ? value.GetString() : null;
        }

        Assert.Null(SunUntil(Status()));
        Assert.Equal("16:30", SunUntil(Status(mode: ChargeControlMode.SolarGrid) with { SolarGrid = sunny }));

        // "none" is the forecast saying the day is over; absent is nobody knowing.
        Assert.Equal("none", SunUntil(Status(mode: ChargeControlMode.SolarGrid) with { SolarGrid = sunny with { NextSunAt = null, SunUntil = null } }));
        Assert.Null(SunUntil(Status(mode: ChargeControlMode.SolarGrid) with { SolarGrid = SolarGridOutlook.Unavailable(2000, at, "no forecast") }));
    }

    [Fact]
    public void TheModeSensorReportsEveryModeByName()
    {
        // The sensor reads value_json.mode, so the string it shows is the enum name -- the same string
        // the select's options used to be, which is what keeps existing dashboards readable.
        foreach (var mode in Enum.GetValues<ChargeControlMode>())
        {
            using var json = JsonDocument.Parse(Discovery.StateJson(Status(mode: mode)));

            Assert.Equal(mode.ToString(), json.RootElement.GetProperty("mode").GetString());
        }
    }

    // -- What a configuration page is allowed to say about the topics (#143).

    [Fact]
    public void WellKnownTopics_AreTheOnesThatAreNotGuessableFromAnObjectId()
    {
        // The list is deliberately short: everything derived from an object id follows the pattern the
        // page states beside it, and printing all forty would turn a reference into a dump.
        var topics = Discovery.WellKnownTopics().ToList();

        Assert.Contains(topics, topic => topic.Topic == Discovery.AvailabilityTopic);
        Assert.Contains(topics, topic => topic.Topic == Discovery.StateTopic);
        Assert.Contains(topics, topic => topic.Topic == Discovery.ActivateTargetCommandTopic);
        Assert.Contains(topics, topic => topic.Topic == Discovery.StopServiceCommandTopic);
        Assert.DoesNotContain(topics, topic => topic.Topic == Discovery.ChargeOffCommandTopic);

        // Every one of them hangs off the prefix, which is the string the page exists to print.
        Assert.All(topics, topic => Assert.StartsWith(Discovery.TopicPrefix, topic.Topic, StringComparison.Ordinal));
    }

    [Fact]
    public void WellKnownTopics_MarkTheOnesThatCanChangeWhatTheChargerIsDoing()
    {
        var topics = Discovery.WellKnownTopics().ToList();

        Assert.False(Assert.Single(topics, topic => topic.Topic == Discovery.StateTopic).Inbound);
        Assert.True(Assert.Single(topics, topic => topic.Topic == Discovery.ActivateTargetCommandTopic).Inbound);
    }

    [Fact]
    public void WellKnownTopics_NameBatteryHoldOnlyWhenTheFeatureIsOn()
    {
        // With the feature off the switch is not published at all, so a page listing its topics would
        // be describing an entity that does not exist.
        Assert.DoesNotContain(
            Discovery.WellKnownTopics(), topic => topic.Topic.Contains("battery_hold", StringComparison.Ordinal));

        Assert.Contains(
            DiscoveryWithBatteryHold.WellKnownTopics(),
            topic => topic.Topic == DiscoveryWithBatteryHold.BatteryHoldCommandTopic);
    }

    [Fact]
    public void TheClientIdIsPerSystemRatherThanPerUniqueIdRoot()
    {
        // Two installations on one broker must not fight over a session. The unique-id root is pinned
        // to something else here, and the client id must not follow it.
        Assert.Equal("gleanvolt-controller-home-roof", Discovery.ClientId);
    }

    [Fact]
    public void TheDeviceIdInForceFallsBackToTheSystemId()
    {
        Assert.Equal("solax_controller", Discovery.DeviceId);
        Assert.Equal(Sites.Home.Id, new HaDiscovery(new HomeAssistantOptions(), Sites.Home).DeviceId);
    }

    [Fact]
    public void ThePriceLimitIsOneNumber_AndThePerModeOnesAreMarkedDeprecated()
    {
        var messages = Discovery.DiscoveryMessages().ToList();

        var shared = Assert.Single(messages, m => m.Topic == $"homeassistant/number/solax_controller/{HaDiscovery.PriceLimitNumber}/config");
        Assert.Contains("\"name\":\"Price limit\"", shared.Payload, StringComparison.Ordinal);
        Assert.Contains("\"step\":0.001", shared.Payload, StringComparison.Ordinal);
        foreach (var id in new[] { "fast_price_limit_max", "solar_grid_price_limit_max", HaDiscovery.TargetPriceLimitNumber })
        {
            var old = Assert.Single(messages, m => m.Topic == $"homeassistant/number/solax_controller/{id}/config");
            Assert.Contains("(deprecated)", old.Payload, StringComparison.Ordinal);
        }
    }
}
