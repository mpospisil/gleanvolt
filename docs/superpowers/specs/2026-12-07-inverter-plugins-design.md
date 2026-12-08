# Inverters as plugins — design

Date: 2026-12-07. Status: draft for approval.

**Gleanvolt 1.5 ships inverters only as plugins** (user, 2026-12-08). No official release carries both paths.

## Intent

Gleanvolt becomes fully modular: no hardware driver lives in the core. The chargers already left (#438–#445,
gleanvolt-chargers); this moves the two inverter families, SolaX and Huawei SUN2000, out the same way. Every
device then reaches Gleanvolt through the MIT provider SDK, which is what a later step needs: AI skills that let
anyone write a plugin for their own hardware. The skills are **not** part of this work.

This reverses the 2026-11-23 decision that inverter drivers stay built in (record it in `docs/DECISIONS.md`).

## Goals

- A new provider kind, **`inverter`**, in `Gleanvolt.Providers.Contracts`, with a client-side provider in
  `Gleanvolt.Providers.Client` and a fake hub in `Gleanvolt.Providers.Testing`, shipped as an SDK 1.5.0-preview.
- Two plugins, **one per device**: `solax-inverter` and `huawei-inverter`, in a new public MIT repo
  `gleanvolt-inverters` laid out like gleanvolt-chargers, released through gleanvolt-plugin-release (image, .deb,
  zip, winget).
- Gleanvolt runs without an inverter (decision A): the UI works, plans don't act, a banner says why.
- In the end, the built-in inverter drivers, the inverter's Modbus client and the core's device search are gone.

## Non-goals

- The AI skills for writing plugins.
- New inverter families. Only SolaX and Huawei move, with the behaviour they have today.
- One plugin covering several kinds (a vendor bundle). The contract stays one kind per plugin.
- Changing what the battery hold or grid export decide. Only where the Modbus writes happen moves.

## Anti-goals

- A battery left blocked or export left off because the plugin and Gleanvolt lost each other.
- Gleanvolt configuring a plugin: it never pushes an address, a unit id or a topology to one.
- A step where the Pi runs plugin code live with no built-in fallback to compare against.

## Constraints and facts found

- **Prerequisite: the grid export follow-up lands first.** #526 is merged, but `design/grid-export-control` carries
  more commits (one switch for price control, the API mirroring the tab, `ExportTarget` `Release|Maximum`, dry run
  per call, `LimitWatts/ReadWatts/RegisterWatts`). The export part of this contract is that branch's final shape,
  so it merges to main before step 1. (No stacked PRs.)

- **The inverter is the heartbeat.** `EnergyStateReader` reads it every poll (`Controller:PollIntervalSeconds`, 5 s);
  every decision starts from that reading.
- **Today setup mode exists because the inverter's address is required** (`SetupStatus.Usable`); in setup mode the
  inverter gets a `NotConfiguredModbusClient`, and provider hubs are not mapped (pairing is).
- **Writes are gated in Gleanvolt today** by `WriteGateModbusClient`: a write goes through only while the battery
  hold is enabled and live, or grid export is out of dry run.
- **Two of the three writes are lasting settings**, not expiring commands:
  - SolaX hold: a timed command (`HoldCommandDuration`); stop renewing it and the inverter returns to its own
    mode within one duration.
  - Huawei hold: max discharge power written as 0; the original is kept in `IDriverStateStore` and written back on
    release, on a normal stop (`ReleaseOnShutdownAsync`), and on the first reconciliation after a crash.
  - SolaX export: limit written as 0, marked as Gleanvolt's in `IDriverStateStore`; not handed back on stop today —
    the next run's coordinator hands it back.
- The charger path already has the shape to copy: `ChargerHub`, `ExternalChargerLink`, `ExternalChargerDriver`
  (an `IEvChargerDriver` over the plugin), `ChargerAvailabilityMonitor` (2-minute suspension), `RememberedProviders`,
  `ExternalChargerOptions` (read/command timeouts, reading max age), the `ExternalCharger:UsePlugin` switch.

## Approaches

1. **Staged, as the chargers went — chosen.** Contract and plugins first; inside Gleanvolt the plugin sits behind
   `IInverterDriver`; for a while main offers both the built-in driver and the plugin behind a switch, the Pi runs
   the plugin (local builds) in dry run, then live; then the built-ins are removed — all before 1.5 ships.
   Cost: a stretch of main in which both paths exist.
