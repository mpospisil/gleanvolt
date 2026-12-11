using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Api.Contracts;

/// <summary>
/// Start controlled charging in one of the modes.
///
/// <para>One call does what one button does: the charger is put into its Fast use-mode and the mode is
/// then selected, so a press works on a charger sitting in Green rather than waiting for somebody to
/// have set the wallbox by hand. A charger that refuses leaves the mode exactly where it was.</para>
/// </summary>
/// <param name="Mode">
/// Which strategy to run. <c>solar</c> follows live surplus once the home battery is full;
/// <c>forecasted</c> lets today's forecast decide how much of the sun the car may have, takes no
/// amount, and charges until the car's own limit stops it;
/// <c>fastNoBattery</c> charges flat out from PV and grid with the home battery held out of it, and
/// ends itself when the car is full; <c>targeted</c> delivers a stated amount by a stated time and
/// needs <c>target</c>; <c>solarGrid</c> follows the surplus while it clears the configured minimum,
/// tops a sub-floor surplus up from the grid, and ends itself when today's forecast has no such sun
/// left. <c>off</c> is not a mode to start — use the stop endpoint.
/// </param>
/// <param name="Target">
/// The target, required for <c>targeted</c> and rejected for every other mode. The same shape the
/// preview takes, so what was quoted is what is committed: it is set as the active request before the
/// mode is selected, and dropped again if the charger refuses.
/// </param>
/// <param name="Fast">
/// How much to deliver before stopping, for <c>fastNoBattery</c> only, and rejected for every other
/// mode. Optional even there: omitted means <c>full</c> — charge until the car itself stops — which is
/// how the mode behaved before it could be given an amount.
/// </param>
public sealed record StartChargingRequest(
    ChargeControlMode Mode,
    TargetedChargeRequestBody? Target = null,
    FastChargeLimitBody? Fast = null);

/// <summary>Arm or release the battery discharge hold.</summary>
/// <param name="Hold">
/// True stops the home battery serving house load, so the car charges from PV and grid while the pack
/// still charges from surplus. Orthogonal to the charge mode: either can be on without the other.
/// </param>
public sealed record BatteryHoldRequest(bool Hold);

/// <summary>
/// Deprecated: use PUT /charging/price-limit. Change <i>low tariff only</i> for one or both of the modes that buy from
/// the grid. True turns the mode's price limit on at the tariff's low import price; false turns it off. A field left
/// out, or null, is left as it is.
/// </summary>
/// <param name="FastNoBattery">True: <c>fastNoBattery</c> charges only at or under the low tariff's price.</param>
/// <param name="SolarGrid">True: <c>solarGrid</c> likewise.</param>
public sealed record LowTariffOnlyRequest(bool? FastNoBattery = null, bool? SolarGrid = null);

/// <summary>Deprecated: read GET /charging/price-limit. Whether each mode's price limit is on.</summary>
/// <param name="FastNoBattery">Whether <c>fastNoBattery</c>'s price limit is on.</param>
/// <param name="SolarGrid">Whether <c>solarGrid</c>'s is.</param>
/// <param name="TariffKnown">Whether a tariff is selected (see GET /tariff).</param>
public sealed record LowTariffOnlyResponse(bool FastNoBattery, bool SolarGrid, bool TariffKnown);

/// <summary>A price limit: charge only while the import final price is at or under <paramref name="MaxPricePerKwh"/>.</summary>
/// <param name="Enabled">Whether the limit applies.</param>
/// <param name="MaxPricePerKwh">
/// The limit, in the site currency per kWh, −100 to 100. Needed to turn it on; kept while it is off.
/// </param>
public sealed record ChargePriceLimitBody(bool Enabled, decimal? MaxPricePerKwh = null)
{
    internal ChargePriceLimit ToLimit() => new(Enabled, MaxPricePerKwh);

    internal static ChargePriceLimitBody From(ChargePriceLimit limit) => new(limit.Enabled, limit.MaxPerKwh);
}

