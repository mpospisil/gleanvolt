using System.Text.Json;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// The installation the examples of <c>docs/HTTP_API.md</c> are about, as far as they need one: a June
/// morning, a targeted charge running on the sun, and enough behind every endpoint that its answer
/// shows what it is for.
/// </summary>
internal static class DocsInstallation
{
    /// <summary>The page's "now". A departure in an example is after it.</summary>
    internal static readonly DateTimeOffset Now = new(2026, 6, 15, 10, 0, 0, TimeSpan.FromHours(2));

    private static readonly Guid SessionId = new("3f0c2a9e-6f0b-4c55-9d53-0c8f3a5b7e21");

    private static readonly DateTimeOffset Departure = new(2026, 6, 16, 7, 0, 0, TimeSpan.FromHours(2));

    /// <summary>A host that hasn't been started, seeded.</summary>
    internal static ApiTestHost Create()
    {
        var host = new ApiTestHost
        {
            Now = Now,
            Car = new EvInfo("family-car", "Family car", "Volkswagen", "ID.4", 77_000, 0.9, 3, 6, 16),
        };

        var weather = new WeatherReading(
            new WeatherObservation(Now.AddMinutes(-5), 21.5, 101_800, 48, 20, 10_000, "Clouds", "few clouds"),
            new DateTimeOffset(2026, 6, 15, 4, 52, 0, Now.Offset),
            new DateTimeOffset(2026, 6, 15, 21, 13, 0, Now.Offset));

        host.Status.Set(Status());
        host.Vehicle.Set(new VehicleState(
            Now.AddMinutes(-40), SocPercent: 42, RangeMetres: 168_000, ChargeTimeRemaining: TimeSpan.FromHours(6),
            VehicleChargeState.Charging, VehiclePlugState.Connected, "volkswagen"));
        host.Weather.IsConfigured = true;
        host.Weather.Reading = weather;
        host.Forecast.Forecast = Forecast();
        host.Forecast.Current = new SolarForecastSnapshot(
            host.Forecast.Forecast, new SolarForecastOrigin("solcast", "Solcast"), Now.AddMinutes(-30));

        host.Energy.Intervals.Add(Fixtures.Interval(Now.AddMinutes(-30), solarKwh: 1.4, evKwh: 1.0));
        host.Energy.Intervals.Add(Fixtures.Interval(Now.AddMinutes(-15), solarKwh: 1.5, evKwh: 1.0));

        host.Prices.GridSlots.Add(new GridPrice(
            Now, Now.AddHours(1), "CZK", new GridSlotPrice(1.42m, 1.72m), new GridSlotPrice(1.42m, 0.97m)));
        host.Prices.GridSlots.Add(new GridPrice(
            Now.AddHours(1), Now.AddHours(2), "CZK", new GridSlotPrice(0.85m, 1.15m), new GridSlotPrice(0.85m, 0.40m)));

        host.Tariff.Stored = Tariff();
        host.PriceLimits.Seed(ChargeControlMode.SolarGrid, new ChargePriceLimit(true, 2.10m));
        host.GridExport.Set(new GridExportStatus(
            Enabled: false, Supported: true, DryRun: false, PriceFeedConfigured: true, ExportOn: null,
            Reason: GridExportReason.Disabled, PricePerKwh: 0.97m, MinimumPricePerKwh: 0.50m, Currency: "CZK",
            Since: null, LastWriteError: null, Timestamp: Now, MaximumExportWatts: 7_500, InverterLimitWatts: 7_500));

        var session = Fixtures.Session(SessionId, Now.AddDays(-1)) with
        {
            WeatherAtStart = weather.Observation,
            Sunrise = weather.Sunrise,
            Sunset = weather.Sunset,
        };
        host.Sessions.Sessions.Add(session);
        host.Sessions.Documents.Add(SessionId, ChargingSessionDocument.Create(session, [Sample()], [
            new ChargingSessionEvent(SessionId, session.StartedAt, ChargingSessionEventKind.SessionStarted, "Targeted started."),
        ]));

        host.Providers.Statuses.Add(new ExternalProviderStatus(
            "grid-price", "Grid price", "/providers/grid-price", HasToken: true, ExternalProviderState.Connected,
            ProviderId: "spotovky", ProviderName: "Spotovky", ProviderVersion: "1.0.2",
            Since: Now.AddDays(-3), LastDataAt: Now.AddHours(-1), Healthy: true));

        return host;
    }

