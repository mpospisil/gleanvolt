using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.GridExport;
using Gleanvolt.Hosting.Resume;
using Gleanvolt.Providers.Contracts.ExportPrice;

namespace Gleanvolt.Hosting.Tests;

/// <summary>Who controls grid export, the minimum price and the last API command, and that they survive a restart.</summary>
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
    public void Defaults_to_inverter_with_minimum_zero()
    {
        var settings = Build();

        Assert.Equal(GridExportController.Inverter, settings.Controller);
        Assert.Equal(0m, settings.MinimumPricePerKwh);
        Assert.Null(settings.ApiCommand);
    }

    [Fact]
    public void Api_commands_are_refused_under_price_control()
    {
        var settings = Build();
        settings.SetPriceControl(true, "test");

        Assert.Equal(GridExportCommandResult.RefusedPriceControl, settings.Command(true, "test"));
        Assert.Equal(GridExportCommandResult.RefusedPriceControl, settings.Release("test"));
        Assert.Equal(GridExportController.Price, settings.Controller);
    }

    [Fact]
    public void Price_control_takes_over_and_drops_the_api_command()
    {
        var settings = Build();
        Assert.Equal(GridExportCommandResult.Accepted, settings.Command(true, "test"));
        Assert.Equal(GridExportController.Api, settings.Controller);
        Assert.True(settings.ApiCommand);

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetPriceControl(true, "test"));

        Assert.Equal(GridExportController.Price, settings.Controller);
        Assert.Null(settings.ApiCommand);
    }

    [Fact]
    public void Switching_price_control_off_keeps_export_as_last_set()
    {
        var settings = Build();
        settings.SetPriceControl(true, "test");

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetPriceControl(false, "test"));

        Assert.Equal(GridExportController.Api, settings.Controller);
        Assert.Null(settings.ApiCommand);
    }

    [Fact]
    public void Release_hands_back_to_the_inverter()
    {
        var settings = Build();
        settings.Command(false, "test");

        Assert.Equal(GridExportCommandResult.Accepted, settings.Release("test"));

        Assert.Equal(GridExportController.Inverter, settings.Controller);
        Assert.Null(settings.ApiCommand);
    }

    [Fact]
    public void Price_control_needs_an_export_price_feed()
    {
        _providers.Remembered = null;
        var settings = Build();

        Assert.Equal(GridExportCommandResult.RefusedNoPriceFeed, settings.SetPriceControl(true, "test"));
        Assert.Equal(GridExportController.Inverter, settings.Controller);
    }

    [Fact]
    public void Price_control_is_refused_while_the_inverter_is_at_zero()
    {
        var settings = Build();
        settings.InverterAtZero = true;

        Assert.Equal(GridExportCommandResult.RefusedInverterAtZero, settings.SetPriceControl(true, "test"));
    }

    [Fact]
    public void Commands_are_refused_when_the_feature_is_off()
    {
        var settings = Build(enabled: false);

        Assert.Equal(GridExportCommandResult.RefusedNotAvailable, settings.Command(true, "test"));
    }

    [Fact]
    public void Price_control_and_release_are_refused_while_disabled()
    {
        var settings = Build();
        Assert.Equal(GridExportCommandResult.Accepted, settings.Command(false, "test"));
        settings.SetEnabled(false, "test");

        Assert.Equal(GridExportCommandResult.RefusedNotAvailable, settings.SetPriceControl(true, "test"));
        Assert.Equal(GridExportCommandResult.RefusedNotAvailable, settings.Release("test"));
        Assert.Equal(GridExportController.Api, settings.Controller);
        Assert.False(settings.ApiCommand);
    }

    [Fact]
    public void Price_control_can_be_switched_off_while_disabled()
    {
        // The owner's way out of price control left on when export control was switched off.
        var settings = Build();
        settings.SetPriceControl(true, "test");
        settings.SetEnabled(false, "test");

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetPriceControl(false, "test"));
        Assert.Equal(GridExportController.Api, settings.Controller);
    }

    [Fact]
    public void Settings_survive_a_restart()
    {
        var before = Build();
        before.SetMinimum(0.05m, "test");
        before.Command(true, "test");

        var after = Build();

        Assert.Equal(GridExportController.Api, after.Controller);
        Assert.Equal(0.05m, after.MinimumPricePerKwh);
        Assert.True(after.ApiCommand);

        after.SetPriceControl(true, "test");
        var third = Build();
        Assert.Equal(GridExportController.Price, third.Controller);
        Assert.Null(third.ApiCommand);
    }

    [Fact]
    public void Enabled_and_dry_run_default_from_config()
    {
        var unset = Build(enabled: false, dryRun: true);
        Assert.False(unset.Enabled);
        Assert.True(unset.DryRun);
        Assert.False(unset.WritesLive);

        var live = Build(enabled: true, dryRun: false, path: Path.Combine(_directory, "other.json"));
        Assert.True(live.Enabled);
        Assert.False(live.DryRun);
        Assert.True(live.WritesLive);
    }

    [Fact]
    public void Command_refused_while_disabled_at_runtime()
    {
        var settings = Build(enabled: true);

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(false, "test"));

        Assert.False(settings.Enabled);
        Assert.Equal(GridExportCommandResult.RefusedNotAvailable, settings.Command(true, "test"));

        Assert.Equal(GridExportCommandResult.Accepted, settings.SetEnabled(true, "test"));
        Assert.Equal(GridExportCommandResult.Accepted, settings.Command(true, "test"));
    }

    [Fact]
    public void Switches_survive_a_restart_and_beat_the_config_seed()
    {
        var before = Build(enabled: false, dryRun: true);
        Assert.Equal(GridExportCommandResult.Accepted, before.SetEnabled(true, "test"));
        Assert.Equal(GridExportCommandResult.Accepted, before.SetDryRun(false, "test"));
        Assert.True(before.WritesLive);

        // The config still says off and dry run; what somebody set wins.
        var after = Build(enabled: false, dryRun: true);

        Assert.True(after.Enabled);
        Assert.False(after.DryRun);
        Assert.True(after.WritesLive);

        after.SetDryRun(true, "test");
        var third = Build(enabled: false, dryRun: false);
        Assert.True(third.Enabled);
        Assert.True(third.DryRun);
        Assert.False(third.WritesLive);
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

    private GridExportSettings Build(bool enabled = true, bool dryRun = true, string? path = null, ILogger<GridExportSettings>? logger = null) => new(
        Options.Create(new GridExportOptions { Enabled = enabled, DryRun = dryRun }),
        _providers,
        logger ?? NullLogger<GridExportSettings>.Instance,
        new ChargeSettingsFile(path ?? SettingsPath, NullLogger<ChargeSettingsFile>.Instance));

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
            new ExternalProviderStatus(ExportPriceContract.Kind, "Export price", "/providers/export-price", true, ExternalProviderState.Waiting, RememberedProviderId: Remembered),
        ];

        public IReadOnlyList<PairingRequestView> Pairing => [];

        public event Action? Changed { add { } remove { } }

        public Task<string> CreateTokenAsync() => throw new NotSupportedException();

        public string? ReadToken() => null;

        public Task<bool> AcceptPairingAsync(string id) => throw new NotSupportedException();

        public void RejectPairing(string id) => throw new NotSupportedException();
    }
}