/// <summary>
/// Change the price limit: <b>one value for every mode</b>, and whether each of <c>fastNoBattery</c> and
/// <c>solarGrid</c> has it on. A field left out, or null, is left as it is. With it on, a mode charges only while the
/// import final price (the tariff's, or the grid price plugin's plus distribution) is at or under the value, and waits
/// otherwise, unknown prices included. A Targeted charge's on/off rides on its request and compares with the same value.
/// </summary>
/// <param name="MaxPricePerKwh">The value, in the site currency per kWh, −100 to 100.</param>
/// <param name="ClearMaxPricePerKwh">True clears the value; refused while a mode has its limit on.</param>
/// <param name="FastNoBattery">
/// <c>fastNoBattery</c>'s on/off. Its <c>maxPricePerKwh</c> is deprecated: it sets the one value, and must then equal
/// every other value in the request.
/// </param>
/// <param name="SolarGrid"><c>solarGrid</c>'s on/off, the same way.</param>
public sealed record ChargePriceLimitsRequest(
    decimal? MaxPricePerKwh = null,
    bool ClearMaxPricePerKwh = false,
    ChargePriceLimitBody? FastNoBattery = null,
    ChargePriceLimitBody? SolarGrid = null);

/// <summary>The price limit as the controller is using it. Applied from the next poll, and kept across restarts.</summary>
/// <param name="MaxPricePerKwh">The one value every mode compares with; null while none is set.</param>
/// <param name="FastNoBattery"><c>fastNoBattery</c>'s on/off; its <c>maxPricePerKwh</c> is the one value (deprecated).</param>
/// <param name="SolarGrid"><c>solarGrid</c>'s, the same way.</param>
/// <param name="LowTariffPricePerKwh">The tariff's low import price: what low tariff only means as a limit. Null when none is entered.</param>
/// <param name="Currency">The site currency the prices are in.</param>
public sealed record ChargePriceLimitsResponse(
    decimal? MaxPricePerKwh,
    ChargePriceLimitBody FastNoBattery,
    ChargePriceLimitBody SolarGrid,
    decimal? LowTariffPricePerKwh,
    string Currency);

/// <summary>
/// Change any of the three day-to-day numbers (issue #392). A field left out, or null, is left as it is.
/// Every field is checked before any is written: one out of range refuses the whole request.
/// </summary>
/// <param name="MinBatterySocPercent">The SOC the home battery is kept above, 0–100 %.</param>
/// <param name="SocResumeMarginPercent">How far above that minimum the battery must recover before a paused charge resumes, 0–50 %.</param>
/// <param name="MinSolarSurplusWatts">The surplus <c>solarGrid</c> needs before the grid may help the car, 0–20000 W.</param>
public sealed record ChargingSettingsRequest(
    double? MinBatterySocPercent = null,
    double? SocResumeMarginPercent = null,
    double? MinSolarSurplusWatts = null);

/// <summary>
/// The three day-to-day numbers as the controller is using them: the runtime values, which start from
/// configuration and follow any change made from the web UI, Home Assistant or the API. A change takes
/// effect on the next poll, including for a mode already running, and is kept across restarts.
/// </summary>
/// <param name="MinBatterySocPercent">The SOC the home battery is kept above.</param>
/// <param name="SocResumeMarginPercent">How far above that minimum the battery must recover before a paused charge resumes.</param>
/// <param name="MinSolarSurplusWatts">The surplus <c>solarGrid</c> needs before the grid may help the car.</param>
public sealed record ChargingSettingsResponse(
    double MinBatterySocPercent,
    double SocResumeMarginPercent,
    double MinSolarSurplusWatts);

/// <summary>One reason a settings change was refused.</summary>
/// <param name="Field">The request field, as named in the body.</param>
/// <param name="Message">What is wrong with it, with the range it has to be in.</param>
public sealed record SettingsProblemResponse(string Field, string Message);

/// <summary>
/// Change <i>until full</i> for <c>forecasted</c> (issue #279): with it on, one session runs over several
/// days, stood down at night, until the car is full, it is unplugged, or the mode is stopped.
/// </summary>
/// <param name="UntilFull">Whether <c>forecasted</c> runs until the car is full rather than ending with the day's sun.</param>
public sealed record UntilFullRequest(bool UntilFull);

