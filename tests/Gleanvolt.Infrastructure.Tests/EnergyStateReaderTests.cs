using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;

namespace Gleanvolt.Infrastructure.Tests;

/// <summary>
/// The charger is optional hardware; the inverter is not. These pin that asymmetry: a charger that is
/// switched off, absent, or whose plugin isn't connected must not cost us the inverter telemetry, which
/// is the whole point of the poll.
/// </summary>
public class EnergyStateReaderTests
{
    private static EnergyStateReader Reader(IInverterDriver inverter, IEvChargerDriver charger) =>
        new(inverter, charger, NullLogger<EnergyStateReader>.Instance);

    [Fact]
    public async Task Reports_inverter_telemetry_when_the_charger_cannot_be_read()
    {
        var inverter = new FakeInverter(new InverterReading(1200, 0, 0, 47, null));

        var state = await Reader(inverter, FakeCharger.Unreachable()).ReadAsync();

        // The inverter half survives intact -- the regression this guard exists for.
        Assert.Equal(47, state.BatterySocPercent);
        Assert.Equal(1200, state.SolarPowerWatts);
    }

    [Fact]
    public async Task Reports_the_charger_as_unknown_when_it_cannot_be_read()
    {
        var state = await Reader(new FakeInverter(), FakeCharger.Unreachable()).ReadAsync();

        Assert.Equal(EvChargerStatus.Unknown, state.EvChargerStatus);
        Assert.Equal(0, state.EvChargerPowerWatts);
        Assert.Null(state.ChargeMode);
        Assert.Null(state.ChargeCurrentAmps);
        Assert.NotNull(state.EvChargerReadError);
    }

    [Fact]
    public async Task Still_fails_the_poll_when_the_inverter_is_unreachable()
    {
        // The other half of the asymmetry: no inverter means no telemetry worth reporting, so this
        // must keep throwing rather than quietly returning a state full of zeroes.
        var reader = Reader(new FakeInverter { Failure = new IOException("no route to host") }, new FakeCharger());

        await Assert.ThrowsAnyAsync<Exception>(() => reader.ReadAsync());
    }

    [Fact]
    public async Task Reads_the_charger_normally_once_it_can_be_read_again()
    {
        var charger = FakeCharger.Unreachable();
        var reader = Reader(new FakeInverter(), charger);

        var duringOutage = await reader.ReadAsync();
        Assert.Equal(EvChargerStatus.Unknown, duringOutage.EvChargerStatus);

        charger.Failure = null;
        charger.Reading = new EvChargerReading(EvChargerStatus.Charging, 7000, 10, null);

        var afterRecovery = await reader.ReadAsync();

        Assert.Equal(EvChargerStatus.Charging, afterRecovery.EvChargerStatus);
        Assert.Equal(7000, afterRecovery.EvChargerPowerWatts);
        Assert.Equal(10, afterRecovery.ChargeCurrentAmps);
        Assert.Null(afterRecovery.EvChargerReadError);
    }

    [Fact]
    public async Task Logs_a_charger_that_is_not_connected_yet_as_one_line_without_a_stack_trace()
    {
        // A plugin attaches seconds after start-up, so the first poll often finds none: that is a state,
        // and a warning with a stack trace on every start only alarms whoever reads the log.
        var logger = new CapturingLogger();
        var reader = new EnergyStateReader(
            new FakeInverter(),
            FakeCharger.Unreachable(() => new ChargerNotConnectedException("No charger plugin is connected to Gleanvolt.")),
            logger);

        var state = await reader.ReadAsync();

        Assert.Equal(EvChargerStatus.Unknown, state.EvChargerStatus);
        var entry = Assert.Single(logger.Entries, e => e.Message.Contains("not connected yet"));
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Null(entry.Exception);
        Assert.DoesNotContain(logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task Logs_an_unreadable_charger_as_a_warning_with_its_exception()
    {
        var logger = new CapturingLogger();
        var reader = new EnergyStateReader(
            new FakeInverter(), FakeCharger.Unreachable(), logger);

        await reader.ReadAsync();

        var entry = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.IsType<IOException>(entry.Exception);
    }

    // #549: an inverter behind a plugin says what it can do only once it has connected, so the missing per-phase output
    // is said at the first reading without it, once, and never at the start.
    [Fact]
    public async Task A_blind_meter_without_per_phase_output_is_said_once_at_the_first_reading_not_at_the_start()
    {
        var logger = new CapturingLogger();
        var site = new PvSystemInfo(
            Id: "", Name: "", Address: "", Latitude: null, Longitude: null, AzimuthDegrees: null, TiltDegrees: null,
            PeakPowerWatts: null, InverterCapacityWatts: null, LossFactor: null, InstallDate: null,
            Inverter: new PvDeviceInfo("Inverter", "", "", new DeviceConfig { Host = "inverter" }))
        {
            UnmeteredGridPhase = GridPhase.L3,
        };

        var reader = new EnergyStateReader(
            new FakeInverter(new InverterReading(PvWatts: 1000, GridWatts: 200, BatteryWatts: 0, BatterySocPercent: 50, InverterOutputPerPhase: null)),
            new FakeCharger(),
            logger,
            site);
        Assert.Empty(logger.Entries);

        await reader.ReadAsync();
        await reader.ReadAsync();

        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("blind on L3", warning.Message);
    }

    private sealed class CapturingLogger : ILogger<EnergyStateReader>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }
}
