using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Resume;

namespace Gleanvolt.Hosting.GridExport;

/// <summary>
/// Thread-safe runtime state of grid export control (see <see cref="IGridExportSettings"/>): whether it is on
/// and a dry run, who controls export, the minimum price, the maximum export power (and whether a save of it is
/// still to be written) and the last API command.
/// Every change is kept in <see cref="ChargeSettingsFile"/> so it survives a restart, and logged with its source. The configured
/// <see cref="GridExportOptions"/> only seed the two switches until somebody sets them.
/// </summary>
public sealed class GridExportSettings : IGridExportSettings
{
    private readonly IExternalProviders _providers;
    private readonly ILogger<GridExportSettings> _logger;
    private readonly ChargeSettingsFile? _file;
    private readonly IOptionsMonitor<PvSystemOptions>? _pv;
    private readonly Lock _gate = new();
    private GridExportController _controller;
    private decimal _minimum;
    private bool? _apiCommand;
    private bool _inverterAtZero;
    private bool _enabled;
    private bool _dryRun;
    private int? _maximum;
    private bool _maximumPending;

    /// <summary>The register's maximum, 65 535 tens of watts: the upper bound when the inverter's capacity is not set.</summary>
    public const int RegisterMaximumWatts = 655_350;

    /// <summary>The lowest maximum export power accepted.</summary>
    public const int MinimumMaximumWatts = 100;

    /// <param name="options">The first default of the two switches.</param>
    /// <param name="providers">Tells whether an export-price provider is paired.</param>
    /// <param name="logger">Where changes are recorded.</param>
    /// <param name="file">Where a change is kept across restarts; null keeps it in memory only.</param>
    /// <param name="pv">
    /// The PV system, read when the maximum is set for the inverter's capacity, its upper bound; null bounds it
    /// by the register only.
    /// </param>
    public GridExportSettings(
        IOptions<GridExportOptions> options,
        IExternalProviders providers,
        ILogger<GridExportSettings> logger,
        ChargeSettingsFile? file = null,
        IOptionsMonitor<PvSystemOptions>? pv = null)
    {
        _providers = providers;
        _logger = logger;
        _file = file;
        _pv = pv;

        var saved = file?.Saved;
        _enabled = saved?.GridExportEnabled ?? options.Value.Enabled;
        _dryRun = saved?.GridExportDryRun ?? options.Value.DryRun;
        _controller = saved?.GridExportController ?? GridExportController.Inverter;
        _minimum = saved?.GridExportMinimumPricePerKwh ?? 0m;
        _apiCommand = _controller == GridExportController.Api ? saved?.GridExportApiCommand : null;
        _maximum = saved?.GridExportMaximumWatts;
        _maximumPending = _maximum is not null && saved?.GridExportMaximumPending == true;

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
    /// Set by the coordinator: export was asked for, but the inverter reads an export limit of zero and no maximum
    /// export power is known, so price control has nothing to switch on to and is refused until one is saved.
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

    public int? MaximumExportWatts
    {
        get { lock (_gate) { return _maximum; } }
    }

    public bool MaximumPending
    {
        get { lock (_gate) { return _maximumPending; } }
    }

    // Read each time, not once at construction: the options follow a configuration reload.
    public int MaximumExportWattsLimit =>
        _pv?.CurrentValue.InverterCapacityKw is double kw and > 0
            ? (int)Math.Min(Math.Round(kw * 1000, MidpointRounding.AwayFromZero), RegisterMaximumWatts)
            : RegisterMaximumWatts;

    public GridExportCommandResult SetMaximum(int watts, string source)
    {
        if (watts < MinimumMaximumWatts || watts > MaximumExportWattsLimit)
        {
            return GridExportCommandResult.RefusedOutOfRange;
        }

        lock (_gate)
        {
            _maximum = watts;
            _maximumPending = true;
            _file?.Update(saved => saved with { GridExportMaximumWatts = watts, GridExportMaximumPending = true });
        }

        _logger.LogInformation("Grid export maximum power saved as {Watts} W by {Source}; it is written to the inverter at the next poll.", watts, source);
        return GridExportCommandResult.Accepted;
    }

    /// <summary>
    /// Set by the coordinator from a non-zero limit read from the inverter that differs from the maximum: somebody
    /// set it (in the SolaX app), so it is the maximum now. Ignored while a save is pending: the save wins.
    /// </summary>
    internal void AdoptMaximum(int watts)
    {
        int? before;
        lock (_gate)
        {
            if (_maximumPending || _maximum == watts)
            {
                return;
            }

            before = _maximum;
            _maximum = watts;
            _file?.Update(saved => saved with { GridExportMaximumWatts = watts });
        }

        _logger.LogInformation(
            "Grid export maximum power taken from the inverter's export limit: {Watts} W (was {Before} W).", watts, before);
    }

    /// <summary>
    /// Set by the coordinator once a saved maximum is written to the inverter (never for a dry run's simulation).
    /// Cleared only while the maximum is still <paramref name="writtenWatts"/> (in the register's tens of watts): a
    /// Save made while the poll was writing stays pending, to be written at the next one.
    /// </summary>
    internal void ClearPendingMaximum(int writtenWatts)
    {
        lock (_gate)
        {
            if (!_maximumPending || _maximum is not { } maximum || Raw(maximum) != Raw(writtenWatts))
            {
                return;
            }

            _maximumPending = false;
            _file?.Update(saved => saved with { GridExportMaximumPending = false });
        }
    }

    // The register holds tens of watts.
    private static int Raw(int watts) => (int)Math.Round(watts / 10m, MidpointRounding.AwayFromZero);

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

            // While export control is off Gleanvolt is not controlling, and a zero it set is written back already.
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
