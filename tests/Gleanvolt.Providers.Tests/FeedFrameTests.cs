using System.Globalization;
using Bunit;
using Gleanvolt.Feeds;
using Gleanvolt.Feeds.Components;
using Gleanvolt.Plugins;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.Weather;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Weather;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Providers.Tests;

/// <summary>
/// The frame every feed plugin's page is drawn in (Gleanvolt.Feeds.Hosting): the status in the viewer's language,
/// when the feed last sent to Gleanvolt, and the plugin's own view and settings under it.
/// </summary>
public sealed class FeedFrameTests : BunitContext
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gleanvolt-feed-frame-" + Guid.NewGuid().ToString("N"));
    private readonly FrameFeed _feed = new();

    public FeedFrameTests()
    {
        var options = Options.Create(new ProviderOptions { ProviderId = "test-weather", Name = "Test weather" });
        var connection = new WeatherProviderConnection(options, _feed, NullLogger<WeatherProviderConnection>.Instance);

        Services.AddSingleton(new PluginInfo("test-weather", "Test weather", "TestWeather", 8131));
        Services.AddSingleton<PluginFeed>(_feed);
        Services.AddSingleton(FeedConnection.Over(connection));
        Services.AddSingleton(new ProviderCredentials(options, new ProviderSecretStore(_directory)));
        Services.AddSingleton(TimeProvider.System);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void TheFrameShowsTheStatusTheLastPublishAndTheSettings()
    {
        var ui = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("cs");

        try
        {
            var problem = new Words("Enter the API key on this page.", "Zadejte na této stránce klíč API.");
            _feed.Needs(problem, ProviderStatusCodes.NotSetUp);
            _feed.Sent(DateTimeOffset.UtcNow);

            var frame = Render<FeedFrame>(parameters => parameters
                .Add(p => p.ChildContent, "<p id=\"own-view\">view</p>")
                .Add(p => p.Settings, "<section id=\"own-settings\">settings</section>"));

            Assert.Equal(problem.Cs, frame.Find("#status").TextContent);
            Assert.NotEmpty(frame.Find("#last-published").TextContent);
            Assert.Contains(FeedText.LastPublished.Cs, frame.Markup, StringComparison.Ordinal);
            Assert.Contains(HostText.NotConnected.Cs, frame.Markup, StringComparison.Ordinal);

            var markup = frame.Markup;
            Assert.True(
                markup.IndexOf("id=\"own-view\"", StringComparison.Ordinal) < markup.IndexOf("id=\"own-settings\"", StringComparison.Ordinal),
                "the settings come after the feed's own view");
        }
        finally
        {
            CultureInfo.CurrentUICulture = ui;
        }
    }

    [Fact]
    public void BeforeAnyStatusTheFrameWaitsAndHasNotSent()
    {
        var frame = Render<FeedFrame>();

        Assert.Equal(FeedText.StatusWaiting.En, frame.Find("#status").TextContent);
        Assert.Empty(frame.FindAll("#last-published"));
    }

    [Fact]
    public void AHealthyFeedSaysItIsPublishing()
    {
        _feed.Fine();

        var frame = Render<FeedFrame>();

        Assert.Equal(FeedText.StatusHealthy.En, frame.Find("#status").TextContent);
        Assert.Contains("ok", frame.Find("#status").ClassList);
    }

    private sealed class FrameFeed : PluginFeed, IWeatherSource
    {
        public void Needs(Words what, string code) => NeedsOwner(what, code);

        public void Fine() => Healthy();

        public void Sent(DateTimeOffset at) => Published(at);

        public Task<WeatherData?> GetReadingAsync(WeatherSite site, CancellationToken cancellationToken) =>
            Task.FromResult<WeatherData?>(null);
    }
}
