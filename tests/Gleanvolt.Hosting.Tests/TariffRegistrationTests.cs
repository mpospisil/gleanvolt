using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Tariff;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// The tariff through the composition root the controller boots on (issue #265): the real schedule
/// wins over the web UI's null object, every built-in strategy is offered in order, and the file is
/// where <c>Tariff:Path</c> says.
/// </summary>
public sealed class TariffRegistrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gleanvolt-tariff-reg-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ServiceProvider Start(params KeyValuePair<string, string?>[] extra)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.AddInMemoryCollection(
        [
            .. UsableSite.Pairs.Where(pair => extra.All(given => given.Key != pair.Key)),
            new("Tariff:Path", Path.Combine(_root, "tariff.json")),
            // Its own file: the default (data/ under the content root) is shared by every run, and the first run's
            // saved limit would hide the upgrade note from the next.
            new("ChargeControl:SettingsStatePath", Path.Combine(_root, "charge-settings.json")),
            .. extra.Length > 0 ? extra : [new("Tariff:Currency", "eur")],
            new("ChargeControl:SolarGrid:LowTariffOnly", "true"),
        ]);
        builder.Services.AddGleanvolt(builder.Configuration);

        return builder.Services.BuildServiceProvider();
    }

    [Fact]
    public void TheRealScheduleIsTheOneResolved()
    {
        using var services = Start();

        Assert.IsType<TariffSchedule>(services.GetRequiredService<ITariffSchedule>());
    }

    [Fact]
    public void EveryBuiltInStrategyIsOfferedNoneFirst()
    {
        using var services = Start();

        Assert.Equal(
            [TariffProviderIds.None, TariffProviderIds.Table, TariffProviderIds.External],
            services.GetRequiredService<ITariffEditor>().Providers.Select(provider => provider.Id));
    }

    [Fact]
    public void LowTariffOnlyConfiguredWithNoTariffPricesIsNotedNotTurnedOn()
    {
        using var services = Start();
        var limits = services.GetRequiredService<IChargePriceLimitSettings>();

        Assert.False(limits.LimitFor(Gleanvolt.Core.Enums.ChargeControlMode.SolarGrid).Enabled);
        Assert.True(limits.LowTariffOnlyWithoutPrices(Gleanvolt.Core.Enums.ChargeControlMode.SolarGrid));
        Assert.False(limits.LowTariffOnlyWithoutPrices(Gleanvolt.Core.Enums.ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public void OnlyFastAndSolarGridHaveALimit()
    {
        using var services = Start();
        var limits = services.GetRequiredService<IChargePriceLimitSettings>();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            limits.Set(Gleanvolt.Core.Enums.ChargeControlMode.Targeted, new Gleanvolt.Core.Models.ChargePriceLimit(true, 2m), "test"));
    }

    [Fact]
    public void TheFileAndCurrencyAreTheConfiguredOnes()
    {
        using var services = Start();
        var file = services.GetRequiredService<TariffSettingsFile>();

        Assert.Equal(Path.Combine(_root, "tariff.json"), file.Path);
        Assert.Equal("EUR", file.Currency);
    }

    [Theory]
    [InlineData("Europe/Prague", "CZK")]
    [InlineData("Europe/Berlin", "EUR")]
    public void UnsetCurrencyFollowsTheTimeZone(string zone, string expected)
    {
        using var services = Start(new KeyValuePair<string, string?>("Controller:TimeZone", zone));

        Assert.Equal(expected, services.GetRequiredService<ITariffEditor>().Currency);
    }

    [Fact]
    public void TheTariffIsAnExternalProviderKind()
    {
        using var services = Start();

        var tariff = services.GetRequiredService<IExternalProviders>().Find("tariff");

        Assert.NotNull(tariff);
        Assert.Equal("/providers/tariff", tariff.HubPath);
        Assert.Equal(ExternalProviderState.Off, tariff.State);
    }

    /// <summary>#401: the external windows are kept beside tariff.json, and a restart answers from them.</summary>
    [Fact]
    public void TheExternalWindowsAreKeptBesideTheTariffFileAcrossARestart()
    {
        var now = DateTimeOffset.UtcNow;
        var start = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
        IReadOnlyList<TariffWindow> windows =
        [
            new(new TimeWindow(start, start.AddHours(2)), TariffRate.Low),
            new(new TimeWindow(start.AddHours(2), start.AddHours(8)), TariffRate.High),
        ];

        using (var first = Start())
        {
            first.GetRequiredService<Gleanvolt.Core.Strategies.ExternalTariffProvider>().Publish(windows, new TariffOrigin("Spot prices", now));
        }

        Assert.True(File.Exists(Path.Combine(_root, "external-tariff.json")));

        using var restarted = Start();
        var tariff = restarted.GetRequiredService<Gleanvolt.Core.Strategies.ExternalTariffProvider>();
        Assert.Equal(windows, tariff.Windows);
        Assert.Equal("Spot prices", tariff.Origin!.Name);
    }
}
