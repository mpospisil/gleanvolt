namespace Gleanvolt.Devices;

/// <summary>
/// Thrown by an inverter driver that has nothing to talk to yet: for an inverter behind a plugin, no plugin is
/// connected. An expected state, not a fault (a plugin connects some seconds after Gleanvolt starts, and can be
/// stopped by its owner), so it is logged as one line, without a stack trace.
/// </summary>
public sealed class InverterNotConnectedException(string message) : InvalidOperationException(message);
