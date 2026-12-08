using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Inverters;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gleanvolt.Hosting.Tests;

/// <summary>Whether Gleanvolt can read the inverter, with the grace period a plugin's reconnect needs.</summary>
public sealed class InverterAvailabilityMonitorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly Clock _clock = new() { Now = Now };

    private InverterAvailabilityMonitor Monitor(Func<Gleanvolt.Core.Interfaces.ExternalProviderStatus?>? plugin = null) =>
        new(_clock, TimeSpan.FromMinutes(2), plugin ?? (() => null), NullLogger<InverterAvailabilityMonitor>.Instance);

    [Fact]
    public void A_failure_shorter_than_the_grace_period_reads_available()
    {
        var monitor = Monitor();

        monitor.Observe("timeout");
        _clock.Now = Now.AddSeconds(119);

        Assert.True(monitor.Observe("timeout").Available);
    }

    [Fact]
    public void Two_minutes_of_failures_read_unavailable_since_the_first()
    {
        var monitor = Monitor();
        monitor.Observe("timeout");
        _clock.Now = Now.AddMinutes(2);

        var availability = monitor.Observe("timeout");

        Assert.Equal(InverterAvailabilityState.Error, availability.State);
        Assert.Equal(Now, availability.Since);
        Assert.Contains("timeout", availability.Reason);
        Assert.Equal("Inverter.Unreadable", availability.ReasonPhrase!.Key);
    }

    [Fact]
    public void A_good_read_is_available_at_once()
    {
        var monitor = Monitor();
        monitor.Observe("timeout");
        _clock.Now = Now.AddMinutes(3);
        monitor.Observe("timeout");

        Assert.True(monitor.Observe(null).Available);
    }

    [Fact]
    public void No_connected_plugin_reads_NoPlugin()
    {
        var monitor = Monitor(() => new Gleanvolt.Core.Interfaces.ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", true, Gleanvolt.Core.Interfaces.ExternalProviderState.Waiting));
        monitor.Observe("no plugin");
        _clock.Now = Now.AddMinutes(2);

        var availability = monitor.Observe("no plugin");

        Assert.Equal(InverterAvailabilityState.NoPlugin, availability.State);
        Assert.Equal("Inverter.NoPlugin", availability.ReasonPhrase!.Key);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
