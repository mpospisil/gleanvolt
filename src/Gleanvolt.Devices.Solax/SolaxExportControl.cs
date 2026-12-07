using System.Globalization;
using Microsoft.Extensions.Logging;
using Gleanvolt.Modbus;

namespace Gleanvolt.Devices.Solax;

/// <summary>
/// SolaX grid export control: the export control user limit, read at
/// <see cref="InverterRegisterMap.ExportLimitRead"/> and written at
/// <see cref="InverterRegisterMap.ExportLimitWrite"/>. The raw value is in tens of watts (750 = 7.5 kW); it
/// is stored and written as it is read, never scaled. Writing 0 switches export off; switching it on writes the
/// maximum asked for (watts / 10, rounded), or, with none, the original back.
///
/// <list type="bullet">
/// <item>The original is stored (<see cref="IDriverStateStore"/>) <i>before</i> the first write, 0 or a
/// maximum; a store that fails means no write. 0 is never stored as the original.</item>
/// <item>The last non-zero value written is stored too (<see cref="WrittenKey"/>), before the write, so that
/// reading it back, even after a restart, is known as Gleanvolt's own and not a cap somebody changed.</item>
/// <item>A non-zero reading that differs from the stored original, from the last value written and from the
/// maximum asked for (someone changed the cap) replaces the original.</item>
/// <item>Handing back writes the original, not the maximum, and forgets both stored values.</item>
/// <item>Switching off again is spaced; switching on never is.</item>
/// <item>Dry-run, decided per call, logs the write and keeps the would-be state in memory. It reads an
/// original (and last written value) a live run stored, but never writes or forgets them. A call whose dry run
/// differs from the last call's drops that simulated state and starts fresh from the inverter and the store.</item>
/// </list>
/// </summary>
public sealed class SolaxExportControl : IExportControl
{
    /// <summary>The state key the original export limit is kept under.</summary>
    public const string OriginalKey = "solax:exportLimitOriginal";

    /// <summary>The state key the last non-zero export limit Gleanvolt wrote is kept under.</summary>
    public const string WrittenKey = "solax:exportLimitWritten";

    private readonly IModbusClient _client;
    private readonly IDriverStateStore _state;
    private readonly ILogger _logger;
    private readonly TimeSpan _offSpacing;

    // Real writes only: a simulated write keeps its own time in the dry-run state below.
    private DateTimeOffset? _lastWriteAt;

    // The last call's dry run: a call that differs drops the simulated state below.
    private bool _dryRun;

    // Dry-run stores and writes nothing, so what it would have is kept here. It reports the would-be state:
    // after the first simulated write the limit is read from here, not from the real register, so it stops
    // following the inverter (a cap changed by someone else is not seen until dry-run is turned off). An
    // original a live run stored is read, never changed: a simulated hand-back only stops seeing it.
    private ushort? _dryOriginal;
    private ushort? _dryLimit;
    private ushort? _dryWritten;
    private bool _dryForgotten;
    private DateTimeOffset? _dryLastWriteAt;

