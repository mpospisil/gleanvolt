using Gleanvolt.Core.Configuration;

namespace Gleanvolt.Core.Tests.Configuration;

/// <summary>The inverter plugins that replaced the built-in inverter drivers in 1.5.</summary>
public sealed class InverterPluginsTests
{
    [Fact]
    public void The_plugins_are_solax_then_huawei()
    {
        Assert.Equal(["solax-inverter", "huawei-inverter"], InverterPlugins.All.Select(plugin => plugin.Profile));
        Assert.Equal(
            "https://github.com/mpospisil/gleanvolt-inverters/tree/main/solax-inverter",
            InverterPlugins.All[0].Url);
    }

    [Theory]
    [InlineData("", "192.168.2.10", "solax-inverter")]
    [InlineData(null, "192.168.2.10", "solax-inverter")]
    [InlineData("solax", "", "solax-inverter")]
    [InlineData("Huawei", null, "huawei-inverter")]
    [InlineData(" huawei ", "192.168.2.10", "huawei-inverter")]
    public void A_driver_or_an_address_names_the_plugin_that_replaced_it(string? driver, string? host, string profile) =>
        Assert.Equal(profile, InverterPlugins.Replacing(driver, host)?.Profile);

    [Theory]
    [InlineData("", "")]
    [InlineData(null, null)]
    [InlineData("x", "h")]
    public void Nothing_or_an_unknown_driver_names_none(string? driver, string? host) =>
        Assert.Null(InverterPlugins.Replacing(driver, host));
}
