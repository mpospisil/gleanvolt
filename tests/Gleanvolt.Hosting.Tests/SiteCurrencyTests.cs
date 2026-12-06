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
