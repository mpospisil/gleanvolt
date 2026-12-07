using Microsoft.Extensions.Logging;
using Gleanvolt.Modbus;

namespace Gleanvolt.Infrastructure.Modbus;

/// <summary>
/// Wraps an <see cref="IModbusClient"/> and lets a write through only while a rule allows it, asking the rule
/// at the moment of every write. Reads and connection handling pass straight through.
///
/// The inverter's client: the battery hold and grid export control write to it, and whether either may is
/// decided at runtime (grid export is switched on the Grid export tab). A refused write is logged and not
/// sent, as <see cref="ReadOnlyModbusClient"/> does: callers are expected to skip writes they may not make,
/// so a refusal here means a caller missed its guard.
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
            "Writes are off: suppressed a write of {Value} to register {Address}. Nothing was sent to the device, but a caller should have skipped this write.",
            value, address);
        return Task.CompletedTask;
    }

    public Task WriteMultipleRegistersAsync(ushort startAddress, ushort[] values, CancellationToken cancellationToken = default)
    {
        if (_mayWrite())
        {
            return _inner.WriteMultipleRegistersAsync(startAddress, values, cancellationToken);
        }

        _logger.LogWarning(
            "Writes are off: suppressed a write of {Count} register(s) starting at {Address}. Nothing was sent to the device, but a caller should have skipped this write.",
            values.Length, startAddress);
        return Task.CompletedTask;
    }

    /// <summary>Another unit on the same connection, behind the same rule.</summary>
    public IModbusClient ForUnit(byte unitId) => new WriteGateModbusClient(new UnitScope(_inner.ForUnit(unitId)), _mayWrite, _logger);

    public ValueTask DisposeAsync() => _inner.DisposeAsync();

    // A unit view's disposal must not reach the shared connection; the view's own is a no-op on the real
    // client, but this does not rely on it.
    private sealed class UnitScope(IModbusClient view) : IModbusClient
    {
        public bool IsConnected => view.IsConnected;
        public Task ConnectAsync(CancellationToken cancellationToken = default) => view.ConnectAsync(cancellationToken);
        public Task<ushort[]> ReadHoldingRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            view.ReadHoldingRegistersAsync(startAddress, numberOfPoints, cancellationToken);
        public Task<ushort[]> ReadInputRegistersAsync(ushort startAddress, ushort numberOfPoints, CancellationToken cancellationToken = default) =>
            view.ReadInputRegistersAsync(startAddress, numberOfPoints, cancellationToken);
        public Task WriteSingleRegisterAsync(ushort address, ushort value, CancellationToken cancellationToken = default) =>
            view.WriteSingleRegisterAsync(address, value, cancellationToken);
        public Task WriteMultipleRegistersAsync(ushort startAddress, ushort[] values, CancellationToken cancellationToken = default) =>
            view.WriteMultipleRegistersAsync(startAddress, values, cancellationToken);
        public IModbusClient ForUnit(byte unitId) => view.ForUnit(unitId);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
