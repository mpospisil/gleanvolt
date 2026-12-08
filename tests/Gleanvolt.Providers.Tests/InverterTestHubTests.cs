using Gleanvolt.Providers.Client.Inverter;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;
using Gleanvolt.Providers.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Gleanvolt.Providers.Tests;

/// <summary>The testing package's inverter hub, as an inverter plugin's repository uses it.</summary>
public sealed class InverterTestHubTests : IAsyncLifetime
{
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
    public async Task A_plugin_on_the_SDK_attaches_and_reads()
    {
        await StartPluginAsync();

        var hello = await _hub.WaitForHelloAsync();
        var reading = await _hub.ReadAsync();

        Assert.Equal("fake-inverter", hello.ProviderId);
        Assert.True(_hub.IsAttached);
        Assert.Equal("fake", _hub.Descriptions[^1].Driver);
        Assert.Contains(_hub.Readings, r => r.InReplyTo == reading.InReplyTo);
    }

    [Fact]
    public async Task A_reading_breaking_the_rules_is_recorded_as_refused_with_the_reason()
    {
        var inverter = await StartPluginAsync();
        await _hub.WaitForHelloAsync();
        inverter.SocPercent = 630;

        var refused = await Assert.ThrowsAsync<InverterContractException>(() => _hub.ReadAsync());

        Assert.Contains(refused.Problems, p => p.Contains("state of charge", StringComparison.Ordinal));
        Assert.Contains(_hub.Refusals, r => r.Reading.BatterySocPercent == 630);
    }

    [Fact]
    public async Task Commands_return_the_plugins_results()
    {
        var inverter = await StartPluginAsync();
        await _hub.WaitForHelloAsync();

        var off = await _hub.SetExportAsync(InverterExportTarget.Off);
        var on = await _hub.SetExportAsync(InverterExportTarget.On, maximumWatts: 7500);

        Assert.False(off.ExportOn);
        Assert.True(off.HoldsExportOff);
        Assert.True(on.ExportOn);
        Assert.Equal(7500, on.LimitWatts);
        Assert.Equal(["export=Off max= dryRun=False", "export=On max=7500 dryRun=False"], inverter.Commands);
    }

    [Fact]
    public async Task Stopping_waits_for_the_command_in_hand_and_runs_none_after_it()
    {
        var inverter = await StartPluginAsync();
        await _hub.WaitForHelloAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        inverter.HoldGate = gate.Task;
        var connection = _plugin!.Services.GetRequiredService<InverterProviderConnection>();

        _ = _hub.SetBatteryHoldAsync(true).ContinueWith(t => t.Exception, TaskScheduler.Default);
        for (var i = 0; i < 250 && inverter.Commands.IsEmpty; i++)
        {
            await Task.Delay(20);
        }

        // Arrives while the first is in hand: queued behind it.
        _ = _hub.SetBatteryHoldAsync(false).ContinueWith(t => t.Exception, TaskScheduler.Default);
        await Task.Delay(300);

        var stopping = connection.StopAsync(CancellationToken.None);
        await Task.Delay(200);
        Assert.False(stopping.IsCompleted);

        gate.SetResult();
        await stopping.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(300);

        Assert.Equal(["hold=True dryRun=False"], inverter.Commands);
    }

    [Fact]
    public async Task A_hello_without_the_inverter_part_is_refused_as_invalid()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddGleanvoltInverterProvider<NoHelloInverter>(options =>
        {
            _hub.Configure(options);
            options.ProviderId = "half-inverter";
            options.Name = "Half inverter";
            options.InitialRetryDelay = TimeSpan.FromMilliseconds(100);
            options.RefusedRetryDelay = TimeSpan.FromMilliseconds(100);
        });
        _plugin = builder.Build();
        await _plugin.StartAsync();

        for (var i = 0; i < 250 && _hub.LastRefusal is null; i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(RefusalCodes.Invalid, _hub.LastRefusal?.Code);
    }

    private async Task<FakeInverter> StartPluginAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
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

    // Features null: the SDK can't send a hello the hub accepts, the way a hand-written client might forget the part.
    private sealed class NoHelloInverter : IInverterSource
    {
        public InverterFeatures Features => null!;

        public InverterDevice Device => null!;

        public event Action? DeviceChanged { add { } remove { } }

        public Task<InverterReading> ReadAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<InverterHoldResult> SetBatteryHoldAsync(InverterHoldCommand command, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<InverterExportResult> SetExportAsync(InverterExportCommand command, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task GleanvoltWentQuietAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
