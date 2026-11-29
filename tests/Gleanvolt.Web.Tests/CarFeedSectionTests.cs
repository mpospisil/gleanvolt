using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The Car tab's Battery level section (2026-11-28): the car plugin the installation remembers, what it last
/// read, and its own page. Without one, targets are in kWh.
/// </summary>
public class CarFeedSectionTests : BunitContext
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset Read = new(2026, 11, 28, 10, 30, 0, TimeSpan.Zero);

    private readonly FakeExternalProviders _providers = new();

    private readonly VehicleStateHolder _held = new();

    private readonly FakeRetiredCarFeed _retired = new();

    public CarFeedSectionTests()
    {
        Services.AddSingleton<IExternalProviders>(_providers);
        Services.AddSingleton<IVehicleTelemetry>(_held);
        Services.AddSingleton<IRetiredCarFeed>(_retired);
        Services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now, Prague));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private void Plugin(
        ExternalProviderState state = ExternalProviderState.Connected,
        bool needsOwner = false,
        Uri? page = null,
        DateTimeOffset? lastData = null) =>
        _providers.Set(new ExternalProviderStatus("vehicle", "Car", "/providers/vehicle", true, state,
            ProviderId: "volkswagen", ProviderName: "Volkswagen", Since: Read, LastDataAt: lastData,
            Healthy: needsOwner ? false : null, NeedsOwner: needsOwner, PageUrl: page,
            StatusMessage: needsOwner ? "The login expired." : null, StatusCode: needsOwner ? "needs-sign-in" : null,
            RememberedProviderId: "volkswagen"));

    [Fact]
    public void NoRememberedPluginSaysTargetsAreInKwh()
    {
        _providers.Set(new ExternalProviderStatus("vehicle", "Car", "/providers/vehicle", true, ExternalProviderState.Waiting));
        var section = Render<CarFeedSection>();

        Assert.Contains("charge targets are in kWh", section.Find("#car-feed-none").TextContent);
        Assert.Empty(section.FindAll("#car-feed-status"));
        Assert.Empty(section.FindAll("iframe"));
    }

    [Fact]
    public void AConnectedPluginWithAReadingSaysWhenAndHowFull()
    {
        Plugin(lastData: Read);
        _held.Set(new VehicleState(Read, SocPercent: 64));

        var status = Render<CarFeedSection>().Find("#car-feed-status").TextContent;

        Assert.Contains("Volkswagen", status);
        Assert.Contains("11:30", status);
        Assert.Contains("64%", status);
    }

    [Fact]
    public void AConnectedPluginWithoutAReadingSaysSo() =>
        Assert.Contains("no reading yet", Render<CarFeedSection>(WithPlugin).Find("#car-feed-status").TextContent);

    private void WithPlugin(ComponentParameterCollectionBuilder<CarFeedSection> _) => Plugin();

    [Fact]
    public void AnOfflinePluginSaysSinceWhenAndDrawsNoFrame()
    {
        Plugin(ExternalProviderState.Disconnected, page: new Uri("http://plugin/"));
        var section = Render<CarFeedSection>();

        var status = section.Find("#car-feed-status").TextContent;
        Assert.Contains("offline since", status);
        Assert.Contains("The last reading is kept", status);
        Assert.Empty(section.FindAll("iframe"));
    }

    [Fact]
    public void APluginThatNeedsTheOwnerIsAnError()
    {
        Plugin(needsOwner: true);
        var status = Render<CarFeedSection>().Find("#car-feed-status");

        Assert.Contains("error", status.ClassList);
        Assert.Contains("needs you", status.TextContent);
        Assert.Contains("sign in on the plugin", status.TextContent);
    }

    [Fact]
    public void APluginWithAPageDrawsItsFrame()
    {
        Plugin(page: new Uri("http://plugin/"));

        Assert.Single(Render<CarFeedSection>().FindAll("iframe"));
    }

    [Fact]
    public void APluginWithoutAPageShowsOnlyTheStatus()
    {
        Plugin(page: null);
        var section = Render<CarFeedSection>();

        Assert.NotEmpty(section.FindAll("#car-feed-status"));
        Assert.Empty(section.FindAll("iframe"));
    }

    [Fact]
    public void TheRetiredNoticeShowsUntilAPluginIsRemembered()
    {
        _retired.Moved(CarFeedPlugin.Skoda);
        _providers.Set(new ExternalProviderStatus("vehicle", "Car", "/providers/vehicle", true, ExternalProviderState.Waiting));
        var section = Render<CarFeedSection>();

        var notice = section.Find("#car-feed-retired").TextContent;
        Assert.Contains("MyŠkoda plugin", notice);
        Assert.Contains("API key", notice);

        _retired.Connect();
        section.WaitForAssertion(() => Assert.Empty(section.FindAll("#car-feed-retired")));
    }

    [Fact]
    public void TheSectionIsInCzechForCzech()
    {
        var ui = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("cs");

        try
        {
            _providers.Set(new ExternalProviderStatus("vehicle", "Car", "/providers/vehicle", true, ExternalProviderState.Waiting));
            var section = Render<CarFeedSection>();

            Assert.Contains("Úroveň baterie", section.Markup);
            Assert.Contains("kWh", section.Find("#car-feed-none").TextContent);
            Assert.DoesNotContain("charge targets", section.Markup);
        }
        finally
        {
            CultureInfo.CurrentUICulture = ui;
        }
    }
}