    private static ChargeControlStatus Status() => new(
        Mode: ChargeControlMode.Targeted,
        DryRun: false,
        HoldingControl: true,
        State: ChargeControlState.Charging,
        SurplusWatts: 5700,
        TargetCurrentAmps: 6,
        ActiveCurrentAmps: 6,
        BatterySocPercent: 78,
        ChargerStatus: EvChargerStatus.Charging,
        CarConnected: true,
        SolarPowerWatts: 6200,
        ForecastSolarPowerWatts: 6000,
        EvChargerPowerWatts: 4140,
        EvChargingCurrentAmps: 6,
        BatteryPowerWatts: 1200,
        GridPowerWatts: -360,
        BatteryHoldEnabled: true,
        BatteryHoldRequested: false,
        BatteryHoldActive: false,
        BatteryHoldTargetWatts: null,
        Plan: null,
        LoanPowerWatts: 0,
        SessionEnergyWh: 2860,
        LoanedTodayWh: 0,
        TomorrowForecastWh: 31_000,
        Timestamp: Now,
        TargetedPlan: Fixtures.Plan(new TargetedChargeRequest(22_000, Departure, Now.AddMinutes(-40))));

    /// <summary>Two whole days of half hours, each peaking at noon.</summary>
    private static SolarForecast Forecast()
    {
        var midnight = new DateTimeOffset(2026, 6, 15, 0, 0, 0, Now.Offset);
        return new SolarForecast(Now.AddMinutes(-30), [.. Enumerable.Range(1, 96).Select(half =>
        {
            var hour = (half * 0.5) % 24;
            var watts = Math.Round(6200 * Math.Max(0, Math.Sin(Math.PI * (hour - 5) / 16)));
            return new SolarForecastPeriod(midnight.AddMinutes(30 * half), TimeSpan.FromMinutes(30), watts, watts * 0.7, watts * 1.2);
        })]);
    }

    private static TariffSettings Tariff() => new(
        TariffProviderIds.Table,
        2.10m,
        4.80m,
        new Dictionary<string, JsonElement>
        {
            ["table"] = JsonSerializer.SerializeToElement(new
            {
                weekday = new[] { new { start = "22:00", end = "24:00" }, new { start = "00:00", end = "06:00" } },
                weekend = new[] { new { start = "00:00", end = "24:00" } },
            }),
        });

    private static ChargingSessionSample Sample() => new(
        SessionId, Now.AddDays(-1), ChargeControlMode.Targeted, ChargeControlState.Charging, EvChargerStatus.Charging,
        BatterySocPercent: 80, SolarPowerWatts: 6200, GridPowerWatts: -360, BatteryPowerWatts: 1200, EvChargerPowerWatts: 4140,
        EvChargingCurrentAmps: 6, ActiveCurrentAmps: 6, TargetCurrentAmps: 6,
        FromSolarWatts: 4140, FromGridWatts: 0, FromBatteryWatts: 0, EnergyDeliveredWh: 12,
        FromSolarWh: 12, FromGridWh: 0, FromBatteryWh: 0, LoanedWh: 0, SolarWh: 17, ForecastSolarWh: 17, GridImportWh: 0,
        VehicleSocPercent: 42, VehicleSocCapturedAt: Now.AddDays(-1), VehicleChargeTimeRemaining: TimeSpan.Zero,
        VehicleChargeTimeRemainingReported: false, SurplusWatts: 5700, LoanPowerWatts: 0, BatteryHoldActive: false,
        ForecastPowerWatts: 6000, PlanRemainingPvWh: 28_000, PlanFeasibleEvEnergyWh: 20_000, PlanRequiredSocFloorPercent: 55);
}
