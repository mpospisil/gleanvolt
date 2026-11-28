using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests.Models;

public class ConfiguredVehicleFeedTests
{
    [Fact]
    public void WithoutAConditionTheFeedIsAlwaysTheService()
    {
        var feed = new FakeFeed();
        Assert.Same(feed, new ConfiguredVehicleFeed(feed).Service);
    }

    [Fact]
    public void ServiceFollowsTheRememberedPluginLive()
    {
        var active = false;
        var feed = new FakeFeed();
        var configured = new ConfiguredVehicleFeed(feed, () => active);

        Assert.Null(configured.Service);
        Assert.Null(configured.Health);

        active = true;
        Assert.Same(feed, configured.Service);
        Assert.Equal(feed.Health, configured.Health);

        active = false;
        Assert.Null(configured.Service);
    }

    private sealed class FakeFeed : IVehicleUpdateService
    {
        public string VehicleId => "fake";
        public string Manufacturer => "Fake";
        public VehicleSourceHealth Health => VehicleSourceHealth.Ok("fine");
        public TimeSpan NextDelay => TimeSpan.FromMinutes(1);
        public Task<VehicleState?> FetchAsync(CancellationToken cancellationToken) => Task.FromResult<VehicleState?>(null);
    }
}
