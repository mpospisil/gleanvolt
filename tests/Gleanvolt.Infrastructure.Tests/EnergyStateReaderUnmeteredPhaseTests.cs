using Microsoft.Extensions.Logging.Abstractions;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;

namespace Gleanvolt.Infrastructure.Tests;

/// <summary>
/// The reader's half of the blind-meter correction: it applies only when the site names a phase, reads the
/// inverter's per-phase output from the block it already fetched, and keeps the meter's own figure.
/// </summary>
public class EnergyStateReaderUnmeteredPhaseTests
{
    private static PvSystemInfo Site(GridPhase? unmetered) => new(
        Id: "", Name: "", Address: "", Latitude: null, Longitude: null, AzimuthDegrees: null, TiltDegrees: null,
        PeakPowerWatts: null, InverterCapacityWatts: null, LossFactor: null, InstallDate: null,
        Inverter: new PvDeviceInfo("Inverter", "", "", new DeviceConfig { Host = "inverter" }))
    {
        UnmeteredGridPhase = unmetered,
    };

    /// <summary>The reference install at 2026-09-12 13:32: car paused, battery full, L3 unmetered.</summary>
    private static FakeInverter Inverter() =>
        new(new InverterReading(
            PvWatts: 1702 + 1534,
            GridWatts: -1031,
            BatteryWatts: 0,
            BatterySocPercent: 99,
            InverterOutputPerPhase: new PhaseWatts(459, 888, 1735)));

    private static Task<EnergyState> Read(GridPhase? unmetered) =>
        new EnergyStateReader(
            Inverter(),
            new FakeCharger(),
            NullLogger<EnergyStateReader>.Instance,
            Site(unmetered),
            new ChargingLimits(6, 16, 3)).ReadAsync();

    [Fact]
    public async Task A_meter_that_sees_every_phase_is_reported_as_it_reads()
    {
        var state = await Read(unmetered: null);

        Assert.Equal(-1031, state.GridPowerWatts);
        Assert.Null(state.MeteredGridPowerWatts);
    }

    [Fact]
    public async Task A_blind_phase_is_estimated_and_the_meter_kept_beside_it()
    {
        var state = await Read(GridPhase.L3);

        Assert.Equal(-2608, state.GridPowerWatts);
        Assert.Equal(-1031, state.MeteredGridPowerWatts);
        Assert.Equal(628, state.OtherLoadsPowerWatts);
    }
}
