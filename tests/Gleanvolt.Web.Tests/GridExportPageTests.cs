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
        _holder.Set(GridExportStatuses.Make(enabled: false, dryRun: true, controller: GridExportController.Api, exportOn: null, reason: GridExportReason.MayStillBeOff));

        var warning = Render<GridExport>().Find("#grid-export-warning");

        Assert.Equal(
            "The inverter may still have export off after Gleanvolt stopped controlling it. Untick dry run above so Gleanvolt can set the export limit back.",
            warning.TextContent.Trim());
        Assert.Null(warning.QuerySelector("a"));
    }

    [Fact]
    public void May_still_be_off_out_of_dry_run_says_it_tries_again()
    {
        _settings.Enabled = false;
        _holder.Set(GridExportStatuses.Make(enabled: false, dryRun: false, controller: GridExportController.Api, exportOn: null,
            reason: GridExportReason.MayStillBeOff, error: "Modbus timeout"));

        var warning = Render<GridExport>().Find("#grid-export-warning");

        Assert.Equal(
            "The inverter may still have export off after Gleanvolt stopped controlling it: Gleanvolt could not set the export limit back yet. See the error below, or set the maximum export power below; Gleanvolt tries again at the next poll.",
            warning.TextContent.Trim());
        Assert.DoesNotContain("dry run", warning.TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dry_run_says_what_it_would_set_the_limit_to()
    {
        _settings.DryRun = true;
        _holder.Set(GridExportStatuses.Make(dryRun: true, exportOn: false, reason: GridExportReason.PriceBelowMinimum,
            inverterLimitWatts: 7_500, dryRunLimitWatts: 0));
        var page = Render<GridExport>();

        // The real register, not the simulation; and the simulation beside it.
        Assert.Equal("Inverter's export limit now: 7.5 kW", page.Find("#grid-export-inverter-limit").TextContent.Trim());
        Assert.Equal("Dry run: Gleanvolt would set it to 0 kW.", page.Find("#grid-export-dry-run-limit").TextContent.Trim());
    }

    [Theory]
    [InlineData(true, 7_500)]
    [InlineData(false, 0)]
    public void No_dry_run_line_when_it_would_not_differ_or_out_of_dry_run(bool dryRun, int simulated)
    {
        _settings.DryRun = dryRun;
        _holder.Set(GridExportStatuses.Make(dryRun: dryRun, inverterLimitWatts: 7_500, dryRunLimitWatts: simulated));

        Assert.Empty(Render<GridExport>().FindAll("#grid-export-dry-run-limit"));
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

        Assert.Contains("Set the maximum export power first", page.Find("#grid-export-message").TextContent);
        Assert.Contains("error", page.Find("#grid-export-message").ClassList);
    }

    [Fact]
    public void Hand_back_hidden_under_price_control()
    {
        _holder.Set(GridExportStatuses.Make());

        var page = Render<GridExport>();

        Assert.Empty(page.FindAll("#grid-export-hand-back"));
        Assert.Contains("Gleanvolt switches export by the export price", page.Find("#grid-export-controller").TextContent);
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
        var tip = head.QuerySelector("details.info")!.TextContent;
        Assert.Contains("This is the inverter's export limit", tip);
        Assert.Contains("as the SolaX app does", tip);
        Assert.Contains("while Gleanvolt has export off, it is written when export is switched on", tip);
        Assert.Contains("between 0 (export off) and this value (export on)", tip);
        Assert.Contains("A limit changed in the SolaX app shows here", tip);
        Assert.Contains("grid operator", tip);

        var outsideTips = string.Join(" ", page.FindAll("p.muted, span.muted")
            .Where(element => element.Closest("details.info") is null)
            .Select(element => element.TextContent));
        Assert.DoesNotContain("SolaX app", outsideTips);
    }

    [Fact]
    public void Save_enabled_while_disabled()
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
    public void Maximum_has_its_own_section_and_inverter_line()
    {
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make(inverterLimitWatts: 7_500));
        var page = Render<GridExport>();

        var section = page.Find("#grid-export-maximum-section");
        Assert.NotNull(section.QuerySelector("#grid-export-maximum"));
        Assert.NotNull(section.QuerySelector("#grid-export-save-maximum"));
        Assert.Equal("Inverter's export limit now: 7.5 kW", section.QuerySelector("#grid-export-inverter-limit")!.TextContent.Trim());
        Assert.Null(page.Find("#grid-export-price").QuerySelector("#grid-export-maximum"));

        // After price control, before who controls export.
        var order = page.FindAll("section").Select(element => element.Id).ToList();
        Assert.True(order.IndexOf("grid-export-price") < order.IndexOf("grid-export-maximum-section"));
        Assert.True(order.IndexOf("grid-export-maximum-section") < order.IndexOf("grid-export-controller"));
    }

    [Fact]
    public void Inverter_line_follows_the_poll_and_says_not_read_yet()
    {
        _holder.Set(GridExportStatuses.Make(inverterLimitWatts: null));
        var page = Render<GridExport>();

        Assert.Equal("Inverter's export limit now: not read yet.", page.Find("#grid-export-inverter-limit").TextContent.Trim());

        _holder.Set(GridExportStatuses.Make(inverterLimitWatts: 0));
        page.WaitForAssertion(() => Assert.Equal(
            "Inverter's export limit now: 0 kW", page.Find("#grid-export-inverter-limit").TextContent.Trim()));
    }

    [Fact]
    public void Box_follows_the_settings_unless_being_edited()
    {
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make());
        var page = Render<GridExport>();

        // Set in the SolaX app and adopted at a poll: the box shows it.
        _settings.MaximumExportWatts = 6_000;
        _holder.Set(GridExportStatuses.Make(maximumWatts: 6_000, inverterLimitWatts: 6_000));
        page.WaitForAssertion(() => Assert.Equal("6", page.Find("#grid-export-maximum").GetAttribute("value")));

        // While the owner is typing a value, a poll does not overwrite it.
        page.Find("#grid-export-maximum").Change("5.5");
        _settings.MaximumExportWatts = 6_500;
        _holder.Set(GridExportStatuses.Make(maximumWatts: 6_500, inverterLimitWatts: 6_500));
        page.WaitForAssertion(() => Assert.Contains("6.5", page.Find("#grid-export-inverter-limit").TextContent));
        Assert.Equal("5.5", page.Find("#grid-export-maximum").GetAttribute("value"));

        // Saved: it follows again.
        page.Find("#grid-export-save-maximum").Click();
        _settings.MaximumExportWatts = 7_000;
        _holder.Set(GridExportStatuses.Make(maximumWatts: 7_000, inverterLimitWatts: 7_000));
        page.WaitForAssertion(() => Assert.Equal("7", page.Find("#grid-export-maximum").GetAttribute("value")));
    }

    [Fact]
    public void Save_in_dry_run_says_logged_only()
    {
        _settings.DryRun = true;
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make(dryRun: true));
        var page = Render<GridExport>();

        page.Find("#grid-export-maximum").Change("6");
        page.Find("#grid-export-save-maximum").Click();

        Assert.Equal([(6_000, "Web UI")], _settings.Maximums);
        var message = page.Find("#grid-export-message");
        Assert.DoesNotContain("error", message.ClassList);
        Assert.Equal(
            "Saved. Dry run is on, so it is only logged; it is written to the inverter once dry run is off.",
            message.TextContent.Trim());
    }

    [Fact]
    public void Save_out_of_dry_run_says_it_is_written_at_the_next_poll()
    {
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make());
        var page = Render<GridExport>();

        page.Find("#grid-export-maximum").Change("6");
        page.Find("#grid-export-save-maximum").Click();

        Assert.Equal("Saved. It is written to the inverter at the next poll.", page.Find("#grid-export-message").TextContent.Trim());
    }

    [Theory]
    [InlineData(false, GridExportController.Price, true, "The saved maximum is written to the inverter at the next poll.")]
    [InlineData(true, GridExportController.Price, true, "The saved maximum is written to the inverter once dry run is off.")]
    [InlineData(false, GridExportController.Price, false, "The saved maximum is written to the inverter when export is switched on.")]
    [InlineData(false, GridExportController.Inverter, false, "The saved maximum is written to the inverter at the next poll.")]
    public void A_pending_save_says_when_it_is_written(bool dryRun, GridExportController controller, bool exportOn, string expected)
    {
        _settings.DryRun = dryRun;
        _settings.Controller = controller;
        _settings.MaximumExportWatts = 6_000;
        _settings.MaximumPending = true;
        _holder.Set(GridExportStatuses.Make(dryRun: dryRun, controller: controller, exportOn: exportOn,
            reason: exportOn ? GridExportReason.PriceAtOrAboveMinimum : GridExportReason.PriceBelowMinimum,
            maximumWatts: 6_000));
        var page = Render<GridExport>();

        Assert.Equal(expected, page.Find("#grid-export-maximum-pending").TextContent.Trim());
    }

    [Fact]
    public void No_pending_line_without_a_pending_save()
    {
        _settings.MaximumExportWatts = 7_500;
        _holder.Set(GridExportStatuses.Make());

        Assert.Empty(Render<GridExport>().FindAll("#grid-export-maximum-pending"));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("cs")]
    public void No_original_text_on_the_page(string language)
    {
        _settings.Controller = GridExportController.Api;
        _settings.MaximumExportWatts = 7_500;
        _settings.MaximumPending = true;
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);

        try
        {
            _holder.Set(GridExportStatuses.Make(controller: GridExportController.Api, reason: GridExportReason.InverterAtZero));
            var markup = Render<GridExport>().Markup;

            foreach (var word in new[] { "original", "restore", "původní", "neobnoví", "obnoví" })
            {
                Assert.DoesNotContain(word, markup, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }
    }

    [Fact]
    public void Enable_checkbox_calls_settings()
    {
        _settings.Enabled = false;
        _holder.Set(GridExportStatuses.Make(enabled: false, controller: GridExportController.Inverter, exportOn: null, reason: GridExportReason.Released));
        var page = Render<GridExport>();
        var box = page.Find("#grid-export-enabled");

        Assert.False(box.HasAttribute("checked"));
        Assert.Contains("the inverter stays at 0", page.Find("#grid-export-setup").TextContent);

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
        Assert.Contains(tips, tip => tip.Contains("Lets Gleanvolt switch grid export")
            && tip.Contains("sets the inverter's export limit back to the maximum export power")
            && tip.Contains("If Gleanvolt is stopped or uninstalled while export is off, the inverter stays at 0"));
        Assert.Contains(tips, tip => tip.Contains("writes nothing to the inverter, not even a saved maximum export power"));
        Assert.Contains(tips, tip => tip.Contains("Below it Gleanvolt switches export off"));
        Assert.Contains(tips, tip => tip.Contains("This is the inverter's export limit"));
        Assert.Contains(tips, tip => tip.Contains("Gleanvolt switches export by the export price")
            && tip.Contains("Gleanvolt does not switch export"));
        Assert.Contains(tips, tip => tip.Contains("Stops Gleanvolt switching export")
            && tip.Contains("sets the inverter's export limit back to the maximum export power"));

        var outsideTips = string.Join(" ", page.FindAll("p.muted, span.muted")
            .Where(element => element.Closest("details.info") is null)
            .Select(element => element.TextContent));
        Assert.DoesNotContain("Lets Gleanvolt switch", outsideTips);
        Assert.DoesNotContain("Below it Gleanvolt", outsideTips);
        Assert.DoesNotContain("Stops Gleanvolt switching", outsideTips);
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
        _holder.Set(GridExportStatuses.Make(enabled: false, dryRun: true, controller: GridExportController.Inverter, exportOn: null, reason: GridExportReason.MayStillBeOff));

        var warning = Render<Dashboard>().Find("#grid-export-warning");

        Assert.Contains(
            "The inverter may still have export off after Gleanvolt stopped controlling it. Untick dry run on the Grid export tab so Gleanvolt can set the export limit back.",
            warning.TextContent);
        Assert.Equal("/grid-export", warning.QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public void May_still_be_off_out_of_dry_run_says_it_tries_again()
    {
        _holder.Set(GridExportStatuses.Make(enabled: false, dryRun: false, controller: GridExportController.Inverter, exportOn: null, reason: GridExportReason.MayStillBeOff));

        var warning = Render<Dashboard>().Find("#grid-export-warning");

        Assert.Contains(
            "The inverter may still have export off after Gleanvolt stopped controlling it: Gleanvolt could not set the export limit back yet. See the error on the Grid export tab, or set the maximum export power there; Gleanvolt tries again at the next poll.",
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
