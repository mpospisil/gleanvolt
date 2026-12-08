using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.GridExport;
using Gleanvolt.Infrastructure;
using Gleanvolt.Infrastructure.Modbus;
using Gleanvolt.Devices;
using Gleanvolt.Modbus;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// How the composition root wires the installation (issue #111). Resolving a Modbus client here is
/// safe: constructing one opens no socket, and nothing started is a hosted service.
/// </summary>
public sealed class PvSystemRegistrationTests : IDisposable
{
    // Where the grid export switches are kept by the tests that change them.
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"grid-export-registration-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static ServiceProvider Build(params (string Key, string? Value)[] settings)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.AddInMemoryCollection(
            settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)));

        // Headless, so a configuration that is not usable refuses to start rather than coming up in
        // setup mode: these tests are about the refusal. Setup mode has its own tests.
        builder.Configuration.AddInMemoryCollection([new("Web:Enabled", "false")]);
        builder.Services.AddGleanvolt(builder.Configuration);

        return builder.Services.BuildServiceProvider();
    }

    private static ServiceProvider BuildWithPvDevices(params (string Key, string? Value)[] settings) =>
        Build([.. UsableSite.Settings, .. settings]);

    [Fact]
    public async Task TheResolvedSiteIsInjectable()
    {
        await using var provider = BuildWithPvDevices(("Pv:Id", "home-roof"), ("Pv:Name", "Home Roof"));

        var site = provider.GetRequiredService<PvSystemInfo>();

        Assert.Equal("home-roof", site.Id);
        Assert.Equal("Home Roof", site.Name);
    }

    [Fact]
    public void PublishingToABrokerNeedsAnIdToPublishUnder()
    {
        // The id fills a topic segment from here on, so an anonymous system is one that would collide
        // with every other anonymous system on the same broker.
        var error = Assert.ThrowsAny<InvalidOperationException>(() => BuildWithPvDevices(("HomeAssistant:Enabled", "true")));

        Assert.Contains("Pv:Id is required", error.Message);
    }

    [Fact]
    public async Task ADeploymentThatPublishesNothingNeedsNoId()
    {
        // A controller-only deployment has no broker and nothing to collide with. Failing it over a
        // value nobody would read would be a rule for its own sake.
        await using var provider = BuildWithPvDevices(("HomeAssistant:Enabled", "false"));

        Assert.Equal(string.Empty, provider.GetRequiredService<PvSystemInfo>().Id);
    }

    [Fact]
    public void AKeyThatHasMovedStopsTheHostBeforeAnythingIsBound()
    {
        // The check runs first in AddGleanvolt, ahead of the section it replaces, so an operator who
        // upgraded without editing .env is told what to change rather than being pointed at a default.
        var error = Assert.ThrowsAny<InvalidOperationException>(() => Build(
            ("Pv:Inverter:Host", "127.0.0.1"),
            ("Solax:Inverter:Host", "127.0.0.9")));

        Assert.Contains("Solax__Inverter", error.Message);
        Assert.Contains("Pv__Inverter", error.Message);
    }

    [Fact]
    public void AHostWithNoDevicesConfiguredDoesNotStart()
    {
        // Registration time, not first-poll time: an address nobody set is a fact about the
        // configuration, and a configuration error should be visible before anything else is.
        var error = Assert.ThrowsAny<InvalidOperationException>(() => Build(("Pv:Name", "Nowhere")));

        Assert.Contains("Pv:Inverter:Host", error.Message);
    }

    [Fact]
    public async Task Gate_refuses_with_nothing_live()
    {
        await using var provider = BuildWithSettingsFile(
            ("BatteryHold:Enabled", "false"),
            ("GridExport:Enabled", "true"),
            ("GridExport:DryRun", "true"));

        var gate = Assert.IsType<WriteGateModbusClient>(provider.GetRequiredKeyedService<IModbusClient>(ModbusClientKeys.Inverter));
        Assert.False(gate.MayWrite);
    }

    [Fact]
    public async Task Gate_follows_export_dry_run()
    {
        // Export control's Enabled no longer gates writes: a Save is written while it is off. Only dry run stops it.
        await using var provider = BuildWithSettingsFile(
            ("BatteryHold:Enabled", "false"),
            ("GridExport:Enabled", "false"),
            ("GridExport:DryRun", "false"));
        var gate = Assert.IsType<WriteGateModbusClient>(provider.GetRequiredKeyedService<IModbusClient>(ModbusClientKeys.Inverter));
        var settings = provider.GetRequiredService<GridExportSettings>();
        Assert.True(gate.MayWrite);

        settings.SetDryRun(true, "test");
        Assert.False(gate.MayWrite);

        settings.SetEnabled(true, "test");
        Assert.False(gate.MayWrite);

        settings.SetDryRun(false, "test");
        Assert.True(gate.MayWrite);
    }

    [Fact]
    public async Task Gate_passes_for_the_hold_alone()
    {
        await using var provider = BuildWithSettingsFile(
            ("BatteryHold:Enabled", "true"),
            ("BatteryHold:DryRun", "false"),
            ("GridExport:Enabled", "false"));

        var gate = Assert.IsType<WriteGateModbusClient>(provider.GetRequiredKeyedService<IModbusClient>(ModbusClientKeys.Inverter));
        Assert.True(gate.MayWrite);
        Assert.True(provider.GetRequiredService<GridExportSettings>().DryRun);
    }

    // The grid export switches are kept in the charge settings file: one in a temporary directory removed after
    // the test, so a test that changes them writes nothing beside the test assembly and reads nothing another run left.
    private ServiceProvider BuildWithSettingsFile(params (string Key, string? Value)[] settings) =>
        BuildWithPvDevices([
            ("ChargeControl:SettingsStatePath", Path.Combine(_directory, "charge-settings.json")),
            .. settings]);
}
