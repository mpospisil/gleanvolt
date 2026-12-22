# Fast charge without the battery (the `FastNoBattery` mode)

> **Using Gleanvolt?** The user manual has this step by step: [Fast (no battery)](https://mpospisil.github.io/gleanvolt/latest/en/using/modes/fast/). This page is the reference behind it.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/mode-fast-dark.svg">
  <img src="images/mode-fast.svg" width="100%"
       alt="Fast (no battery) on a morning: the car is plugged in at 07:00 and leaves at 09:00. It charges at full power the whole time: the weak morning sun covers a little, the grid the rest, and the home battery level stays where it was.">
</picture>

**Charge as fast as the installation allows, and keep the home battery out of it.** While it is selected:

1. The **battery discharge hold is armed** once the car charges, so the pack does not serve the car (see
   [Battery discharge hold](BATTERY_HOLD.md)). You can switch it off while the charge runs; see
   [The hold](#the-hold).
2. The charger is pinned at **`MaxChargingCurrentAmps`**: written by the start action itself, before the
   first poll, then re-commanded every cycle whatever the sun, the SOC, the forecast or the time. PV
   covers what it can and the **grid covers the rest**.
3. When the charge is over (the **amount you asked for** is delivered, or the car stopped at **its own**
   limit) the setpoint drops to `PauseCurrentAmps`, the charger is written `Stop`, the mode returns to
   **`Off`** and the hold is released, all in one cycle.

## How much? (the amount)

By default the **car** decides when it has had enough. You can instead say how much to deliver. The
amount is a **stopping condition and nothing else**:

| Basis | What you say | When it ends |
|---|---|---|
| **Until the car stops** *(default)* | nothing | the car reaches its own charge limit and stops drawing |
| **Energy to add** | `20` kWh | 20 kWh has been delivered, measured at the charger |
| **Battery target** | `60` % | the same, against kilowatt-hours converted from the gap |

- **It does not pace the charge.** The setpoint is at the maximum from the first cycle to the last. To
  pace a charge around the sun, use [`Targeted`](MODE_TARGETED.md).
- **A battery target is converted once**, when you press the button, using
  `Ev:Vehicles:0:BatteryCapacityKWh` and `Ev:Vehicles:0:ChargeEfficiency`; a later reading does not move
  it (as with [a targeted SOC request](MODE_TARGETED.md#setting-a-target)). It needs a configured
  capacity **and** a reading from the car no older than `Vehicle:MaxAge`; an older reading is refused,
  with its age. Ask in kilowatt-hours instead, or press `Full`.
- **Delivery is metered from the moment you start.** Energy the car took under an earlier mode does not
  count.
- **Whichever comes first wins.** A car that reaches its own limit at 12 kWh of the 20 asked for ends the
  mode there and says how far short it got.
- **A restart keeps it**, with what was delivered ([After a restart](CHARGE_CONTROL.md#after-a-restart)).

## When? (the departure)

By default the charge starts at once. Give it a **departure** and it starts as late as it can while still
finishing in time, so the car's battery doesn't sit full for hours:

```
start no later than  =  departure − safety margin − (energy still needed ÷ charging power)
```

30 kWh at 11 kW, wanted by 07:00, with the 15-minute margin: the charge waits until about **04:02**, then
runs flat out. Until then the charger sits in `Fast` at `PauseCurrentAmps` and the controller says what
it is waiting for.

- **It changes *when*, never *how*.** When it runs, it runs at `MaxChargingCurrentAmps`. It consults no
  forecast (with a price limit, below, it waits for the price).
- **It needs an amount.** With **Until the car stops** there is no duration to work back from; the
  combination is refused in words.
- **The schedule is rebuilt every poll**: the start moves *later* as energy goes in, and *earlier* when
  the car draws less than the charger offers (an 11 kW wallbox and a 7.4 kW on-board charger).
- **Before the car draws anything, the plan is a guess**: it uses the installation's maximum and says so
  (*"the installation's maximum, not yet measured"*).
- **Not enough time?** It charges flat out from now and reports how far short it will fall.
- **Plugged in after the start time?** It begins at once. The plan is a "not before" gate, never a "not
  after" one.
- **The departure passing ends the mode**, reporting what was delivered, as `Targeted` does.
- **A restart resumes a deferred charge** however long Gleanvolt was down, unless the departure passed
  meanwhile.

## The hold

A fast charge **arms the battery discharge hold when it starts charging**, not when the mode is
selected, so a charge deferred to 04:02 doesn't keep the pack from the house all night. Ending it, for
*any* reason (Off, the car finished, the amount delivered, unplugged), **releases it**.

In between, the switch is yours: turn **Battery discharge hold** off and the pack helps, while the car
goes on charging at maximum.

- **A hold you had switched on before starting is off when the charge ends.**
- **Taking the charger out of `Fast` at the wallbox is not an ending.** The mode stays selected, the
  controller goes `Idle`, and the hold stays armed. Press **Off** if that is what you meant.

> ⚠️ **`MaxChargingCurrentAmps` is a supply limit in this mode, not a preference.** This mode sits there
> for hours: on the reference install 16 A × 230 V × 3 phases ≈ **11 kW**, from PV and grid together. Set
> it to what your supply and main breaker allow.

## When is the car "finished"?

What a charger reports at the end of a session is firmware-specific, so the rule leans on power:

- the car counts as **idle** while it draws no more than `CompletionPowerThresholdWatts` (200 W), **or**
  while the charger reports `SuspendedEv` or `Finishing`;
- the session is **finished** once it has been idle continuously for `CompletionDwell` (2 min);
- but only if the car **has drawn power at least once** since it was plugged in, so a car still
  negotiating, or waiting on its own timer, doesn't end the mode;
- **unplugging ends it immediately**.

`ChargePaused` and `SuspendedEvse` are *not* "the car is done": they are what our own pause produces.

## FastNoBattery with a price limit

With a [grid tariff](CONFIGURATION.md#grid-tariff-the-tariff-section) set up, the **price limit** (**Price
limit** on the *Fast* tab, the **Fast price limit** switch in Home Assistant, or
`PUT /charging/price-limit`) makes the mode charge only while the **final import price** is at or under
the limit, flat out once it falls to it. The final price is the tariff's price, or the grid price
plugin's price plus the tariff's distribution. The value is one for every mode, set on **Settings →
Forecast & prices**. `ChargeControl:Fast:LowTariffOnly` (`false`) is still accepted: on a first boot it
turns the limit on at the low tariff's price, and a saved low-tariff-only setting becomes that limit (or,
with no tariff prices, stays off with a note on the tab). A runtime change is kept across restarts.

- **An unknown price waits**, as a price above the limit does.
- **A wait is not a finished car.** The car is "finished" only while the mode is asking it to charge, so
  hours of no draw above the limit end nothing, and when the price falls the car gets a fresh
  `CompletionDwell`. A car that reaches its own limit under the price limit still ends the mode.
- **The charger is stood down** for a wait of 15 minutes or more and paused for a shorter one
  ([How every mode waits and ends](CHARGE_CONTROL.md#how-every-mode-waits-and-ends)).
- **The discharge hold is released through the wait** and armed again when the price falls, so the
  house isn't run on the grid at the expensive price.
- **A car plugged in above the limit draws for a moment.** The charger starts it at plug-in (Fast, 16 A),
  and the next poll stops it.
- **A departure time doesn't know about prices.** The latest start is worked out as if the car could
  charge at any hour, so a wait for a low price can leave a deferred charge short; the plan says so.
- **Turning it on needs a tariff**: with none, no import price can be known.

## What FastNoBattery doesn't do

- **It doesn't change the charger's use-mode while it runs.** Starting it writes `Fast` once and ending it
  writes `Stop`; in between it only moves the current setpoint.
- **It doesn't act on a charger that isn't in `Fast`.** If the read-back says anything else, every cycle
  logs *"Charger use-mode is X, not Fast; leaving it untouched"* and **no current is commanded**. That
  line is the first thing to check when a fast charge appears to do nothing.

With `BatteryHold:Enabled` false the mode still charges at maximum current, and logs a warning once on
selection: it cannot keep the battery out of the charge.

```jsonc
"ChargeControl": {
  "MaxChargingCurrentAmps": 16,          // the ceiling this mode pins the charger at
  "CompletionPowerThresholdWatts": 200,  // below this draw, the car counts as not charging
  "CompletionDwell": "00:02:00"          // idle this long -> finished; pause and return to Off
}
```

The amount and the departure belong to one charge, so they are not configuration. A battery target reads
`Ev:Vehicles:0:BatteryCapacityKWh` and `Ev:Vehicles:0:ChargeEfficiency`, as a targeted SOC request does; a
departure reads `ChargeControl:Targeted:SafetyMargin` and `ChargeControl:Targeted:MaxHorizon`, shared
with `Targeted`.
