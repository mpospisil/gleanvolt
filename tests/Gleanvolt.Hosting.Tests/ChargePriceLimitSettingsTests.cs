using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Resume;
using Gleanvolt.Hosting.Tariff;

namespace Gleanvolt.Hosting.Tests;

/// <summary>The price limit per mode: seeded from low tariff only, kept across a restart, readable by an older build.</summary>
public sealed class ChargePriceLimitSettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"price-limit-{Guid.NewGuid():N}");
    private readonly GridPriceTimelineSourceTests.Editor _tariff = new()
    {
        Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m },
    };

    private string SettingsPath => Path.Combine(_directory, "charge-settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private ChargeSettingsFile File() => new(SettingsPath, NullLogger<ChargeSettingsFile>.Instance);

    private ChargePriceLimitSettings Build(bool fastConfigured = false, bool solarGridConfigured = false) => new(
        Options.Create(new FastChargeOptions { LowTariffOnly = fastConfigured }),
        Options.Create(new SolarGridChargeOptions { LowTariffOnly = solarGridConfigured }),
        _tariff,
        NullLogger<ChargePriceLimitSettings>.Instance,
        File());

    [Fact]
    public void OffByDefault()
    {
        var settings = Build();

        Assert.Equal(ChargePriceLimit.Off, settings.LimitFor(ChargeControlMode.FastNoBattery));
        Assert.False(settings.LowTariffOnlyWithoutPrices(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public void OldSavedBoolBecomesTheLowPrice()
    {
        File().Update(saved => saved with { SolarGridLowTariffOnly = true });

        Assert.Equal(new ChargePriceLimit(true, 2.10m), Build().LimitFor(ChargeControlMode.SolarGrid));
        Assert.Equal(new ChargePriceLimit(true, 2.10m), File().Saved!.SolarGridPriceLimit);
    }

    [Fact]
    public void ConfiguredLowTariffOnlySeedsTheLowPrice() =>
        Assert.Equal(new ChargePriceLimit(true, 2.10m), Build(fastConfigured: true).LimitFor(ChargeControlMode.FastNoBattery));

    [Fact]
    public void OldBoolWithoutTariffPricesStaysOffWithANote()
    {
        _tariff.Settings = _tariff.Settings with { LowPricePerKwh = null, HighPricePerKwh = null };
        File().Update(saved => saved with { FastNoBatteryLowTariffOnly = true });

        var settings = Build();

        Assert.Equal(ChargePriceLimit.Off, settings.LimitFor(ChargeControlMode.FastNoBattery));
        Assert.True(settings.LowTariffOnlyWithoutPrices(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public void OldBoolWithOnlyTheLowPriceStaysOffWithANote()
    {
        _tariff.Settings = _tariff.Settings with { HighPricePerKwh = null };
        File().Update(saved => saved with { FastNoBatteryLowTariffOnly = true });

        var settings = Build();

        Assert.Equal(ChargePriceLimit.Off, settings.LimitFor(ChargeControlMode.FastNoBattery));
        Assert.True(settings.LowTariffOnlyWithoutPrices(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public void AConvertedNoteIsSavedOffSoALaterRestartChangesNothing()
    {
        // Prices entered after the upgrade must not turn the limit on by themselves at some later restart.
        _tariff.Settings = _tariff.Settings with { LowPricePerKwh = null, HighPricePerKwh = null };
        File().Update(saved => saved with { SolarGridLowTariffOnly = true });
        Build();

        _tariff.Settings = _tariff.Settings with { LowPricePerKwh = 2.10m, HighPricePerKwh = 4.80m };
        var restarted = Build();

        Assert.Equal(ChargePriceLimit.Off, restarted.LimitFor(ChargeControlMode.SolarGrid));
        Assert.Equal(ChargePriceLimit.Off, File().Saved!.SolarGridPriceLimit);
    }

    [Fact]
    public void SavedLimitWinsOverTheSeed()
    {
        File().Update(saved => saved with { FastNoBatteryPriceLimit = new ChargePriceLimit(false, 3m), FastNoBatteryLowTariffOnly = false });

        Assert.Equal(new ChargePriceLimit(false, 3m), Build(fastConfigured: true).LimitFor(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public void SetRoundTripsThroughTheFile()
    {
        Assert.Equal(PriceLimitSetResult.Accepted, Build().Set(ChargeControlMode.FastNoBattery, new ChargePriceLimit(true, 3.25m), "test"));

        Assert.Equal(new ChargePriceLimit(true, 3.25m), Build().LimitFor(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public void SaveAlsoWritesTheOldBool()
    {
        var settings = Build();

        settings.Set(ChargeControlMode.SolarGrid, new ChargePriceLimit(true, 3m), "test");
        Assert.True(File().Saved!.SolarGridLowTariffOnly);

        settings.Set(ChargeControlMode.SolarGrid, new ChargePriceLimit(false, 3m), "test");
        Assert.False(File().Saved!.SolarGridLowTariffOnly);
    }

    [Fact]
    public void ASetClearsTheNote()
    {
        _tariff.Settings = _tariff.Settings with { LowPricePerKwh = null };
        File().Update(saved => saved with { FastNoBatteryLowTariffOnly = true });
        var settings = Build();

        settings.Set(ChargeControlMode.FastNoBattery, ChargePriceLimit.Off, "test");

        Assert.False(settings.LowTariffOnlyWithoutPrices(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public void OnWithoutALimitIsRefused()
    {
        var settings = Build();

        Assert.Equal(PriceLimitSetResult.RefusedNoLimit, settings.Set(ChargeControlMode.FastNoBattery, new ChargePriceLimit(true, null), "test"));
        Assert.Equal(ChargePriceLimit.Off, settings.LimitFor(ChargeControlMode.FastNoBattery));
    }

    [Fact]
    public void OnWithNoTariffIsRefused()
    {
        _tariff.Settings = TariffSettings.None;

        Assert.Equal(PriceLimitSetResult.RefusedNoPriceSource, Build().Set(ChargeControlMode.SolarGrid, new ChargePriceLimit(true, 3m), "test"));
    }

    [Fact]
    public void NonGridModeThrows() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Build().Set(ChargeControlMode.Forecasted, ChargePriceLimit.Off, "test"));
}