/// <summary><i>Until full</i> as the controller is using it, and the session running with it, if any.</summary>
/// <param name="UntilFull">Whether <c>forecasted</c> runs until the car is full.</param>
/// <param name="Session">The <c>forecasted</c> session running with it; null when there is none.</param>
public sealed record UntilFullResponse(bool UntilFull, UntilFullStatusResponse? Session);

/// <summary>
/// What an action did, and what the controller looks like afterwards — so a caller never has to poll
/// to find out whether the thing it asked for happened.
/// </summary>
/// <param name="Succeeded">
/// Whether the action was carried out. False is a real answer, not an error: a hardware write can fail,
/// and the mode is then left exactly as it was.
/// </param>
/// <param name="Message">Why it failed, when it did. Null on success.</param>
/// <param name="Target">The targeted request now in force, or null when there is none.</param>
/// <param name="Fast">
/// The fast charge's limit now in force, or null when the fast charge is unlimited or another mode is
/// running. Reported with nothing delivered yet: this is the action's answer, and the meter starts on
/// the next poll.
/// </param>
/// <param name="Status">
/// The controller's state after the action. Note that the fields the poll loop owns — powers, the
/// charger's read-back current — are from the <em>last</em> poll and will not reflect this action until
/// the next one completes. Null only when no poll has completed since startup.
/// </param>
/// <param name="ForecastMovedSinceQuote">
/// Whether the solar forecast has been refreshed since the plan you were quoted was built — only when
/// you sent that plan's <c>planId</c> back, and null whenever there is no way to tell. Advisory: the
/// charge started either way, and the plan is rebuilt from the current forecast on the next poll
/// regardless.
/// </param>
public sealed record ControlActionResponse(
    bool Succeeded,
    string? Message,
    TargetedRequestResponse? Target,
    StatusResponse? Status,
    FastChargeResponse? Fast = null,
    bool? ForecastMovedSinceQuote = null);

/// <summary>
/// Whether the controller is alive and what it can currently see. The endpoint to poll when the
/// question is "is this thing working?" rather than "what is the roof doing?".
/// </summary>
/// <param name="Ok">
/// Whether a poll has completed recently enough to trust everything else being reported. False means
/// the figures on <c>/status</c> are stale or absent — the inverter is unreachable, or the service has
/// only just started.
/// </param>
/// <param name="Version">The running build.</param>
/// <param name="Now">The controller's own clock, so a caller can tell a stale reading from a skewed clock.</param>
/// <param name="TimeZoneId">The zone every local-time decision here is made in.</param>
/// <param name="LastPollAt">When the last poll completed, or null when none has since startup.</param>
/// <param name="LastPollAgeSeconds">How long ago that was.</param>
/// <param name="Mode">The mode currently selected, or null when no poll has completed.</param>
/// <param name="DryRun">Whether charge control is deciding without writing to the charger.</param>
/// <param name="ForecastAvailable">Whether a usable solar forecast is in hand.</param>
/// <param name="ForecastRetrievedAt">When it was fetched.</param>
/// <param name="WeatherConfigured">Whether a weather provider is configured at all.</param>
/// <param name="WeatherSource">
/// Where the weather comes from (#424): <c>notProvided</c>, <c>openWeather</c> or <c>external</c>. With
/// <c>external</c>, <paramref name="WeatherConfigured"/> is true whether or not the provider is connected.
/// </param>
/// <param name="VehicleAvailable">Whether any vehicle reading has arrived.</param>
/// <param name="VehicleAgeSeconds">How old that reading is.</param>
/// <param name="VehicleStale">Whether it is past the configured maximum age — a dead feed rather than an old number.</param>
/// <param name="EnergyHistoryAvailable">Whether the energy-interval store answered a probe query.</param>
/// <param name="SessionHistoryAvailable">Whether the charging-session store answered a probe query.</param>
/// <param name="SystemId">The installation's stable id — the MQTT topic segment and HA device id.</param>
/// <param name="SystemName">What this installation is called.</param>
/// <param name="SecretStore">
/// What protects the secrets in the data directory (issue #215) — <c>owner-only files (0600) in the
/// data directory</c>, <c>Windows DPAPI, this user</c>. Deliberately not the word <i>encrypted</i>: the
/// controller must come back from a restart unattended, so whatever protects a stored secret is
/// undoable by this process without a person, and a claim of encryption a local root can undo is the
/// sentence someone repeats when deciding where to put a backup. <b>The data directory is
/// secret-bearing whichever this says.</b>
/// </param>
public sealed record HealthResponse(
    bool Ok,
    string Version,
    string SystemId,
    string SystemName,
    DateTimeOffset Now,
    string TimeZoneId,
    DateTimeOffset? LastPollAt,
    double? LastPollAgeSeconds,
    ChargeControlMode? Mode,
    bool? DryRun,
    bool ForecastAvailable,
    DateTimeOffset? ForecastRetrievedAt,
    bool WeatherConfigured,
    WeatherSource WeatherSource,
    bool VehicleAvailable,
    double? VehicleAgeSeconds,
    bool VehicleStale,
    bool EnergyHistoryAvailable,
    bool SessionHistoryAvailable,
    string SecretStore);

