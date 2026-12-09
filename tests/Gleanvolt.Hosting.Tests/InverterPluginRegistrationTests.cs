using Gleanvolt.Devices;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Hosting.Inverters;
using Gleanvolt.Hosting.Setup;
using Gleanvolt.Modbus;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gleanvolt.Hosting.Tests;

/// <summary>Since 1.5 the inverter is always behind a plugin, and Gleanvolt opens no socket to it in any mode.</summary>
public sealed class InverterPluginRegistrationTests
{
    private static readonly SetupHost Prague =
        new(TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague"), IsWindows: false);

    private static ServiceProvider Build(params (string Key, string? Value)[] settings)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.AddInMemoryCollection(settings
            .GroupBy(setting => setting.Key)
            .Select(group => new KeyValuePair<string, string?>(group.Key, group.Last().Value)));
        builder.Services.AddGleanvolt(builder.Configuration, Prague);
        return builder.Services.BuildServiceProvider();
    }

    public static TheoryData<string> Modes => ["usable", "setup"];

    private static ServiceProvider BuildIn(string mode) =>
        mode == "usable" ? Build(UsableSite.Settings) : Build();

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task The_container_has_no_inverter_modbus_client(string mode)
    {
        await using var provider = BuildIn(mode);

        Assert.Null(provider.GetKeyedService<IModbusClient>("Inverter"));
        Assert.Empty(provider.GetServices<IModbusClient>());
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task The_driver_is_the_plugins(string mode)
    {
        await using var provider = BuildIn(mode);

        Assert.IsType<ExternalInverterDriver>(provider.GetRequiredService<IInverterDriver>());
        Assert.NotNull(provider.GetService<Gleanvolt.Core.Interfaces.IInverterAvailability>());
        Assert.NotNull(provider.GetService<Gleanvolt.Core.Interfaces.IDescribedInverter>());
    }

    [Fact]
    public async Task An_old_inverter_address_changes_nothing()
    {
        await using var provider = Build([.. UsableSite.Settings, ("Pv:Inverter:Host", "192.168.2.10"), ("Pv:Inverter:Driver", "huawei")]);

        Assert.False(provider.GetRequiredService<ISetupState>().SetupMode);
        Assert.IsType<ExternalInverterDriver>(provider.GetRequiredService<IInverterDriver>());
        Assert.Equal(string.Empty, provider.GetRequiredService<Gleanvolt.Core.Models.PvSystemInfo>().Inverter.Connection.Host);
    }

    [Fact]
    public async Task The_poll_loop_and_the_actions_get_the_inverter_monitor()
    {
        await using var provider = Build(UsableSite.Settings);

        var monitor = provider.GetRequiredService<InverterAvailabilityMonitor>();
        var poll = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<PollingService>().Single();
        var field = typeof(PollingService).GetField("_inverter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        Assert.Same(monitor, field.GetValue(poll));
    }

    [Fact]
    public void The_inverter_hub_is_on_in_setup_mode_too()
    {
        using var provider = Build();

        Assert.True(provider.GetRequiredService<Gleanvolt.Providers.Server.ExternalProviderRegistry>().IsEnabled(InverterHub.Kind));
    }
}
