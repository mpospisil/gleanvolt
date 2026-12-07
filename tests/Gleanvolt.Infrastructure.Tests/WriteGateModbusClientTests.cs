using Microsoft.Extensions.Logging.Abstractions;
using Gleanvolt.Infrastructure.Modbus;
using Gleanvolt.Modbus;
using Gleanvolt.Modbus.Tests;

namespace Gleanvolt.Infrastructure.Tests;

/// <summary>The inverter's write gate: the rule is asked on every write, reads never wait on it.</summary>
public class WriteGateModbusClientTests
{
    private static WriteGateModbusClient Gate(IModbusClient inner, Func<bool> mayWrite) =>
        new(inner, mayWrite, NullLogger<WriteGateModbusClient>.Instance);

    [Fact]
    public async Task Writes_are_refused_with_an_exception_while_the_rule_refuses()
    {
        var inner = new FakeModbusClient();
        var gate = Gate(inner, () => false);

        // Thrown, not swallowed: the caller must see a failed write, not record one that never happened.
        await Assert.ThrowsAsync<ModbusWriteRefusedException>(() => gate.WriteSingleRegisterAsync(0x42, 0));
        await Assert.ThrowsAsync<ModbusWriteRefusedException>(() => gate.WriteMultipleRegistersAsync(0x42, [1, 2]));

        Assert.Empty(inner.Writes);
        Assert.False(gate.MayWrite);
    }

    [Fact]
    public async Task Writes_go_through_while_the_rule_allows()
    {
        var inner = new FakeModbusClient();
        var gate = Gate(inner, () => true);

        await gate.WriteSingleRegisterAsync(0x42, 7);

        Assert.Equal([((ushort)0x42, (ushort)7)], inner.Writes);
        Assert.True(gate.MayWrite);
    }

    [Fact]
    public async Task The_rule_is_asked_at_every_write()
    {
        var inner = new FakeModbusClient();
        var open = false;
        var gate = Gate(inner, () => open);

        await Assert.ThrowsAsync<ModbusWriteRefusedException>(() => gate.WriteSingleRegisterAsync(0x42, 1));
        open = true;
        await gate.WriteSingleRegisterAsync(0x42, 2);
        open = false;
        await Assert.ThrowsAsync<ModbusWriteRefusedException>(() => gate.WriteSingleRegisterAsync(0x42, 3));

        Assert.Equal([((ushort)0x42, (ushort)2)], inner.Writes);
    }

    [Fact]
    public async Task Reads_and_connect_pass_through_whatever_the_rule()
    {
        var inner = new FakeModbusClient();
        inner.SetHolding(0xB6, 5000);
        var gate = Gate(inner, () => throw new InvalidOperationException("a read must not ask the rule"));

        await gate.ConnectAsync();

        Assert.True(gate.IsConnected);
        Assert.Equal(5000, (await gate.ReadHoldingRegistersAsync(0xB6, 1))[0]);
    }

    [Fact]
    public async Task Gate_keeps_its_rule_for_another_unit()
    {
        await using var server = new FakeModbusTcpServer();
        await using var tcp = new ModbusTcpClient(new ModbusEndpoint("127.0.0.1")
        {
            Port = server.Port, UnitId = 1, MinRequestInterval = TimeSpan.Zero,
        });
        var open = false;
        var unit = Gate(tcp, () => open).ForUnit(0);

        await unit.ReadHoldingRegistersAsync(31657, 2);
        await Assert.ThrowsAsync<ModbusWriteRefusedException>(() => unit.WriteSingleRegisterAsync(40000, 1));
        await Assert.ThrowsAsync<ModbusWriteRefusedException>(() => unit.WriteMultipleRegistersAsync(40000, [1, 2]));
        Assert.Equal(new byte[] { 0 }, server.UnitIds);

        open = true;
        await unit.WriteSingleRegisterAsync(40000, 1);
        Assert.Equal(new byte[] { 0, 0 }, server.UnitIds);
    }
}
