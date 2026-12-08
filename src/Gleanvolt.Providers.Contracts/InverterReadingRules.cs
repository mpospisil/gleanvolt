using System.Globalization;

namespace Gleanvolt.Providers.Contracts.Inverter;

/// <summary>
/// The rules an <see cref="InverterReading"/> must meet to be accepted, in one place for Gleanvolt and for a plugin's
/// tests.
/// </summary>
public static class InverterReadingRules
{
    /// <summary>How far ahead of the host's clock <see cref="InverterReading.ReadAt"/> may be.</summary>
    public static readonly TimeSpan MaxAhead = TimeSpan.FromMinutes(5);

    /// <summary>How old <see cref="InverterReading.ReadAt"/> may be: the inverter is controlled on what it does now.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);

    /// <summary>The largest power, either way, in W.</summary>
    public const double MaxWatts = 1_000_000;

    /// <summary>Every rule <paramref name="reading"/> breaks at <paramref name="now"/>, in English; empty when it is accepted.</summary>
    public static IReadOnlyList<string> Check(InverterReading reading, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var problems = new List<string>();
        var readAt = reading.ReadAt;

        if (readAt == default)
        {
            problems.Add("The reading has no time.");
        }
        else if (readAt > now + MaxAhead)
        {
            problems.Add(Invariant($"The inverter was read at {readAt:O}, more than {MaxAhead.TotalMinutes:0} minutes ahead of Gleanvolt's clock."));
        }
        else if (readAt < now - MaxAge)
        {
            problems.Add(Invariant($"The inverter was read at {readAt:O}, more than {MaxAge.TotalSeconds:0} seconds ago."));
        }

        if (!(double.IsFinite(reading.PvWatts) && reading.PvWatts is >= 0 and <= MaxWatts))
        {
            problems.Add(Invariant($"The solar power is {reading.PvWatts:0.###} W; it is 0 to {MaxWatts:0} W."));
        }

        Power("grid power", reading.GridWatts, problems);
        Power("battery power", reading.BatteryWatts, problems);

        if (!(double.IsFinite(reading.BatterySocPercent) && reading.BatterySocPercent is >= 0 and <= 100))
        {
            problems.Add(Invariant($"The battery's state of charge is {reading.BatterySocPercent:0.###} %; it is 0 to 100 %."));
        }

        if (reading.OutputPerPhase is { } phases
            && !(Sound(phases.L1) && Sound(phases.L2) && Sound(phases.L3)))
        {
            problems.Add(Invariant(
                $"The output per phase is {phases.L1:0.###}, {phases.L2:0.###}, {phases.L3:0.###} W; each is -{MaxWatts:0} to {MaxWatts:0} W."));
        }

        return problems;
    }

    private static bool Sound(double watts) => double.IsFinite(watts) && Math.Abs(watts) <= MaxWatts;

    private static void Power(string what, double watts, List<string> problems)
    {
        if (!Sound(watts))
        {
            problems.Add(Invariant($"The {what} is {watts:0.###} W; it is -{MaxWatts:0} to {MaxWatts:0} W."));
        }
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
