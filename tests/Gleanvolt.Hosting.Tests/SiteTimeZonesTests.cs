using Gleanvolt.Hosting.Configuration;

namespace Gleanvolt.Hosting.Tests;

public sealed class SiteTimeZonesTests
{
    [Fact]
    public void TheHostsZonesAreListed()
    {
        var prague = Assert.Single(SiteTimeZones.Known, zone => zone.Id == "Europe/Prague");
        Assert.Equal(TimeSpan.FromHours(1), prague.StandardOffset);
        Assert.Equal(SiteTimeZones.Known.Select(zone => zone.Id).Order(StringComparer.Ordinal), SiteTimeZones.Known.Select(zone => zone.Id));
    }

    [Fact]
    public void LegacyNamesAreLeftOut()
    {
        var ids = SiteTimeZones.From([Custom("Etc/GMT+1", -1), Custom("EST5EDT", -5), Custom("UTC", 0),
            Custom("SystemV/EST5", -5), Custom("posix/Europe/Prague", 1), Custom("right/Europe/Prague", 1), Custom("Europe/Prague", 1)])
            .Select(zone => zone.Id);
        Assert.Equal(["Europe/Prague"], ids);
    }

    // Converted without a region, "Central Europe Standard Time" is Budapest only: Prague would be missing on Windows.
    [Fact]
    public void AWindowsIdListsTheZonesOfEveryRegion()
    {
        var zones = SiteTimeZones.From([Custom("Central Europe Standard Time", 1)]);
        var ids = zones.Select(zone => zone.Id).ToList();
        Assert.Contains("Europe/Prague", ids);
        Assert.Contains("Europe/Budapest", ids);
        Assert.All(zones, zone => Assert.Equal(TimeSpan.FromHours(1), zone.StandardOffset));
        Assert.All(ids, id => Assert.Contains('/', id));
    }

    [Fact]
    public void ADuplicateIsListedOnce() =>
        Assert.Single(SiteTimeZones.From([Custom("Europe/Prague", 1), Custom("Europe/Prague", 1)]));

    private static TimeZoneInfo Custom(string id, int hours) =>
        TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(hours), id, id);
}
