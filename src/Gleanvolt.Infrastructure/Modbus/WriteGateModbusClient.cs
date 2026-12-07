using Microsoft.Extensions.Logging;
using Gleanvolt.Modbus;

namespace Gleanvolt.Infrastructure.Modbus;

/// <summary>
/// Wraps an <see cref="IModbusClient"/> and lets a write through only while a rule allows it, asking the rule
/// at the moment of every write. Reads and connection handling pass straight through.
///
/// The inverter's client: the battery hold and grid export control write to it, and whether either may is
/// decided at runtime (grid export is switched on the Grid export tab). A refused write is logged, not sent,
/// and thrown as <see cref="ModbusWriteRefusedException"/>, so the caller sees a failed write rather than
/// recording a change that never happened. Usually a caller skips writes it may not make; a refusal here
/// most often means a switch changed between the caller's decision and its write.
/// </summary>
public sealed class WriteGateModbusClient : IModbusClient
{
    private readonly IModbusClient _inner;
    private readonly Func<bool> _mayWrite;
    private readonly ILogger<WriteGateModbusClient> _logger;

    /// <param name="inner">The client writes go to when allowed.</param>
    /// <param name="mayWrite">Asked at every write; true lets it through.</param>
    /// <param name="logger">Where a refused write is recorded.</param>
    public WriteGateModbusClient(IModbusClient inner, Func<bool> mayWrite, ILogger<WriteGateModbusClient> logger)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(mayWrite);
        ArgumentNullException.ThrowIfNull(logger);
        _inner = inner;
        _mayWrite = mayWrite;
        _logger = logger;
    }

    /// <summary>Whether a write made now would be sent.</summary>
    public bool MayWrite => _mayWrite();

    public bool IsConnected => _inner.IsConnected;

    public Task ConnectAsync(CancellationToken cancellationToken = default) =>
        _inner.ConnectAsync(cancellationToken);

    public Task<ushort[]> ReadHoldingRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
        _inner.ReadHoldingRegistersAsync(startAddress, numberOfPoints, cancellationToken);

    public Task<ushort[]> ReadInputRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
        _inner.ReadInputRegistersAsync(startAddress, numberOfPoints, cancellationToken);

    public Task WriteSingleRegisterAsync(ushort address, ushort value, CancellationToken cancellationToken = default)
    {
        if (_mayWrite())
        {
            return _inner.WriteSingleRegisterAsync(address, value, cancellationToken);
        }

        _logger.LogWarning(
            "Refused a write of {Value} to register {Address}: no feature that writes to the inverter is live at this moment (its setting may have just changed). Nothing was sent.",
            value, address);
        return Task.FromException(new ModbusWriteRefusedException(
            $"Writes to the inverter are off at this moment; the write to register {address} was not sent."));
    }

    public Task WriteMultipleRegistersAsync(ushort startAddress, ushort[] values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (_mayWrite())
        {
            return _inner.WriteMultipleRegistersAsync(startAddress, values, cancellationToken);
        }

        _logger.LogWarning(
            "Refused a write of {Count} register(s) starting at {Address}: no feature that writes to the inverter is live at this moment (its setting may have just changed). Nothing was sent.",
            values.Length, startAddress);
        return Task.FromException(new ModbusWriteRefusedException(
            $"Writes to the inverter are off at this moment; the write of {values.Length} register(s) at {startAddress} was not sent."));
    }

    /// <summary>Another unit on the same connection, behind the same rule.</summary>
    public IModbusClient ForUnit(byte unitId) => new WriteGateModbusClient(new UnitScope(_inner.ForUnit(unitId)), _mayWrite, _logger);

    public ValueTask DisposeAsync() => _inner.DisposeAsync();
}
