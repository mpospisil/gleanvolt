using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Resume;

namespace Gleanvolt.Hosting.GridExport;

/// <summary>
/// Thread-safe runtime state of grid export control (see <see cref="IGridExportSettings"/>): whether it is on
/// and a dry run, who controls export, the minimum price and the last API command. Every change is kept in
/// <see cref="ChargeSettingsFile"/> so it survives a restart, and logged with its source. The configured
/// <see cref="GridExportOptions"/> only seed the two switches until somebody sets them.
/// </summary>
public sealed class GridExportSettings : IGridExportSettings
{
    private readonly IExternalProviders _providers;
    private readonly ILogger<GridExportSettings> _logger;
    private readonly ChargeSettingsFile? _file;
    private readonly Lock _gate = new();
    private GridExportController _controller;
    private decimal _minimum;
    private bool? _apiCommand;
    private bool _inverterAtZero;
    private bool _enabled;
    private bool _dryRun;

    /// <param name="options">The first default of the two switches.</param>
    /// <param name="providers">Tells whether an export-price provider is paired.</param>
    /// <param name="logger">Where changes are recorded.</param>
    /// <param name="file">Where a change is kept across restarts; null keeps it in memory only.</param>
    public GridExportSettings(
        IOptions<GridExportOptions> options,
        IExternalProviders providers,
        ILogger<GridExportSettings> logger,
        ChargeSettingsFile? file = null)
    {
        _providers = providers;
        _logger = logger;
        _file = file;

        var saved = file?.Saved;
        _enabled = saved?.GridExportEnabled ?? options.Value.Enabled;
        _dryRun = saved?.GridExportDryRun ?? options.Value.DryRun;
        _controller = saved?.GridExportController ?? GridExportController.Inverter;
        _minimum = saved?.GridExportMinimumPricePerKwh ?? 0m;
        _apiCommand = _controller == GridExportController.Api ? saved?.GridExportApiCommand : null;

        if (_enabled != options.Value.Enabled || _dryRun != options.Value.DryRun)
        {
            // Configuration only seeds the switches; say so when what was last set overrides it.
            _logger.LogInformation(
                "Grid export control {Enabled}, dry run {DryRun}, as last set; the configuration's GridExport:Enabled={ConfiguredEnabled}, GridExport:DryRun={ConfiguredDryRun} only seed the first default.",
                _enabled ? "enabled" : "disabled",
                _dryRun ? "on" : "off",
                options.Value.Enabled,
                options.Value.DryRun);
        }

        if (saved?.GridExportController is not null)
        {
            _logger.LogInformation(
                "Grid export control {Controller} as last set (minimum price {Minimum}, API command {Command}).",
                _controller,
                _minimum,
                _apiCommand);
        }
    }

    /// <summary>
    /// Set by the coordinator: the inverter was last seen at an export limit of zero with no earlier limit
    /// stored, so price control has nothing to restore and is refused.
    /// </summary>
    internal bool InverterAtZero
    {
        set { lock (_gate) { _inverterAtZero = value; } }
    }

    public bool Enabled
    {
        get { lock (_gate) { return _enabled; } }
    }

    public bool DryRun
    {
        get { lock (_gate) { return _dryRun; } }
    }

    /// <summary>Whether grid export control may write to the inverter now: on and not a dry run.</summary>
    public bool WritesLive
    {
        get { lock (_gate) { return _enabled && !_dryRun; } }
    }

    public GridExportController Controller
    {
        get { lock (_gate) { return _controller; } }
    }

    public decimal MinimumPricePerKwh
    {
        get { lock (_gate) { return _minimum; } }
    }

    public bool? ApiCommand
    {
        get { lock (_gate) { return _apiCommand; } }
    }

    public GridExportCommandResult SetPriceControl(bool on, string source)
    {
        lock (_gate)
        {
            if (on)
            {
                if (!_enabled)
                {
                    return GridExportCommandResult.RefusedNotAvailable;
                }

                if (!ExportPriceFeed.IsConfigured(_providers))
                {
                    return GridExportCommandResult.RefusedNoPriceFeed;
                }

                if (_inverterAtZero)
                {
                    return GridExportCommandResult.RefusedInverterAtZero;
                }

                Apply(GridExportController.Price, null);
            }
            else if (_controller == GridExportController.Price)
            {
                Apply(GridExportController.Api, null);
            }
            else
            {
                return GridExportCommandResult.Accepted;
            }
        }

        _logger.LogInformation("Grid export price control {State} by {Source}.", on ? "on" : "off", source);
        return GridExportCommandResult.Accepted;
    }

    public GridExportCommandResult SetMinimum(decimal perKwh, string source)
    {
        lock (_gate)
        {
            _minimum = perKwh;
            _file?.Update(saved => saved with { GridExportMinimumPricePerKwh = perKwh });
        }

        _logger.LogInformation("Grid export minimum price set to {Minimum} per kWh by {Source}.", perKwh, source);
        return GridExportCommandResult.Accepted;
    }

    public GridExportCommandResult SetEnabled(bool on, string source)
    {
        lock (_gate)
        {
            _enabled = on;
            _file?.Update(saved => saved with { GridExportEnabled = on });
        }

        _logger.LogInformation("Grid export control {State} by {Source}.", on ? "enabled" : "disabled", source);
        return GridExportCommandResult.Accepted;
    }

    public GridExportCommandResult SetDryRun(bool on, string source)
    {
        lock (_gate)
        {
            _dryRun = on;
            _file?.Update(saved => saved with { GridExportDryRun = on });
        }

        _logger.LogInformation("Grid export dry run {State} by {Source}.", on ? "on" : "off", source);
        return GridExportCommandResult.Accepted;
    }

    public GridExportCommandResult Command(bool exportOn, string source)
    {
        lock (_gate)
        {
            if (_controller == GridExportController.Price)
            {
                return GridExportCommandResult.RefusedPriceControl;
            }

            if (!_enabled)
            {
                return GridExportCommandResult.RefusedNotAvailable;
            }

            Apply(GridExportController.Api, exportOn);
        }

        _logger.LogInformation("Grid export commanded {State} by {Source}.", exportOn ? "on" : "off", source);
        return GridExportCommandResult.Accepted;
    }

    public GridExportCommandResult Release(string source)
    {
        lock (_gate)
        {
            if (_controller == GridExportController.Price)
            {
                return GridExportCommandResult.RefusedPriceControl;
            }

            // Nothing would write the original back while export control is off: refused, not left to look done.
            if (!_enabled)
            {
                return GridExportCommandResult.RefusedNotAvailable;
            }

            Apply(GridExportController.Inverter, null);
        }

        _logger.LogInformation("Grid export control released to the inverter by {Source}.", source);
        return GridExportCommandResult.Accepted;
    }

    // Caller holds the gate.
    private void Apply(GridExportController controller, bool? apiCommand)
    {
        _controller = controller;
        _apiCommand = apiCommand;
        _file?.Update(saved => saved with { GridExportController = controller, GridExportApiCommand = apiCommand });
    }
}
