using System.Globalization;
using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;
using Gleanvolt.Providers.Contracts.Inverter;

namespace Gleanvolt.Hosting.Inverters;

/// <summary>
/// What an inverter plugin may publish, checked before the control loop sees it. Every decision starts from this
/// reading, so one in the wrong units or from a minute ago is refused whole. The limits are the contract's
/// (<see cref="InverterReadingRules"/>); each problem is a sentence for the plugin's log and a phrase for the web UI.
/// </summary>
public static class InverterReadingValidator
{
    /// <summary>The problems with <paramref name="reading"/>; empty when it can be held.</summary>
    public static ConfigurationProblems Check(InverterReading reading, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var problems = new ConfigurationProblems();
        var readAt = reading.ReadAt;
        var max = InverterReadingRules.MaxWatts;

        if (readAt == default)
        {
            problems.Add("The reading has no time.", Phrase.Of("Inverter.NoReadAt"));
        }
        else if (readAt > now + InverterReadingRules.MaxAhead)
        {
            problems.Add(
                $"The inverter was read at {readAt:O}, more than {InverterReadingRules.MaxAhead.TotalMinutes:0} minutes ahead of Gleanvolt's clock.",
                Phrase.Of("Inverter.Future", new PhraseArg.Date(readAt), new PhraseArg.Clock(readAt), new PhraseArg.Duration(InverterReadingRules.MaxAhead)));
        }
        else if (readAt < now - InverterReadingRules.MaxAge)
        {
            problems.Add(
                $"The inverter was read at {readAt:O}, more than {InverterReadingRules.MaxAge.TotalSeconds:0} seconds ago.",
                Phrase.Of("Inverter.TooOld", new PhraseArg.Date(readAt), new PhraseArg.Clock(readAt), new PhraseArg.Duration(InverterReadingRules.MaxAge)));
        }

        if (!(double.IsFinite(reading.PvWatts) && reading.PvWatts is >= 0 and <= InverterReadingRules.MaxWatts))
        {
            var text = Text(reading.PvWatts);
            problems.Add($"The solar power is {text} W; it is 0 to {max:0} W.",
                Phrase.Of("Inverter.Solar", new PhraseArg.Text(text), new PhraseArg.Number((long)max)));
        }

        if (!Sound(reading.GridWatts))
        {
            var text = Text(reading.GridWatts);
            problems.Add($"The grid power is {text} W; it is -{max:0} to {max:0} W.",
                Phrase.Of("Inverter.Grid", new PhraseArg.Text(text), new PhraseArg.Number((long)max)));
        }

        if (!Sound(reading.BatteryWatts))
        {
            var text = Text(reading.BatteryWatts);
            problems.Add($"The battery power is {text} W; it is -{max:0} to {max:0} W.",
                Phrase.Of("Inverter.Battery", new PhraseArg.Text(text), new PhraseArg.Number((long)max)));
        }

        if (!(double.IsFinite(reading.BatterySocPercent) && reading.BatterySocPercent is >= 0 and <= 100))
        {
            var text = Text(reading.BatterySocPercent);
            problems.Add($"The battery's state of charge is {text} %; it is 0 to 100 %.",
                Phrase.Of("Inverter.Soc", new PhraseArg.Text(text)));
        }

        if (reading.OutputPerPhase is { } phases && !(Sound(phases.L1) && Sound(phases.L2) && Sound(phases.L3)))
        {
            var text = $"{Text(phases.L1)}, {Text(phases.L2)}, {Text(phases.L3)}";
            problems.Add($"The output per phase is {text} W; each is -{max:0} to {max:0} W.",
                Phrase.Of("Inverter.Phases", new PhraseArg.Text(text), new PhraseArg.Number((long)max)));
        }

        return problems;
    }

    private static bool Sound(double watts) => double.IsFinite(watts) && Math.Abs(watts) <= InverterReadingRules.MaxWatts;

    private static string Text(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
