namespace Gleanvolt.Modbus;

/// <summary>
/// A write was refused before it reached the device: the client sits behind a rule that did not allow writing
/// at that moment (the inverter's write gate, when no feature that writes is live). Nothing was sent. A
/// driver treats it as a failed write, so it does not record a change that never happened.
/// </summary>
public sealed class ModbusWriteRefusedException : Exception
{
    public ModbusWriteRefusedException(string message)
        : base(message)
    {
    }
}