/// <summary>
/// What this API is, and how to use it — the answer at <c>/api/v1/</c>, which is the first place
/// anybody looks.
///
/// <para>The one endpoint that needs no key. It carries nothing an unauthenticated caller could act
/// on: which operations exist, where the document is, and how to authenticate.</para>
/// </summary>
/// <param name="Name">The product this is the API of.</param>
/// <param name="Version">The API version, which is also the path segment everything sits under.</param>
/// <param name="Build">The running build of the controller.</param>
/// <param name="Documentation">Where the OpenAPI document is served. It needs no key either.</param>
/// <param name="Authentication">How to present a key on every other endpoint.</param>
/// <param name="Operations">Every operation this build serves, path first.</param>
public sealed record ApiIndexResponse(
    string Name,
    string Version,
    string Build,
    string Documentation,
    string Authentication,
    IReadOnlyList<ApiOperationResponse> Operations);

/// <summary>One operation, as the index lists it.</summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="Path">The route.</param>
/// <param name="Summary">What it answers, in a line. The same summary the OpenAPI document carries.</param>
public sealed record ApiOperationResponse(string Method, string Path, string? Summary);

/// <summary>
/// How much a fast charge should deliver before it stops itself (#119). A <b>stopping condition</b>,
/// not a plan: the charger stays pinned at the installation's maximum throughout, and nothing here
/// defers anything to a sunnier hour. That is what the targeted mode is for.
///
/// <para>Omitting this from a <c>fastNoBattery</c> start is the same as sending <c>full</c>, which is
/// how the mode behaved before it could be given an amount: the car decides when it has had enough.</para>
/// </summary>
/// <param name="Basis">
/// What is being aimed at. <c>full</c> needs neither figure below; <c>energy</c> reads
/// <paramref name="EnergyWh"/>; <c>soc</c> reads <paramref name="TargetSocPercent"/> and needs both a
/// configured pack capacity and a reported reading from the car.
/// </param>
/// <param name="EnergyWh">The energy to deliver in Wh, measured at the charger.</param>
/// <param name="TargetSocPercent">
/// The state of charge to stop at. Converted to energy <b>once</b>, when the mode is started, and never
/// re-derived from a later reading — a parked car's cloud SOC arrives when it feels like it, and a
/// limit already half delivered must not move because the car finally phoned home.
/// </param>
/// <param name="DepartBy">
/// When the car has to be ready, or omitted to charge from the moment the mode starts.
///
/// <para>With a departure the charge is <b>deferred</b>: the controller works out the latest moment it
/// can begin and still finish in time, waits, and then charges flat out. The reason to want it is the
/// pack — a car asked to go above 80% and charged at 22:00 sits there all night, and it is the sitting
/// rather than the charging that ages the cells.</para>
///
/// <para>It needs one of the amounts above to work back from: a departure with <c>full</c> is refused,
/// because there is no duration and so no such thing as the latest moment it could start.</para>
/// </param>
public sealed record FastChargeLimitBody(
    FastChargeBasis Basis = FastChargeBasis.Full,
    double? EnergyWh = null,
    double? TargetSocPercent = null,
    DateTimeOffset? DepartBy = null);

