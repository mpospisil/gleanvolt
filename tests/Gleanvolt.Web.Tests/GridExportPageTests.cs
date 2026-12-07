using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components;
using Gleanvolt.Web.Components.Layout;
using Gleanvolt.Web.Components.Pages;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The Grid export page: what export is doing now and why, price control and its minimum, who controls export
/// and the way back to the inverter. Follows the poll through <see cref="GridExportStatusHolder"/>; every change
/// goes through <see cref="IGridExportSettings"/>, the same seam as the REST API.
/// </summary>
public class GridExportPageTests : PageTest
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private readonly GridExportStatusHolder _holder = new();
    private readonly FakeGridExportSettings _settings = new(GridExportController.Price, 0.50m);

    public GridExportPageTests()
    {
        Services.AddSingleton(_holder);
        Services.AddSingleton<IGridExportSettings>(_settings);
        Services.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 8, 12, 12, 0, 0, TimeSpan.Zero), Prague));
        _settings.Enabled = true;
        _settings.DryRun = false;
    }

    [Fact]
    public void Says_whether_export_is_on_and_why_with_the_price_and_the_minimum()
    {
        _holder.Set(GridExportStatuses.Make(exportOn: false, reason: GridExportReason.PriceBelowMinimum, price: 0.12m, minimum: 0.50m));

        var now = Render<GridExport>().Find("#grid-export-now").TextContent;

        Assert.Contains("Export now: off", now);
        Assert.Contains("price 0.12 CZK/kWh is below your minimum 0.50 CZK/kWh", now);
        Assert.Contains("since 13:15", now);
    }

    [Fact]
    public void Shows_no_price_warning()
    {
        _holder.Set(GridExportStatuses.Make(exportOn: false, reason: GridExportReason.NoPrice, price: null));

        var warning = Render<GridExport>().Find("#grid-export-warning");

        Assert.Equal("No export price for now: export is blocked.", warning.TextContent.Trim());
    }

    [Fact]
    public void May_still_be_off_on_the_tab_points_to_the_switch_above()
    {
        _settings.Enabled = false;
        _holder.Set(GridExportStatuses.Make(enabled: false, controller: GridExportController.Api, exportOn: null, reason: GridExportReason.MayStillBeOff));

        var warning = Render<GridExport>().Find("#grid-export-warning");

        Assert.Equal(
            "Grid export control is switched off, and the inverter may still have export off. Enable it above and hand export back to the inverter.",
            warning.TextContent.Trim());
        Assert.Null(warning.QuerySelector("a"));
    }

    [Fact]
    public void Follows_the_poll()
    {
        _holder.Set(GridExportStatuses.Make());
        var page = Render<GridExport>();
        Assert.Empty(page.FindAll("#grid-export-warning"));

        _holder.Set(GridExportStatuses.Make(exportOn: false, reason: GridExportReason.NoPrice, price: null));

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#grid-export-warning")));
        Assert.Contains("Export now: off", page.Find("#grid-export-now").TextContent);
    }

    [Fact]
    public void Says_a_dry_run_and_a_failed_write()
    {
        _holder.Set(GridExportStatuses.Make(dryRun: true, error: "Modbus timeout"));

        var page = Render<GridExport>();

        Assert.Contains("writes nothing", page.Find("#grid-export-dry-run").TextContent);
        Assert.Contains("Modbus timeout", page.Find("#grid-export-error").TextContent);
    }

    [Fact]
    public void Price_checkbox_disabled_without_a_feed()
    {
        _settings.Controller = GridExportController.Api;
        _holder.Set(GridExportStatuses.Make(controller: GridExportController.Api, priceFeed: false, reason: GridExportReason.ApiCommand));

        var page = Render<GridExport>();

        Assert.True(page.Find("#grid-export-price-control").HasAttribute("disabled"));
        Assert.Contains("No export price feed is set up", page.Find("#grid-export-no-feed").TextContent);
    }

    [Fact]
    public void Price_control_can_be_switched_off_after_its_feed_went()
    {
        _holder.Set(GridExportStatuses.Make(priceFeed: false, exportOn: false, reason: GridExportReason.NoPrice, price: null));

        var page = Render<GridExport>();
        var box = page.Find("#grid-export-price-control");

        Assert.False(box.HasAttribute("disabled"));
        Assert.True(box.HasAttribute("checked"));
        Assert.Contains("No export price feed is set up", page.Find("#grid-export-no-feed").TextContent);

        box.Change(false);

        Assert.Equal([(false, "Web UI")], _settings.PriceControls);
    }

    [Fact]
    public void Ticking_price_control_calls_settings()
    {
        _settings.Controller = GridExportController.Api;
        _holder.Set(GridExportStatuses.Make(controller: GridExportController.Api, reason: GridExportReason.ApiCommand));
        var page = Render<GridExport>();

        page.Find("#grid-export-price-control").Change(true);

        Assert.Equal([(true, "Web UI")], _settings.PriceControls);
        Assert.Contains("next poll", page.Find("#grid-export-message").TextContent);
        Assert.Contains("price", page.Find("#grid-export-controller").TextContent);
    }

    [Fact]
    public void A_refusal_is_said()
    {
        _settings.Controller = GridExportController.Api;
        _settings.Result = GridExportCommandResult.RefusedInverterAtZero;
        _holder.Set(GridExportStatuses.Make(controller: GridExportController.Api, reason: GridExportReason.ApiCommand));
        var page = Render<GridExport>();

        page.Find("#grid-export-price-control").Change(true);

        Assert.Contains("export limit is zero", page.Find("#grid-export-message").TextContent);
        Assert.Contains("error", page.Find("#grid-export-message").ClassList);
    }

    [Fact]
    public void Hand_back_hidden_under_price_control()
    {
        _holder.Set(GridExportStatuses.Make());

        var page = Render<GridExport>();

        Assert.Empty(page.FindAll("#grid-export-hand-back"));
        Assert.Contains("does not restore the inverter's export setting when it stops", page.Find("#grid-export-controller").TextContent);
    }

    [Fact]
    public void Hand_back_under_api_control_releases()
    {
        _settings.Controller = GridExportController.Api;
        _holder.Set(GridExportStatuses.Make(controller: GridExportController.Api, reason: GridExportReason.ApiCommand));
        var page = Render<GridExport>();

        Assert.Contains("an API client", page.Find("#grid-export-controller").TextContent);
        page.Find("#grid-export-hand-back").Click();

        Assert.Equal(["Web UI"], _settings.Releases);
        Assert.Contains("the inverter", page.Find("#grid-export-controller").TextContent);
    }

    [Fact]
    public void Saving_the_minimum_calls_settings()
    {
        _holder.Set(GridExportStatuses.Make());
        var page = Render<GridExport>();

        Assert.Equal("0.50", page.Find("#grid-export-minimum").GetAttribute("value"));
        page.Find("#grid-export-minimum").Change("0.75");
        page.Find("#grid-export-save-minimum").Click();

        Assert.Equal([(0.75m, "Web UI")], _settings.Minimums);
    }

    [Fact]
    public void A_minimum_out_of_range_is_not_saved()
    {
        _holder.Set(GridExportStatuses.Make());
        var page = Render<GridExport>();

        page.Find("#grid-export-minimum").Change("500");
        page.Find("#grid-export-save-minimum").Click();

        Assert.Empty(_settings.Minimums);
        Assert.Contains("error", page.Find("#grid-export-message").ClassList);
    }

    [Fact]
    public void Maximum_can_be_saved()
    {
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make());
        var page = Render<GridExport>();

        Assert.Equal("7.5", page.Find("#grid-export-maximum").GetAttribute("value"));
        Assert.Equal("0.1", page.Find("#grid-export-maximum").GetAttribute("min"));
        Assert.Equal("655.35", page.Find("#grid-export-maximum").GetAttribute("max"));
        page.Find("#grid-export-maximum").Change("6.2");
        page.Find("#grid-export-save-maximum").Click();

        Assert.Equal([(6_200, "Web UI")], _settings.Maximums);
        Assert.DoesNotContain("error", page.Find("#grid-export-message").ClassList);
    }

    [Fact]
    public void Maximum_bounds_are_invariant_in_czech()
    {
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make());
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("cs");

        try
        {
            // HTML number attributes take a dot whatever the viewer's language.
            var box = Render<GridExport>().Find("#grid-export-maximum");
            Assert.Equal("0.1", box.GetAttribute("min"));
            Assert.Equal("655.35", box.GetAttribute("max"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Maximum_out_of_range_shows_the_range()
    {
        _settings.MaximumExportWatts = 7_500;
        _settings.MaximumExportWattsLimit = 10_000;
        _settings.Result = GridExportCommandResult.RefusedOutOfRange;
        _holder.Set(GridExportStatuses.Make());
        var page = Render<GridExport>();

        page.Find("#grid-export-maximum").Change("12");
        page.Find("#grid-export-save-maximum").Click();

        var message = page.Find("#grid-export-message");
        Assert.Contains("error", message.ClassList);
        Assert.Equal("The maximum export power must be from 0.1 to 10 kW.", message.TextContent.Trim());
    }

    [Fact]
    public void Maximum_empty_until_seeded()
    {
        _settings.MaximumExportWatts = null;
        _holder.Set(GridExportStatuses.Make(maximumWatts: null));
        var page = Render<GridExport>();

        var box = page.Find("#grid-export-maximum");
        Assert.True(string.IsNullOrEmpty(box.GetAttribute("value")));
        Assert.False(string.IsNullOrEmpty(box.GetAttribute("placeholder")));

        // Saving nothing saves nothing.
        page.Find("#grid-export-save-maximum").Click();
        Assert.Empty(_settings.Maximums);
        Assert.Contains("error", page.Find("#grid-export-message").ClassList);

        // The poll that first controls export takes the inverter's own limit; the box follows.
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make());
        page.WaitForAssertion(() => Assert.Equal("7.5", page.Find("#grid-export-maximum").GetAttribute("value")));
    }

    [Fact]
    public void Maximum_help_is_in_a_tip()
    {
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make());
        var page = Render<GridExport>();

        var head = page.Find("#grid-export-maximum").Closest(".control")!.QuerySelector(".control-head")!;
        Assert.Contains("Maximum export power", head.QuerySelector("label")!.TextContent);
        var tip = page.FindComponents<InfoTip>().Single(t => t.Markup.Contains("the maximum export power"));
        Assert.Contains("overwritten", tip.Markup);
        Assert.Contains("original", tip.Markup);

        var outsideTips = string.Join(" ", page.FindAll("p.muted, span.muted")
            .Where(element => element.Closest("details.info") is null)
            .Select(element => element.TextContent));
        Assert.DoesNotContain("overwritten", outsideTips);
    }

    [Fact]
    public void The_maximum_can_be_saved_while_disabled()
    {
        _settings.Enabled = false;
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make(enabled: false));
        var page = Render<GridExport>();

        Assert.False(page.Find("#grid-export-maximum").HasAttribute("disabled"));
        Assert.False(page.Find("#grid-export-save-maximum").HasAttribute("disabled"));
        page.Find("#grid-export-maximum").Change("5");
        page.Find("#grid-export-save-maximum").Click();

        Assert.Equal([(5_000, "Web UI")], _settings.Maximums);
    }

    [Fact]
    public void Enable_checkbox_calls_settings()
    {
        _settings.Enabled = false;
        _holder.Set(GridExportStatuses.Make(enabled: false, controller: GridExportController.Inverter, exportOn: null, reason: GridExportReason.Released));
        var page = Render<GridExport>();
        var box = page.Find("#grid-export-enabled");

        Assert.False(box.HasAttribute("checked"));
        Assert.Contains("does not restore the inverter's export setting", page.Find("#grid-export-setup").TextContent);

        box.Change(true);

        Assert.Equal([(true, "Web UI")], _settings.EnabledChanges);
        Assert.True(page.Find("#grid-export-enabled").HasAttribute("checked"));
        Assert.Contains("next poll", page.Find("#grid-export-message").TextContent);
    }

    [Fact]
    public void Dry_run_checkbox_calls_settings()
    {
        _settings.DryRun = true;
        _holder.Set(GridExportStatuses.Make(dryRun: true));
        var page = Render<GridExport>();
        var box = page.Find("#grid-export-dry-run-switch");

        Assert.True(box.HasAttribute("checked"));
        Assert.Contains("Dry run", page.Find("#grid-export-setup").TextContent);

        box.Change(false);

        Assert.Equal([(false, "Web UI")], _settings.DryRunChanges);
        Assert.False(page.Find("#grid-export-dry-run-switch").HasAttribute("checked"));
    }

    [Fact]
    public void Detailed_descriptions_are_in_tips()
    {
        _settings.Enabled = true;
        _settings.Controller = GridExportController.Api;
        _holder.Set(GridExportStatuses.Make(enabled: true, controller: GridExportController.Api, reason: GridExportReason.ApiCommand));
        var page = Render<GridExport>();

        // Enable, dry run, the minimum, the maximum, who controls export and hand back each carry an (i); the
        // long help is in them, not in a muted line under the control.
        var tips = page.FindComponents<InfoTip>().Select(tip => tip.Markup).ToList();
        Assert.Equal(6, tips.Count);
        Assert.Contains(tips, tip => tip.Contains("Lets Gleanvolt switch grid export"));
        Assert.Contains(tips, tip => tip.Contains("writes nothing to the inverter. Untick it"));
        Assert.Contains(tips, tip => tip.Contains("Below it Gleanvolt switches export off"));
        Assert.Contains(tips, tip => tip.Contains("Writes back the export setting"));
        Assert.Contains(tips, tip => tip.Contains("does not restore the inverter's export setting when it stops: before"));

        var outsideTips = string.Join(" ", page.FindAll("p.muted, span.muted")
            .Where(element => element.Closest("details.info") is null)
            .Select(element => element.TextContent));
        Assert.DoesNotContain("Lets Gleanvolt switch", outsideTips);
        Assert.DoesNotContain("Below it Gleanvolt", outsideTips);
        Assert.DoesNotContain("Writes back the export setting", outsideTips);
        Assert.DoesNotContain("next poll", outsideTips);
    }

    [Fact]
    public void Controls_disabled_until_enabled()
    {
        _settings.Enabled = false;
        _settings.Controller = GridExportController.Api;
        _holder.Set(GridExportStatuses.Make(enabled: false, controller: GridExportController.Api, reason: GridExportReason.KeptAsLastSet));
        var page = Render<GridExport>();

        // The headline says control is off, the controls do not work, and one line says why. The minimum is
        // only configuration, so it can still be set.
        Assert.Equal("Export control is off.", page.Find("#grid-export-now").TextContent.Trim());
        Assert.True(page.Find("#grid-export-price-control").HasAttribute("disabled"));
        Assert.False(page.Find("#grid-export-minimum").HasAttribute("disabled"));
        Assert.False(page.Find("#grid-export-save-minimum").HasAttribute("disabled"));
        Assert.True(page.Find("#grid-export-hand-back").HasAttribute("disabled"));
        Assert.Equal("Enable export control to use these.", page.Find("#grid-export-enable-first").TextContent.Trim());

        page.Find("#grid-export-enabled").Change(true);

        Assert.False(page.Find("#grid-export-price-control").HasAttribute("disabled"));
        Assert.False(page.Find("#grid-export-minimum").HasAttribute("disabled"));
        Assert.False(page.Find("#grid-export-save-minimum").HasAttribute("disabled"));
        Assert.False(page.Find("#grid-export-hand-back").HasAttribute("disabled"));
        Assert.Empty(page.FindAll("#grid-export-enable-first"));
    }

    [Fact]
    public void The_minimum_can_be_saved_while_disabled()
    {
        _settings.Enabled = false;
        _holder.Set(GridExportStatuses.Make(enabled: false));
        var page = Render<GridExport>();

        // Checked first: bUnit would click a disabled button too.
        Assert.False(page.Find("#grid-export-minimum").HasAttribute("disabled"));
        Assert.False(page.Find("#grid-export-save-minimum").HasAttribute("disabled"));
        page.Find("#grid-export-minimum").Change("0.75");
        page.Find("#grid-export-save-minimum").Click();

        Assert.Equal([(0.75m, "Web UI")], _settings.Minimums);
    }

    [Fact]
    public void Disabled_headline_says_control_is_off_and_keeps_the_may_still_be_off_warning()
    {
        _settings.Enabled = false;
        _holder.Set(GridExportStatuses.Make(enabled: false, exportOn: null, reason: GridExportReason.MayStillBeOff));
        var page = Render<GridExport>();

        Assert.Equal("Export control is off.", page.Find("#grid-export-now").TextContent.Trim());
        Assert.Contains("may still have export off", page.Find("#grid-export-warning").TextContent);
    }

    [Fact]
    public void Price_control_can_be_unticked_while_disabled()
    {
        // The owner's way out: price control left on when export control was switched off.
        _settings.Enabled = false;
        _holder.Set(GridExportStatuses.Make(enabled: false));
        var page = Render<GridExport>();
        var box = page.Find("#grid-export-price-control");

        Assert.False(box.HasAttribute("disabled"));
        box.Change(false);

        Assert.Equal([(false, "Web UI")], _settings.PriceControls);
    }

    [Fact]
    public void Says_when_the_inverter_cannot_switch_export()
    {
        _holder.Set(GridExportStatuses.Make(supported: false));

        var page = Render<GridExport>();

        Assert.Contains("cannot switch grid export", page.Find("#grid-export-unavailable").TextContent);
        Assert.Empty(page.FindAll("#grid-export-enabled"));
    }

    [Fact]
    public void Nav_link_shown_with_a_feed_even_when_disabled()
    {
        _holder.Set(GridExportStatuses.Make(enabled: false, controller: GridExportController.Inverter, priceFeed: true));

        var links = Render<GridExportNavLink>().FindAll("a");

        Assert.Single(links);
        Assert.Equal("/grid-export", links[0].GetAttribute("href"));
    }

    [Theory]
    [InlineData(true, true, true, GridExportController.Inverter, true)]
    [InlineData(true, true, false, GridExportController.Inverter, false)]
    [InlineData(true, true, false, GridExportController.Price, true)]
    [InlineData(true, true, false, GridExportController.Api, true)]
    [InlineData(true, false, true, GridExportController.Price, false)]
    [InlineData(false, true, true, GridExportController.Price, true)]
    [InlineData(false, true, false, GridExportController.Inverter, false)]
    public void Nav_link_shown_only_where_there_is_something_to_control(
        bool enabled, bool supported, bool priceFeed, GridExportController controller, bool shown)
    {
        _holder.Set(GridExportStatuses.Make(enabled: enabled, supported: supported, priceFeed: priceFeed, controller: controller));

        var links = Render<GridExportNavLink>().FindAll("a");

        Assert.Equal(shown, links.Count == 1);
        if (shown)
        {
            Assert.Equal("/grid-export", links[0].GetAttribute("href"));
            Assert.Equal("Grid export", links[0].TextContent.Trim());
        }
    }

    [Fact]
    public void Nav_link_hidden_before_the_first_poll()
    {
        Assert.Empty(Render<GridExportNavLink>().FindAll("a"));
    }
}

