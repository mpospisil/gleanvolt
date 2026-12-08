using Gleanvolt.Modbus;

namespace Gleanvolt.Infrastructure.Modbus;

/// <summary>
/// Another unit's view of a shared connection, as a wrapping client hands it out from <c>ForUnit</c>. Everything
/// passes through except disposal: a unit view's disposal must not reach the shared connection. The view's own
/// is a no-op on the real client, but this does not rely on it.
/// </summary>
internal sealed class UnitScope(IModbusClient view) : IModbusClient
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
