using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Auth;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The tariff on Settings (issue #265). What it has to get right: the choice lists the strategies this
/// build registers and each brings its own panel; every rule shows in place as the owner types; Save
/// stays disabled while anything is an error and warnings save through; nothing is written before Save;
/// switching strategy and back keeps the first one's settings; and the preview draws what the form holds.
/// </summary>
public class TariffEditorFormTests : BunitContext
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private static readonly TariffTable NightTable = new(
        [new("00:00", "06:00"), new("22:00", "24:00")],
        [new("00:00", "08:00")]);

    private FakeTariffEditor _editor = new();

    public TariffEditorFormTests()
    {
        Services.AddSingleton<ITariffEditor>(_ => _editor);
        Services.AddSingleton(new TariffPanelRegistration(TariffProviderIds.Table, typeof(TariffTablePanel)));

        // A login, which is what makes the form editable at all.
        Services.AddSingleton(Options.Create(new WebOptions { PasswordHash = "hash" }));
        Services.AddSingleton(new WebPasswordState("hash"));

        // Noon on a Wednesday in Prague, so today is a weekday and tomorrow is too.
        Services.AddSingleton<TimeProvider>(
            new FixedTimeProvider(new DateTimeOffset(2026, 10, 21, 10, 0, 0, TimeSpan.Zero), Prague));
    }

    private IRenderedComponent<TariffEditorForm> RenderTable(TariffTable? table = null)
    {
        _editor.Stored = TestTariffs.Table(table ?? NightTable);
        return Render<TariffEditorForm>();
    }

    private static bool SaveDisabled(IRenderedComponent<TariffEditorForm> form) =>
        form.Find("#tariff-save").HasAttribute("disabled");

    [Fact]
    public void WithoutALoginItCanBeReadButNotChanged()
    {
        using var open = new BunitContext();
        open.Services.AddSingleton<ITariffEditor>(new FakeTariffEditor { Stored = TestTariffs.Table(NightTable) });
        open.Services.AddSingleton(new TariffPanelRegistration(TariffProviderIds.Table, typeof(TariffTablePanel)));
        open.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(DateTimeOffset.UnixEpoch, Prague));
        open.Services.AddSingleton(Options.Create(new WebOptions()));
        open.Services.AddSingleton(new WebPasswordState(null));

        var form = open.Render<TariffEditorForm>();

        Assert.Equal("22:00", form.Find("#tariff-weekday-1-start").GetAttribute("value"));
        Assert.All(form.FindAll("input"), input => Assert.True(input.HasAttribute("disabled")));
        Assert.Empty(form.FindAll("button"));
        Assert.Contains("no login", form.Find("#tariff-readonly").TextContent);
    }

    [Fact]
    public void WithNoProviderOnlyTheChoiceIsShown()
    {
        var form = Render<TariffEditorForm>();

        Assert.True(form.Find("#tariff-provider-none").HasAttribute("checked"));
        Assert.Empty(form.FindAll("#tariff-weekday"));
        Assert.Empty(form.FindAll("#tariff-low-price"));
        Assert.True(SaveDisabled(form));
    }

    [Fact]
    public void TheChoiceListsEveryRegisteredStrategy()
    {
        _editor = new FakeTariffEditor(new PanelLessProvider());

        var form = Render<TariffEditorForm>();

        Assert.Equal(["None", "Table", "Test feed"], form.FindAll("#tariff-provider label").Select(label => label.TextContent.Trim()));
    }

    [Fact]
    public void AStrategyWithoutAPanelHasNothingToSetButStillHasPrices()
    {
        _editor = new FakeTariffEditor(new PanelLessProvider());
        var form = Render<TariffEditorForm>();

        form.Find("#tariff-provider-testfeed").Change(true);

        Assert.Contains("Test feed has nothing to set here.", form.Find("#tariff-no-panel").TextContent);
        Assert.NotNull(form.Find("#tariff-low-price"));

        form.Find("#tariff-save").Click();

        Assert.Equal("TestFeed", Assert.Single(_editor.Saves).Provider);
    }

    [Fact]
    public void ASavedStrategyThisBuildLacksIsSaidAndBlocksSaveUntilAnotherIsChosen()
    {
        _editor.Stored = TestTariffs.Table(NightTable) with { Provider = "Egd" };
        var form = Render<TariffEditorForm>();

        Assert.Contains("Egd, is not in this build", form.Find("#tariff-provider-unknown").TextContent);

        form.Find("#tariff-provider-table").Change(true);

        Assert.Equal("22:00", form.Find("#tariff-weekday-1-start").GetAttribute("value"));
        Assert.False(SaveDisabled(form));
    }

    [Fact]
    public void TheSavedTableIsShownWithTheCurrencyOnThePrices()
    {
        var form = RenderTable();

        Assert.Equal("22:00", form.Find("#tariff-weekday-1-start").GetAttribute("value"));
        Assert.Equal("24:00", form.Find("#tariff-weekday-1-end").GetAttribute("value"));
        Assert.Equal("2.10", form.Find("#tariff-low-price").GetAttribute("value"));
        Assert.Contains("CZK/kWh", form.Find("label[for=tariff-low-price]").TextContent);
        Assert.True(SaveDisabled(form));
    }

    [Fact]
    public void NotATimeShowsOnTheRowAndBlocksSave()
    {
        var form = RenderTable();

        form.Find("#tariff-weekday-0-end").Input("6:6");

        Assert.Contains("Not a time.", form.Find("#tariff-weekday").TextContent);
        Assert.True(SaveDisabled(form));
    }

    [Fact]
    public void APeriodOverMidnightSaysToSplitIt()
    {
        var form = RenderTable();

        form.Find("#tariff-weekend-0-start").Input("22:00");
        form.Find("#tariff-weekend-0-end").Input("06:00");

        Assert.Contains("Split a period over midnight into two rows.", form.Find("#tariff-weekend").TextContent);
        Assert.True(SaveDisabled(form));
    }

    [Fact]
    public void AnOverlapShowsOnBothRows()
    {
        var form = RenderTable();

        form.Find("#tariff-weekday-1-start").Input("05:00");
        form.Find("#tariff-weekday-1-end").Input("07:00");

        var text = form.Find("#tariff-weekday").TextContent;
        Assert.Contains("Overlaps 05:00–07:00.", text);
        Assert.Contains("Overlaps 00:00–06:00.", text);
        Assert.True(SaveDisabled(form));
    }

    [Fact]
    public void ANegativeOrUnreadablePriceBlocksSave()
    {
        var form = RenderTable();

        form.Find("#tariff-high-price").Input("-1");
        Assert.Contains("can't be negative", form.Find("#tariff-high-price").ParentElement!.TextContent);
        Assert.True(SaveDisabled(form));

        form.Find("#tariff-high-price").Input("cheap");
        Assert.Contains("Not a price.", form.Find("#tariff-high-price").ParentElement!.TextContent);
        Assert.True(SaveDisabled(form));
    }

    [Fact]
    public void ALowPriceAboveTheHighOneWarnsButSaves()
    {
        var form = RenderTable();

        form.Find("#tariff-low-price").Input("5,20");

        Assert.Contains("The low tariff costs more than the high tariff.", form.Find("#tariff-low-price").ParentElement!.TextContent);
        Assert.False(SaveDisabled(form));

        form.Find("#tariff-save").Click();

        Assert.Equal(5.20m, Assert.Single(_editor.Saves).LowPricePerKwh);
    }

    [Fact]
    public void NoPeriodsAtAllWarnsButSaves()
    {
        var form = RenderTable();

        form.Find("#tariff-weekend-0-remove").Click();
        form.Find("#tariff-weekday-1-remove").Click();
        form.Find("#tariff-weekday-0-remove").Click();

        Assert.Contains("every hour would be high tariff", form.Find("#tariff-table-problem").TextContent);

        form.Find("#tariff-save").Click();

        Assert.Single(_editor.Saves);
    }

    [Fact]
    public void AnEmptyListSaysWhatItMeans()
    {
        var form = RenderTable();

        Assert.Empty(form.FindAll("#tariff-weekend-empty"));

        form.Find("#tariff-weekend-0-remove").Click();

        Assert.Contains("high tariff all day on Saturday and Sunday", form.Find("#tariff-weekend-empty").TextContent);
    }

    [Fact]
    public void ANewRowStartsWhereTheLastEnded()
    {
        var form = RenderTable();

        form.Find("#tariff-weekend-add").Click();

        Assert.Equal("08:00", form.Find("#tariff-weekend-1-start").GetAttribute("value"));
        Assert.Equal(string.Empty, form.Find("#tariff-weekend-1-end").GetAttribute("value"));
    }

    [Fact]
    public void NothingIsWrittenUntilSaveAndCancelPutsTheSavedTableBack()
    {
        var form = RenderTable();

        form.Find("#tariff-weekday-0-end").Input("07:00");

        Assert.Empty(_editor.Saves);

        form.Find("#tariff-cancel").Click();

        Assert.Equal("06:00", form.Find("#tariff-weekday-0-end").GetAttribute("value"));
        Assert.True(SaveDisabled(form));
    }

    [Fact]
    public void SaveStoresTheRowsSortedAndSaysItApplies()
    {
        var form = RenderTable(TariffTable.Empty);

        form.Find("#tariff-weekday-add").Click();
        form.Find("#tariff-weekday-0-start").Input("13:00");
        form.Find("#tariff-weekday-0-end").Input("15:00");
        form.Find("#tariff-weekday-add").Click();
        form.Find("#tariff-weekday-1-start").Input("0:00");
        form.Find("#tariff-weekday-1-end").Input("6:00");
        form.Find("#tariff-save").Click();

        Assert.Single(_editor.Saves);
        Assert.Equal(
            [new TariffPeriod("00:00", "06:00"), new TariffPeriod("13:00", "15:00")],
            TestTariffs.TableOf(_editor.Stored).Weekday);
        Assert.Equal("00:00", form.Find("#tariff-weekday-0-start").GetAttribute("value"));
        Assert.Contains("applies now", form.Find("#tariff-message").TextContent);
    }

    [Fact]
    public void SwitchingToNoneAndBackKeepsWhatWasTyped()
    {
        var form = RenderTable();

        form.Find("#tariff-weekday-0-end").Input("07:00");
        form.Find("#tariff-provider-none").Change(true);

        Assert.Empty(form.FindAll("#tariff-weekday"));

        form.Find("#tariff-provider-table").Change(true);

        Assert.Equal("07:00", form.Find("#tariff-weekday-0-end").GetAttribute("value"));
    }

    [Fact]
    public void SwitchingToNoneSavesTheSelectionAndKeepsTheTable()
    {
        var form = RenderTable();

        form.Find("#tariff-provider-none").Change(true);
        form.Find("#tariff-save").Click();

        Assert.True(Assert.Single(_editor.Saves).Selects(TariffProviderIds.None));
        Assert.Equal(2, TestTariffs.TableOf(_editor.Stored).Weekday.Count);
    }

    [Fact]
    public void ThePreviewShadesWhatTheFormHolds()
    {
        var form = RenderTable();

        var today = form.FindAll(".tariff-bar")[0];
        Assert.Equal("Today: low tariff 00:00–06:00, 22:00–24:00", today.GetAttribute("aria-label"));
        Assert.Equal(2, today.QuerySelectorAll(".tariff-low").Length);
        Assert.Equal("left: 0%; width: 25%", today.QuerySelector(".tariff-low")!.GetAttribute("style"));

        // A typo, 16:00 for 06:00, shows up as a wrong-looking day before anything is saved.
        form.Find("#tariff-weekday-0-end").Input("16:00");

        Assert.Equal(
            "Today: low tariff 00:00–16:00, 22:00–24:00",
            form.FindAll(".tariff-bar")[0].GetAttribute("aria-label"));
    }

    // A strategy registered only here, with no panel: proof that the form needs no change for a new one.
    private sealed class PanelLessProvider : ITariffProvider
    {
        public string Id => "TestFeed";

        public string Name => "Test feed";

        public IReadOnlyList<TariffProblem> Check(JsonElement settings) => [];

        public TariffTimeline? Expand(TariffContext context) => null;
    }

    [Fact]
    public void Every_string_on_the_form_comes_from_a_resource()
    {
        var form = PseudoLocale.Render(() => RenderTable());

        PseudoLocale.AssertTranslated(form.Markup, "CZK");
    }

    // Each import pricing keeps its own pair: the fixed price typed in is not shown as the distribution (2026-12-11).
    [Fact]
    public void ImportSpotShowsItsOwnDistributionPrices()
    {
        var form = RenderTable();
        form.Find("#tariff-low-price").Input("1");

        form.Find("#tariff-import-pricing-spot").Change(true);

        Assert.Empty(form.FindAll("#tariff-low-price"));
        Assert.StartsWith("Distribution, low tariff", form.Find("label[for=tariff-distribution-low]").TextContent);
        Assert.StartsWith("Distribution, high tariff", form.Find("label[for=tariff-distribution-high]").TextContent);
        Assert.Equal(string.Empty, form.Find("#tariff-distribution-low").GetAttribute("value") ?? string.Empty);

        form.Find("#tariff-distribution-low").Input("0,90");
        form.Find("#tariff-distribution-high").Input("1.20");
        form.Find("#tariff-import-pricing-fixed").Change(true);
        Assert.Equal("1", form.Find("#tariff-low-price").GetAttribute("value"));

        form.Find("#tariff-import-pricing-spot").Change(true);
        Assert.Equal("0,90", form.Find("#tariff-distribution-low").GetAttribute("value"));
        form.Find("#tariff-save").Click();

        var saved = Assert.Single(_editor.Saves);
        Assert.Equal(GridPricing.Spot, saved.ImportPricing);
        Assert.Equal(1m, saved.LowPricePerKwh);
        Assert.Equal(0.90m, saved.DistributionLowPerKwh);
        Assert.Equal(1.20m, saved.DistributionHighPerKwh);
    }

    [Fact]
    public void ADistributionThatIsNotAPriceIsShownOnItsField()
    {
        var form = RenderTable();
        form.Find("#tariff-import-pricing-spot").Change(true);

        form.Find("#tariff-distribution-low").Input("abc");

        Assert.NotNull(form.Find("#tariff-distribution-low").ParentElement!.QuerySelector(".hint.error"));
        Assert.True(form.Find("#tariff-save").HasAttribute("disabled"));
    }

    [Fact]
    public void ExportFixedShowsExportPricesAndSavesThem()
    {
        var form = RenderTable();
        Assert.True(form.Find("#tariff-export-pricing-spot").HasAttribute("checked"));
        Assert.Empty(form.FindAll("#tariff-export-low-price"));

        form.Find("#tariff-export-pricing-fixed").Change(true);
        Assert.Contains("not entered", form.Find("#tariff-export-pricing-problem").TextContent);
        form.Find("#tariff-export-low-price").Input("1,10");
        form.Find("#tariff-export-high-price").Input("1.40");
        form.Find("#tariff-save").Click();

        var saved = Assert.Single(_editor.Saves);
        Assert.Equal(GridPricing.Fixed, saved.ExportPricing);
        Assert.Equal(1.10m, saved.ExportLowPricePerKwh);
        Assert.Equal(1.40m, saved.ExportHighPricePerKwh);
    }

    [Fact]
    public void ANegativeExportPriceStopsTheSave()
    {
        var form = RenderTable();

        form.Find("#tariff-export-pricing-fixed").Change(true);
        form.Find("#tariff-export-low-price").Input("-1");

        Assert.True(SaveDisabled(form));
    }

    [Fact]
    public void AHiddenExportPriceDoesNotStopTheSave()
    {
        var form = RenderTable();

        form.Find("#tariff-export-pricing-fixed").Change(true);
        form.Find("#tariff-export-low-price").Input("abc");
        form.Find("#tariff-export-high-price").Input("-1");
        form.Find("#tariff-export-pricing-spot").Change(true);

        Assert.False(SaveDisabled(form));
    }

    [Fact]
    public void StoredPricingIsShown()
    {
        _editor.Stored = TestTariffs.Table(NightTable) with
        {
            ImportPricing = GridPricing.Spot,
            ExportPricing = GridPricing.Fixed,
            ExportLowPricePerKwh = 0.9m,
        };

        var form = Render<TariffEditorForm>();

        Assert.True(form.Find("#tariff-import-pricing-spot").HasAttribute("checked"));
        Assert.True(form.Find("#tariff-export-pricing-fixed").HasAttribute("checked"));
        Assert.Equal("0.90", form.Find("#tariff-export-low-price").GetAttribute("value"));
    }

    [Fact]
    public void ImportFromThePluginWithoutOneWarns()
    {
        Services.AddSingleton<IExternalProviders>(new FakeExternalProviders());
        var form = RenderTable();

        form.Find("#tariff-import-pricing-spot").Change(true);

        Assert.Contains("No grid price plugin", form.Find("#tariff-no-grid-price-plugin").TextContent);
    }

    [Fact]
    public void ExportOnTheDefaultWithoutAPluginOnlyNotes()
    {
        // Export from the plugin is the default: a site with a tariff and no plugin is told quietly, not warned.
        Services.AddSingleton<IExternalProviders>(new FakeExternalProviders());

        var form = RenderTable();

        Assert.Empty(form.FindAll("#tariff-no-grid-price-plugin"));
        Assert.Contains("no export price", form.Find("#tariff-export-no-plugin").TextContent);
        Assert.DoesNotContain("warning", form.Find("#tariff-export-no-plugin").ClassName);
    }

    [Fact]
    public void SpotWithAPairedPluginDoesNotWarn()
    {
        var providers = new FakeExternalProviders();
        providers.Statuses.Add(new ExternalProviderStatus(
            GridPriceFeed.Kind, "Grid prices", "/providers/grid-price", true, ExternalProviderState.Waiting, RememberedProviderId: "spotovky"));
        Services.AddSingleton<IExternalProviders>(providers);

        var form = RenderTable();

        Assert.Empty(form.FindAll("#tariff-no-grid-price-plugin"));
        Assert.Empty(form.FindAll("#tariff-export-no-plugin"));
    }
}
