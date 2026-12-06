using Gleanvolt.Hosting.Configuration;

namespace Gleanvolt.Hosting.Tests;

public sealed class SiteCurrencyTests : IDisposable
{
    private readonly string _zoneTab = Path.Combine(Path.GetTempPath(), $"zone-{Guid.NewGuid():N}.tab");

    public SiteCurrencyTests() =>
        File.WriteAllText(_zoneTab, string.Join('\n',
            "# tzdb timezone descriptions (deprecated version)",
            "#",
            "CZ\t+5005+01426\tEurope/Prague",
            "SK\t+4809+01707\tEurope/Bratislava",
            "DE\t+5230+01322\tEurope/Berlin\tmost of Germany",
            ""));

    public void Dispose() => File.Delete(_zoneTab);

    private static TimeZoneInfo Zone(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);

    [Theory]
    [InlineData("Europe/Prague", "CZK")]
    [InlineData("Europe/Bratislava", "EUR")]
    [InlineData("Europe/Berlin", "EUR")]
    public void SuggestReadsZoneTab(string zone, string expected) =>
        Assert.Equal(expected, SiteCurrency.Suggest(Zone(zone), _zoneTab));

    [Theory]
    [InlineData("Europe/Warsaw", "PLN")]
    [InlineData("Europe/Prague", "CZK")]
    [InlineData("Europe/Vienna", "EUR")]
    public void WithoutZoneTabTheBuiltInTableAnswers(string zone, string expected) =>
        Assert.Equal(expected, SiteCurrency.Suggest(Zone(zone), "/nonexistent/zone.tab"));

    [Fact]
    public void UtcAndUnknownZonesFallBackToEuro()
    {
        Assert.Equal("EUR", SiteCurrency.Suggest(TimeZoneInfo.Utc, _zoneTab));
        Assert.Equal("EUR", SiteCurrency.Suggest(
            TimeZoneInfo.CreateCustomTimeZone("Mars/Base", TimeSpan.Zero, "Mars", "Mars"), _zoneTab));
    }

    // On Linux a zone name that is a directory of tzdata ("Europe/") throws SecurityException: typed on the way to
    // "Europe/Prague", it must not take the page down.
    [Theory]
    [InlineData("Europe/Prague", "CZK")]
    [InlineData("Europe/", "EUR")]
    [InlineData("Europe", "EUR")]
    [InlineData("Europe/Prag", "EUR")]
    [InlineData("not a zone at all", "EUR")]
    public void SuggestForAZoneNameNeverThrows(string zone, string expected) =>
        Assert.Equal(expected, SiteCurrency.SuggestFor(zone));

    // A Windows host reports a Windows id; without the region, "Central Europe Standard Time" is Budapest's.
    [Fact]
    public void AWindowsIdIsReadWithTheHostsRegion() =>
        Assert.Equal("CZK", SiteCurrency.Suggest(
            TimeZoneInfo.CreateCustomTimeZone("Central Europe Standard Time", TimeSpan.FromHours(1), "CET", "CET"), _zoneTab, region: "CZ"));

    [Fact]
    public void ResolvePrefersTheConfiguredCode()
    {
        Assert.Equal("CZK", SiteCurrency.Resolve(" czk ", Zone("Europe/Berlin")));
        Assert.Equal("CZK", SiteCurrency.Resolve(null, Zone("Europe/Prague")));
    }

    [Fact]
    public void KnownHoldsRealCodesOnly()
    {
        Assert.Contains("CZK", SiteCurrency.Known);
        Assert.Contains("EUR", SiteCurrency.Known);
        Assert.True(SiteCurrency.IsKnown(" eur "));
        Assert.False(SiteCurrency.IsKnown("CKZ"));
        Assert.False(SiteCurrency.IsKnown(""));
    }
}
