# Targeted charging (the `Targeted` mode)

> **Using Gleanvolt?** The user manual has this step by step: [Targeted](https://mpospisil.github.io/gleanvolt/latest/en/using/modes/targeted/). This page is the reference behind it.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/mode-targeted-dark.svg">
  <img src="images/mode-targeted.svg" width="100%"
       alt="Targeted: the car is plugged in at 14:00 and needs 22 kWh by 07:00. It charges from the afternoon sun with a thin layer from the grid on top, and the grid tops up the weakening evening sun. It finishes in the evening, long before departure, and buys nothing at night.">
</picture>

**"I need 22 kWh in the car by 07:00; use as little grid as you can."**

The mode takes an **energy in kWh** and a **departure time**, and plans backwards from the deadline. The
plan is rebuilt from a refreshed forecast and the **measured** delivery on every poll; nothing in it is
committed to. With a [car plugin](VEHICLE.md#where-the-cars-state-of-charge-comes-from) reading the car,
the target can be a **state of charge** instead (*"80 % by seven"*), converted to kilowatt-hours once,
when you start ([Setting a target](#setting-a-target)).

Everything turns on one comparison: what is still needed against `P_max × (departure − now)`, the charger
running flat out for every remaining minute.

**Not enough time**: the charger takes everything from now until departure, sun and grid together, with
the discharge hold armed. The plan reports how much will really reach the car, how far short that is, and
the departure time that *would* have covered it.

**Enough time**: the car is **paced** across the whole window rather than run flat out, because the
charger can only use the sun that shines while it runs.

```
pace = (energy still needed − sun forecast to reach the car) ÷ time left to the deadline
charge at  live surplus + pace,  clamped to the charger's 6–16 A range
```

Sun above the pace is taken in full and lowers the pace for every minute after it. Sun below it is
topped up from the grid. Falling behind raises the pace on the next poll. A pace of **zero** means the
forecast covers the target outright: the car waits for the sun and buys nothing (activated at 02:00 for
15 kWh by 17:00 on a good forecast, charging starts at the first half-hour whose surplus clears the 6 A
floor).

## Sun first, grid allowed — or sun only

Sun is the **preferred** source. The plan schedules *imports*, not sunshine, so sun the forecast missed is
used all the same. Only the plan's SOC floor, the home battery's priority, holds the car back from the
sun.

Grid energy arrives in two ways: the planned block above, and the **grid bridge**. A surplus under the
6 A floor (~4.14 kW on three phases) cannot charge the car alone, so on a plan that already owes the grid
the bridge runs the charger at its floor and buys only the difference now, instead of the whole amount
after dark. It shrinks the planned grid block watt for watt. It is the trade `Forecasted` makes with its
[battery loan](MODE_FORECASTED.md#the-battery-loan), funded from the grid because this mode does not touch
the pack.

The bridge never funds a session on its own. It is refused when the sun covers the whole target, below
the plan's SOC floor, and on a surplus under `ChargeControl:Forecast:MinBridgeSurplusWatts`; it is sized
to reach the floor and not one watt past it. Set `ChargeControl:Targeted:GridBridge` to `false` to keep
imports strictly inside the planned blocks.

The plan keeps two sun figures: what the sun could do **unaided** decides whether anything need be bought,
and what it can do **assisted** (held at the floor) decides how much. Once the sun can't finish alone, the
plan itself runs any slice with a surplus at all at the floor, whatever the bridge's live threshold: a
3.2 kW half-hour then costs 0.9 kW of grid instead of the whole 4.14 kW after dark.

**Sun only** turns the grid off for one request: the checkbox on the *Targeted* tab, the **Target sun
only** switch in Home Assistant, `maxGridEnergyWh: 0` through the API. Whatever the sun can't deliver by
the departure is reported as **shortfall**, and the preview shows that figure before you start. The
bridge never arms. Expect close to no import rather than exactly none: a cloud the 3-minute average
hasn't caught up with can still draw a little while the car runs at its floor.
**Just in time** is off under Sun only: holding the last stretch back, with no grid to make up a cloudy
hour, can only lose sun. The web form greys it out, and Home Assistant charges a sun-only `JustInTime`
request as `Cheapest` and says so in the log. The API takes any grid budget in kWh; the form and Home
Assistant offer only the two ends.

**Price limit**: the value is one for every mode, set on **Settings → Forecast & prices**
(`price_limit_max` in Home Assistant, `maxPricePerKwh` on `/charging/price-limit`). A targeted request
carries only its on/off: the **Price limit** tick on the *Targeted* tab, the **Target price limit** switch
in Home Assistant, `editable.priceLimit.enabled` through the API. The request compares with the current
value at every replan, so a new value reaches a running target. A started request sent with its own
`maxPricePerKwh` sets the one value; a preview sent with one plans with it and sets nothing.

Through every stretch whose final import price is above the limit, or unknown, the charger waits, **sun
or not**, as Fast does, even with no time left: the price wins over the deadline. Those stretches up to
the departure are forbidden windows for the plan, rebuilt each poll from the prices of the next 48 hours,
so it counts only on stretches at or under the limit; what doesn't fit is **shortfall** in the preview.
With no value set, a limit that is on (or the still-accepted `lowTariffOnly: true`) is the tariff's low
price, read when the plan is built, or no limit while the tariff has no import prices. It cannot be
combined with Sun only: the form greys it out, and Home Assistant and the API keep Sun only when both are
sent. Just in time stays available.

## What it does and doesn't do

- **The home battery keeps its priority.** Its need is reserved out of the forecast by the backward pass
  `Forecasted` uses ([the battery's booking](MODE_FORECASTED.md#the-battery-gets-the-weak-sun)), so the
  car is only offered what is left. The discharge hold arms **whenever the car draws more than the roof
  gives**: inside a grid block, while the bridge runs, or when a cloud leaves the car drawing more than
  `BatteryHold:BridgeShortfallWatts` (300 W) beyond the live surplus before the 3-minute average notices.
  Outside a block it stays armed for `BatteryHold:BridgeReleaseDwell` (3 min) after the last of those
  while the car charges. Below the plan's SOC floor the sun belongs to the pack: the car still gets its
  pace, funded entirely by the grid, and all of it counts as imported, so the hold covers all of it.
- **No battery loan.** The grid is the source for the gap, bridge included.
- **No usable forecast is not a failure.** The plan becomes grid-only and the target is still met; live
  surplus is used anyway.
- **Delivery is metered on measured charger power** from the moment the request was activated. A car that
  takes less than asked simply gets a longer grid block on the next poll.
- **A safety margin** (`ChargeControl:Targeted:SafetyMargin`, 15 minutes) pulls the finish line in from
  the departure, so "ready at 07:00" doesn't mean "still charging at 07:00".
- **It returns itself to `Off`** when the target is met, when the departure passes, or when the car stops
  drawing at its own limit.
- **A restart resumes it** with the same target, counting what was already delivered, unless the
  departure passed meanwhile ([After a restart](CHARGE_CONTROL.md#after-a-restart)).

## Charging priority: cheapest, or just in time

By default a targeted charge is delivered **as cheaply as possible**, and usually finishes well before you
leave. For a full charge that means a car sitting at 100 % all night, which ages the pack. So the request
carries a **priority**:

| | |
|---|---|
| **Cheapest** | The default. |
| **Just in time** | Everything up to a **rest SOC** is delivered as *Cheapest* would, on the sun, whenever it is there. The **last stretch above that** is held back and scheduled to land shortly before departure. |

The rest SOC is 80 % by default (`ChargeControl:Targeted:JustInTime:RestSocPercent`), settable per
request:

```
100% |                                          .--  departure
     |                                        .-'
 80% +========================================'      <- rest SOC: reached on
     |      /  sun-driven, paced, any time               sun, then held here
 45% +-----'
     +--------------------------------------------------------------
      12:00          16:00          20:00        04:00   06:45
                                                  ^ release
```

The release point is `deadline - tail / max charge power - ReleaseSlack`. There is no taper model: the
plan is rebuilt from *measured* delivery every poll, so a car that takes the tail slowly raises its own
pace, and **Target shortfall** reports a gap before departure. A car that stops at its own limit is
reported as *"car stopped drawing for 12 min at 12.4 kWh of 15.0 kWh — its own limit, short of the
target"*.

> **It can cost money, and says so first.** While the tail waits, sun is turned down. *Preview* runs the
> planner both ways and names the difference: *"Just in time buys about 4.2 kWh more from the grid than
> charging as cheaply as possible would."*

**The deadline outranks the priority.** The hold is given up, and the plan reverts to an ordinary paced
charge, when the release point has passed, when there is nothing above the rest point to hold, or when
holding would leave more than the shortened window can deliver.

**Offered only when it can be honoured.** It needs the car's reported SOC *and*
`Ev:Vehicles:0:BatteryCapacityKWh`, as the **Battery target (%)** basis does. Without both, the control
does not appear on the web tab, and a Home Assistant activation logs a warning and charges with nothing
held.

While the tail is held the charger sits **idle**, sometimes for hours, and the web UI and Home Assistant
say *"the charger is idle on purpose"*.

## Setting a target

From the web UI, the **Targeted** tab of **Charging plan**: what the car needs, the departure, **Preview
plan**, then **Start charging**.

**The plan is shown before the charger moves.** *Preview* runs the same planner the poll loop runs and
writes nothing; *Start charging* commits exactly that plan. Editing any field drops the preview. It is
how you learn, before starting, that *"even flat out you get 24 of the 31 kWh you asked for; the
departure that covers it is 05:40"*.

**Two ways to say what you need.** The default, and the only one without a vehicle feed, is **Energy to
add (kWh)**. With a car reporting its SOC *and* a configured pack capacity, **Battery target (%)** appears,
and the kilowatt-hours are worked out for you:

```
(target% − now%) / 100 × usable capacity ÷ charge efficiency
```

The tab shows what the car last said above the form (**battery, range, plug state, charge state and the
age of the reading**), because the plan is built from those numbers.

**A reading older than `Vehicle:MaxAge` is refused rather than converted.** The form says how old it is
and asks for kilowatt-hours instead:

> The car last reported 42% 13.0 h ago, past the 12.0 h this installation treats as current
> (`Vehicle:MaxAge`), so there is no honest way to say what that target is in kilowatt-hours. Read the
> car again, or ask in kilowatt-hours instead.

The car plugin publishes a fresh reading when the car changes. Asking in kilowatt-hours never depends on
the car's reading, so a dead feed can't stop a charge.

The conversion happens **once, when you start**: a SOC that jumps six points at 02:00 does not move a
promise already half delivered. What is promised and metered is the energy; the target and starting SOC
are kept so the request reads "42% → 80%".

From Home Assistant: the **Target energy** number, the **Departure time** text (`07:00` means the next
07:00; `2026-08-11 07:00` means exactly that), and the **Activate target** button. Home Assistant asks in
kilowatt-hours only. **Start charging** puts the charger into `Fast`; **Cancel** is **Off** plus dropping
the request.

A departure may be at most `ChargeControl:Targeted:MaxHorizon` (36 hours) ahead.

```jsonc
"ChargeControl": {
  "Targeted": {
    "SafetyMargin": "00:15:00",   // finish this long before the stated departure
    "MaxHorizon": "1.12:00:00",   // the furthest ahead a departure may be set (d.hh:mm:ss -- "36:00:00" is 36 *days*)
    "GridBridge": true,           // may the grid lift a sub-floor surplus to 6A? see above
    "JustInTime": {
      "RestSocPercent": 80,       // where the car waits before the last stretch is released
      "ReleaseSlack": "00:30:00"  // how much earlier than strictly necessary that stretch starts
    }
  }
}
```
