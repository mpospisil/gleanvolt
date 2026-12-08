namespace Gleanvolt.Core.Models;

/// <summary>The inverter as its plugin's own page has it. Reported, never acted on.</summary>
/// <param name="Driver">The family, lower case, such as <c>solax</c>.</param>
public sealed record DescribedInverterDevice(string Driver, string Model, string Name, string Host, int Port, int UnitId);
