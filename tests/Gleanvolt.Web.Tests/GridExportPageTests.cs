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
    public void Says_when_grid_export_control_is_switched_off()
    {
        _holder.Set(GridExportStatuses.Make(enabled: false, controller: GridExportController.Inverter, exportOn: null, reason: GridExportReason.Released));

        var page = Render<GridExport>();

        Assert.Contains("switched off", page.Find("#grid-export-unavailable").TextContent);
        Assert.Empty(page.FindAll("#grid-export-price-control"));
    }

    [Fact]
    public void Nav_link_hidden_when_disabled()
    {
        _holder.Set(GridExportStatuses.Make(enabled: false));

        Assert.Empty(Render<GridExportNavLink>().FindAll("a"));
    }

    [Theory]
    [InlineData(true, true, true, GridExportController.Inverter, true)]
    [InlineData(true, true, false, GridExportController.Inverter, false)]
    [InlineData(true, true, false, GridExportController.Price, true)]
    [InlineData(true, true, false, GridExportController.Api, true)]
    [InlineData(true, false, true, GridExportController.Price, false)]
    [InlineData(false, true, true, GridExportController.Price, false)]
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
    public void Dashboard_warns_when_export_may_still_be_off()
    {
        _holder.Set(GridExportStatuses.Make(enabled: false, controller: GridExportController.Inverter, exportOn: null, reason: GridExportReason.MayStillBeOff));

        var warning = Render<Dashboard>().Find("#grid-export-warning");

        Assert.Contains(
            "Grid export control is switched off, and the inverter may still have export off. Switch it back on and hand export back to the inverter.",
            warning.TextContent);
        Assert.Equal("/settings", warning.QuerySelector("a")!.GetAttribute("href"));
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
