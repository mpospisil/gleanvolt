using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests.Configuration;

/// <summary>With the inverter behind a plugin, Gleanvolt has no address and no driver for it: none is asked for.</summary>
public class PvSystemRulesPluginTests
{
    private static (PvSystemInfo Site, ConfigurationProblems Problems) Resolve(PvSystemOptions pv)
    {
        var problems = new ConfigurationProblems();
        return (PvSystemRules.Resolve(pv, "Inverter", problems, inverterFromPlugin: true), problems);
    }

    [Fact]
    public void With_the_inverter_from_a_plugin_no_inverter_or_driver_is_required()
    {
        var (site, problems) = Resolve(new PvSystemOptions());

        Assert.Empty(problems);
        Assert.Equal("Inverter", site.Inverter.Id);
        Assert.Equal(string.Empty, site.Inverter.Connection.Host);
        Assert.Equal(string.Empty, site.InverterDriver);
        Assert.Equal(string.Empty, site.InverterTopology);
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
    public void Without_the_plugin_a_missing_inverter_is_still_a_problem()
    {
        var problems = new ConfigurationProblems();

        PvSystemRules.Resolve(new PvSystemOptions(), "Inverter", problems);

        Assert.Contains(problems, problem => problem.Contains("Pv:Inverter:Host", StringComparison.Ordinal));
    }
}
