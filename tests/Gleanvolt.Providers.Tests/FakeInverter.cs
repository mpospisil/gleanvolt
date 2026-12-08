using System.Collections.Concurrent;
using Gleanvolt.Providers.Client.Inverter;
using Gleanvolt.Providers.Contracts.Inverter;

namespace Gleanvolt.Providers.Tests;

/// <summary>An inverter for the SDK's tests: says what it was told, and reads as its properties say.</summary>
internal sealed class FakeInverter : IInverterSource
{
    private InverterDevice _device = new("fake", "Fake X1", "Roof", "192.168.2.10", 502, 1);
    private int _quiet;
    private InverterDevice? _changeDuringHello;

    public InverterFeatures Features { get; set; } = new(HasBatteryHold: true, HasPhaseOutput: true, HasExportControl: true);

    public InverterDevice Device
    {
        get
        {
            var device = _device;

            // The owner changes the device just as the hello is built: before Gleanvolt has welcomed the plugin.
            if (Interlocked.Exchange(ref _changeDuringHello, null) is { } changed)
            {
                Change(changed);
            }

            return device;
        }
    }

    /// <summary>A device the owner switches to right after the first hello reads the device.</summary>
    public InverterDevice? ChangeDuringHello
    {
        get => _changeDuringHello;
        set => _changeDuringHello = value;
    }

    public event Action? DeviceChanged;

    public double SocPercent { get; set; } = 63;

    public TimeSpan Age { get; set; }

    public string? RefuseCommands { get; set; }

    public ConcurrentQueue<string> Commands { get; } = new();

    /// <summary>When set, a hold waits for it after saying it arrived: a command still in hand.</summary>
    public Task? HoldGate { get; set; }

    public int QuietCalls => Volatile.Read(ref _quiet);

    public void Change(InverterDevice device)
    {
        _device = device;
        DeviceChanged?.Invoke();
    }

    public Task<InverterReading> ReadAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new InverterReading(DateTimeOffset.UtcNow - Age, 4200, -1500, -800, SocPercent, new PhasePower(1400, 1400, 1400)));

    public async Task<InverterHoldResult> SetBatteryHoldAsync(InverterHoldCommand command, CancellationToken cancellationToken)
    {
        Commands.Enqueue($"hold={command.Hold} dryRun={command.DryRun}");
        if (HoldGate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        if (RefuseCommands is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }

        return new InverterHoldResult(command.Id, null, command.Hold, command.ActivePowerTargetWatts, DateTimeOffset.UtcNow, Wrote: !command.DryRun);
    }

    public Task<InverterExportResult> SetExportAsync(InverterExportCommand command, CancellationToken cancellationToken)
    {
        Commands.Enqueue($"export={command.Target} max={command.MaximumWatts} dryRun={command.DryRun}");
        if (RefuseCommands is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }

        var on = command.Target != InverterExportTarget.Off;
        return Task.FromResult(new InverterExportResult(command.Id, on, Wrote: !command.DryRun, InverterAtZero: false, Error: null,
            LimitWatts: on ? command.MaximumWatts : 0, HoldsExportOff: !on));
    }

    /// <summary>How many of the next failsafe calls fail, the way a busy dongle refuses the write.</summary>
    public int FailQuiet { get; set; }

    public Task GleanvoltWentQuietAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _quiet);
        if (FailQuiet > 0)
        {
            FailQuiet--;
            throw new IOException("The inverter did not answer.");
        }

        return Task.CompletedTask;
    }
}
