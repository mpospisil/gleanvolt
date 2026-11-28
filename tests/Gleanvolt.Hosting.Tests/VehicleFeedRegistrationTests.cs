using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.HomeAssistant;
using Gleanvolt.Hosting.Vehicles;
using Gleanvolt.Hosting.Vehicles.External;
using Gleanvolt.Providers.Server;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// Which vehicle feed the composition root turns on (issues #140, #212): <b>one car, one feed</b> — the car plugin
/// Gleanvolt remembers, or none. The built-in manufacturer feeds are gone (#477), and the owner's own MQTT topic
/// (#486).
///
/// <para>Asserted on the registrations rather than by resolving hosted services, because resolving
/// them all would build a Modbus stack this test has no use for.</para>
/// </summary>
public class VehicleFeedRegistrationTests
{
    private static readonly (string Key, string? Value)[] MinimalDevices =
    [.. UsableSite.Settings];

    private static readonly (string Key, string? Value)[] TheCar =
    [
        ("Ev:Vehicles:0:Id", "id4"),
        ("Ev:Vehicles:0:BatteryCapacityKWh", "77"),
    ];

    private static IServiceCollection Services(params (string Key, string? Value)[] settings)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.AddInMemoryCollection(
            MinimalDevices.Concat(settings)
                .GroupBy(s => s.Key)
                .Select(group => new KeyValuePair<string, string?>(group.Key, group.Last().Value)));
        builder.Services.AddGleanvolt(builder.Configuration);

        return builder.Services;
    }

    private static bool Registers<T>(IServiceCollection services) =>
        services.Any(descriptor => descriptor.ImplementationType == typeof(T));

    [Fact]
    public async Task NoCarPluginRememberedLooksLikeChargeOnly()
    {
        // Nothing starts itself, and since #486 there is no MQTT topic to subscribe to either: with no car plugin
        // remembered, every surface reads as charge only.
        var services = Services(TheCar);
        Assert.True(Registers<VehicleUpdateWorker>(services));

        await using var provider = services.BuildServiceProvider();

        Assert.Null(provider.GetRequiredService<ConfiguredVehicleFeed>().Service);
        Assert.DoesNotContain(
            provider.GetRequiredService<HaDiscovery>().DiscoveryMessages(),
            message => message.Topic.Contains("car_feed", StringComparison.Ordinal));

        // The kind is on all the same, so a car plugin can say hello and be remembered.
        Assert.Equal(ExternalProviderState.Waiting, provider.GetRequiredService<IExternalProviders>().Find("vehicle")!.State);
    }

    [Fact]
    public async Task A_built_in_feeds_old_settings_alone_start_nothing()
    {
        // #477: a VIN or a username left in .env from a built-in, without its flag, is not a feed.
        await using var provider = Services(TheCar.Concat([("Vehicle:Website:Vin", "WVWZZZE2ZMP000001"), ("Vehicle:DataAct:Username", "owner@example.com")]).ToArray())
            .BuildServiceProvider();

        Assert.Null(provider.GetRequiredService<ConfiguredVehicleFeed>().Service);
    }

    [Fact]
    public async Task Make_alone_chooses_no_feed()
    {
        await using var provider = Services(TheCar.Concat([("Ev:Vehicles:0:Make", "Škoda")]).ToArray()).BuildServiceProvider();

        Assert.Null(provider.GetRequiredService<ConfiguredVehicleFeed>().Service);
    }

    [Fact]
    public void The_plugin_feed_is_the_one_feed_registered()
    {
        // One car, one feed: a car plugin's, registered whether or not one is remembered.
        var services = Services(TheCar);

        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IVehicleUpdateService));
    }

    private static readonly (string Key, string? Value)[] ARememberedPlugin = [("ExternalProviders:vehicle:RememberedId", "volkswagen")];

    [Fact]
    public async Task A_remembered_car_plugin_is_the_feed()
    {
        await using var provider = Services(TheCar.Concat(ARememberedPlugin).ToArray()).BuildServiceProvider();
        var configured = provider.GetRequiredService<ConfiguredVehicleFeed>();

        var feed = Assert.IsType<ExternalVehicleFeed>(configured.Service);
        Assert.Equal("external", feed.Manufacturer);
        Assert.True(feed.IsPushed);
        Assert.Contains(
            provider.GetRequiredService<HaDiscovery>().DiscoveryMessages(),
            message => message.Topic.Contains("car_feed", StringComparison.Ordinal));

        var status = provider.GetRequiredService<IExternalProviders>().Find("vehicle")!;
        Assert.Equal(ExternalProviderState.Waiting, status.State);
        Assert.Equal("volkswagen", status.RememberedProviderId);
    }

    [Fact]
    public async Task The_feed_follows_what_is_remembered_without_a_restart()
    {
        await using var provider = Services(TheCar).BuildServiceProvider();
        var configured = provider.GetRequiredService<ConfiguredVehicleFeed>();
        var remembered = provider.GetRequiredService<IRememberedProviders>();

        remembered.Remember("vehicle", "skoda");
        Assert.IsType<ExternalVehicleFeed>(configured.Service);

        remembered.Forget("vehicle");
        Assert.Null(configured.Service);
    }

    [Fact]
    public async Task TheExternalFlagNoLongerDecidesTheFeed()
    {
        await using (var on = Services(TheCar.Concat([("Vehicle:External:Enabled", "true")]).ToArray()).BuildServiceProvider())
        {
            Assert.Null(on.GetRequiredService<ConfiguredVehicleFeed>().Service);
        }

        await using var off = Services(TheCar.Concat(ARememberedPlugin).Concat([("Vehicle:External:Enabled", "false")]).ToArray())
            .BuildServiceProvider();

        Assert.IsType<ExternalVehicleFeed>(off.GetRequiredService<ConfiguredVehicleFeed>().Service);
    }

    [Fact]
    public void The_watcher_that_clears_a_forgotten_plugins_reading_is_registered()
    {
        Assert.True(Registers<ForgottenCarPluginWatcher>(Services(TheCar)));
    }
}
