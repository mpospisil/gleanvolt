using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The export price section on the Grid export page: today's and tomorrow's prices drawn, a note while tomorrow is
/// not out yet, the plugin's own page collapsed beneath, and the chart kept current while the page is open.
/// </summary>
public class ExportPriceSectionTests : PageTest
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);
    private static readonly DateTimeOffset Today = new(2026, 12, 9, 0, 0, 0, Winter);

    private readonly FakeExternalProviders _providers = new();
    private readonly FakeGridPriceStore _prices = new();
    private readonly FakeTimeProvider _time = new(Today.AddHours(10));
    private readonly FakeTariffEditor _tariff = new();
    private readonly FakeGridPriceTimelineSource _source;

    public ExportPriceSectionTests()
    {
        _time.SetLocalTimeZone(Prague);
        Services.AddSingleton<IExternalProviders>(_providers);
        _source = new FakeGridPriceTimelineSource(_prices);
        Services.AddSingleton<IGridPriceTimelineSource>(_source);
        Services.AddSingleton<ITariffEditor>(_tariff);
        Services.AddSingleton<TimeProvider>(_time);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private void Paired() =>
        _providers.Set(new ExternalProviderStatus(
            "grid-price", "Grid prices", "/providers/grid-price", HasToken: true, ExternalProviderState.Connected,
            ProviderId: "spotovky", ProviderName: "Spotovky", PageUrl: new Uri("http://127.0.0.1:8110/"),
            RememberedProviderId: "spotovky"));

    private void AddDay(DateTimeOffset start, decimal price = 1.5m)
    {
        for (var h = 0; h < 24; h++)
        {
            _prices.Slots.Add(new ExportPrice(start.AddHours(h), start.AddHours(h + 1), price, "CZK"));
        }
    }

    private IReadOnlyList<JSRuntimeInvocation> Draws() =>
        JSInterop.Invocations["solaxCharts.renderExportPriceChart"];

    private ExportPriceChartSeries LastDrawn() =>
        Assert.IsType<ExportPriceChartSeries>(Draws()[^1].Arguments[1]);

    [Fact]
    public void Draws_todays_prices_and_says_tomorrow_is_pending()
    {
        Paired();
        AddDay(Today);

        var section = Render<ExportPriceSection>();

        section.WaitForAssertion(() =>
        {
            Assert.NotNull(section.Find("#export-price-chart"));
            Assert.Equal("export-price-chart", Assert.Single(Draws()).Arguments[0]);
            Assert.Contains("Tomorrow's prices usually come in the early afternoon.", section.Find("#export-price-tomorrow-pending").TextContent);
        });
    }

    [Fact]
    public void On_the_spot_basis_the_chart_draws_the_spot_price_the_minimum_is_compared_with()
    {
        Paired();
        _prices.GridSlots.Add(new GridPrice(Today.AddHours(10), Today.AddHours(11), "CZK", null, new GridSlotPrice(1.20m, 0.80m)));

        var section = Render<ExportPriceSection>(p => p.Add(s => s.Basis, PriceBasis.Final));
        section.WaitForAssertion(() => Assert.Equal(0.80, LastDrawn().PricePerKwh[0]!.Value, 6));

        section.Render(parameters => parameters.Add(s => s.Basis, PriceBasis.Spot));

        section.WaitForAssertion(() => Assert.Equal(1.20, LastDrawn().PricePerKwh[0]!.Value, 6));
    }

    [Fact]
    public void With_tomorrows_prices_the_pending_note_goes()
    {
        Paired();
        AddDay(Today);
        AddDay(Today.AddDays(1));

        var section = Render<ExportPriceSection>();

        section.WaitForAssertion(() => Assert.True(LastDrawn().HasTomorrow));
        Assert.Empty(section.FindAll("#export-price-tomorrow-pending"));
    }

    [Fact]
    public void The_plugin_page_is_collapsed()
    {
        Paired();
        AddDay(Today);

        var details = Render<ExportPriceSection>().Find("details#export-price-plugin");

        Assert.False(details.HasAttribute("open"));
        Assert.Contains("Plugin settings (Spotovky)", details.QuerySelector("summary")!.TextContent);
        Assert.NotNull(details.QuerySelector("iframe#external-grid-price-frame"));
    }

    [Fact]
    public void Passes_the_minimum_to_the_chart()
    {
        Paired();
        AddDay(Today);

        var section = Render<ExportPriceSection>(p => p.Add(s => s.MinimumPerKwh, 0.50m));
        section.WaitForAssertion(() => Assert.Equal(0.5, LastDrawn().MinimumPerKwh));

        var before = Draws().Count;
        section.Render(p => p.Add(s => s.MinimumPerKwh, (decimal?)null));

        section.WaitForAssertion(() =>
        {
            Assert.True(Draws().Count > before);
            Assert.Null(LastDrawn().MinimumPerKwh);
        });
    }

    [Fact]
    public void Refreshes_when_the_provider_publishes()
    {
        Paired();
        AddDay(Today);
        var section = Render<ExportPriceSection>();
        section.WaitForAssertion(() => Assert.Single(Draws()));

        AddDay(Today.AddDays(1));
        _providers.RaiseChanged();

        section.WaitForAssertion(() =>
        {
            Assert.True(LastDrawn().HasTomorrow);
            Assert.Empty(section.FindAll("#export-price-tomorrow-pending"));
        });
    }

    [Fact]
    public void A_slow_load_that_answers_last_does_not_undo_a_newer_one()
    {
        Paired();
        AddDay(Today);
        var section = Render<ExportPriceSection>();
        section.WaitForAssertion(() => Assert.Single(Draws()));

        // The first reload is held and will answer with today alone; the second, asked after tomorrow arrived,
        // answers at once.
        var slow = new TaskCompletionSource();
        _prices.Gates.Enqueue(slow);
        _providers.RaiseChanged();
        AddDay(Today.AddDays(1));
        _providers.RaiseChanged();
        section.WaitForAssertion(() => Assert.True(LastDrawn().HasTomorrow));

        // The held answer lands now; the empty call after it runs once the component has dealt with it.
        slow.SetResult();
        section.InvokeAsync(() => { }).Wait();

        Assert.True(LastDrawn().HasTomorrow);
        Assert.Empty(section.FindAll("#export-price-tomorrow-pending"));
    }

    [Fact]
    public void Rolls_to_the_next_day_at_midnight()
    {
        Paired();
        AddDay(Today);
        AddDay(Today.AddDays(1));
        var section = Render<ExportPriceSection>();
        section.WaitForAssertion(() => Assert.Single(Draws()));

        _time.Advance(TimeSpan.FromHours(14) + TimeSpan.FromMinutes(5));

        section.WaitForAssertion(() =>
            Assert.Equal(Today.AddDays(1).ToUnixTimeSeconds(), LastDrawn().DayStart));
    }

    [Fact]
    public void The_now_marker_moves_on_while_the_page_stays_open()
    {
        Paired();
        AddDay(Today);
        var section = Render<ExportPriceSection>();
        section.WaitForAssertion(() => Assert.Single(Draws()));

        // Tick by tick, as the five-minute timer does: each tick alone moves "now" by less than the redraw threshold.
        for (var tick = 0; tick < 3; tick++)
        {
            _time.Advance(TimeSpan.FromMinutes(5));
        }

        section.WaitForAssertion(() =>
            Assert.Equal(Today.AddHours(10).AddMinutes(15).ToUnixTimeSeconds(), LastDrawn().Now));
    }

    [Fact]
    public void Paired_without_prices_says_so()
    {
        Paired();

        var section = Render<ExportPriceSection>();

        section.WaitForAssertion(() => Assert.Contains("No export prices for today yet.", section.Find("#export-price-none").TextContent));
        Assert.Empty(section.FindAll("#export-price-chart"));
    }

    [Fact]
    public void Without_a_plugin_shows_only_the_panel()
    {
        _providers.Set(new ExternalProviderStatus("grid-price", "Grid prices", "/providers/grid-price", HasToken: false, ExternalProviderState.Waiting));

        var section = Render<ExportPriceSection>();

        Assert.NotNull(section.Find("section#export-price"));
        Assert.Empty(section.FindAll("#export-price-chart"));
        Assert.Empty(section.FindAll("#export-price-none"));
        Assert.Empty(section.FindAll("details#export-price-plugin"));
    }

    [Fact]
    public void Every_string_comes_from_a_resource()
    {
        Paired();
        AddDay(Today);

        var section = PseudoLocale.Render(() => Render<ExportPriceSection>());

        section.WaitForAssertion(() => PseudoLocale.AssertTranslated(section.Markup, "Spotovky"));
    }

    [Fact]
    public void Fixed_export_prices_draw_without_a_plugin()
    {
        var fixedExport = TestTariffs.Table(TariffTable.Empty) with
        {
            ExportPricing = GridPricing.Fixed,
            ExportLowPricePerKwh = 0.9m,
            ExportHighPricePerKwh = 1.1m,
        };
        _tariff.Stored = fixedExport;
        _source.Settings = fixedExport;
        _source.Tariff = FakeTariffSchedule.Night(new DateOnly(2026, 12, 9), Prague);

        var section = Render<ExportPriceSection>();

        section.WaitForAssertion(() => Assert.NotEmpty(Draws()));
        Assert.Contains(1.1, LastDrawn().PricePerKwh);
        Assert.Contains(0.9, LastDrawn().PricePerKwh);
    }
}
