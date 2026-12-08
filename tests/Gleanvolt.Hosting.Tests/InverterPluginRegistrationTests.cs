using Gleanvolt.Devices;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Inverters;
using Gleanvolt.Hosting.Setup;
using Gleanvolt.Infrastructure;
using Gleanvolt.Modbus;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gleanvolt.Hosting.Tests;

/// <summary>ExternalInverter:UsePlugin chooses the inverter's driver, and with it on Gleanvolt opens no socket to the inverter.</summary>
public sealed class InverterPluginRegistrationTests
{
    private static readonly SetupHost Prague =
        new(TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague"), IsWindows: false);

    private static ServiceProvider Build(params (string Key, string? Value)[] extra)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.AddInMemoryCollection(UsableSite.Settings.Concat(extra)
            .GroupBy(setting => setting.Key)
            .Select(group => new KeyValuePair<string, string?>(group.Key, group.Last().Value)));
        builder.Services.AddGleanvolt(builder.Configuration, Prague);
        return builder.Services.BuildServiceProvider();
    }

    [Fact]
    public async Task With_UsePlugin_on_the_driver_is_external_and_the_inverter_client_refuses_every_call()
    {
        await using var provider = Build(("ExternalInverter:UsePlugin", "true"));

        Assert.IsType<ExternalInverterDriver>(provider.GetRequiredService<IInverterDriver>());
        var client = provider.GetRequiredKeyedService<IModbusClient>(ModbusClientKeys.Inverter);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task With_UsePlugin_off_the_configured_built_in_driver_is_used_as_today()
    {
        await using var provider = Build();

        Assert.IsNotType<ExternalInverterDriver>(provider.GetRequiredService<IInverterDriver>());
    }
}
