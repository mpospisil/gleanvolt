# The charger's interface, and its map

Fill this in during steps 2 and 4, before writing the driver. Keep it in the pull request's description, or in the
plugin's README if it helps the next person. Every row has a source.

## Where to look, in order

1. **The manufacturer's own document** for this model and firmware: search the vendor's download area for
   "Modbus", "protocol", "API", "interface", "EMS", "load balancing", "third-party". Note its title and version.
   For a charger it is often written for energy management systems, not for owners.
2. **Open-source projects that already drive this model:** [evcc](https://github.com/evcc-io/evcc)
   (`templates/definition/charger/*.yaml`, and its Go chargers in `charger/`), Home Assistant integrations, libraries
   for the brand. Note the file and the commit or release. They are a cross-check, never the only source of a value
   the plugin writes.
3. **Forum reports** from owners, for quirks: a setting that must be on first, a register that must be repeated, a
   firmware that moved something.

Where sources disagree, write both. On the here and elsewhere routes, the charger decides in step 7. On
documentation only, the manufacturer's document wins, and the pull request says where the others disagreed.

## Is it usable at all? (step 2)

A charger Gleanvolt can drive has an interface **on the local network** that both **reads** and **sets the
current, or pauses and starts**. Write down which kind it is:

| Kind | Usable? | Starting point (step 6) |
|---|---|---|
| Modbus TCP, setpoint in amps | Yes | `solax/`; `alfen/` if it falls back on its own |
| Modbus TCP, setpoint in power | Yes | `huawei/` |
| HTTP on the local network | Yes | `goe/` |
| JSON-RPC (HTTP or WebSocket) | Yes | `shelly/` |
| Another documented local protocol (UDP, plain TCP text commands) | Yes, if documented; no plugin speaks it yet, so ask in the pull request | The closest in shape (`goe/` for text commands), with a fake of your own for tests |
| Modbus RTU only (RS485) | With an RS485-to-Modbus-TCP gateway | `solax/` or `huawei/` |
| OCPP only | Not yet: Gleanvolt has no OCPP plugin | Stop; offer an issue |
| Cloud API only | No | Stop |
| Local API that only reads | No | Stop |
| Radio to a hub, or a hub with its own regulation | No, unless the hub has a documented local API **and** its own regulation can be switched off | Stop, usually |

Also note anything that must be done before the interface answers: a licence, an installer tool, a setting in the
app ("load balancing source", "external control", "Modbus enabled"), a firmware version. The owner may not be able
to do it themselves. It goes first in the plugin's README.

### Two dead ends, as examples (checked 2026-12-16)

- **A-Z Charger Crystal** (aztraders.cz): the datasheet lists its communication as "proprietary 433 MHz, A-Z CONNECT
  ecosystem". It has no network interface of its own; the bundled A-Z Router Smart drives it by radio. The router
  has an undocumented local REST API (community Home Assistant integrations use it) that sets charging **power per
  phase**, and it runs its own surplus control that would fight Gleanvolt's. Stop: an undocumented API, a second
  controller, and no way to say which of them is in charge.
- **Tesla Wall Connector Gen 3:** its documented local API (`/api/1/vitals` and others) only reads. Setting the
  current needs an undocumented endpoint behind a maintenance mode, or Tesla's cloud API through the car, and the
  charger updates its firmware by itself. Stop: no documented local control.

## What Gleanvolt needs

| Value | Gleanvolt's unit | Required |
|---|---|---|
| Status | one of OCPP 1.6's: `available`, `preparing`, `charging`, `suspendedEv`, `suspendedEvse`, `finishing`, `faulted`, `unavailable`, `unknown` | Yes |
| Power delivered | W, all phases together | Yes |
| The applied maximum current | A, what the charger takes now | If it's the charger's own limit; not if it follows the setpoint (step 4) |
| Model and firmware | text, for the page and the search | Yes |
| Serial number | text | Read only to remove it from recordings |
| The setpoint | A (or the charger's unit, converted) | Yes |
| Pause | how, below the charger's minimum | Yes |
| Stop and start | how, or "none: the plugin remembers it" | Yes |

**The status map** is the part most often wrong. The charger's own states (IEC 61851's A–F, or the vendor's list) map
to OCPP's: no car is `available`; a car plugged in and waiting is `preparing`, or `suspendedEvse` when the charger or
Gleanvolt holds it; a car that stopped taking power by itself (full) is `suspendedEv`; an error is `faulted`.
`suspendedEv` and `finishing` tell Gleanvolt **the car is done**, so never use them for a pause.

## One row per register or field

| Value | Address or path | Read or write | Type (U16, S32, float32, string, JSON) | Words, order | Unit, scale | Unit id or socket | Source |
|---|---|---|---|---|---|---|---|
| Power delivered | 0x0000 | read | float32 | 2, high word first | W | 1 | Vendor doc v1.2, table 5 |

The example row is a format, not a real register.

## How it takes commands

| | |
|---|---|
| The setpoint: register or field, unit (A, or W per phase), lowest and highest, step | |
| Below the minimum: does it pause (0 A, a pause flag), refuse, or clamp? | |
| Stop and start: a register or field, or none | |
| **When its controller keeps polling after a stop:** what does the plugin write, and how often? | |
| **When its controller goes quiet:** a timeout, a "safe" or fallback current, or does it keep the last setpoint for ever? | |
| One client or several at a time | |
| Phases: fixed by the installer, or switchable | |
| Quirks (a pause between writes, a setting that must be on, a write that must be repeated) | |
| Source | |

The two bold rows decide the plugin's design (step 4 of the skill): a charger that falls back on its own needs its
setpoint refreshed, but only while Gleanvolt is asking.
