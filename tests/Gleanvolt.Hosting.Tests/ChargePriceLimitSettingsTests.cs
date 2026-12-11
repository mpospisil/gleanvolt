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

        Assert.False(restarted.LimitFor(ChargeControlMode.SolarGrid).Enabled);
        Assert.False(File().Saved!.SolarGridPriceLimit!.Enabled);
    }

    [Fact]
    public void SavedTickWinsOverTheConfiguredFlag()
    {
        File().Update(saved => saved with { FastNoBatteryPriceLimit = new ChargePriceLimit(false, 3m), FastNoBatteryLowTariffOnly = false });

        Assert.False(Build(fastConfigured: true).LimitFor(ChargeControlMode.FastNoBattery).Enabled);
    }

    [Fact]
    public void OneValueAppliesToBothModes()
    {
        var settings = Build();

        Assert.Equal(PriceLimitSetResult.Accepted, settings.SetMax(3.574m, "test"));
        Assert.Equal(PriceLimitSetResult.Accepted, settings.SetEnabled(ChargeControlMode.FastNoBattery, true, "test"));

        Assert.Equal(new ChargePriceLimit(true, 3.574m), settings.LimitFor(ChargeControlMode.FastNoBattery));
        Assert.Equal(new ChargePriceLimit(false, 3.574m), settings.LimitFor(ChargeControlMode.SolarGrid));
    }

    [Fact]
    public void KeepsFourDecimalsAcrossARestart()
    {
        Build().SetMax(3.574m, "test");

        Assert.Equal(3.574m, Build().MaxPerKwh);
        Assert.Contains("\"priceLimitPerKwh\": 3.574", System.IO.File.ReadAllText(SettingsPath), StringComparison.Ordinal);
    }

    [Fact]
    public void AChangedValueAppliesWithoutARestart()
    {
        var settings = Build();
        var changes = 0;
        settings.Changed += () => changes++;
        settings.SetMax(3.0m, "test");
        settings.SetEnabled(ChargeControlMode.FastNoBattery, true, "test");

        settings.SetMax(3.6m, "test");

        Assert.Equal(3.6m, settings.LimitFor(ChargeControlMode.FastNoBattery).MaxPerKwh);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void AFreshInstallHasNoValue() => Assert.Null(Build().MaxPerKwh);

    [Fact]
    public void MigrationSeedsFromTheLowTariffPriceFirst()
    {
        File().Update(saved => saved with { FastNoBatteryPriceLimit = new ChargePriceLimit(true, 3.57m) });

        var settings = Build();

        Assert.Equal(2.10m, settings.MaxPerKwh);
        Assert.Equal(new ChargePriceLimit(true, 2.10m), settings.LimitFor(ChargeControlMode.FastNoBattery));
        Assert.Equal(2.10m, File().Saved!.PriceLimitPerKwh);
    }

    [Fact]
    public void WithoutALowPriceMigrationSeedsFromFastThenSolarGrid()
    {
        _tariff.Settings = _tariff.Settings with { LowPricePerKwh = null, HighPricePerKwh = null };
        File().Update(saved => saved with
        {
            FastNoBatteryPriceLimit = new ChargePriceLimit(true, 3.57m),
            SolarGridPriceLimit = new ChargePriceLimit(false, 3.00m),
        });

        var settings = Build();

        Assert.Equal(new ChargePriceLimit(true, 3.57m), settings.LimitFor(ChargeControlMode.FastNoBattery));
        Assert.Equal(new ChargePriceLimit(false, 3.57m), settings.LimitFor(ChargeControlMode.SolarGrid));
    }

    [Fact]
    public void WithOnlySolarGridSavedMigrationSeedsFromIt()
    {
        _tariff.Settings = _tariff.Settings with { LowPricePerKwh = null, HighPricePerKwh = null };
        File().Update(saved => saved with { SolarGridPriceLimit = new ChargePriceLimit(true, 3.00m) });

        Assert.Equal(3.00m, Build().MaxPerKwh);
    }

    [Fact]
    public void ClearingIsRefusedWhileAModeIsOn()
    {
        var settings = Build();
        settings.SetMax(3m, "test");
        settings.SetEnabled(ChargeControlMode.SolarGrid, true, "test");

        Assert.Equal(PriceLimitSetResult.RefusedInUse, settings.SetMax(null, "test"));
        Assert.Equal(3m, settings.MaxPerKwh);
    }

    [Fact]
    public void ClearingIsAcceptedWithEveryModeOff()
    {
        var settings = Build();
        settings.SetMax(3m, "test");

        Assert.Equal(PriceLimitSetResult.Accepted, settings.SetMax(null, "test"));
        Assert.Null(Build().MaxPerKwh);
    }

    [Fact]
    public void ATickNeedsAValue() =>
        Assert.Equal(PriceLimitSetResult.RefusedNoLimit, Build().SetEnabled(ChargeControlMode.FastNoBattery, true, "test"));

    [Fact]
    public void AValueOutOfRangeIsRefused() =>
        Assert.Equal(PriceLimitSetResult.RefusedLimitOutOfRange, Build().SetMax(100.5m, "test"));

    [Fact]
    public void EverySaveWritesTheValueIntoBothModeEntriesForAnOlderBuild()
    {
        var settings = Build();
        settings.SetEnabled(ChargeControlMode.FastNoBattery, false, "test");

        settings.SetMax(3.574m, "test");

        Assert.Equal(3.574m, File().Saved!.FastNoBatteryPriceLimit!.MaxPerKwh);
        Assert.Equal(3.574m, File().Saved!.SolarGridPriceLimit!.MaxPerKwh);
    }

    [Fact]
    public void TheOldPerModeSetSetsTheSharedValue()
    {
        var settings = Build();

        settings.Set(ChargeControlMode.SolarGrid, new ChargePriceLimit(true, 3.3m), "test");

        Assert.Equal(new ChargePriceLimit(false, 3.3m), settings.LimitFor(ChargeControlMode.FastNoBattery));
        Assert.Equal(new ChargePriceLimit(true, 3.3m), settings.LimitFor(ChargeControlMode.SolarGrid));
    }

    [Fact]
    public void ARefusedOldSetWritesNothing()
    {
        _tariff.Settings = TariffSettings.None;
        var settings = Build();

        settings.Set(ChargeControlMode.SolarGrid, new ChargePriceLimit(true, 3m), "test");

        Assert.Null(settings.MaxPerKwh);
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

    [Fact]
    public void ClearingIsRefusedWhileARunningTargetHasItsLimitOn()
    {
        var (settings, _) = WithATarget(ChargeControlMode.Targeted, new ChargePriceLimit(true, null));
        settings.SetMax(3m, "test");

        Assert.Equal(PriceLimitSetResult.RefusedInUse, settings.SetMax(null, "test"));
        Assert.Equal(3m, settings.MaxPerKwh);
    }

    [Fact]
    public void AFinishedTargetsRequestDoesNotBlockClearing()
    {
        // The request stays set after the target ends; only a running one holds the value.
        var (settings, _) = WithATarget(ChargeControlMode.Off, new ChargePriceLimit(true, null));
        settings.SetMax(3m, "test");

        Assert.Equal(PriceLimitSetResult.Accepted, settings.SetMax(null, "test"));
    }

    [Fact]
    public void ARunningTargetWithItsLimitOffDoesNotBlockClearing()
    {
        var (settings, _) = WithATarget(ChargeControlMode.Targeted, null);
        settings.SetMax(3m, "test");

        Assert.Equal(PriceLimitSetResult.Accepted, settings.SetMax(null, "test"));
    }

    private (ChargePriceLimitSettings Settings, Gleanvolt.Hosting.Targeting.TargetedChargeSelector Target) WithATarget(
        ChargeControlMode mode, ChargePriceLimit? limit)
    {
        var target = new Gleanvolt.Hosting.Targeting.TargetedChargeSelector(NullLogger<Gleanvolt.Hosting.Targeting.TargetedChargeSelector>.Instance);
        var now = DateTimeOffset.UtcNow;
        target.Set(new TargetedChargeRequest(18_000, now.AddHours(9), now) { Constraints = TargetedChargeConstraints.Of(false, limit) }, "test");
        var selector = new Gleanvolt.Hosting.ChargeControlModeSelector(mode, NullLogger<Gleanvolt.Hosting.ChargeControlModeSelector>.Instance);
        var settings = new ChargePriceLimitSettings(
            Options.Create(new FastChargeOptions()),
            Options.Create(new SolarGridChargeOptions()),
            _tariff,
            NullLogger<ChargePriceLimitSettings>.Instance,
            File(),
            target,
            selector);
        return (settings, target);
    }
}
