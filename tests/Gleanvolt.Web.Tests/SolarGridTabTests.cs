using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components.Pages;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The Solar + grid tab of the charging-plan page: its one number, written through the same seam the
/// Home Assistant entity writes, and its one verdict — when the forecast's useful sun ends.
/// </summary>
public class SolarGridTabTests : PageTest
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    private readonly ChargeControlStatusHolder _holder = new();
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 9, 12, 10, 0, 0, TimeSpan.Zero), Prague);
    private readonly FakeChargeControlModeSelector _mode = new();
    private readonly FakeChargeActions _actions;
    private readonly FakeSolarGridSettings _settings = new();

    // The price limit: off, with no tariff set up, unless a test says otherwise.
    private readonly FakeChargePriceLimitSettings _limits = new() { HasTariff = false };
    private readonly FakeTariffSchedule _tariff = new();

    public SolarGridTabTests()
    {
        _actions = new FakeChargeActions(_mode);

        Services.AddSingleton(_holder);
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton<IChargeControlModeSelector>(_mode);
        Services.AddSingleton<IChargeActions>(_actions);
        Services.AddSingleton<IBatteryHoldSelector>(new FakeBatteryHoldSelector());
        Services.AddSingleton<ISolarGridSettings>(_settings);
        Services.AddSingleton<IChargePriceLimitSettings>(_limits);
        Services.AddSingleton<ITariffSchedule>(_tariff);
    }

    private IRenderedComponent<ChargingPlan> RenderTab() =>
        Render<ChargingPlan>(parameters => parameters.Add(p => p.Tab, "solar-grid"));

    // -- The price limit (once low tariff only, #274)

    private void WithATariff()
    {
        _tariff.Timeline = FakeTariffSchedule.Night(new DateOnly(2026, 9, 12), Prague);
        _limits.HasTariff = true;
    }

    private static readonly DateTimeOffset TenPm = new(2026, 9, 12, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_price_limit_is_greyed_out_with_no_tariff_and_says_where_to_set_one_up()
    {
        var page = RenderTab();

        var box = page.Find("#price-limit-solar-grid");
        Assert.True(box.HasAttribute("disabled"));
        Assert.True(page.Find("#price-limit-solar-grid-max").HasAttribute("disabled"));
        Assert.Contains("Set up a tariff in Settings", box.Closest(".control")!.TextContent);
    }

    [Fact]
    public void Ticking_it_takes_the_low_tariffs_price_and_writes_through_the_settings()
    {
        WithATariff();
        var page = RenderTab();

        Assert.Equal(2.10m.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture), page.Find("#price-limit-solar-grid-max").GetAttribute("value"));
        Assert.Contains("sun or not", page.Find("#price-limit-solar-grid").Closest(".control")!.TextContent);

        page.Find("#price-limit-solar-grid").Change(true);

        Assert.Equal((ChargeControlMode.SolarGrid, new ChargePriceLimit(true, 2.10m), "Web UI"), Assert.Single(_limits.Sets));
    }

    [Fact]
    public void Under_spot_import_the_box_is_not_prefilled_with_the_distribution_price()
    {
        WithATariff();
        Services.AddSingleton<ITariffEditor>(new FakeTariffEditor
        {
            Stored = TariffSettings.None with
            {
                Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m, ImportPricing = GridPricing.Spot,
            },
        });

        var page = RenderTab();

        Assert.Equal(string.Empty, page.Find("#price-limit-solar-grid-max").GetAttribute("value") ?? string.Empty);
    }

    [Fact]
    public void A_new_limit_applies_to_a_limit_that_is_on()
    {
        WithATariff();
        _limits.Limits[ChargeControlMode.SolarGrid] = new ChargePriceLimit(true, 2.10m);
        var page = RenderTab();

        page.Find("#price-limit-solar-grid-max").Change("3,25");

        Assert.Equal(new ChargePriceLimit(true, 3.25m), _limits.LimitFor(ChargeControlMode.SolarGrid));
    }

    [Fact]
    public void A_limit_that_is_not_a_number_is_refused_and_said()
    {
        WithATariff();
        var page = RenderTab();

        page.Find("#price-limit-solar-grid-max").Change("cheap");
        page.Find("#price-limit-solar-grid").Change(true);

        Assert.Empty(_limits.Sets);
        Assert.Contains("as a number", page.Find("#price-limit-solar-grid-problem").TextContent);
        Assert.False(page.Find("#price-limit-solar-grid").HasAttribute("checked"));
    }

    [Fact]
    public void A_limit_out_of_range_is_refused_and_said()
    {
        WithATariff();
        var page = RenderTab();

        page.Find("#price-limit-solar-grid-max").Change("150");
        page.Find("#price-limit-solar-grid").Change(true);

        Assert.Empty(_limits.Sets);
        Assert.Contains("-100 and 100", page.Find("#price-limit-solar-grid-problem").TextContent);
    }

    [Fact]
    public void A_limit_on_from_elsewhere_with_no_tariff_can_still_be_turned_off_here()
    {
        _limits.Limits[ChargeControlMode.SolarGrid] = new ChargePriceLimit(true, 2.10m);
        var page = RenderTab();

        var box = page.Find("#price-limit-solar-grid");
        Assert.True(box.HasAttribute("checked"));
        Assert.False(box.HasAttribute("disabled"));

        box.Change(false);

        Assert.False(_limits.LimitFor(ChargeControlMode.SolarGrid).Enabled);
    }

    [Fact]
    public void Says_when_low_tariff_only_could_not_become_a_limit()
    {
        _limits.WithoutPrices.Add(ChargeControlMode.SolarGrid);

        var page = RenderTab();

        Assert.Contains("Low tariff only was on", page.Find("#price-limit-solar-grid-note").TextContent);
    }

    [Fact]
    public void Says_when_the_mode_is_waiting_for_the_price_to_fall()
    {
        WithATariff();
        _limits.Limits[ChargeControlMode.SolarGrid] = new ChargePriceLimit(true, 2.10m);
        _holder.Set(Statuses.Sample(_time.Now, ChargeControlMode.SolarGrid) with
        {
            PriceLimit = new PriceLimitStatus(true, TenPm, PriceGateReason.AboveLimit, 4.80m, 2.10m),
        });

        var page = RenderTab();

        Assert.Equal("Waiting: the import price 4.80 CZK/kWh is above the limit until 22:00.", page.Find("#price-limit-solar-grid-state").TextContent);
    }

    [Fact]
    public void Says_when_no_import_price_is_known()
    {
        WithATariff();
        _limits.Limits[ChargeControlMode.SolarGrid] = new ChargePriceLimit(true, 2.10m);
        _holder.Set(Statuses.Sample(_time.Now, ChargeControlMode.SolarGrid) with
        {
            PriceLimit = new PriceLimitStatus(true, null, PriceGateReason.NoPrice, null, 2.10m),
        });

        var page = RenderTab();

        Assert.Equal("Waiting: no import price is known.", page.Find("#price-limit-solar-grid-state").TextContent);
    }

    [Fact]
    public void Shows_the_minimum_the_controller_is_using()
    {
        var page = RenderTab();

        Assert.Equal("2000", page.Find("#min-solar-surplus").GetAttribute("value"));
    }

    [Fact]
    public void Changing_the_minimum_writes_it_through_the_runtime_settings()
    {
        var page = RenderTab();

        page.Find("#min-solar-surplus").Change("3500");

        Assert.Equal((3500d, "Web UI"), Assert.Single(_settings.Sets));
    }

    [Fact]
    public void Says_when_the_useful_sun_ends_while_the_mode_is_driving()
    {
        var until = new DateTimeOffset(2026, 9, 12, 14, 30, 0, TimeSpan.Zero);
        _holder.Set(Statuses.Sample(_time.Now, ChargeControlMode.SolarGrid) with
        {
            SolarGrid = new SolarGridOutlook(2000, _time.Now, ForecastUsable: true, _time.Now, until, "forecast surplus clears 2000W"),
        });

        var page = RenderTab();

        // 14:30 UTC is 16:30 in Prague in September.
        Assert.Contains("16:30", page.Markup);
        Assert.Contains("forecast surplus clears 2000W", page.Markup);
    }

    [Fact]
    public void Says_there_is_no_sun_left_once_the_forecast_has_none()
    {
        _holder.Set(Statuses.Sample(_time.Now, ChargeControlMode.SolarGrid) with
        {
            SolarGrid = new SolarGridOutlook(2000, _time.Now, ForecastUsable: true, null, null, "no forecast period left today"),
        });

        var page = RenderTab();

        Assert.Contains("none left today", page.Markup);
    }

    [Fact]
    public void Every_string_on_the_solar_grid_tab_comes_from_a_resource()
    {
        WithATariff();
        _limits.Limits[ChargeControlMode.SolarGrid] = new ChargePriceLimit(true, 2.10m);
        _limits.WithoutPrices.Add(ChargeControlMode.SolarGrid);
        _holder.Set(Statuses.Sample(_time.Now, ChargeControlMode.SolarGrid) with
        {
            PriceLimit = new PriceLimitStatus(true, TenPm, PriceGateReason.AboveLimit, 4.80m, 2.10m),
        });

        var page = PseudoLocale.Render(() => RenderTab());

        PseudoLocale.AssertTranslated(page.Markup, "CZK");
    }
}
