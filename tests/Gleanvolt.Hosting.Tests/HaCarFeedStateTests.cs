using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Fast;
using Gleanvolt.Hosting.Forecasting;
using Gleanvolt.Hosting.HomeAssistant;
using Gleanvolt.Hosting.Targeting;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The car_feed state follows the remembered car plugin live: a plugin remembered after the worker was
/// built shows its health, and one that is forgotten stops showing it.
/// </summary>
public class HaCarFeedStateTests
{
    private static readonly HomeAssistantOptions HaOptions = new()
    {
        BaseTopic = "solax",
        DeviceId = "solax_controller",
        DiscoveryPrefix = "homeassistant",
    };

    private static readonly HaDiscovery Discovery = new(HaOptions, Sites.Home, vehicleFeedConfigured: true);

    private static ChargeControlStatus Status() =>
        new(ChargeControlMode.Solar, DryRun: true, HoldingControl: true, ChargeControlState.Charging, 4180.7, 6, 16,
            BatterySocPercent: 98.6, ChargerStatus: EvChargerStatus.Charging, CarConnected: true,
            SolarPowerWatts: 7010.4, ForecastSolarPowerWatts: 6488.6, EvChargerPowerWatts: 10784.9,
            EvChargingCurrentAmps: 16, BatteryPowerWatts: -1250.2, GridPowerWatts: 1601.4,
            BatteryHoldEnabled: false, BatteryHoldRequested: false, BatteryHoldActive: false,
            BatteryHoldTargetWatts: null, Plan: null, LoanPowerWatts: 0, SessionEnergyWh: 8400,
            LoanedTodayWh: 1800, TomorrowForecastWh: null, Timestamp: DateTimeOffset.UtcNow);

    [Fact]
    public void ThePublishedCarFeedFollowsAPluginRememberedOrForgottenAfterStart()
    {
        var remembered = false;
        var feed = new ConfiguredVehicleFeed(new StubFeed(), () => remembered);
        var worker = Worker(feed);

        Assert.Null(CarFeed(worker));

        remembered = true;
        Assert.Equal("Ok", CarFeed(worker));

        remembered = false;
        Assert.Null(CarFeed(worker));
    }

    private static string? CarFeed(HomeAssistantMqttWorker worker)
    {
        using var json = JsonDocument.Parse(worker.StateJsonFor(Status()));
        return json.RootElement.TryGetProperty("car_feed", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static HomeAssistantMqttWorker Worker(ConfiguredVehicleFeed feed) =>
        new(
            Options.Create(HaOptions),
            Options.Create(new BatteryHoldOptions()),
            new NoActions(),
            new BatteryHoldSelector(initialHold: false, NullLogger<BatteryHoldSelector>.Instance),
            new ForecastRuntimeSettings(
                Options.Create(new ForecastChargeOptions { BatteryCapacityKWh = 9.0 }),
                NullLogger<ForecastRuntimeSettings>.Instance),
            new TargetedChargeSelector(NullLogger<TargetedChargeSelector>.Instance),
            new FastChargeSelector(NullLogger<FastChargeSelector>.Instance),
            new NoopShutdown(),
            new ChargeControlStatusHolder(),
            NullLogger<HomeAssistantMqttWorker>.Instance,
            Options.Create(new TargetedChargeOptions()),
            Options.Create(new VehicleOptions()),
            EvInfo.Unknown,
            Discovery,
            vehicle: null,
            vehicleFeed: feed);

    private sealed class NoopShutdown : IServiceShutdown
    {
        public void RequestStop(string source) { }

        public void RequestRestart(string source) { }

        public ServiceSupervisor Supervisor => ServiceSupervisor.Container;
    }

    private sealed class StubFeed : IVehicleUpdateService
    {
        public string VehicleId => "car";

        public string Manufacturer => "external";

        public VehicleSourceHealth Health => VehicleSourceHealth.Ok("fine");

        public TimeSpan NextDelay => TimeSpan.FromMinutes(15);

        public Task<VehicleState?> FetchAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class NoActions : IChargeActions
    {
        public Task<ChargeActionResult> StartAsync(
            ChargeControlMode mode, string source, CancellationToken cancellationToken = default) =>
            Task.FromResult(ChargeActionResult.Success);

        public Task<ChargeActionResult> StopAsync(string source, CancellationToken cancellationToken = default) =>
            Task.FromResult(ChargeActionResult.Success);
    }
}
