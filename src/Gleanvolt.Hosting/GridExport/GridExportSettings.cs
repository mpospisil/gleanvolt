using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Resume;

namespace Gleanvolt.Hosting.GridExport;

/// <summary>
/// Thread-safe runtime state of grid export control (see <see cref="IGridExportSettings"/>): whether it is on
/// and a dry run, the minimum price, and the maximum export power (and whether a save of it is still to be
/// written). Export control on is price control: there is no other way to switch export.
/// Every change is kept in <see cref="ChargeSettingsFile"/> so it survives a restart, and logged with its source. The configured
/// <see cref="GridExportOptions"/> only seed the two switches until somebody sets them.
/// </summary>
public sealed class GridExportSettings : IGridExportSettings
{
    private readonly IExternalProviders _providers;
    private readonly ILogger<GridExportSettings> _logger;
    private readonly ChargeSettingsFile? _file;
    private readonly IOptionsMonitor<PvSystemOptions>? _pv;
    private readonly ITariffEditor? _tariff;
    private readonly Lock _gate = new();
    private decimal _minimum;
    private PriceBasis _basis;
    private bool _enabled;
    private bool _dryRun;
    private int? _maximum;
    private bool _maximumPending;

    /// <summary>The register's maximum, 65 535 tens of watts: the upper bound when the inverter's capacity is not set.</summary>
    public const int RegisterMaximumWatts = 655_350;

    /// <summary>The lowest maximum export power accepted.</summary>
    public const int MinimumMaximumWatts = 100;

    /// <param name="options">The first default of the two switches.</param>
    /// <param name="providers">Tells whether a grid price plugin is paired.</param>
    /// <param name="logger">Where changes are recorded.</param>
    /// <param name="file">Where a change is kept across restarts; null keeps it in memory only.</param>
    /// <param name="pv">
    /// The PV system, read when the maximum is set for the inverter's capacity, its upper bound; null bounds it
    /// by the register only.
    /// </param>
    /// <param name="tariff">
    /// The tariff, read for fixed export prices: with them export has a price without a plugin. Null asks only
    /// for a plugin.
    /// </param>
    public GridExportSettings(
        IOptions<GridExportOptions> options,
        IExternalProviders providers,
        ILogger<GridExportSettings> logger,
        ChargeSettingsFile? file = null,
        IOptionsMonitor<PvSystemOptions>? pv = null,
        ITariffEditor? tariff = null)
    {
        _providers = providers;
        _logger = logger;
        _file = file;
        _pv = pv;
        _tariff = tariff;

        var saved = file?.Saved;
        _enabled = saved?.GridExportEnabled ?? options.Value.Enabled;
        _dryRun = saved?.GridExportDryRun ?? options.Value.DryRun;
        _minimum = saved?.GridExportMinimumPricePerKwh ?? 0m;
        _basis = saved?.GridExportPriceBasis ?? PriceBasis.Final;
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
    }

    public bool Enabled
    {
        get { lock (_gate) { return _enabled; } }
    }

    public bool DryRun
    {
        get { lock (_gate) { return _dryRun; } }
    }

    public decimal MinimumPricePerKwh
    {
        get { lock (_gate) { return _minimum; } }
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
            // While export control is on Gleanvolt switches between 0 and the maximum: it is not changed under it.
            if (_enabled)
            {
                return GridExportCommandResult.RefusedWhileEnabled;
            }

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

    public PriceBasis PriceBasis
    {
        get { lock (_gate) { return _basis; } }
    }

    public GridExportCommandResult SetPriceBasis(PriceBasis basis, string source)
    {
        if (basis == PriceBasis.Spot && FixedExport)
        {
            return GridExportCommandResult.RefusedSpotBasisWithFixedExport;
        }

        lock (_gate)
        {
            _basis = basis;
            _file?.Update(saved => saved with { GridExportPriceBasis = basis });
        }

        _logger.LogInformation("Grid export price basis set to {Basis} by {Source}.", basis, source);
        return GridExportCommandResult.Accepted;
    }

    public bool FixedExport => _tariff?.Read() is { } tariff && IsFixedExport(tariff);

    /// <summary>Whether the tariff prices export itself: fixed prices, which have no spot price.</summary>
    public static bool IsFixedExport(TariffSettings tariff) =>
        !tariff.Selects(TariffProviderIds.None) && tariff.ExportPricing == GridPricing.Fixed;

    private bool HasExportPrice() => _tariff is null
        ? GridPriceFeed.IsConfigured(_providers)
        : GridPriceFeed.ExportPriceConfigured(_tariff.Read(), _providers);

    public GridExportCommandResult SetEnabled(bool on, string source)
    {
        lock (_gate)
        {
            // Export control on is price control, so switching it on needs an export price: a paired plugin, or
            // fixed export prices on the tariff. Switching off is always allowed, the way out once the price went
            // away; and "on" while already on changes nothing, so it is no error.
            if (on && !_enabled && !HasExportPrice())
            {
                return GridExportCommandResult.RefusedNoPriceFeed;
            }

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
}
