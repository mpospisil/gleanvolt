using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Chargers;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Vehicles.External;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The other half of <see cref="EvEditorTests"/> (issue #214): what a save is <i>worth</i>. A save
/// writes the configuration the next start reads, so the thing to assert is that the next start reads
/// it — through the same composition root the controller boots on, not through a second model of it.
/// </summary>
public sealed class EvEditorRegistrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gleanvolt-car-" + Guid.NewGuid().ToString("N"));

    public EvEditorRegistrationTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // The controller's own start: the overrides file is added exactly where AddGleanvolt(WebApplicationBuilder) adds it.
    private IServiceCollection Start(params KeyValuePair<string, string?>[] environment)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.AddInMemoryCollection(
        [
            .. UsableSite.Pairs,
            new("Ev:Vehicles:0:Id", "id4"),
            .. environment,
        ]);

        builder.Configuration.AddPvSystemOverrides(_root);
        builder.Services.AddGleanvolt(builder.Configuration);

        return builder.Services;
    }

    // An editor over the same file, as the running process would hold one.
    private EvEditor Editor()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection([new("Ev:Vehicles:0:Id", "id4")]);
        configuration.AddPvSystemOverrides(_root);

        return new EvEditor(configuration, EvEditor.Snapshot(configuration), 6, 16, NullLogger<EvEditor>.Instance);
    }

    // The car's feed as the start builds it: the plugin's, while a car plugin is remembered, else none.
    private static IVehicleUpdateService? Feed(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<ConfiguredVehicleFeed>().Service;
    }

    [Fact]
    public void A_remembered_plugin_is_the_feed_the_next_start_builds()
    {
        // What the car hub keeps when a car plugin first says hello, read back from the same file.
        new RememberedProviders(Overrides()).Remember("vehicle", "volkswagen");

        Assert.IsType<ExternalVehicleFeed>(Feed(Start()));
    }

    [Fact]
    public void The_make_selects_nothing_at_runtime()
    {
        // The natural-looking mistake this page must not make: a typo in a reported-only field must never change
        // which feed reads the car.
        Assert.True(Editor().Save(new Dictionary<string, string>
        {
            [EvSettingKeys.Make] = "Škoda",
            [EvSettingKeys.Model] = "Enyaq 85",
        }).Saved);

        var file = PvSystemOverrides.Read(Path.Combine(_root, "data", "pv-system.json"));
        Assert.Equal([EvSettingKeys.Make, EvSettingKeys.Model], file.Keys.Order(StringComparer.Ordinal).ToArray());

        Assert.Null(Feed(Start()));
    }

    [Theory]
    [InlineData("Vehicle:Website:Enabled")]
    [InlineData("Vehicle:Skoda:Enabled")]
    [InlineData("Vehicle:DataAct:Enabled")]
    [InlineData("VW_ENABLED")]
    public void A_built_in_feed_left_enabled_waits_for_the_plugin(string flag)
    {
        // #477: the page names the plugin to run, and the car has no feed until that plugin says hello and is
        // remembered.
        Assert.Null(Feed(Start(KeyValuePair.Create<string, string?>(flag, "true"))));
        Assert.Equal(VehicleFeed.External, Snapshot(KeyValuePair.Create<string, string?>(flag, "true")).Feed);
    }

    private IConfiguration Overrides()
    {
        var configuration = new ConfigurationManager();
        configuration.AddPvSystemOverrides(_root);
        return configuration;
    }

    private EvRunningState Snapshot(KeyValuePair<string, string?> environment)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection([environment]);
        configuration.AddPvSystemOverrides(_root);
        return EvEditor.Snapshot(configuration);
    }
}
