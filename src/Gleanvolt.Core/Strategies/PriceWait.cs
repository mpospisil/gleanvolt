using System.Globalization;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Strategies;

/// <summary>
/// The one rule for a mode with a <b>price limit</b>, shared by Fast, SolarGrid and Targeted (it replaces low tariff
/// only, #274 and #382): while the import price is above the limit or unknown the car waits, and the decision says
/// until when.
///
/// <para><b>A wait, not a finish.</b> It is decided as a pause or a stand-down, never as a charge, so the
/// coordinator's own state reads "not charging" through it, which keeps it from being read as the car having reached
/// its limit. <b>Stood down for a long wait</b>, paused for a short one, through <see cref="ChargerWait"/> like every
/// other wait: an expensive stretch can last most of a day, and this wallbox tolerates 0 A in Fast for minutes, not
/// hours (#135).</para>
/// </summary>
public static class PriceWait
{
    /// <summary>The wait, or null when <paramref name="input"/> carries no gate or the gate allows charging.</summary>
    /// <param name="input">This cycle's input; its <see cref="ChargingControlInput.PriceGate"/> decides.</param>
    /// <param name="mode">The mode's name as the owner knows it, for the reason: "Fast", "SolarGrid", "Targeted".</param>
    public static ChargingControlDecision? For(ChargingControlInput input, string mode)
    {
        if (input.PriceGate is not { Allowed: false } gate)
        {
            return null;
        }

        if (gate.LimitPerKwh is not { } limit)
        {
            return ChargerWait.For(
                input, null, $"No price limit is set, and the tariff has no low price to use instead; waiting ({mode}, price limit).");
        }

        var what = gate.PricePerKwh is { } price
            ? $"Import price {PriceText.Format(price, CultureInfo.InvariantCulture)} above {PriceText.Format(limit, CultureInfo.InvariantCulture)}"
            : "No import price known";
        var until = gate.NextChange is { } change
            ? $" until {change.LocalDateTime:HH:mm}"
            : gate.KnownUntil is { } end && gate.PricePerKwh is not null
                ? Beyond(input.State.Timestamp, end)
                : string.Empty;

        return ChargerWait.For(input, gate.NextChange, $"{what}{until}; waiting ({mode}, price limit).");
    }

    // Past the last allowed stretch. Prices are asked for 48 h ahead, so known prices that reach (nearly) that far mean
    // nothing in the whole horizon passes; otherwise where they end, dated when that is not today (it read as today).
    private static string Beyond(DateTimeOffset now, DateTimeOffset end)
    {
        if (end >= now.AddHours(HorizonHours - 1))
        {
            return $"; nothing at or under the limit in the next {HorizonHours} h";
        }

        var local = end.LocalDateTime;
        var format = local.Date == now.LocalDateTime.Date ? "HH:mm" : "d MMM HH:mm";
        return $", no price known after {local.ToString(format, CultureInfo.InvariantCulture)}";
    }

    private const int HorizonHours = 48;
}
