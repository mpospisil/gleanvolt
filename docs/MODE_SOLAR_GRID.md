# Solar with grid help (the `SolarGrid` mode)

> **Using Gleanvolt?** The user manual has this step by step: [Solar + grid](https://mpospisil.github.io/gleanvolt/latest/en/using/modes/solar-grid/). This page is the reference behind it.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/mode-solar-grid-dark.svg">
  <img src="images/mode-solar-grid.svg" width="100%"
       alt="Solar + grid on a hazy day: whenever the sun gives at least 2 kW, the car charges at its minimum power and the grid adds what the sun is missing. With less sun the car pauses, and it stops when the sun is over.">
</picture>

The car takes the sun as it comes, the grid lifts a weak sun to the charger's floor, and the mode ends
when the day's sun is over. There is no battery-full gate.

One number steers it: the **minimum solar surplus**, `ChargeControl:SolarGrid:MinSurplusWatts`, 2000 W
by default, settable at runtime from the **Solar + grid** tab and the **Min solar surplus** entity. It is
compared with the smoothed 3-minute surplus, as in every solar mode.

| Smoothed surplus | Decision | From the grid |
|---|---|---|
| at or above the charger's floor (~4.14 kW at 6 A on three phases) | follow the surplus, whole amps, up to `MaxChargingCurrentAmps` | nothing |
| at or above your minimum, below the floor | charge at the 6 A floor | the gap to the floor, with the discharge hold armed |
| below your minimum | pause (see below) | nothing, except while a running charge is held at the floor |

A minimum at or above the floor means the grid never helps: plain surplus charging with no battery gate,
ending at sunset.

## Clouds

- The **3-minute moving average** (`ChargeControl:SurplusAverageWindow`) is compared, never the
  instantaneous reading.
- A paused car restarts only **`ResumeHysteresisWatts` above** the minimum; a running one continues down
  to the minimum itself.
- A running charge that dips below the minimum is **held at 6 A** for `ChargeControl:Forecast:MinRunTime`
  (10 min), with the gap reported as a grid bridge so the pack stays out of it. A paused one waits
  `ChargeControl:Forecast:MinPauseTime` (15 min) before restarting.
- The restart wait applies only once **this mode** has charged the car. A charge the charger started by
  itself at plug-in does not count: the mode takes that car over at once, at whatever the surplus supports.

## The end of the day

Only once the live surplus is under the minimum does the forecast get a say. It answers one question:
does any stretch of the rest of today have a forecast surplus, PV at
`ChargeControl:SolarGrid:ForecastConfidence` (`P50` by default) less the learned house load, that clears
the minimum?

- **Yes, now or within 15 minutes**: pause; this is a dip. A dip that outlasts 5 minutes is stood down.
- **Yes, but later**: the charger is **stood down** (use-mode `Stop`). The first live surplus over the
  start threshold re-arms it.
- **No**: the car is paused and the mode returns itself to `Off`, as the Off button would.

**The forecast never turns away real sun**: a surplus over the minimum charges the car whatever the
forecast said. With **no usable forecast** (none fetched, or older than
`ChargeControl:Forecast:StaleForecastAfter` with sun still in it) the mode waits on live surplus, stood
down, and never ends itself on the forecast's word. The exception is an old forecast with no PV left
today even in its optimistic band: "the sun has set" does not go out of date.

It also ends when the car **stops drawing** or is **unplugged**
([How every mode waits and ends](CHARGE_CONTROL.md#how-every-mode-waits-and-ends)).

## The home battery

- **No battery-full gate.** The car competes with the home battery for the surplus from the first watt
  over the minimum. Use `Forecasted` if the battery must reach 100 % by evening.
- **No battery loan.** The grid is the only source for the bridge, and the hold keeps the pack out of it
  (with `BatteryHold:Enabled`). The hold arms whenever the car draws more than the sun gives: while the
  bridge runs, and when a cloud leaves the car drawing more than `BatteryHold:BridgeShortfallWatts`
  (300 W) beyond the live surplus before the 3-minute average has caught up. It stays armed for
  `BatteryHold:BridgeReleaseDwell` (3 min) after the last of those while the car charges; a pause or the
  end of the mode releases it at once. Without the hold the bridge still runs, but the inverter serves
  the gap from the pack; a warning says so when the mode is selected.
- **A restart keeps the minimum** and resumes a running `SolarGrid`
  ([After a restart](CHARGE_CONTROL.md#after-a-restart)).

## SolarGrid with a price limit

With a [grid tariff](CONFIGURATION.md#grid-tariff-the-tariff-section) set up, the **price limit** (**Price
limit** on the *Solar + grid* tab, the **SolarGrid price limit** switch in Home Assistant, or
`PUT /charging/price-limit`) makes **a final import price above the limit pause the car, sun or not**, as
`Fast` does. An unknown price pauses it too. The cost is a sunny afternoon above the limit: the surplus
goes to the home battery or the grid rather than the car.

The day's end still applies: the limit narrows when the mode charges and never keeps it alive past its
sun. A low price that starts after dark charges nothing in this mode; use `Fast` with a limit for that.

| Key | Default | Meaning |
|---|---|---|
| `ChargeControl:SolarGrid:MinSurplusWatts` | `2000` | The boot value of the minimum solar surplus, in watts. |
| `ChargeControl:SolarGrid:ForecastConfidence` | `P50` | The forecast band that decides whether sun is still to come. |
| `ChargeControl:SolarGrid:LowTariffOnly` | `false` | Still accepted: on a first boot, turns the price limit on at the low tariff's price. |
