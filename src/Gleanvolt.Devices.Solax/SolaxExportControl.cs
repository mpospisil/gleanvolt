using System.Globalization;
using Microsoft.Extensions.Logging;
using Gleanvolt.Modbus;

namespace Gleanvolt.Devices.Solax;

/// <summary>
/// SolaX grid export control: the export control user limit, read at
/// <see cref="InverterRegisterMap.ExportLimitRead"/> and written at
/// <see cref="InverterRegisterMap.ExportLimitWrite"/>. The raw value is in tens of watts (750 = 7.5 kW); it
/// is stored and written as it is read, never scaled. Writing 0 switches export off.
///
/// <list type="bullet">
/// <item>The original is stored (<see cref="IDriverStateStore"/>) <i>before</i> 0 is written; a store that
/// fails means no write. 0 is never stored as the original.</item>
/// <item>A non-zero reading that differs from the stored original (someone changed the cap) replaces it.</item>
/// <item>Switching off again is spaced; switching on never is.</item>
/// <item>Dry-run, decided per call, logs the write and keeps the would-be state in memory. It reads an
/// original a live run stored, but never writes or forgets it. A call whose dry run differs from the last
/// call's drops that simulated state and starts fresh from the inverter and the store.</item>
/// </list>
/// </summary>
public sealed class SolaxExportControl : IExportControl
{
    /// <summary>The state key the original export limit is kept under.</summary>
    public const string OriginalKey = "solax:exportLimitOriginal";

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
        ExportTarget target, bool dryRun, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (dryRun != _dryRun)
        {
            // Dry run switched since the last call: what it simulated no longer applies either way.
            _dryRun = dryRun;
            _dryOriginal = null;
            _dryLimit = null;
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
            return new ExportControlState(null, false, false, $"The export limit could not be read: {ex.Message}");
        }

        var error = AdoptChangedCap(reading);
        if (error is not null)
        {
            // The stored original is stale and could not be replaced: writing it back (or 0 over a cap whose
            // original is lost) would overwrite the owner's new cap. Write nothing this call.
            return new ExportControlState(reading > 0, false, false, error);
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
                        return new ExportControlState(reading > 0, false, false, $"The original export limit could not be stored, so export was left as it is: {ex.Message}");
                    }
                }

                write = 0;
                break;

            case ExportTarget.On:
                if (original is { } restore)
                {
                    write = reading != restore ? restore : null;
                }
                else if (reading == 0)
                {
                    atZero = true;
                    _logger.LogWarning(
                        "Export was asked for, but the SolaX export limit reads 0 and no original is stored: it was set by someone else. Leaving it alone.");
                }

                break;

            case ExportTarget.Original when original is { } stored:
                write = reading != stored ? stored : null;
                if (write is null && TryForget("The export setting is back to the original") is { } notForgotten)
                {
                    return new ExportControlState(reading > 0, false, false, notForgotten);
                }

                break;
        }

        if (write is not { } value)
        {
            return new ExportControlState(reading > 0, false, atZero, error);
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

            return new ExportControlState(reading > 0, false, false, $"The export limit could not be written: {ex.Message}");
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

        return new ExportControlState(value > 0, true, false, error);
    }

    // Someone changed a cap that was not zero: that is the setting to give back, not the one stored.
    private string? AdoptChangedCap(ushort reading)
    {
        if (reading == 0 || Original() is not { } stored || stored == reading)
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

    private ushort? Stored() =>
        ushort.TryParse(_state.Get(OriginalKey), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value != 0
            ? value
            : null;

    private void SetOriginal(ushort value)
    {
        if (_dryRun)
        {
            _dryOriginal = value;
            return;
        }

        _state.Set(OriginalKey, value.ToString(CultureInfo.InvariantCulture));
    }

    // Forgets the stored original; a store that fails is reported, never thrown, so ApplyAsync does not throw.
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
            _dryForgotten = true;
            return;
        }

        _state.Set(OriginalKey, null);
    }
}
