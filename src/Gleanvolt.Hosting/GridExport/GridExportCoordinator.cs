using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Devices;

namespace Gleanvolt.Hosting.GridExport;

/// <summary>
/// Applies grid export control once per poll, also while it is switched off: works out what export should be from
/// who controls it, moves the inverter's export limit towards it through the driver, and publishes the outcome as
/// <see cref="GridExportStatus"/>. The maximum export power is the inverter's limit: a saved one is written (and
/// waits while Gleanvolt holds export off), a different one read from the inverter with no save pending is adopted,
/// and when Gleanvolt stops controlling with export at 0 it is written back once. It is the only caller of the
/// driver's <see cref="IExportControl"/>, and is only called from the poll loop, because the driver does no locking
/// of its own.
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
        var maximum = _settings.MaximumExportWatts;
        var pending = _settings.MaximumPending;

        if (control is null)
        {
            return Publish(now, enabled, dryRun, supported, controller, minimum, null, GridExportReason.Released, null, null, null, null);
        }

        var controlling = enabled && controller != GridExportController.Inverter;
        decimal? price = null;
        ExportTarget target;
        GridExportReason why;
        if (!controlling)
        {
            // Not deciding export: a zero Gleanvolt set goes back to the maximum (Release, read only without one),
            // and a save is written whatever the limit reads.
            target = pending ? ExportTarget.Maximum : ExportTarget.Release;
            why = GridExportReason.Released;
        }
        else if (controller == GridExportController.Api)
        {
            if (_settings.ApiCommand is { } command)
            {
                target = command ? OnTarget(pending) : ExportTarget.Off;
                why = GridExportReason.ApiCommand;
            }
            else
            {
                // Kept as last set; a save is written only while export is known to be on, else it waits.
                target = pending && _lastExportOn == true ? ExportTarget.Maximum : ExportTarget.Unchanged;
                why = GridExportReason.KeptAsLastSet;
            }
        }
        else
        {
            var slots = await ReadSlotsAsync(now, cancellationToken);
            var decision = GridExportPriceRule.Decide(slots, now, minimum, _tariff.Currency);
            price = slots.FirstOrDefault(s => s.Start <= now && now < s.End)?.PricePerKwh;
            target = decision.ExportOn ? OnTarget(pending) : ExportTarget.Off;
            why = decision.Reason;
        }

        var state = await control.ApplyAsync(target, dryRun, maximum, now, cancellationToken);
        _settings.InverterAtZero = state.InverterAtZero;

        if (pending && !dryRun && state.LimitWatts is { } written && SameLimit(written, maximum))
        {
            // The limit is the saved maximum now (written, or there already): the save is done. A dry run only
            // simulates it, so the save stays pending until dry run is off; and a Save made during this poll is
            // not cleared by the value written before it.
            _settings.ClearPendingMaximum(written);
        }
        else if (!pending && state.ReadWatts is > 0 and var read && !SameLimit(read, maximum))
        {
            // A non-zero limit that is not the maximum, with no save pending: somebody set it in the SolaX app (or
            // it is the first reading). Taken from what was read, before an Off could write 0 over it.
            _settings.AdoptMaximum(read);
        }

        if (state.InverterAtZero && target == ExportTarget.On)
        {
            why = GridExportReason.InverterAtZero;
        }

        if (!controlling && control.HoldsExportOff)
        {
            // The zero Gleanvolt set is still there for real (dry run on, or the write back failed).
            why = GridExportReason.MayStillBeOff;
        }

        if (state.Error is not null)
        {
            _logger.LogWarning("Grid export {Target} could not be applied: {Error}", target, state.Error);
        }

        // Not controlling while disabled: whether export is on is the inverter's business, not reported.
        var exportOn = enabled ? state.ExportOn : null;
        return Publish(now, enabled, dryRun, supported, controller, minimum, exportOn, why, price, state.Error, state.RegisterWatts,
            dryRun ? state.LimitWatts : null);
    }

    // Export on: a pending save is written over whatever the limit reads; otherwise only a zero is raised.
    private static ExportTarget OnTarget(bool pending) => pending ? ExportTarget.Maximum : ExportTarget.On;

    // The register holds tens of watts: a maximum of 6 005 W reads back as 6 010 W and is the same limit.
    private static bool SameLimit(int watts, int? maximum) =>
        maximum is { } other && Raw(watts) == Raw(other);

    private static int Raw(int watts) => (int)Math.Round(watts / 10m, MidpointRounding.AwayFromZero);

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
        bool? exportOn, GridExportReason reason, decimal? price, string? error, int? inverterLimit, int? dryRunLimit)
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
            MaximumExportWatts: _settings.MaximumExportWatts,
            InverterLimitWatts: inverterLimit,
            DryRunLimitWatts: dryRunLimit);
        _holder.Set(status);
        return status;
    }
}
