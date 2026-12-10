using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.GridExport;
using Gleanvolt.Hosting.Resume;
using Gleanvolt.Providers.Contracts.GridPrice;

namespace Gleanvolt.Hosting.Tests;

/// <summary>Grid export control's switches, the minimum price and the maximum export power, and that they survive a restart.</summary>
public sealed class GridExportSettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"grid-export-{Guid.NewGuid():N}");
    private readonly Providers _providers = new() { Remembered = "feed" };

    private string SettingsPath => Path.Combine(_directory, "charge-settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Defaults_to_minimum_zero()
    {
        var settings = Build();

        Assert.Equal(0m, settings.MinimumPricePerKwh);
        Assert.Null(settings.MaximumExportWatts);
    }

    [Fact]
    public void PriceBasisDefaultsToFinalAndSurvivesARestart()
    {
        var settings = Build();
        Assert.Equal(PriceBasis.Final, settings.PriceBasis);

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetPriceBasis(PriceBasis.Spot, "test"));

        Assert.Equal(PriceBasis.Spot, settings.PriceBasis);
        Assert.Equal(PriceBasis.Spot, Build().PriceBasis);
    }

    [Fact]
    public void SpotBasisWithFixedExportIsRefused()
    {
        // Fixed export prices are the tariff's own: there is no spot price to go by.
        _tariff.Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, ExportPricing = GridPricing.Fixed };
        var settings = Build();

        Assert.Equal(GridExportCommandResult.RefusedSpotBasisWithFixedExport, settings.SetPriceBasis(PriceBasis.Spot, "test"));
        Assert.Equal(PriceBasis.Final, settings.PriceBasis);
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetPriceBasis(PriceBasis.Final, "test"));
    }

    [Fact]
    public void Enable_needs_a_price_feed()
    {
        _providers.Remembered = null;
        var settings = Build(enabled: false);

        Assert.Equal(GridExportCommandResult.RefusedNoPriceFeed, settings.SetEnabled(true, "test"));
        Assert.False(settings.Enabled);
        Assert.False(Build(enabled: false).Enabled);

        // Switching it off is always allowed: the way out once a feed went away.
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));

        _providers.Remembered = "feed";
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(true, "test"));
        Assert.True(settings.Enabled);
    }

    [Fact]
    public void Enable_is_accepted_on_fixed_export_prices_without_a_plugin()
    {
        _providers.Remembered = null;
        _tariff.Settings = TariffSettings.None with
        {
            Provider = TariffProviderIds.Table,
            ExportPricing = GridPricing.Fixed,
            ExportLowPricePerKwh = 1.10m,
            ExportHighPricePerKwh = 1.40m,
        };
        var settings = Build(enabled: false);

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(true, "test"));
        Assert.True(settings.Enabled);
    }

    [Fact]
    public void Enable_on_fixed_export_needs_an_export_price()
    {
        _providers.Remembered = null;
        _tariff.Settings = TariffSettings.None with { Provider = TariffProviderIds.Table, ExportPricing = GridPricing.Fixed };

        Assert.Equal(GridExportCommandResult.RefusedNoPriceFeed, Build(enabled: false).SetEnabled(true, "test"));
    }

    [Fact]
    public void Disable_is_accepted_without_a_feed()
    {
        var settings = Build(enabled: true);
        _providers.Remembered = null;

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));
        Assert.False(settings.Enabled);
    }

    [Fact]
    public void Enable_again_without_a_feed_is_accepted_while_already_on()
    {
        // A client re-sending all its settings after the feed went: an unchanged field is no error.
        var settings = Build(enabled: true);
        _providers.Remembered = null;

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(true, "test"));
        Assert.True(settings.Enabled);
    }

    [Fact]
    public void Save_refused_while_enabled()
    {
        var settings = Build(enabled: true);

        Assert.Equal(GridExportCommandResult.RefusedWhileEnabled, settings.SetMaximum(6_000, "test"));
        Assert.Null(settings.MaximumExportWatts);
        Assert.False(settings.MaximumPending);

        settings.SetEnabled(false, "test");
        Assert.Equal(GridExportCommandResult.Accepted, settings.SetMaximum(6_000, "test"));
        Assert.Equal(6_000, settings.MaximumExportWatts);
        Assert.True(settings.MaximumPending);
    }

    [Fact]
    public void Old_settings_file_loads()
    {
        // Written by an earlier build, with who controls export and the last API command: both ignored now.
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, """
            {
              "gridExportController": "Api",
              "gridExportApiCommand": false,
              "gridExportMinimumPricePerKwh": 0.5,
              "gridExportEnabled": true,
              "gridExportDryRun": false,
              "gridExportMaximumWatts": 6000
            }
            """);

        var settings = Build(enabled: false, dryRun: true);

        Assert.True(settings.Enabled);
        Assert.False(settings.DryRun);
        Assert.Equal(0.5m, settings.MinimumPricePerKwh);
        Assert.Equal(6_000, settings.MaximumExportWatts);

        // The next write leaves the old fields out.
        settings.SetMinimum(0.6m, "test");
        var written = File.ReadAllText(SettingsPath);
        Assert.DoesNotContain("gridExportController", written);
        Assert.DoesNotContain("gridExportApiCommand", written);
    }

    [Fact]
    public void Settings_survive_a_restart()
    {
        var before = Build();
        before.SetMinimum(0.05m, "test");

        Assert.Equal(0.05m, Build().MinimumPricePerKwh);
    }

    [Fact]
    public void Enabled_and_dry_run_default_from_config()
    {
        var unset = Build(enabled: false, dryRun: true);
        Assert.False(unset.Enabled);
        Assert.True(unset.DryRun);

        var live = Build(enabled: true, dryRun: false, path: Path.Combine(_directory, "other.json"));
        Assert.True(live.Enabled);
        Assert.False(live.DryRun);
    }

    [Fact]
    public void Switches_survive_a_restart_and_beat_the_config_seed()
    {
        var before = Build(enabled: false, dryRun: true);
        Assert.Equal(GridExportCommandResult.Accepted, before.SetEnabled(true, "test"));
        Assert.Equal(GridExportCommandResult.Accepted, before.SetDryRun(false, "test"));

        // The config still says off and dry run; what somebody set wins.
        var after = Build(enabled: false, dryRun: true);

        Assert.True(after.Enabled);
        Assert.False(after.DryRun);

        after.SetDryRun(true, "test");
        var third = Build(enabled: false, dryRun: false);
        Assert.True(third.Enabled);
        Assert.True(third.DryRun);
    }

    [Fact]
    public void A_restored_switch_that_overrides_the_config_seed_is_logged_at_startup()
    {
        Build(enabled: false, dryRun: true).SetEnabled(true, "test");

        var quiet = new CapturingLogger();
        Build(enabled: true, dryRun: true, logger: quiet);
        Assert.DoesNotContain(quiet.Messages, message => message.Contains("only seed"));

        var told = new CapturingLogger();
        Build(enabled: false, dryRun: true, logger: told);
        Assert.Contains(told.Messages, message => message.Contains("enabled, dry run on, as last set") && message.Contains("GridExport:Enabled=False"));
    }

    [Fact]
    public void Maximum_is_null_until_saved_or_adopted()
    {
        Assert.Null(Build().MaximumExportWatts);
    }

    [Fact]
    public void Set_maximum_persists()
    {
        var before = Build();

        Assert.Equal(GridExportCommandResult.Accepted, before.SetMaximum(6_000, "test"));
        Assert.Equal(6_000, before.MaximumExportWatts);

        Assert.Equal(6_000, Build().MaximumExportWatts);
    }

    [Fact]
    public void Maximum_range_follows_inverter_capacity()
    {
        var capacity = new PvMonitor(new PvSystemOptions { InverterCapacityKw = 15 });
        var capped = Build(pv: capacity);

        Assert.Equal(15_000, capped.MaximumExportWattsLimit);
        Assert.Equal(GridExportCommandResult.Accepted, capped.SetMaximum(15_000, "test"));
        Assert.Equal(GridExportCommandResult.RefusedOutOfRange, capped.SetMaximum(15_100, "test"));
        Assert.Equal(15_000, capped.MaximumExportWatts);
        Assert.Equal(GridExportCommandResult.RefusedOutOfRange, capped.SetMaximum(99, "test"));
        Assert.Equal(GridExportCommandResult.Accepted, capped.SetMaximum(100, "test"));

        // Read when the maximum is set, not once at construction.
        capacity.Value = new PvSystemOptions();
        Assert.Equal(655_350, capped.MaximumExportWattsLimit);
        Assert.Equal(GridExportCommandResult.Accepted, capped.SetMaximum(15_100, "test"));

        var unset = Build(path: Path.Combine(_directory, "other.json"));
        Assert.Equal(GridExportCommandResult.Accepted, unset.SetMaximum(655_350, "test"));
        Assert.Equal(GridExportCommandResult.RefusedOutOfRange, unset.SetMaximum(655_360, "test"));
        Assert.Equal(655_350, unset.MaximumExportWatts);
    }

    [Fact]
    public void Save_is_pending_until_cleared_and_survives_a_restart()
    {
        var before = Build();
        Assert.False(before.MaximumPending);

        Assert.Equal(GridExportCommandResult.Accepted, before.SetMaximum(6_000, "test"));
        Assert.True(before.MaximumPending);

        var after = Build();
        Assert.True(after.MaximumPending);
        Assert.Equal(6_000, after.MaximumExportWatts);

        // Written was another value (a Save landed meanwhile): still pending.
        after.ClearPendingMaximum(5_000);
        Assert.True(after.MaximumPending);

        after.ClearPendingMaximum(6_000);
        Assert.False(after.MaximumPending);
        Assert.False(Build().MaximumPending);
    }

    [Fact]
    public void A_refused_save_changes_nothing()
    {
        var settings = Build();

        Assert.Equal(GridExportCommandResult.RefusedOutOfRange, settings.SetMaximum(50, "test"));

        Assert.Null(settings.MaximumExportWatts);
        Assert.False(settings.MaximumPending);
    }

    [Fact]
    public void Adopt_sets_the_maximum_and_persists()
    {
        var settings = Build();

        settings.AdoptMaximum(7_500);
        settings.AdoptMaximum(6_500);

        Assert.Equal(6_500, settings.MaximumExportWatts);
        Assert.False(settings.MaximumPending);
        Assert.Equal(6_500, Build().MaximumExportWatts);
    }

    [Fact]
    public void Adopt_does_not_override_a_pending_save()
    {
        var settings = Build();
        settings.SetMaximum(6_000, "test");

        settings.AdoptMaximum(7_500);

        Assert.Equal(6_000, settings.MaximumExportWatts);
        Assert.True(settings.MaximumPending);
    }

    private GridExportSettings Build(
        bool enabled = false, bool dryRun = true, string? path = null, ILogger<GridExportSettings>? logger = null, IOptionsMonitor<PvSystemOptions>? pv = null) => new(
        Options.Create(new GridExportOptions { Enabled = enabled, DryRun = dryRun }),
        _providers,
        logger ?? NullLogger<GridExportSettings>.Instance,
        new ChargeSettingsFile(path ?? SettingsPath, NullLogger<ChargeSettingsFile>.Instance),
        pv,
        _tariff);

    private readonly GridPriceTimelineSourceTests.Editor _tariff = new();

    private sealed class PvMonitor(PvSystemOptions value) : IOptionsMonitor<PvSystemOptions>
    {
        public PvSystemOptions Value { get; set; } = value;

        public PvSystemOptions CurrentValue => Value;

        public PvSystemOptions Get(string? name) => Value;

        public IDisposable? OnChange(Action<PvSystemOptions, string?> listener) => null;
    }

    private sealed class CapturingLogger : ILogger<GridExportSettings>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private sealed class Providers : IExternalProviders
    {
        public string? Remembered { get; set; }

        public IReadOnlyList<ExternalProviderStatus> All =>
        [
            new ExternalProviderStatus(GridPriceContract.Kind, "Grid prices", "/providers/grid-price", true, ExternalProviderState.Waiting, RememberedProviderId: Remembered),
        ];

        public IReadOnlyList<PairingRequestView> Pairing => [];

        public event Action? Changed { add { } remove { } }

        public Task<string> CreateTokenAsync() => throw new NotSupportedException();

        public string? ReadToken() => null;

        public Task<bool> AcceptPairingAsync(string id) => throw new NotSupportedException();

        public void RejectPairing(string id) => throw new NotSupportedException();
    }
}
