using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Resume;
using Gleanvolt.Providers.Contracts.ExportPrice;

namespace Gleanvolt.Hosting.GridExport;

/// <summary>
/// Thread-safe runtime state of grid export control (see <see cref="IGridExportSettings"/>): who controls
/// export, the minimum price and the last API command. Every change is kept in <see cref="ChargeSettingsFile"/>
/// so it survives a restart, and logged with its source.
/// </summary>
public sealed class GridExportSettings : IGridExportSettings
{
    private readonly GridExportOptions _options;
    private readonly IExternalProviders _providers;
    private readonly ILogger<GridExportSettings> _logger;
    private readonly ChargeSettingsFile? _file;
    private readonly Lock _gate = new();
    private GridExportController _controller;
    private decimal _minimum;
    private bool? _apiCommand;
    private bool _inverterAtZero;

    /// <param name="options">Whether the feature is on.</param>
    /// <param name="providers">Tells whether an export-price provider is paired.</param>
    /// <param name="logger">Where changes are recorded.</param>
    /// <param name="file">Where a change is kept across restarts; null keeps it in memory only.</param>
    public GridExportSettings(
        IOptions<GridExportOptions> options,
        IExternalProviders providers,
        ILogger<GridExportSettings> logger,
        ChargeSettingsFile? file = null)
    {
        _options = options.Value;
        _providers = providers;
        _logger = logger;
        _file = file;

        var saved = file?.Saved;
        _controller = saved?.GridExportController ?? GridExportController.Inverter;
        _minimum = saved?.GridExportMinimumPricePerKwh ?? 0m;
        _apiCommand = _controller == GridExportController.Api ? saved?.GridExportApiCommand : null;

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
                // A provider that is remembered is a paired one; Find returns an entry for every kind this build has.
                if (_providers.Find(ExportPriceContract.Kind)?.RememberedProviderId is null)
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

    public GridExportCommandResult Command(bool exportOn, string source)
    {
        lock (_gate)
        {
            if (_controller == GridExportController.Price)
            {
                return GridExportCommandResult.RefusedPriceControl;
            }

            if (!_options.Enabled)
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
