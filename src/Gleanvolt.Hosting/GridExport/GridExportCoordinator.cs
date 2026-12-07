using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Devices;

namespace Gleanvolt.Hosting.GridExport;

/// <summary>
/// Applies grid export control once per poll: works out what export should be from who controls it, moves the
/// inverter's export setting towards it through the driver (with the owner's maximum export power when export is
/// on), takes the default maximum from the inverter's own limit the first time it can, and publishes the outcome as
/// <see cref="GridExportStatus"/>. It is the only caller of the driver's <see cref="IExportControl"/>, and is only
/// called from the poll loop, because the driver does no locking of its own.
/// </summary>
public sealed class GridExportCoordinator
{
    private readonly IInverterDriver _driver;
    private readonly GridExportSettings _settings;
    private readonly IExportPriceStore _prices;
    private readonly ITariffEditor _tariff;
    private readonly IExternalProviders _providers;
    private readonly GridExportStatusHolder _holder;
    private readonly ILogger<GridExportCoordinator> _logger;
    private bool? _lastExportOn;
    private DateTimeOffset? _since;

    public GridExportCoordinator(
        IInverterDriver driver,
        GridExportSettings settings,
        IExportPriceStore prices,
        ITariffEditor tariff,
        IExternalProviders providers,
        GridExportStatusHolder holder,
        ILogger<GridExportCoordinator> logger)
    {
        _driver = driver;
        _settings = settings;
        _prices = prices;
        _tariff = tariff;
        _providers = providers;
        _holder = holder;
        _logger = logger;
    }

    /// <summary>One line for the startup log: whether it is on, whether it writes, and whether the inverter can.</summary>
    public string StartupSummary()
    {
        var supported = _driver.Capabilities.HasExportControl && _driver.ExportControl is not null;
        var support = supported ? "the inverter supports it" : "the inverter does not support it";
        if (!_settings.Enabled)
        {
            return $"disabled ({support})";
        }

        return _settings.DryRun
            ? $"enabled, dry run — no writes ({support})"
            : $"enabled, live — writing to the inverter ({support})";
    }

    /// <summary>One poll's worth: decide, apply, publish. Returns what was published.</summary>
    public async Task<GridExportStatus> ApplyAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var control = _driver.ExportControl;
        var supported = _driver.Capabilities.HasExportControl && control is not null;
        var controller = _settings.Controller;
        var minimum = _settings.MinimumPricePerKwh;

        // Read once per poll, so the decision, the call and the status agree even if somebody switches them meanwhile.
        var enabled = _settings.Enabled;
        var dryRun = _settings.DryRun;

        if (!enabled || control is null)
        {
            // Nothing is written. If an earlier run left export switched off, say so: it stays off until
            // somebody turns the feature on and hands the setting back.
            var reason = control is { HoldsOriginal: true } ? GridExportReason.MayStillBeOff : GridExportReason.Released;
            return Publish(now, enabled, dryRun, supported, controller, minimum, null, reason, null, null);
        }

        decimal? price = null;
        ExportTarget target;
        GridExportReason why;
        switch (controller)
        {
            case GridExportController.Inverter:
                target = ExportTarget.Original;
                why = GridExportReason.Released;
                break;
            case GridExportController.Api:
                if (_settings.ApiCommand is { } command)
                {
                    target = command ? ExportTarget.On : ExportTarget.Off;
                    why = GridExportReason.ApiCommand;
                }
                else
                {
                    target = ExportTarget.Unchanged;
                    why = GridExportReason.KeptAsLastSet;
                }

                break;
            default:
                var slots = await ReadSlotsAsync(now, cancellationToken);
                var decision = GridExportPriceRule.Decide(slots, now, minimum, _tariff.Currency);
                price = slots.FirstOrDefault(s => s.Start <= now && now < s.End)?.PricePerKwh;
                target = decision.ExportOn ? ExportTarget.On : ExportTarget.Off;
                why = decision.Reason;
                break;
        }

        var maximum = target == ExportTarget.On ? _settings.MaximumExportWatts : null;
        var state = await control.ApplyAsync(target, dryRun, maximum, now, cancellationToken);
        _settings.InverterAtZero = state.InverterAtZero;

        // The default maximum is the inverter's own limit: the original held, else what it reads. A zero is
        // nobody's maximum, so it seeds nothing. Never over a value already set.
        if ((state.OriginalWatts ?? (state.LimitWatts > 0 ? state.LimitWatts : null)) is { } seed)
        {
            _settings.SeedMaximum(seed);
        }

        if (state.InverterAtZero && target == ExportTarget.On)
        {
            why = GridExportReason.InverterAtZero;
        }

        if (state.Error is not null)
        {
            _logger.LogWarning("Grid export {Target} could not be applied: {Error}", target, state.Error);
        }

        return Publish(now, enabled, dryRun, supported, controller, minimum, state.ExportOn, why, price, state.Error);
    }

    private async Task<IReadOnlyList<Gleanvolt.Core.Models.ExportPrice>> ReadSlotsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            return await _prices.GetSlotsAsync(now, now + TimeSpan.FromMinutes(1), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "The export prices could not be read; export is treated as having no price.");
            return [];
        }
    }

    private GridExportStatus Publish(
        DateTimeOffset now, bool enabled, bool dryRun, bool supported, GridExportController controller, decimal minimum,
        bool? exportOn, GridExportReason reason, decimal? price, string? error)
    {
        if (exportOn != _lastExportOn)
        {
            _lastExportOn = exportOn;
            _since = exportOn is null ? null : now;
        }

        var status = new GridExportStatus(
            Enabled: enabled,
            Supported: supported,
            DryRun: dryRun,
            PriceFeedConfigured: ExportPriceFeed.IsConfigured(_providers),
            Controller: controller,
            ExportOn: exportOn,
            Reason: reason,
            PricePerKwh: price,
            MinimumPricePerKwh: minimum,
            Currency: _tariff.Currency,
            Since: _since,
            LastWriteError: error,
            Timestamp: now,
            MaximumExportWatts: _settings.MaximumExportWatts);
        _holder.Set(status);
        return status;
    }
}
