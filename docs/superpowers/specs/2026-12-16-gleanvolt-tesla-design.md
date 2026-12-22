# gleanvolt-tesla: a Tesla car plugin and a Tesla Wall Connector plugin, over Bluetooth

Agreed in conversation, 2026-12-16.

## Why

Gleanvolt has no way to drive a Tesla. The Tesla Wall Connector Gen 3 and the Universal Wall Connector have a local
HTTP API that **only reads**; the Alfen charger skill design (2026-12-16) dropped the Wall Connector for that reason.
evcc shows the way round it: read the Wall Connector, and send start, stop and current **to the car**. Tesla cars
accept those commands locally over Bluetooth LE, signed with a key the owner pairs once with the key card, so no
cloud, account or per-call fee is needed.

No particular owner is waiting for this; it is Gleanvolt covering Tesla, the largest EV brand, in its local-first
way. Nobody here has a Tesla or a Wall Connector, so both plugins ship **Expected** (not verified on hardware), like
go-e, Huawei and Shelly.

## Goals

- A new public MIT repository, **`mpospisil/gleanvolt-tesla`**, on SDK 1.5.0, released with the shared
  gleanvolt-plugin-release workflow, holding two plugins and one shared library:
  - **`tesla-wallconnector`** (kind `charger`, port **8112**): reads a Gen 3 or Universal Wall Connector over its
    local API and carries out Gleanvolt's charger commands **on the car**.
  - **`tesla`** (kind `car`, port **8113**): reports the car's battery level, cable and charging state (the charge
    limit only on its own page: the car contract has no field for it). It works on its own with **any** charger
    plugin, e.g. a Tesla charging on a go-e.
  - **`Gleanvolt.Tesla.Link`**: the shared "car link", one interface with two backends (below).