2. **One cut.** Contract, plugins and removal in one release. Less parallel code, but the Pi's first plugin run has
   no fallback, on the code that writes to the battery. Rejected for that.
3. **In-process plugins (assemblies loaded by Gleanvolt).** No protocol to build, but a different model from every
   other provider and third-party code inside the core. Rejected.

The user picked 1 and **one plugin per device** (not per vendor).

## Design

### The contract (`inverter`, 1.0)

Modelled on `ChargerContract`; `HubPath = "/providers/inverter"`.

- **Hello / capabilities** (as the charger sends its capabilities in the hello): `HasBatteryHold`,
  `HasPhaseOutput`, `HasExportControl` — today's `InverterCapabilities`.
  Plus the device description the REST API forwards (see REST API below).
- **Welcome**: `DryRun` defaults and `TimeZone`, as `ChargerWelcome`.
- **Server → plugin**: `RefreshRequested(RefreshRequest)`; `SetBatteryHold(InverterHoldCommand)` with
  `Id, Hold, ActivePowerTargetWatts, DryRun, Reason`; `SetExport(InverterExportCommand)` with
  `Id, Target (Unchanged|On|Off|Release|Maximum), MaximumWatts?, DryRun, Reason`.
- **Plugin → server**: `Publish(InverterReading)` with `ReadAt, PvWatts, GridWatts, BatteryWatts,
  BatterySocPercent, PerPhase?, InReplyTo?`; `CommandDone(result)` carrying what `BatteryHoldState` and
  `ExportControlState` carry today, so the coordinator and the UI see exactly what they see now.
- Reading rules (ranges, SOC 0–100, finite numbers) are checked server-side like `ChargerReadingRules`.

### Gleanvolt side

