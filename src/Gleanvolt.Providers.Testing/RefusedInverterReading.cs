using Gleanvolt.Providers.Contracts.Inverter;

namespace Gleanvolt.Providers.Testing;

/// <summary>A reading the hub refused, with why.</summary>
public sealed record RefusedInverterReading(InverterReading Reading, IReadOnlyList<string> Problems);
