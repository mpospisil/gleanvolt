using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The band the layout carries on every page while a plugin says only its owner can fix something (#488): the
/// Volkswagen plugin waiting for an emailed code, a charger plugin with no address. It names the plugin, says what
/// it said and links to the Settings section that frames the plugin's own page.
/// </summary>
public class PluginNeedsOwnerAlertTests : PageTest
{
    private readonly FakeExternalProviders _providers = new();

    public PluginNeedsOwnerAlertTests()
    {
        Services.AddSingleton<IExternalProviders>(_providers);
        Services.AddSingleton(TimeProvider.System);
    }

    private static ExternalProviderStatus Status(
        string kind = "vehicle",
        string? name = "Volkswagen",
        bool needsOwner = true,
        ExternalProviderState state = ExternalProviderState.Connected,
        string? message = "volkswagen.de wants a one-time code.") =>
        new(kind, kind, "/hubs/" + kind, HasToken: true, state, ProviderId: kind + "-plugin", ProviderName: name,
            Healthy: !needsOwner, StatusMessage: message, NeedsOwner: needsOwner);

    [Fact]
    public void Nothing_is_shown_while_no_plugin_needs_its_owner()
    {
        _providers.Statuses.Add(Status(needsOwner: false, message: null));

        Assert.Empty(Render<PluginNeedsOwnerAlert>().Markup.Trim());
    }

    [Fact]
    public void A_plugin_that_needs_its_owner_is_named_with_what_it_said_and_linked_to_its_section()
    {
        _providers.Statuses.Add(Status());

        var alert = Render<PluginNeedsOwnerAlert>().Find("#needs-owner-vehicle");

        Assert.Equal("alert", alert.GetAttribute("role"));
        Assert.Contains("attention", alert.ClassList);
        Assert.Contains("Volkswagen needs you", alert.TextContent);
        Assert.Contains("volkswagen.de wants a one-time code.", alert.TextContent);
        var link = alert.QuerySelector("a")!;
        Assert.Equal("/settings/car#car-editor", link.GetAttribute("href"));
        Assert.Contains("Open Volkswagen", link.TextContent);
    }

    [Fact]
    public void Each_kind_gets_its_own_band()
    {
        _providers.Statuses.Add(Status());
        _providers.Statuses.Add(Status("charger", "SolaX EV charger", message: "No charger address yet."));
        _providers.Statuses.Add(Status("tariff", "Spot prices", needsOwner: false, message: null));

        var page = Render<PluginNeedsOwnerAlert>();

        Assert.Equal(2, page.FindAll("[role=alert]").Count);
        Assert.Equal("/settings#charger-editor", page.Find("#needs-owner-charger a").GetAttribute("href"));
        Assert.Contains("No charger address yet.", page.Find("#needs-owner-charger").TextContent);
    }

    [Fact]
    public void A_disconnected_plugin_gets_no_band()
    {
        // Its last word is stale, and its panel already says it has gone.
        _providers.Statuses.Add(Status(state: ExternalProviderState.Disconnected));

        Assert.Empty(Render<PluginNeedsOwnerAlert>().Markup.Trim());
    }

    [Fact]
    public void Without_a_message_the_band_still_says_why()
    {
        _providers.Statuses.Add(Status(name: null, message: null));

        var alert = Render<PluginNeedsOwnerAlert>().Find("#needs-owner-vehicle");

        Assert.Contains("vehicle needs you", alert.TextContent);
        Assert.Contains("Only you can fix what it reports.", alert.TextContent);
    }

    [Fact]
    public void The_band_is_not_shown_on_its_own_settings_tab()
    {
        _providers.Statuses.Add(Status());
        _providers.Statuses.Add(Status("charger", "SolaX EV charger", message: "No charger address yet."));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/settings/car");

        var page = Render<PluginNeedsOwnerAlert>();

        Assert.Empty(page.FindAll("#needs-owner-vehicle"));
        Assert.Single(page.FindAll("#needs-owner-charger"));
    }

    [Fact]
    public void It_appears_and_clears_on_a_page_already_open()
    {
        // A browser left open overnight is where the emailed code is noticed, so the band follows the registry.
        _providers.Statuses.Add(Status(needsOwner: false, message: null));
        var page = Render<PluginNeedsOwnerAlert>();
        Assert.Empty(page.Markup.Trim());

        _providers.Statuses[0] = Status();
        _providers.RaiseChanged();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("#needs-owner-vehicle")));

        _providers.Statuses[0] = Status(needsOwner: false, message: null);
        _providers.RaiseChanged();
        page.WaitForAssertion(() => Assert.Empty(page.Markup.Trim()));
    }
}
