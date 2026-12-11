using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Auth;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The price limit on Settings → Forecast &amp; prices (2026-12-11): one value for every mode, typed and kept as
/// typed (3.574 is not 3.57), the modes only ticking it on the Charging plan.
/// </summary>
public class PriceLimitFormTests : BunitContext
{
    private readonly FakeChargePriceLimitSettings _limits = new();
    private readonly FakeTariffEditor _tariff = new()
    {
        Stored = TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = 3.574m, HighPricePerKwh = 4.38m },
    };

    public PriceLimitFormTests()
    {
        Services.AddSingleton(Options.Create(new WebOptions { PasswordHash = "hash" }));
        Services.AddSingleton(new WebPasswordState("hash"));
        Services.AddSingleton<IChargePriceLimitSettings>(_limits);
        Services.AddSingleton<ITariffEditor>(_tariff);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void Saving_3_574_stores_3_574()
    {
        var form = Render<PriceLimitForm>();

        form.Find("#price-limit-value").Change("3.574");
        form.Find("#price-limit-save").Click();

        Assert.Equal(3.574m, _limits.MaxPerKwh);
        Assert.Empty(form.FindAll("#price-limit-problem"));
    }

    [Fact]
    public void Czech_comma_is_accepted()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("cs");
        try
        {
            var form = Render<PriceLimitForm>();

            form.Find("#price-limit-value").Change("3,574");
            form.Find("#price-limit-save").Click();

            Assert.Equal(3.574m, _limits.MaxPerKwh);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void A_decimal_comma_is_accepted_whatever_the_culture()
    {
        // A live circuit's handler need not run in the viewer's culture: the comma must not depend on it.
        var form = Render<PriceLimitForm>();

        form.Find("#price-limit-value").Change("3,574");
        form.Find("#price-limit-save").Click();

        Assert.Equal(3.574m, _limits.MaxPerKwh);
    }

    [Fact]
    public void Shows_the_value_in_force_with_its_decimals()
    {
        _limits.MaxPerKwh = 3.574m;

        Assert.Equal("3.574", Render<PriceLimitForm>().Find("#price-limit-value").GetAttribute("value"));
    }

    [Fact]
    public void Says_what_the_tariffs_low_rate_is()
    {
        var hint = Render<PriceLimitForm>().Find("#price-limit-low-rate").TextContent;

        Assert.Contains("3.574", hint);
    }

    [Fact]
    public void Clearing_while_a_mode_is_on_is_refused_and_said()
    {
        _limits.Seed(ChargeControlMode.FastNoBattery, new ChargePriceLimit(true, 3m));
        var form = Render<PriceLimitForm>();

        form.Find("#price-limit-value").Change("");
        form.Find("#price-limit-save").Click();

        Assert.Equal(3m, _limits.MaxPerKwh);
        Assert.Contains("ticked", form.Find("#price-limit-problem").TextContent);
    }

    [Fact]
    public void A_value_that_is_not_a_number_is_refused_and_said()
    {
        var form = Render<PriceLimitForm>();

        form.Find("#price-limit-value").Change("cheap");
        form.Find("#price-limit-save").Click();

        Assert.Null(_limits.MaxPerKwh);
        Assert.Contains("as a number", form.Find("#price-limit-problem").TextContent);
    }

    [Fact]
    public void A_value_out_of_range_is_refused_and_said()
    {
        var form = Render<PriceLimitForm>();

        form.Find("#price-limit-value").Change("150");
        form.Find("#price-limit-save").Click();

        Assert.Null(_limits.MaxPerKwh);
        Assert.Contains("-100 and 100", form.Find("#price-limit-problem").TextContent);
    }

    [Fact]
    public void Is_read_only_without_a_login()
    {
        Services.AddSingleton(Options.Create(new WebOptions()));
        Services.AddSingleton(new WebPasswordState(null));

        var form = Render<PriceLimitForm>();

        Assert.True(form.Find("#price-limit-value").HasAttribute("disabled"));
        Assert.Empty(form.FindAll("#price-limit-save"));
    }
}
