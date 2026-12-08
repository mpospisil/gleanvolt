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
    private readonly ConnectionLog _log = new();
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
    public async Task A_command_that_wrote_nothing_is_logged_at_debug_one_that_wrote_at_information()
    {
        // Gleanvolt sends the release every poll; a plugin's log must not grow by a line each time.
        var inverter = await StartPluginAsync();
        await _hub.WaitForHelloAsync();

        await _hub.SetBatteryHoldAsync(false, dryRun: true);
        await _hub.SetBatteryHoldAsync(true, targetWatts: 300);

        await Eventually(() => _log.Lines.Count(l => l.Message.StartsWith("Inverter: ", StringComparison.Ordinal)) == 2);
        Assert.Contains(_log.Lines, l => l.Level == LogLevel.Debug && l.Message.Contains("release the battery", StringComparison.Ordinal));
        Assert.Contains(_log.Lines, l => l.Level == LogLevel.Information && l.Message.Contains("hold the battery", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_device_changed_while_the_hello_is_answered_is_described_once_welcomed()
    {
        // CI on main (#529): a change before the welcome was dropped, and Gleanvolt kept the hello's device.
        var moved = new InverterDevice("fake", "Fake X1", "Roof", "192.168.2.11", 502, 1);

        await StartPluginAsync(inverter => inverter.ChangeDuringHello = moved);
        await _hub.WaitForHelloAsync();

        await Eventually(() => _hub.Descriptions.LastOrDefault() == moved);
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
    public async Task A_failsafe_that_fails_is_tried_again_until_it_succeeds()
    {
        var inverter = await StartPluginAsync(i => i.FailQuiet = 2);
        await _hub.WaitForHelloAsync();

        _clock.Advance(TimeSpan.FromMinutes(2));
        await Eventually(() => inverter.QuietCalls == 1);
        await Task.Delay(100); // the failure handled, the retry armed

        _clock.Advance(TimeSpan.FromSeconds(30));
        await Eventually(() => inverter.QuietCalls == 2);
        await Task.Delay(100);

        _clock.Advance(TimeSpan.FromSeconds(30));
        await Eventually(() => inverter.QuietCalls == 3);

        // Succeeded: nothing more until Gleanvolt is heard from and goes quiet again.
        _clock.Advance(TimeSpan.FromMinutes(4));
        await Task.Delay(100);
        Assert.Equal(3, inverter.QuietCalls);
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

    private async Task<FakeInverter> StartPluginAsync(Action<FakeInverter>? before = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Debug);
        builder.Logging.AddProvider(_log);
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
        before?.Invoke(inverter);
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

    // Every line the inverter connection writes, with its level.
    private sealed class ConnectionLog : ILoggerProvider
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message)> _lines = new();

        public IReadOnlyList<(LogLevel Level, string Message)> Lines => [.. _lines];

        public ILogger CreateLogger(string categoryName) => categoryName.EndsWith(nameof(InverterProviderConnection), StringComparison.Ordinal)
            ? new Logger(_lines)
            : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Dispose()
        {
        }

        private sealed class Logger(System.Collections.Concurrent.ConcurrentQueue<(LogLevel, string)> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue((logLevel, formatter(state, exception)));
        }
    }
}
