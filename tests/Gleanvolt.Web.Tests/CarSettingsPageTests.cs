using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web;
using Gleanvolt.Web.Components.Pages;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The car's Settings tab (issues #214, #227; a tab since 2026-11-28).
///
/// <para>The form at the top keeps its own tests in <see cref="CarEditorFormTests"/>. The cases below run once per
/// <see cref="VehicleFeed"/> value where it matters, so that nothing is silent and nothing is red for the wrong
/// reason. The built-in manufacturer feeds, their sign-in and the Data Act diagnostics went in #477.</para>
/// </summary>
public class CarSettingsPageTests : PageTest
{
    /// <summary>When the car reported, for the tests that show a reading.</summary>
    private static readonly DateTimeOffset Reported = new(2026, 9, 2, 10, 29, 46, TimeSpan.Zero);

    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private readonly FakeEvEditor _editor = new();

    /// <summary>The external providers' sessions, for the External feed's panel (#408).</summary>
    private readonly FakeExternalProviders _providers = new();

    /// <summary>Now, for the reading ages the card prints (#178). Two hours after <see cref="Reported"/>.</summary>
    private readonly FixedTimeProvider _time =
        new(new DateTimeOffset(2026, 9, 2, 12, 29, 46, TimeSpan.Zero), Prague);

    /// <summary>What the feed is holding. Empty by default: the install with no feed switched on.</summary>
    private readonly VehicleStateHolder _held = new();

    private IVehicleStateRefresh _refresh = new FakeVehicleStateRefresh(canRefresh: false);

    /// <summary>A UI with a login, which is what makes the form editable.</summary>
    private WebOptions _web = new() { PasswordHash = "hash" };

    public CarSettingsPageTests()
    {
        Services.AddSingleton<IEvEditor>(_editor);
        Services.AddSingleton<IServiceShutdown>(new FakeServiceShutdown());
        Services.AddSingleton<IExternalProviders>(_providers);
        Services.AddSingleton<IRetiredCarFeed>(new FakeRetiredCarFeed());
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    /// <summary>An ID.4 Pro: 77 kWh usable, three phases, 6–16 A.</summary>
    private static EvInfo Id4 { get; } = new(
        "id4", "The ID.4", "Volkswagen", "ID.4 Pro", 77_000, 0.9, 3, 6, 16);

    private sealed class StubFeed : IVehicleUpdateService
    {
        public string VehicleId => "id4";

        public string Manufacturer => "external";

        public string DisplayName => "Volkswagen plugin";

        public VehicleSourceHealth Health { get; } = VehicleSourceHealth.Ok("signed in");

        public TimeSpan NextDelay => TimeSpan.FromMinutes(5);

        public Task<VehicleState?> FetchAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("A render must never fetch.");
    }

    private IRenderedComponent<CarSettings> Page(
        EvInfo? car = null,
        VehicleFeed feed = VehicleFeed.ChargeOnly,
        int minAmps = 6,
        int maxAmps = 16)
    {
        var resolved = car ?? Id4;
        _editor.RunningFeed = feed;

        Services.AddSingleton(resolved);
        Services.AddSingleton(Options.Create(_web));
        Services.AddSingleton(new Gleanvolt.Web.Auth.WebPasswordState(_web.PasswordHash));
        Services.AddSingleton(ChargingLimits.Intersect(minAmps, maxAmps, 3, resolved));
        Services.AddSingleton(_refresh);
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton<IVehicleTelemetry>(_held);

        return Render<CarSettings>();
    }

    [Fact]
    public void TheTabShowsTheCarForm()
    {
        var page = Page();

        Assert.NotEmpty(page.FindAll("#car-editor"));
        Assert.Equal("/settings/car", page.Find("a.tab.active").GetAttribute("href"));
    }

    // -------------------------------------------------------------------- one page, one outline (#227)

    /// <summary>
    /// The heading outline: one <c>h1</c>, above every <c>h2</c>, whatever reads the car.
    /// </summary>
    [Theory]
    [InlineData(VehicleFeed.External)]
    [InlineData(VehicleFeed.ChargeOnly)]
    public void There_is_one_h1_and_it_precedes_every_h2(VehicleFeed feed)
    {
        var page = Page(feed: feed);
        var headings = page.FindAll("h1, h2");

        Assert.Equal("H1", headings[0].TagName);
        Assert.Single(headings, heading => heading.TagName == "H1");
    }

    /// <summary>
    /// The rule #204 set for the device addresses, which #214 applied to these fields and the merge
    /// must not quietly drop: without a login, anyone on the LAN could change what reads this car, so
    /// the form is shown and not usable.
    /// </summary>
    [Fact]
    public void Without_a_login_the_form_is_still_read_only()
    {
        _web = new WebOptions();

        var page = Page(feed: VehicleFeed.External);

        Assert.Contains("Read-only", page.Find("#car-readonly").TextContent);
        Assert.Empty(page.FindAll("#car-save"));
    }

    /// <summary>Nothing on the page points at the route that is now a redirect.</summary>
    [Fact]
    public void Nothing_links_to_the_page_that_was_folded_in() =>
        Assert.DoesNotContain(
            Page().FindAll("a"), link => link.GetAttribute("href") == "/vehicle-portal");

    [Theory]
    [InlineData(VehicleFeed.ChargeOnly)]
    [InlineData(VehicleFeed.External)]
    public void Every_string_on_the_car_page_comes_from_a_resource(VehicleFeed feed)
    {
        Services.AddSingleton<IRetiredCarFeed>(new FakeRetiredCarFeed(CarFeedPlugin.Volkswagen));
        var page = PseudoLocale.Render(() => Page(Id4, feed));

        // Only names: the car's and the plugin's.
        PseudoLocale.AssertTranslated(
            page.Markup,
            "The ID.4", "Volkswagen ID.4 Pro", "id4", "Volkswagen");
    }
}
