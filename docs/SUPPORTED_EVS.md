# Supported electric vehicles

Which cars Gleanvolt can charge, and which it can read. Those are **two different questions**, and
the answer to the first does not depend on the second.

> **Last reviewed 2026-11-28.** The charging half is a fact about the charging standard and changes
> slowly. The reading half depends on manufacturers' cloud services, which change without notice —
> VW closed its app API to third parties in May 2026. Treat every row marked *not tested* as a
> pointer, not a promise.

## At a glance

| Your car | Can Gleanvolt charge it? | Can Gleanvolt read its battery? | Tested |
|---|---|---|---|
| **Any EV or plug-in hybrid with a Type 2 AC inlet** | Yes — the charger drives it, the car needs no account | Not by itself; see the rows below | — |
| **Volkswagen, Audi, Škoda, SEAT, Cupra, Bentley** | Yes | **The vwgroup plugin**: the VW Group EU Data Act portal | VW ID.4 Pro (as a built-in feed) |
| **Volkswagen** (a car in myVolkswagen) | Yes | **The volkswagen plugin**: volkswagen.de, live while charging | VW ID.4 Pro |
| **Škoda** (a car in MySkoda) | Yes | **The skoda plugin**: the MyŠkoda Public API, live | **Not yet** — built from the published spec |
| **Any other brand** | Yes | Through a [car plugin of your own](https://mpospisil.github.io/gleanvolt/latest/en/devices/add-your-own/); otherwise targets are given in kWh instead of % | — |

The reference installation charges a **VW ID.4 Pro** (77 kWh usable, three-phase, 16 A). It is the
only car Gleanvolt has been run against. Everything else below is what the design and the charging
standard say should work, and says so.

---

## Part 1 — Charging: any Type 2 AC car

Gleanvolt never talks to the car to charge it. It talks to the **SolaX X1/X3-HAC charger** over Modbus
TCP, and the charger talks to the car over the Type 2 control pilot (IEC 61851) exactly as any
wallbox does. From the car's side there is no Gleanvolt, only a wallbox offering a current.

That makes the list of chargeable cars simple: **every EV and plug-in hybrid sold in Europe with a
Type 2 AC inlet.** No manufacturer account, no cloud and no internet connection is involved, and a
dead car feed changes nothing about how the charger is driven.

What does differ from car to car is what it will accept. **Describe it on
[Settings → Car](WEB_UI.md#settings--car) in the web UI** — fill in the car's
details and restart — or in the [`Ev` section](VEHICLE.md#the-car-the-ev-section)
(`EV_*` in `deploy/.env`) if you would rather edit a file. Either way the controller works to the
narrower of the car and the installation:

| On Settings → Car | In `.env` | Why it matters for your car |
|---|---|---|
| **Phases** | `EV_PHASES` | **The one that goes wrong quietly.** A single-phase car behind a three-phase charger that does not say so has every power figure overstated threefold. The page offers 1, 2 or 3 rather than free text. |
| **Minimum current** | `EV_MIN_CHARGING_CURRENT_AMPS` | A car that refuses 6 A draws nothing at all when offered it, and a connected car drawing nothing reads as *finished*. |
| **Maximum current** | `EV_MAX_CHARGING_CURRENT_AMPS` | The on-board charger's ceiling. An ID.4 takes 16 A per phase even from a 32 A wallbox. Never raises the installation's. |
| **Usable pack (kWh)** | `VEHICLE_BATTERY_CAPACITY_KWH` | The **usable** pack, not the brochure's gross figure. Needed only to ask for a target as a percentage. |

A value saved on Settings → Car goes to the overrides file and **wins over `.env`**, key by key. A save is
refused — naming the key — when it describes a car the charger could never serve, so *"the car's
minimum 8 A is above the installation's maximum 6 A"* is caught at the form rather than at 2 a.m. on
the next restart.

### Cars that need a closer look

None of these stops a car charging. They are the cases where leaving the settings above at their
defaults gives a charge that stalls, flaps, or is budgeted wrongly.

| Behaviour | Cars known to show it | What to do |
|---|---|---|
| **Minimum current above 6 A** | Renault Zoe and Twingo Electric: 8 A on three phases, older Zoe 10 A ([evcc docs](https://docs.evcc.io/en/vehicles/renault/)) | Set `EV_MIN_CHARGING_CURRENT_AMPS`. Surplus modes then start later in the day, which is correct. |
| **Single-phase on-board charger** | Nissan Leaf (ZE0/ZE1), and many plug-in hybrids | Set `EV_PHASES=1`. The X1-HAC or a three-phase HAC then runs the car from 6 A ≈ 1.4 kW, so surplus charging starts far earlier. |
| **Refuses to resume after repeated pauses** | Reported for early Renault Zoe and Nissan Leaf models | Solar modes pause by dropping the current to 0 A. Hysteresis (`ResumeHysteresisWatts`) and the restart wait (`MinPauseTime`, 15 min) keep pauses rare, but a car that faults after a few will need replugging. Not tested. |
| **High three-phase floor** | Every three-phase car | The HAC does not switch phases, so 6 A × 3 ≈ **4.2 kW** of surplus is needed before a solar charge starts. That is the charger, not the car; single-phase cars start at ~1.4 kW. |

If your car shows a behaviour that is not in this table, that is worth an issue: this table is how the
next owner of the same car finds out.

---

## Part 2 — Reading the car: optional

A car plugin adds a **battery target as a percentage**, the car's own range and charge state on the dashboard, and a
state-of-charge curve for each session. **No charging decision depends on it**: without one, every kWh target, every
solar mode and every fast charge works unchanged.

The car plugins, which to take for your car, and a setup page for each are in
**[gleanvolt-cars](https://github.com/mpospisil/gleanvolt-cars#the-plugins)**, with plugins by other authors. A **Tesla**
is read over Bluetooth by [gleanvolt-tesla](https://github.com/mpospisil/gleanvolt-tesla#the-plugins) (expected, not yet
run on a car), which also steers a Tesla Wall Connector. Another car can have one: see [Add your own device](https://mpospisil.github.io/gleanvolt/latest/en/devices/add-your-own/).

**Prefer the weakest credential that does the job.** Every car plugin keeps something that signs in as you (an API
key, a session, a password) in its data directory, protected by a file mode on Linux and DPAPI on Windows, not by
encryption. A revocable, car-scoped key is better than a brand password.

---

## Help the list grow

If you charge a car that is not the reference ID.4, an issue with **the make, model and year, the
phases and minimum current it actually charges at, and which route (if any) reads it** is the most
useful thing you can contribute to this page. A row that says *tested* is worth ten that say
*expected*.
