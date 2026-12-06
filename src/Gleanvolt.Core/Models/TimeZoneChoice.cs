namespace Gleanvolt.Core.Models;

/// <summary>A zone name <c>Controller:TimeZone</c> may be set to, with its offset from UTC outside summer time.</summary>
/// <param name="Id">The IANA name, such as <c>Europe/Prague</c>.</param>
/// <param name="StandardOffset">The zone's standard offset from UTC.</param>
public sealed record TimeZoneChoice(string Id, TimeSpan StandardOffset);
