using System.Text.Json;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;

namespace Gleanvolt.Providers.Tests;

/// <summary>The inverter kind's contract (#inverter plugins): its identity and the rules a reading must meet.</summary>
public sealed class InverterContractTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static InverterReading Sound() => new(Now, PvWatts: 4200, GridWatts: -1500, BatteryWatts: -800, BatterySocPercent: 63);

    [Fact]
    public void The_contract_is_inverter_1_0_on_its_own_path()
    {
        Assert.Equal("inverter", InverterContract.Kind);
        Assert.Equal(1, InverterContract.Major);
        Assert.Equal(0, InverterContract.Minor);
        Assert.Equal("/providers/inverter", InverterContract.HubPath);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(100.1)]
    [InlineData(double.NaN)]
    public void A_state_of_charge_outside_0_to_100_is_refused(double soc)
    {
        var problems = InverterReadingRules.Check(Sound() with { BatterySocPercent = soc }, Now);

        var problem = Assert.Single(problems);
        Assert.Contains("state of charge", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_reading_older_than_a_minute_or_five_minutes_ahead_is_refused()
    {
        Assert.Single(InverterReadingRules.Check(Sound() with { ReadAt = Now - TimeSpan.FromSeconds(61) }, Now));
        Assert.Single(InverterReadingRules.Check(Sound() with { ReadAt = Now + TimeSpan.FromMinutes(5.1) }, Now));
        Assert.Single(InverterReadingRules.Check(Sound() with { ReadAt = default }, Now));
    }

    [Fact]
    public void A_power_that_is_not_finite_or_above_a_megawatt_is_refused()
    {
        Assert.Single(InverterReadingRules.Check(Sound() with { PvWatts = double.PositiveInfinity }, Now));
        Assert.Single(InverterReadingRules.Check(Sound() with { GridWatts = 1_000_001 }, Now));
        Assert.Single(InverterReadingRules.Check(Sound() with { BatteryWatts = -1_000_001 }, Now));
        Assert.Single(InverterReadingRules.Check(Sound() with { OutputPerPhase = new PhasePower(1000, double.NaN, 1000) }, Now));
    }

    [Fact]
    public void A_sound_reading_has_no_problems()
    {
        Assert.Empty(InverterReadingRules.Check(Sound(), Now));
        Assert.Empty(InverterReadingRules.Check(Sound() with { OutputPerPhase = new PhasePower(1400, -200, 1400) }, Now));
    }

    [Fact]
    public void A_1_0_charger_hello_without_the_inverter_field_still_deserialises()
    {
        const string json = """{"providerId":"solax","name":"SolaX","version":"1.0.0","contractMajor":1,"contractMinor":1}""";

        var hello = JsonSerializer.Deserialize<ProviderHello>(json, JsonSerializerOptions.Web)!;

        Assert.Null(hello.Inverter);
        Assert.Equal("solax", hello.ProviderId);
    }

    [Fact]
    public void An_inverter_hello_round_trips_its_features_and_device()
    {
        var inverter = new InverterHello(
            new InverterFeatures(HasBatteryHold: true, HasPhaseOutput: true, HasExportControl: true),
            new InverterDevice("solax", "X3-Hybrid G4", "Roof", "192.168.2.10", 502, 1));
        var hello = new ProviderHello("solax-inverter", "SolaX inverter", "1.0.0", 1, 0, Inverter: inverter);

        var back = JsonSerializer.Deserialize<ProviderHello>(JsonSerializer.Serialize(hello, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;

        Assert.Equal(inverter, back.Inverter);
    }
}
