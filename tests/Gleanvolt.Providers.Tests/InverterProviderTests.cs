using Gleanvolt.Providers.Client.Inverter;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;
using Gleanvolt.Providers.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Gleanvolt.Providers.Tests;

/// <summary>
/// The inverter kind's connection, as a plugin uses it: a plugin on the ordinary SDK over a real socket to
/// <see cref="InverterTestHub"/>, with the quiet failsafe on a fake clock.
/// </summary>
public sealed class InverterProviderTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private InverterTestHub _hub = null!;
    private IHost? _plugin;

    public async Task InitializeAsync() =>
        _hub = await InverterTestHub.StartAsync(new InverterTestHubOptions { Timeout = TimeSpan.FromSeconds(5) });

    public async Task DisposeAsync()
    {
        if (_plugin is not null)
        {
            await _plugin.StopAsync();
            _plugin.Dispose();
        }

        await _hub.DisposeAsync();
    }

    [Fact]
    public async Task The_hello_carries_the_features_and_the_device()
    {
        var inverter = await StartPluginAsync();

        var hello = await _hub.WaitForHelloAsync();

        Assert.Equal(new InverterHello(inverter.Features, inverter.Device), hello.Inverter);
        Assert.Equal(inverter.Features, _hub.Features);
    }

    [Fact]
    public async Task A_refresh_is_answered_with_a_reading_in_reply_to_it()
    {
        await StartPluginAsync();
        await _hub.WaitForHelloAsync();

        var reading = await _hub.ReadAsync();

        Assert.NotNull(reading.InReplyTo);
        Assert.Equal(63, reading.BatterySocPercent);
        Assert.Equal(new PhasePower(1400, 1400, 1400), reading.OutputPerPhase);
    }

    [Fact]
    public async Task A_hold_command_is_carried_out_and_its_result_comes_back()
    {
        var inverter = await StartPluginAsync();
        await _hub.WaitForHelloAsync();

        var result = await _hub.SetBatteryHoldAsync(true, targetWatts: 300, dryRun: true);

        Assert.Null(result.Error);
        Assert.True(result.Held);
        Assert.Equal(300, result.ActivePowerTargetWatts);
        Assert.False(result.Wrote);
        Assert.Equal(["hold=True dryRun=True"], inverter.Commands);
    }

    [Fact]
    public async Task A_command_that_throws_comes_back_as_an_error_not_a_dropped_call()
    {
        var inverter = await StartPluginAsync();
        inverter.RefuseCommands = "the inverter said no";
        await _hub.WaitForHelloAsync();

        var hold = await _hub.SetBatteryHoldAsync(true);
        var export = await _hub.SetExportAsync(InverterExportTarget.Off);

        Assert.Equal("the inverter said no", hold.Error);
        Assert.Equal("the inverter said no", export.Error);
    }

    [Fact]
    public async Task A_changed_device_is_described_again()
    {
        var inverter = await StartPluginAsync();
        await _hub.WaitForHelloAsync();
        var moved = inverter.Device with { Host = "192.168.2.11" };

        inverter.Change(moved);

        await Eventually(() => _hub.Descriptions.LastOrDefault() == moved);
    }

    [Fact]
    public async Task Two_minutes_without_a_refresh_calls_the_failsafe_once()
    {
        var inverter = await StartPluginAsync();
        await _hub.WaitForHelloAsync();

        _clock.Advance(TimeSpan.FromSeconds(119));
        await Task.Delay(100);
        Assert.Equal(0, inverter.QuietCalls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await Eventually(() => inverter.QuietCalls == 1);

        _clock.Advance(TimeSpan.FromMinutes(4));
        await Task.Delay(100);
        Assert.Equal(1, inverter.QuietCalls);
    }

    [Fact]
    public async Task Refreshes_that_resume_and_stop_again_call_the_failsafe_again()
    {
        var inverter = await StartPluginAsync();
        await _hub.WaitForHelloAsync();
        _clock.Advance(TimeSpan.FromMinutes(2));
        await Eventually(() => inverter.QuietCalls == 1);

        await _hub.ReadAsync();
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _hub.ReadAsync();
        _clock.Advance(TimeSpan.FromSeconds(119));
        await Task.Delay(100);
        Assert.Equal(1, inverter.QuietCalls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await Eventually(() => inverter.QuietCalls == 2);
    }

    private async Task<FakeInverter> StartPluginAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<TimeProvider>(_clock);
        builder.Services.AddGleanvoltInverterProvider<FakeInverter>(options =>
        {
            _hub.Configure(options);
            options.ProviderId = "fake-inverter";
            options.Name = "Fake inverter";
            options.InitialRetryDelay = TimeSpan.FromMilliseconds(100);
            options.RefusedRetryDelay = TimeSpan.FromMilliseconds(100);
        });

        _plugin = builder.Build();
        var inverter = (FakeInverter)_plugin.Services.GetRequiredService<IInverterSource>();
        await _plugin.StartAsync();
        return inverter;
    }

    private static async Task Eventually(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }
}