    public SolaxExportControl(IModbusClient client, IDriverStateStore state, ILogger logger, TimeSpan offSpacing)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(logger);
        _client = client;
        _state = state;
        _logger = logger;
        _offSpacing = offSpacing;
    }

    // The persisted original only: a dry run's simulated switch-off or hand-back never changes it.
    public bool HoldsOriginal => Stored() is not null;

    public async Task<ExportControlState> ApplyAsync(
        ExportTarget target, bool dryRun, int? maximumWatts, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        // Raw is tens of watts; the settings keep the maximum in range, this only keeps it a register value.
        ushort? maximum = maximumWatts is { } watts
            ? (ushort)Math.Clamp((int)Math.Round(watts / 10m, MidpointRounding.AwayFromZero), 1, ushort.MaxValue)
            : null;

        if (dryRun != _dryRun)
        {
            // Dry run switched since the last call: what it simulated no longer applies either way.
            _dryRun = dryRun;
            _dryOriginal = null;
            _dryLimit = null;
            _dryWritten = null;
            _dryForgotten = false;
            _dryLastWriteAt = null;
        }

        ushort reading;
        try
        {
            reading = await ReadLimitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return State(null, false, false, $"The export limit could not be read: {ex.Message}", null);
        }

        var error = AdoptChangedCap(reading, maximum);
        if (error is not null)
        {
            // The stored original is stale and could not be replaced: writing it back (or 0 over a cap whose
            // original is lost) would overwrite the owner's new cap. Write nothing this call.
            return State(reading > 0, false, false, error, reading);
        }

        var storedNow = false;

        var original = Original();
        ushort? write = null;
        var atZero = false;

        switch (target)
        {
            case ExportTarget.Off when reading > 0:
                if ((_dryRun ? _dryLastWriteAt : _lastWriteAt) is { } last && now - last < _offSpacing)
                {
                    _logger.LogDebug("SolaX export control: not switching export off within {Spacing} of the last write.", _offSpacing);
                    break;
                }

                if (original is null)
                {
                    try
                    {
                        // Stored first: if it cannot be kept, 0 is not written.
                        SetOriginal(reading);
                        storedNow = true;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        return State(reading > 0, false, false, $"The original export limit could not be stored, so export was left as it is: {ex.Message}", reading);
                    }
                }

                write = 0;
                break;

            case ExportTarget.On:
                if (original is null && reading == 0)
                {
                    // Even with a maximum: the zero is somebody else's, so it is left to them.
                    atZero = true;
                    _logger.LogWarning(
                        "Export was asked for, but the SolaX export limit reads 0 and no original is stored: it was set by someone else. Leaving it alone.");
                    break;
                }

                if ((maximum ?? original) is not { } desired || reading == desired)
                {
                    break;
                }

                if (original is null)
                {
                    try
                    {
                        // The inverter's own limit, stored before Gleanvolt's maximum replaces it.
                        SetOriginal(reading);
                        storedNow = true;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        return State(reading > 0, false, false, $"The original export limit could not be stored, so export was left as it is: {ex.Message}", reading);
                    }
                }

                write = desired;
                break;

            case ExportTarget.Original when original is { } stored:
                write = reading != stored ? stored : null;
                if (write is null && TryForget("The export setting is back to the original") is { } notForgotten)
                {
                    return State(reading > 0, false, false, notForgotten, reading);
                }

                break;
        }

        if (write is not { } value)
        {
            return State(reading > 0, false, atZero, error, reading);
        }

        if (value > 0 && target != ExportTarget.Original)
        {
            try
            {
                // Stored first, like the original: a value written but not known as Gleanvolt's own would be
                // read back next poll as a cap somebody changed.
                SetWritten(value);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (storedNow)
                {
                    TryForget("The export limit was not written");
                }

                return State(reading > 0, false, false, $"The export limit to be written could not be stored, so export was left as it is: {ex.Message}", reading);
            }
        }

        try
        {
            await WriteLimitAsync(reading, value, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (storedNow)
            {
                // Stored only for this write, which did not happen: nothing was changed, so nothing to give back.
                TryForget("The export limit could not be written");
            }

            return State(reading > 0, false, false, $"The export limit could not be written: {ex.Message}", reading);
        }

        if (_dryRun)
        {
            _dryLastWriteAt = now;
        }
        else
        {
            _lastWriteAt = now;
        }

        if (target == ExportTarget.Original)
        {
            error = TryForget("The original export setting was written back") ?? error;
        }

        return State(value > 0, true, false, error, value);
    }

    // The outcome, with the limit and the original it holds in watts.
    private ExportControlState State(bool? exportOn, bool wrote, bool atZero, string? error, ushort? limit) =>
        new(exportOn, wrote, atZero, error, limit * 10, Original() * 10);

    // Someone changed a cap that was not zero: that is the setting to give back, not the one stored. A reading
    // of the value Gleanvolt last wrote, or of the maximum asked for now, is Gleanvolt's own, not a change.
    private string? AdoptChangedCap(ushort reading, ushort? maximum)
    {
        if (reading == 0 || Original() is not { } stored || stored == reading || reading == Written() || reading == maximum)
        {
            return null;
        }

        _logger.LogInformation(
            "The SolaX export limit now reads {Reading} (x10 W), not the stored original {Stored}: keeping {Reading} as the original.",
            reading, stored, reading);
        try
        {
            SetOriginal(reading);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return $"The changed export limit could not be stored: {ex.Message}";
        }
    }

    private async Task<ushort> ReadLimitAsync(CancellationToken cancellationToken)
    {
        if (_dryLimit is { } would)
        {
            return would;
        }

        var registers = await _client.ReadHoldingRegistersAsync(InverterRegisterMap.ExportLimitRead, 1, cancellationToken).ConfigureAwait(false);
        return registers[0];
    }

    private async Task WriteLimitAsync(ushort reading, ushort value, CancellationToken cancellationToken)
    {
        if (_dryRun)
        {
            _logger.LogInformation("[DRY RUN] would write the SolaX export limit: {From} -> {To} (x10 W).", reading, value);
            _dryLimit = value;
            return;
        }

        _logger.LogInformation("Writing the SolaX export limit: {From} -> {To} (x10 W).", reading, value);
        await _client.WriteSingleRegisterAsync(InverterRegisterMap.ExportLimitWrite, value, cancellationToken).ConfigureAwait(false);
    }

    private ushort? Original() =>
        _dryRun
            ? _dryOriginal ?? (_dryForgotten ? null : Stored())
            : Stored();

    private ushort? Stored() => Read(OriginalKey);

    private ushort? Written() =>
        _dryRun
            ? _dryWritten ?? (_dryForgotten ? null : Read(WrittenKey))
            : Read(WrittenKey);

    private ushort? Read(string key) =>
        ushort.TryParse(_state.Get(key), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value != 0
            ? value
            : null;

    private void SetWritten(ushort value)
    {
        if (_dryRun)
        {
            _dryWritten = value;
            return;
        }

        _state.Set(WrittenKey, value.ToString(CultureInfo.InvariantCulture));
    }

    private void SetOriginal(ushort value)
    {
        if (_dryRun)
        {
            _dryOriginal = value;
            return;
        }

        _state.Set(OriginalKey, value.ToString(CultureInfo.InvariantCulture));
    }

    // Forgets the stored original and the last value written; a store that fails is reported, never thrown, so
    // ApplyAsync does not throw.
    private string? TryForget(string what)
    {
        try
        {
            Forget();
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "{What}, but the stored original export limit could not be forgotten.", what);
            return $"{what}, but the stored original export limit could not be forgotten: {ex.Message}";
        }
    }

    private void Forget()
    {
        if (_dryRun)
        {
            _dryOriginal = null;
            _dryWritten = null;
            _dryForgotten = true;
            return;
        }

        _state.Set(OriginalKey, null);
        _state.Set(WrittenKey, null);
    }
}
