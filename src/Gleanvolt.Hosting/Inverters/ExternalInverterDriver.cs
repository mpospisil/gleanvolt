using Gleanvolt.Devices;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Providers.Contracts.Inverter;
using Microsoft.Extensions.Options;
using DeviceReading = Gleanvolt.Devices.InverterReading;

namespace Gleanvolt.Hosting.Inverters;

/// <summary>
/// The inverter behind a plugin, as the control loop sees every inverter: <see cref="IInverterDriver"/>. Readings
/// and commands go through <see cref="ExternalInverterLink"/>. The hold and export control always exist, because
/// they are taken once at start, before any plugin has said what it can do; a plugin without the feature is never
/// sent the command.
/// </summary>
public sealed class ExternalInverterDriver : IInverterDriver
{
    private readonly ExternalInverterLink _link;
    private readonly ExternalBatteryHold _hold;
    private readonly ExternalExportControl _export;

    public ExternalInverterDriver(ExternalInverterLink link, IOptions<BatteryHoldOptions> hold, ILogger<ExternalInverterDriver> logger)
    {
        _link = link;
        _hold = new ExternalBatteryHold(link, hold.Value.DryRun, logger);
        _export = new ExternalExportControl(link);
    }

    /// <summary>The attached, or last, plugin's features; none before any plugin has said hello.</summary>
    public InverterCapabilities Capabilities => _link.Features is { } features
        ? new InverterCapabilities(features.HasBatteryHold, features.HasPhaseOutput, features.HasExportControl)
        : new InverterCapabilities(HasBatteryHold: false, HasPhaseOutput: false, HasExportControl: false);

    /// <summary>Whether a plugin has said what it can do; until then <see cref="Capabilities"/> says nothing about the inverter.</summary>
    public bool CapabilitiesKnown => _link.Features is not null;

    public IBatteryDischargeControl? BatteryHold => _hold;

    public IExportControl? ExportControl => _export;

    public async Task<DeviceReading> ReadAsync(CancellationToken cancellationToken = default)
    {
        var reading = await _link.ReadAsync(cancellationToken).ConfigureAwait(false);
        _export.Read(reading.HoldsExportOff);

        return new DeviceReading(
            reading.PvWatts,
            reading.GridWatts,
            reading.BatteryWatts,
            reading.BatterySocPercent,
            reading.OutputPerPhase is { } phases ? new PhaseWatts(phases.L1, phases.L2, phases.L3) : null);
    }

    /// <summary>Recognised when a plugin is attached; the reading is its state of charge.</summary>
    public async Task<InverterProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        if (!_link.IsAttached)
        {
            return new InverterProbeResult(Recognised: false, 0);
        }

        var reading = await _link.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new InverterProbeResult(Recognised: true, reading.BatterySocPercent);
    }

    private sealed class ExternalBatteryHold(ExternalInverterLink link, bool dryRun, ILogger logger) : IBatteryDischargeControl
    {
        public async Task<BatteryHoldState> ApplyAsync(
            bool hold, double activePowerTargetWatts, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            if (link.Features is { HasBatteryHold: false })
            {
                return new BatteryHoldState(Held: false, null, null, Wrote: false);
            }

            var result = await link.SetBatteryHoldAsync(
                hold, activePowerTargetWatts, dryRun, hold ? "battery hold" : "battery hold released", cancellationToken).ConfigureAwait(false);

            if (result.Error is { } error)
            {
                throw new InvalidOperationException($"The inverter plugin could not {(hold ? "hold" : "release")} the battery: {error}");
            }

            return new BatteryHoldState(result.Held, result.ActivePowerTargetWatts, result.ArmedAt, result.Wrote);
        }

        // The plugin's own failsafe covers a Gleanvolt that dies; a clean stop says so at once.
        public async Task ReleaseOnShutdownAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                if (link.Features is not { HasBatteryHold: false })
                {
                    await link.SetBatteryHoldAsync(false, 0, dryRun, "Gleanvolt is stopping", cancellationToken).ConfigureAwait(false);
                }
            }
            catch (InverterNotConnectedException)
            {
                // Nothing to tell: the plugin's failsafe releases what it holds.
            }
            catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
            {
                logger.LogWarning("Could not release the battery hold on stopping ({Reason}); the plugin's failsafe will.", ex.Message);
            }
        }
    }

    private sealed class ExternalExportControl(ExternalInverterLink link) : IExportControl
    {
        private volatile bool _holdsExportOff;

        public bool HoldsExportOff => _holdsExportOff;

        public async Task<ExportControlState> ApplyAsync(
            ExportTarget target, bool dryRun, int? maximumWatts, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            if (link.Features is { HasExportControl: false })
            {
                return new ExportControlState(null, Wrote: false, InverterAtZero: false, "The inverter plugin can't control export.");
            }

            var result = await link.SetExportAsync(Target(target), maximumWatts, dryRun, $"grid export {target}", cancellationToken)
                .ConfigureAwait(false);

            if (result.Error is null)
            {
                _holdsExportOff = result.HoldsExportOff;
            }

            return new ExportControlState(
                result.ExportOn, result.Wrote, result.InverterAtZero, result.Error, result.LimitWatts, result.ReadWatts, result.RegisterWatts);
        }

        internal void Read(bool holdsExportOff) => _holdsExportOff = holdsExportOff;

        private static InverterExportTarget Target(ExportTarget target) => target switch
        {
            ExportTarget.Unchanged => InverterExportTarget.Unchanged,
            ExportTarget.On => InverterExportTarget.On,
            ExportTarget.Off => InverterExportTarget.Off,
            ExportTarget.Release => InverterExportTarget.Release,
            ExportTarget.Maximum => InverterExportTarget.Maximum,
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "An export target the contract doesn't know."),
        };
    }
}
