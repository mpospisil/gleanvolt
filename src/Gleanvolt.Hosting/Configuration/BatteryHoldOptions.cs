namespace Gleanvolt.Hosting.Configuration;

/// <summary>
/// Configuration for the battery discharge hold (issue #20). Bound from the <c>"BatteryHold"</c>
/// section. Disabled by default: this is one of two features that write to the <b>inverter</b> (the other is
/// grid export control, <see cref="GridExportOptions"/>), and the register addresses and field layout must be
/// verified against your device before it is safe to enable (see <c>InverterControlRegister</c> and docs/DECISIONS.md).
/// </summary>
public sealed class BatteryHoldOptions
{
    public const string SectionName = "BatteryHold";

    /// <summary>
    /// Master switch for the feature, off by default. While it is false the feature is entirely inert
    /// — no Home Assistant switch is published and the poll loop skips it, so no hold command reaches the
    /// inverter's plugin at all.
    ///
    /// <para>It does not arm the hold: the hold itself always starts off, and only Home Assistant (or
    /// the forecast mode's own floor guard) turns it on.</para>
    /// </summary>
    public bool Enabled { get; init; }

    /// <summary>
    /// When true (and <see cref="Enabled"/>), the hold is decided and logged — including the encoded
    /// register values it would write — but no Modbus write is performed. Use it to validate the
    /// power-control block against your inverter before letting it write for real. Defaults to
    /// <c>true</c>: enabling the feature without saying anything else gets you the safe option.
    /// </summary>
    public bool DryRun { get; init; } = true;

    // Since 1.5 the hold is carried out by the inverter's plugin, which has its own command duration, retarget
    // threshold and state: Duration, TargetChangeThresholdWatts and StatePath are not bound here (a leftover is
    // warned about by RemovedInverterSettings, and StatePath is still read there for a 1.4 Huawei crash record).

    /// <summary>
    /// How far the car's draw must exceed the live solar surplus before <c>SolarGrid</c> and
    /// <c>Targeted</c> arm the hold with no grid bridge running (#197). The bridge is decided on the
    /// 3-minute average, which lags a cloud; this catches the shortfall in the cycle it appears. Large
    /// enough that meter noise and the pack's own standby trickle do not arm it.
    /// </summary>
    public double BridgeShortfallWatts { get; init; } = 300;

    /// <summary>
    /// How long <c>SolarGrid</c> and <c>Targeted</c> keep that hold armed after the last poll that needed
    /// it — a bridge or a shortfall — while the car is still being charged (#197). Matches
    /// <c>ChargeControl:SurplusAverageWindow</c>: the bridge is itself a 3-minute average, and letting go
    /// faster than it settles is what made the hold flap. A paused or ended charge releases at once.
    /// </summary>
    public TimeSpan BridgeReleaseDwell { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// The state of charge at or above which the pack counts as full for the hold's target. A full pack
    /// that is not charging cannot take the PV the target leaves over, so the target caps PV instead —
    /// see <see cref="FullPackHeadroomWatts"/>.
    /// </summary>
    public double FullPackSocPercent { get; init; } = 95;

    /// <summary>
    /// How far past the PV being read the hold's target may reach while the pack is full, so PV the
    /// target itself capped can climb back. Without it PV ratcheted from 6.1 kW to 115 W in three minutes
    /// on 2026-09-16. Never past the forecast for the moment and never past the house load, so a sun that
    /// really is that weak takes at most this much from a full pack. 0 turns it off.
    /// </summary>
    public double FullPackHeadroomWatts { get; init; } = 1000;
}
