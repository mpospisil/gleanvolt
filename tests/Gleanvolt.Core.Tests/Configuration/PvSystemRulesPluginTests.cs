using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests.Configuration;

/// <summary>Since 1.5 the inverter is behind a plugin: Gleanvolt has no address and no driver for it, and none is asked for.</summary>
public class PvSystemRulesPluginTests
{
    private static (PvSystemInfo Site, ConfigurationProblems Problems) Resolve(PvSystemOptions pv)
    {
        var problems = new ConfigurationProblems();
        return (PvSystemRules.Resolve(pv, "Inverter", problems), problems);
    }

    [Fact]
    public void No_inverter_or_driver_is_required()
    {
        var (site, problems) = Resolve(new PvSystemOptions());

        Assert.Empty(problems);
        Assert.Equal("Inverter", site.Inverter.Id);
        Assert.Equal(string.Empty, site.Inverter.Connection.Host);
        Assert.Equal(string.Empty, site.InverterDriver);
    }

    [Fact]
    public void A_leftover_built_in_inverter_section_is_ignored_not_refused()
    {
        var (site, problems) = Resolve(new PvSystemOptions
        {
            Inverter = new PvInverterOptions { Driver = "no-such-driver", Host = "192.168.2.10", Port = 70000, Topology = "nonsense" },
        });

        Assert.Empty(problems);
        Assert.Equal(string.Empty, site.Inverter.Connection.Host);
    }

    [Fact]
    public void The_grid_meters_blind_phase_is_still_read_and_checked()
    {
        Assert.Equal(Gleanvolt.Devices.GridPhase.L3,
            Resolve(new PvSystemOptions { Inverter = new PvInverterOptions { UnmeteredGridPhase = "T" } }).Site.UnmeteredGridPhase);
        Assert.Single(Resolve(new PvSystemOptions { Inverter = new PvInverterOptions { UnmeteredGridPhase = "L4" } }).Problems);
    }
}
