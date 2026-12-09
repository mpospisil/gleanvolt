
namespace Gleanvolt.Core.Models;

/// <summary>
/// The installation itself, bound from the <c>"Pv"</c> configuration section (issue #111): where the
/// array is, what it is made of, and what to call it.
///
/// <para>It lives in <c>Gleanvolt.Core</c> rather than beside a feature's options because it belongs
/// to no feature: the weather client wants its coordinates, the composition root wants its devices,
/// and the API and the web UI want its name. Core is the one assembly all of them may reference.</para>
///
/// <para><b>Nothing here is required.</b> An empty section is a valid state — it is what an existing
/// deployment upgrades into, still described by the older keys (<c>Solax:Inverter</c>,
/// <c>Solax:EvCharger</c>, <c>Weather:Latitude</c>, <c>Weather:Longitude</c>). The rules for reconciling
/// the two, and every validation message, live in the host's <c>PvSystemResolver</c>; this type is only
/// the shape of the section. What comes out of that resolution is <see cref="PvSystemInfo"/>, and that
/// is what the rest of the codebase reads.</para>
/// </summary>
public sealed class PvSystemOptions
{
    public const string SectionName = "Pv";

    /// <summary>
    /// The system's stable identity: a slug (<c>a-z</c>, <c>0-9</c>, <c>-</c>, <c>_</c>) chosen once and
    /// never changed casually, because it is what an MQTT topic, a Home Assistant device and anything
    /// upstream in the cloud agree on.
    ///
    /// <para>Optional while nothing consumes it — the topics still carry the fixed
    /// <c>HomeAssistant:DeviceId</c>. It becomes required in the phase that puts it in a topic, which
    /// is also the first phase in which changing it would cost anything.</para>
    /// </summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>What a human calls this system ("Home Roof"). Free text; never used as a key.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// The postal address, for a person reading a dashboard. Deliberately never parsed or geocoded —
    /// <see cref="Latitude"/> and <see cref="Longitude"/> are what anything computes from.
    /// </summary>
    public string Address { get; init; } = string.Empty;

    /// <summary>
    /// The site's latitude in decimal degrees. Null rather than 0 when unset, on the reasoning already
    /// written on <c>WeatherOptions.Latitude</c>: 0,0 is a real place in the Atlantic, and a defaulted
    /// coordinate silently records the weather in the Gulf of Guinea rather than saying nothing.
    /// </summary>
    public double? Latitude { get; init; }

    /// <summary>The site's longitude in decimal degrees. Null when unset — see <see cref="Latitude"/>.</summary>
    public double? Longitude { get; init; }

    /// <summary>
    /// The direction the array faces, as a compass bearing from true north: 0 = north, 90 = east,
    /// 180 = south, 270 (or -90) = west. Stored normalised into [0, 360).
    ///
    /// <para><b>Not yet sent anywhere.</b> Nothing computes from this today — the forecast is fetched by
    /// Solcast resource id, which already encodes the orientation in Solcast's account. Before this
    /// value is ever passed to a provider, check that provider's own azimuth convention against this
    /// one: an array described 180° from where it points still produces a plausible-looking forecast,
    /// which is why this is the field that goes silently wrong rather than loudly wrong.</para>
    /// </summary>
    public double? AzimuthDegrees { get; init; }

    /// <summary>The array's tilt from horizontal, in degrees: 0 = flat, 90 = vertical.</summary>
    public double? TiltDegrees { get; init; }

    /// <summary>Peak DC capacity of the array in kWp.</summary>
    public double? CapacityKwp { get; init; }

    /// <summary>
    /// The inverter's AC-side capacity in kW, where it is smaller than the array. Optional: it says
    /// where a forecast should be clipped, and nothing else.
    /// </summary>
    public double? InverterCapacityKw { get; init; }

    /// <summary>System loss factor in (0, 1] — the fraction of DC yield that reaches the meter.</summary>
    public double? LossFactor { get; init; }

    /// <summary>
    /// When the system was commissioned, as <c>yyyy-MM-dd</c>. A string rather than a
    /// <see cref="DateOnly"/> so that an unparsable value is reported as a named configuration error
    /// instead of a binder exception with no key in it.
    /// </summary>
    public string InstallDate { get; init; } = string.Empty;

    /// <summary>What Gleanvolt keeps of the inverter: the grid meter's blind phase. Null when the section is absent.</summary>
    public PvInverterOptions? Inverter { get; init; }
}

/// <summary>
/// What Gleanvolt keeps of the inverter's section. Since 1.5 the inverter is its plugin's: the driver, topology,
/// model, host, port and unit id that lived here are not even bound, so a leftover value of any shape is ignored
/// (with the startup warning <c>RemovedInverterSettings</c> gives) rather than stopping the start at the binder.
/// </summary>
public sealed class PvInverterOptions
{
    /// <summary>
    /// The phase the grid meter does not measure — <c>L1</c>, <c>L2</c> or <c>L3</c>, or SolaX's
    /// <c>R</c>, <c>S</c>, <c>T</c> — or empty for a meter that sees all three, which is every correctly
    /// wired installation and the default.
    ///
    /// <para><b>A workaround for wiring, not a tuning knob.</b> A meter missing a phase clamp makes the
    /// house appear to use the sun the inverter exports on that phase, and to generate while the car
    /// charges; with this set, the grid figure is estimated instead (see
    /// <see cref="Strategies.UnmeteredGridPhaseEstimate"/>). The fix is the clamp, and the day it is
    /// fitted this goes back to empty. A string rather than an enum so that a typo is a named startup
    /// error rather than a binder exception.</para>
    /// </summary>
    public string UnmeteredGridPhase { get; init; } = string.Empty;
}