/// <summary>The Overview's warning while export may be blocked, so nobody has to open the Grid export page to see it.</summary>
public class GridExportDashboardTests : PageTest
{
    private readonly GridExportStatusHolder _holder = new();

    public GridExportDashboardTests()
    {
        Services.AddSingleton(_holder);
        Services.AddSingleton(new ChargeControlStatusHolder());
        Services.AddSingleton<ITariffSchedule>(new FakeTariffSchedule());
        Services.AddSingleton<TimeProvider>(new FixedTimeProvider(
            new DateTimeOffset(2026, 8, 12, 10, 0, 0, TimeSpan.Zero), TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague")));
        Services.AddSingleton<IVehicleTelemetry>(new VehicleStateHolder());
        Services.AddSingleton<IVehicleStateRefresh>(new FakeVehicleStateRefresh());
        Services.AddSingleton<ISolarForecastService>(new FakeSolarForecastService());
        Services.AddSingleton(new VehicleDisplayOptions(TimeSpan.FromHours(12)));
        Services.AddSingleton(EvInfo.Unknown);
    }

    [Fact]
    public void May_still_be_off_links_to_the_tab()
    {
        _holder.Set(GridExportStatuses.Make(enabled: false, controller: GridExportController.Inverter, exportOn: null, reason: GridExportReason.MayStillBeOff));

        var warning = Render<Dashboard>().Find("#grid-export-warning");

        Assert.Contains(
            "Grid export control is switched off, and the inverter may still have export off. Enable it on the Grid export tab and hand export back to the inverter.",
            warning.TextContent);
        Assert.Equal("/grid-export", warning.QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public void Dashboard_warns_when_there_is_no_export_price()
    {
        _holder.Set(GridExportStatuses.Make(exportOn: false, reason: GridExportReason.NoPrice, price: null));

        var warning = Render<Dashboard>().Find("#grid-export-warning");

        Assert.Contains("No export price for now: export is blocked.", warning.TextContent);
        Assert.Equal("/grid-export", warning.QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public void Dashboard_says_nothing_while_export_is_fine()
    {
        _holder.Set(GridExportStatuses.Make());

        Assert.Empty(Render<Dashboard>().FindAll("#grid-export-warning"));
    }

    [Fact]
    public void Dashboard_follows_the_poll()
    {
        var page = Render<Dashboard>();
        Assert.Empty(page.FindAll("#grid-export-warning"));

        _holder.Set(GridExportStatuses.Make(exportOn: false, reason: GridExportReason.NoPrice, price: null));

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#grid-export-warning")));
    }
}