/// <summary>The fast charge's limit and how it is going, or absent when there is no limit.</summary>
/// <param name="RequiredEnergyWh">The energy asked for, at the charger.</param>
/// <param name="DeliveredEnergyWh">What has been delivered against it since it was set.</param>
/// <param name="RemainingEnergyWh">What is still to come, floored at zero.</param>
/// <param name="ActivatedAt">When the limit was set. Delivery is metered from here, not from when the car plugged in.</param>
/// <param name="TargetSocPercent">The state of charge asked for, when it was asked that way round.</param>
/// <param name="VehicleSocPercentAtRequest">What the car was reporting when the conversion was made.</param>
/// <param name="DepartBy">When the car has to be ready, when a departure was asked for. Null on a charge-now request.</param>
/// <param name="Schedule">
/// When the deferred charge starts, and whether it fits. Null when no departure was asked for, and
/// null in an action's answer — the schedule is built by the poll loop, so it first appears on the
/// status.
/// </param>
public sealed record FastChargeResponse(
    double RequiredEnergyWh,
    double DeliveredEnergyWh,
    double RemainingEnergyWh,
    DateTimeOffset ActivatedAt,
    double? TargetSocPercent,
    double? VehicleSocPercentAtRequest,
    DateTimeOffset? DepartBy = null,
    FastChargeScheduleResponse? Schedule = null)
{
    internal static FastChargeResponse From(FastChargeProgress progress) => new(
        progress.Limit.RequiredEnergyWh,
        progress.DeliveredWh,
        progress.RemainingWh,
        progress.Limit.ActivatedAt,
        progress.Limit.TargetSocPercent,
        progress.Limit.VehicleSocPercentAtRequest,
        progress.Limit.DepartBy,
        progress.Plan is { } plan ? FastChargeScheduleResponse.From(plan) : null);

    internal static FastChargeResponse From(FastChargeLimit limit) => new(
        limit.RequiredEnergyWh,
        0,
        limit.RequiredEnergyWh,
        limit.ActivatedAt,
        limit.TargetSocPercent,
        limit.VehicleSocPercentAtRequest,
        limit.DepartBy);
}

/// <summary>
/// When a deferred fast charge starts. One division and the clock — there are no blocks here and no
/// forecast; see the targeted plan for those.
/// </summary>
/// <param name="ReadyBy">When the charge must be finished: the departure less the safety margin.</param>
/// <param name="StartNoLaterThan">
/// The latest instant charging can begin and still reach <paramref name="ReadyBy"/>. In the past when
/// there is already too little time, which is deliberate: a plan clamped forward would read as punctual.
/// </param>
/// <param name="DurationSeconds">How long the remaining energy needs at <paramref name="ChargePowerWatts"/>.</param>
/// <param name="RemainingEnergyWh">What is still to deliver.</param>
/// <param name="ChargePowerWatts">
/// The power this is computed at. The car's own, once it has drawn anything; the installation's maximum
/// before that.
/// </param>
/// <param name="PowerObserved">
/// Whether that power was measured at the car (true) or assumed from configuration (false). False means
/// the schedule is a well-founded guess — a car with a smaller on-board charger than the wallbox is not
/// knowable until it draws.
/// </param>
/// <param name="ShortfallEnergyWh">
/// How much will not fit before <paramref name="ReadyBy"/>. Zero on a feasible plan. Non-zero never
/// stops the charge — the charger runs flat out and delivers what it can — it is a promise declined.
/// </param>
public sealed record FastChargeScheduleResponse(
    DateTimeOffset ReadyBy,
    DateTimeOffset StartNoLaterThan,
    double DurationSeconds,
    double RemainingEnergyWh,
    double ChargePowerWatts,
    bool PowerObserved,
    double ShortfallEnergyWh)
{
    internal static FastChargeScheduleResponse From(FastChargePlan plan) => new(
        plan.ReadyBy,
        plan.StartNoLaterThan,
        plan.Duration.TotalSeconds,
        plan.RemainingEnergyWh,
        plan.ChargePowerWatts,
        plan.PowerObserved,
        plan.ShortfallWh);
}