- **Two Bluetooth backends**, chosen on each plugin's page:
  - **TeslaBleHttpProxy** ([wimaha/TeslaBleHttpProxy](https://github.com/wimaha/TeslaBleHttpProxy), Apache-2.0,
    pinned 2.5.0): a Docker container on a Linux box within Bluetooth range of the car, usually Gleanvolt's own Pi.
  - **ESP32 with ESPHome** ([yoziru/esphome-tesla-ble](https://github.com/yoziru/esphome-tesla-ble), AGPL-3.0, pinned to
    a commit): a ~€10 ESP32 in the garage, Bluetooth to the car and Wi-Fi to the LAN, for an owner whose NAS or Pi is
    out of Bluetooth range. The repo ships a ready ESPHome YAML for the classic ESP32 (`esp32dev`, e.g. DevKitC V4)
    that adds `web_server`; the plugins talk to its HTTP interface.
- Setup guides in each plugin folder's README (the plugin-first docs rule): the backend, pairing, range, the Wall
  Connector's address, dry run first.

## Non-goals

- **Wall Connector Gen 2** (RS-485, works with any car): a separate plugin with no shared code; later, if asked.
- **Tesla's Fleet API** (cloud, paid, developer account): not a third backend for now.
- **A non-Tesla car on a Gen 3 Wall Connector**: nothing can steer it; the Wall Connector plugin refuses to command
  (see anti-goals) and says so on its page.
- **Our own ESP32 firmware.** We ship a YAML that uses the community component; we do not fork or vendor it.
- **Anything beyond charging**: climate, locks, trunk, sentry. The key's role forbids them anyway.
- **Wall Connector power sharing** setups (a secondary drops off the network) and phase switching.
- **No change to Gleanvolt's code or the SDK.** Both plugins fit the charger and car kinds as they are. Gleanvolt's
  docs only gain a pointer to the new repo.
- **Releasing.** `v1.0.0` of either plugin waits for the maintainer's explicit yes, like every release.

## Anti-goals: failures even if it works

- **Commanding a car that is not on the charger.** The Wall Connector does not say which car is plugged in. A
  visitor's car on the Wall Connector while the owner's Tesla is parked in range must not make Gleanvolt start or stop
  the Tesla. Before a start or resume the plugin checks the car link agrees: the car reports a connected cable (or is
  charging) while the Wall Connector reports a vehicle. When they disagree, the command fails with a plain reason and
  nothing is sent (the rules, with a sleeping car, are under "The Wall Connector plugin").
- **Polling that wakes the car** or keeps it awake. Reads never wake; only a command does.
- **An Owner key.** Both backends pair with the **Charging Manager** role (proxy: the dashboard's Charging Manager
  key; ESPHome: `role: CHARGING_MANAGER`). A leaked key or an open port can then only start, stop and set amps.
- **A command reported done that the car did not accept.** The plugin answers `CommandDone` only after the backend
  confirms, or fails it.
- **"Car finished" when Gleanvolt paused it.** A pause stops the car, so the Wall Connector sees a car that stopped
  drawing. The plugin remembers it paused and reports `SuspendedEvse` and current 0, never `SuspendedEv`.
- **A report that hides what the car is doing.** A Tesla holds its own stop, loses it on unplug and starts by itself
  (on plug-in, on its schedule, from the Tesla app). When power flows against the plugin's remembered pause or stop,
  the plugin reports the truth, never a pause that is not happening.
- **An Expected plugin that reads as verified.** READMEs, the repo table and the PRs say Expected; fixtures are
  labelled synthetic.
- **Vendoring AGPL code** into the MIT repo. The YAML references the component by git URL and commit; the owner's
  ESPHome builds it.

## Constraints

- **Charger contract** ([Charger.cs](../../../src/Gleanvolt.Providers.Contracts/Charger.cs)): a reading within 5 s of
  every `RefreshRequested`; `CommandDone` within 10 s; current below the minimum pauses without ending the session;
  `SetChargingAllowed` never touches the setpoint; a start while paused stays paused until a setpoint resumes.
- **Car contract** ([Vehicle.cs](../../../src/Gleanvolt.Providers.Contracts/Vehicle.cs)) as it stands.
- **Hosting runs one kind per process** (`Gleanvolt.Chargers.Hosting`, `Gleanvolt.Cars.Hosting`), hence two plugins.
- **Bluetooth is slow and single-file.** The proxy serializes everything through one queue and one connection
  (about 29 s kept open after a command; data cached 30 s). Waking a sleeping car can take longer than the 10 s
  command budget. Infotainment commands (set amps) need an awake car.
- **The car allows 3 phone keys**, shared with phones and watches; the backend takes one.
- **Neither backend has a login by default.** The proxy has none; ESPHome's `web_server` has optional basic auth.
- **The proxy needs Linux Docker** with `privileged`, host networking and dbus mounted, and it holds the Bluetooth
  adapter unless `releaseAdapterWhenIdle=true`. Range is about 5–10 m.
- **Ports:** 8111 is Alfen's; 8112 and 8113 are free.

## Approaches

For the overall shape:

- **A. Two plugins sharing one Bluetooth backend** (picked, in its own repo). Fits the one-kind-per-process hosting
  and the release pipeline; no Gleanvolt change. Cost: the owner installs a backend and two plugins.
- **B. One plugin serving both kinds.** One install, but the hosting SDK would learn to run two kinds in one process
  (a stable-SDK change for one device family), and the car part would not be a normal car plugin usable alone.
- **C. Bluetooth from .NET, no proxy.** Reimplementing Tesla's signed vehicle-command protocol over BlueZ:
  large, security-sensitive, and already done by the proxy. Dropped.

The maintainer picked A and put it in a **new repository** rather than gleanvolt-chargers and gleanvolt-cars, because
Tesla is a special case: both plugins share the link library, and a car-steered charger does not belong among
chargers that obey commands themselves.

For the link to the car:

- **1. Proxy only**, the garage case covered by a Pi Zero running the proxy. One client, but a Pi with an SD card is
  less of an appliance.
- **2. Proxy or ESP32** (picked). Covers both kinds of owner; the ESP32 is the cheaper, sturdier garage box. Cost: two
  backends to test, and a dependency on a community component's entity names.
- **3. Our own ESP32 firmware imitating the proxy's API.** One client, but we would own C++ firmware, Wi-Fi
  provisioning and OTA. Dropped.

## The design

### The car link (`Gleanvolt.Tesla.Link`)

One interface both plugins use; the names are the builder's, the operations are these:

- **Read charge state, never waking**: battery level %, charge limit %, charging state (disconnected, stopped,
  charging, complete), actual amps, and whether the car is asleep. Asleep or unreachable is a result, not an error.
- **Wake**, **start charging**, **stop charging**, **set charging amps** — each confirmed or failed, with a deadline.
- **Check**: reachable, paired, which backend version — for the plugin page.

**Proxy backend.** Base URL plus VIN. Commands `POST /api/1/vehicles/{VIN}/command/{charge_start|charge_stop|
set_charging_amps|wake_up}?wait=true`, amps as `{"charging_amps": "<n>"}` (a string, as the proxy's examples send
it). Data `GET /api/1/vehicles/{VIN}/vehicle_data?endpoints=charge_state` (no `wakeup`); sleep from
`GET /api/1/vehicles/{VIN}/body_controller_state`, which never wakes. Errors: `result: false`, HTTP 503, queue full.

**ESPHome backend.** Base URL of the ESP32, optional basic-auth user and password. Uses ESPHome `web_server` REST:
`POST /switch/<charger switch>/turn_on|turn_off`, `POST /number/<charging amps>/set?value=<n>`,
`POST /button/<wake up>/press`, `GET /sensor/<id>` (or the `/events` stream) for battery level, charge limit,
charging state, charge current and asleep. The shipped YAML **fixes the entity names** the backend relies on, so a
change in the component's defaults does not break the plugin. Confirmation is read back: after a set, the backend
polls the entity until it shows the new value or the deadline passes.

### The Wall Connector plugin (`tesla-wallconnector`, charger, 8112)

- **Reads** `GET http://<wall connector>/api/1/vitals` on every `RefreshRequested`, over the LAN, never Bluetooth, so
  the 5 s answer is safe. Maps `vehicle_connected`, `contactor_closed`, `evse_state` and the per-phase currents onto
  `ChargerState` and `PowerWatts` (sum of phase current × voltage). `CurrentAmps` is the setpoint the plugin last
  sent, 0 while it holds a pause; `ChargingAllowed` is its own remembered state.
- **Capabilities**: minimum **5 A** (Tesla's usual floor, to be confirmed on hardware), maximum and phases as the
  owner enters them on the page (the installer's limit; the vitals do not report it), pause current 0.
- **SetCurrent(≥ min)**: the wrong-car check; `set_charging_amps`; if it was paused, `charge_start`.
  **SetCurrent(< min)**: `charge_stop`, remember paused. **SetChargingAllowed(false)**: `charge_stop`, remember
  stopped. **SetChargingAllowed(true)**: `charge_start` unless paused, remember allowed. Each within **9 s**, else
  `Failed("the car did not answer in time")`; Gleanvolt retries on a later poll.
- **The wrong-car check** (start, resume, set amps while charging is allowed): if the car is asleep, **wake it once**
  and read its cable state. Cable in (or charging): it is the car on the Wall Connector, go ahead. Cable out: it is
  another car; the plugin refuses every start and setpoint with a plain reason **until the Wall Connector's
  `vehicle_connected` goes false**, so a visitor's plug-in wakes the owner's Tesla at most once. Agreed 2026-12-16:
  one wake per visitor plug-in is acceptable.
- **Stop and pause** (SetCurrent(< min), SetChargingAllowed(false)): if the Wall Connector shows **no current
  flowing**, the plugin remembers the state and reports success **without sending anything** (nothing is charging,
  and an asleep or absent car needs no stop). Only with current flowing does it reach the car, and only then can a
  stop fail.
- **The car starts by itself** (agreed 2026-12-16: report, don't enforce). On a new plug-in (`vehicle_connected`
  false → true) the plugin forgets its pause and stop. Whenever current flows against a remembered pause or stop, it
  forgets them too and reports `Charging`, the real power, and `CurrentAmps` rounded from the measured current; it
  sends no stop of its own. Gleanvolt then decides again, as it does with a charger that starts the car at plug-in
  (the SolaX does this at 16 A).
- **Status**: while the plugin holds a pause or stop and nothing flows, `SuspendedEvse`; a car that stopped by itself
  with the plugin allowing and not paused, `SuspendedEv`.
- **One Tesla per installation**: one VIN, one paired backend. A second Tesla on the same Wall Connector fails the
  wrong-car check and is never commanded; the README says so.
- **Page**: Wall Connector address (with a test read), backend choice and its settings, VIN (proxy), maximum current
  and phases, the link's state (reachable, paired, asleep), the last command and its outcome.

### The car plugin (`tesla`, car, 8113)

- Reports battery level, cable and charging state (and range, if the backend gives it) from the car link, on its own
  background cadence: about **every minute while a cable is in**, every **10 minutes** otherwise. It never wakes the
  car. **While the car sleeps it publishes nothing new** (the SDK's fetch returns null), so Gleanvolt keeps the last
  reading with its age instead of losing the battery level every night.
- The charge limit appears on the plugin's own page only; the car contract has no field for it, and adding one is out
  of scope.
- Same backend settings as the Wall Connector plugin; both point at the same proxy or ESP32.

### Pairing and security

- **Proxy**: the owner opens the proxy's `/dashboard`, generates the **Charging Manager** key, enters the VIN, sends
  the key and taps the key card. The README recommends binding the proxy to `127.0.0.1` when it runs on Gleanvolt's
  machine (pairing then through an ssh tunnel or a temporary bind), and never exposing it to the internet.
- **ESP32**: the shipped YAML sets `role: CHARGING_MANAGER` and enables `web_server` **with** basic auth; the owner
  sets secrets (Wi-Fi, VIN, the car's BLE MAC, the web password), flashes with ESPHome, and presses **Pair BLE key**
  (reachable from `web_server`, so no Home Assistant is needed), then taps the key card.
- The README warns: if the ESP32 is also added to Home Assistant, HA can change the charging amps and fight Gleanvolt.

### Docs and repo

- Repo README: what the two plugins do, the backend choice, an **Expected** status table, and a compose example
  (proxy pinned to 2.5.0 + both plugins).
- Each plugin folder's README: setup, pairing, dry run first, "record a session and attach it to an issue".
- Gleanvolt: the repo added wherever plugin repos are listed (docs and the plugin list Gleanvolt shows, if any), and a
  `docs/DECISIONS.md` record: Tesla is steered through the car over Bluetooth, two backends, Charging Manager role.
- Testing: unit tests against fakes of both backends and of the Wall Connector, fixtures from the projects' docs,
  labelled synthetic.

## Accepted consequences

- **If Gleanvolt goes away mid-charge, the car keeps charging at the last setpoint.** The Wall Connector has no
  validity timer and the car none either; the same as a charger that holds its last current.
- **A command can fail because the car is slow to wake**; Gleanvolt's next poll retries. On some sessions the first
  setpoint lands a poll late.
- **A sleeping car's battery level is stale** until it wakes; Gleanvolt shows it with its age rather than the plugin
  waking the car.
- **A visitor's plug-in can wake the owner's Tesla once.**
- **On plug-in the car charges at its own saved amps** until Gleanvolt's next decision, as with a charger that starts
  the car on plug-in.
- **The ESP32 backend depends on a community component** we do not control; the YAML pins a commit.

## Open, to be found on hardware

The lowest amps the car accepts (5 A assumed); how long a wake from deep sleep takes; whether a classic ESP32 has
enough memory for Wi-Fi, Bluetooth and `web_server` together (the component's tested boards are newer); the exact
`evse_state` values of the vitals.

## Left to the builder

Class and project names; the vitals → `ChargerState` table; the ESPHome entity names the YAML fixes; persisting the
paused/stopped state across a plugin restart (a new plug-in clears it anyway); poll cadences within the ranges above;
the compose file's layout.