- `Gleanvolt.Hosting/Inverters/`: `InverterHub`, `ExternalInverterLink`, `ExternalInverterDriver : IInverterDriver`
  exposing `BatteryHold` and `ExportControl` adapters over the commands, `ExternalInverterOptions` (same three
  timings as the charger's), and an availability monitor.
- `EnergyStateReader`, the battery-hold logic and `GridExportCoordinator` are unchanged: they still see an
  `IInverterDriver`.
- **Driver tuning moves to the plugin** (my call): hold command duration, hold retarget threshold, export-off
  spacing and the state file path become the plugin's own settings; Gleanvolt stops passing them. The Pi's current
  values are carried over by hand in step 5.
- **Dry run travels in each command.** Gleanvolt computes it as `WriteGateModbusClient` does today (hold: enabled
  and not dry-run; export: the grid export tab's dry-run switch) and the plugin must not write when it is set.
- **No inverter (decision A).** Setup mode stops depending on the inverter: with the plugin chosen, no inverter
  address is required. Until a plugin has connected, or after ~2 minutes without a reading, a banner says so and
  plans don't act; a running mode is suspended (not cancelled) and resumes when readings return — the charger's rule.
  A tick without a reading makes no decision, as an unreadable inverter does today.
- The first inverter plugin id is remembered until Forget, as for chargers.
- The provider hubs must be reachable for the wizard's Inverter step (pairing already is in setup mode).

### REST API: unchanged (user, 2026-12-08)

- `/site` keeps its shape: `Inverter` (`SiteDeviceResponse`: Id, Name, Model, Host, Port, UnitId) and
  `InverterDriver` (`solax`/`huawei`). Gleanvolt fills them from what the plugin reports instead of from
  `Pv:Inverter`.
- So the plugin's hello carries a **device description**, reported and never acted on: `Driver` (the family id,
  e.g. `solax`), `Model`, `Name`, `Host`, `Port`, `UnitId` — the values on the plugin's own page. A changed setting
  on the plugin page is re-announced (a fresh hello or a status update; builder's choice).
- Before any inverter plugin has connected, the fields hold empty strings and zeros (`Inverter` stays non-null);
  after one has, the last description is remembered with the plugin id, so `/site` doesn't go blank while it is
  briefly away. `Id` keeps the value it has today.
- `/status` and every other endpoint are unchanged: they already read through `IInverterDriver`.
- No change to gleanvolt-ha or the MCP server's OpenAPI copy is needed.

### Wizard and Settings

- The wizard never offers the address form and the plugin side by side: the switch exists only for the Pi's
  transition. The Inverter step becomes "connect your inverter plugin": links to the install instructions, shows the pairing
  request, and continues once the plugin has paired and published one reading.
- Settings → the inverter section shows the connected plugin, its status and a link to its page, instead of the
  address form. The register snapshot button moves to the plugin's page (as the charger's did, #350).

### The plugins (`gleanvolt-inverters`)

- Each is a `Gleanvolt.Plugins.Hosting` web host with its own page: address, port, unit id, topology (Huawei),
  a device search for its own family (the probes from `Gleanvolt.Discovery`), the register snapshot, status.
- The driver code moves over as it is: `SolaxInverterDriver`, `BatteryDischargeControl`, `SolaxExportControl`,
  `HuaweiSun2000Driver`, `HuaweiBatteryHold`, register maps, with their tests. `IDriverStateStore` becomes a file
  in the plugin's `/data`.
- **Failsafe rule for every inverter plugin:** what it holds must end on its own if Gleanvolt goes away.
  - SolaX hold: stop renewing; the inverter's own timer ends it.
  - Huawei hold: release (write the original back) when no command has come from Gleanvolt for the
    suspension window (~2 min), and on the plugin's own stop.
  - SolaX export: keep today's behaviour — the marker persists and the next contact hands it back.
- Plugin ids `solax-inverter`, `huawei-inverter`; image `ghcr.io/mpospisil/gleanvolt-plugin-<id>`.
- **The device pieces are shared (user, 2026-12-08: option 1).** What a charger plugin gets from
  `Gleanvolt.Chargers.Hosting` that is not about chargers (`ModbusDevice`, `DeviceAddress`, `LanScan`,
  `DeviceRecorder`, the recording section, the address and search texts) moves to a new MIT package
  `Gleanvolt.Devices.Hosting`. `Gleanvolt.Chargers.Hosting` and a new `Gleanvolt.Inverters.Hosting` both build on it.
  Charger plugins keep compiling with `using Gleanvolt.Chargers;` (the package's `.targets` adds the new namespace and
  keeps `FoundCharger` as an alias, as #472 did for the shared host), so gleanvolt-chargers changes nothing to move to 1.5.

### Rollout (issues under one parent)

1. Contract, client provider, testing hub — SDK 1.5.0-preview.
2. Gleanvolt: hub, `ExternalInverterDriver`, availability, `/site` filled from the plugin's description, the temporary switch
   `ExternalInverter:UsePlugin` (config only, overlay on `Pv:Inverter:Driver`; deploy scripts set it when
   `GLEANVOLT_PLUGINS` names an inverter plugin, at most one), setup no longer requiring the address with the
   plugin chosen.
3. Wizard and Settings for the plugin path; manual en+cs and screenshots.
4. `gleanvolt-inverters` repo with both plugins, released through gleanvolt-plugin-release (needs the official
   release step, with the user's yes).
5. Pi (local builds, see the local-build routine): a plain switch, not a shadow run — the SolaX dongle may not
   take a second Modbus client. Plugin in dry run, readings compared with the built-in's history, then live. The switch-over is a normal stop of the
   built-in (which releases a Huawei hold); a SolaX export zero left at the switch is reported as
   `InverterAtZero` and raised by the next `On`.
6. Removal, before 1.5 ships: `Gleanvolt.Devices.Solax`, `.Huawei`, `Gleanvolt.Discovery`, `.Discovery.Cli`, the
   inverter keyed Modbus client and `WriteGateModbusClient`, the inverter part of `DeviceSnapshot` and
   `PvSystemEditor`, `Pv:Inverter` config (retired keys), the device search panel; update `skills/gleanvolt-setup`,
   `deploy/`, the manual and HOME_ASSISTANT.md if entities change.

### Huawei (my call)

`huawei-inverter` ships like the Huawei charger plugin: labelled "expected, not verified", covered by tests against
the testing hub, including release after silence and on stop. The built-in Huawei driver is removed on the same
schedule as SolaX's; it was never verified on hardware either.

## Left to the builder

- Exact record names and the contract's minor/major numbering.
- Whether `Gleanvolt.Devices.Abstractions` keeps the inverter interfaces as they are or slims them once only
  the external driver implements them.
- Test layout: contract tests against the testing hub, the moved driver tests in the plugin repo.
