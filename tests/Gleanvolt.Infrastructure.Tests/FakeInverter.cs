using Gleanvolt.Devices;

namespace Gleanvolt.Infrastructure.Tests;

/// <summary>An inverter as its plugin reports it: one reading, or a failure.</summary>
internal sealed class FakeInverter(InverterReading? reading = null) : IInverterDriver
{
    public InverterReading Reading { get; set; } = reading ?? new InverterReading(0, 0, 0, 0, null);

    /// <summary>What a read throws; null reads <see cref="Reading"/>.</summary>
    public Exception? Failure { get; set; }

    public InverterCapabilities Capabilities => new(HasBatteryHold: false, HasPhaseOutput: true, HasExportControl: false);

    public IBatteryDischargeControl? BatteryHold => null;

    public IExportControl? ExportControl => null;

    public Task<InverterReading> ReadAsync(CancellationToken cancellationToken = default) =>
        Failure is { } failure ? Task.FromException<InverterReading>(failure) : Task.FromResult(Reading);

    public Task<InverterProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new InverterProbeResult(Failure is null, Reading.BatterySocPercent));
}
