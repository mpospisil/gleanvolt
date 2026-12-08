# Grid export control — design

Date: 2026-12-07. Builds on [the export price feed](2026-12-05-export-price-feed-design.md) and
[export price in the REST API](2026-12-06-export-price-api-design.md).

## Why

With a spot export price, exported energy is sometimes worth almost nothing, and at times of negative prices
exporting costs the owner money. Gleanvolt already knows the price of every slot. It should be able to switch
grid export off on the inverter when the price is below a minimum the owner sets, and back on when it reaches
it. Owners who prefer their own logic (Home Assistant, a script) should be able to switch export through the
REST API instead.

## Goals

- **Price control:** with an export price feed configured and an inverter that supports it, the owner sets a
  minimum export price; Gleanvolt keeps export on while the current slot's price is at or above it, off while
  it is below.
- **Fail closed:** when Gleanvolt is in charge and has no price for the current slot, export is off, and the
  web UI says so and why.
- **API control:** when price control is off, an API client switches export on or off.
- Export is decided by price (or the API client) alone.

Non-goals:
- Any link to the charge modes. Surplus solar that the inverter throttles while export is off is not routed
  to the car or otherwise planned for (owner's decision: the inverter serves the house and the car first;
  SolaX exports only what is not needed at home).
- Partial limits (export up to N W). Export is on or off.
- MQTT, Home Assistant entities, the MCP server and the HA integration. Follow-ups in their own repos, after
  the API exists.
- Charger, car or feed plugin changes. Plugin SDK changes.

Anti-goals:
- A second writer on the inverter's Modbus connection.
- Export silently left off without the UI saying so.
- Writing the inverter every poll.
- Gleanvolt putting export back on just because it is unsure.

## Approaches

- **A. Inside the existing polling loop (chosen).** `PollingService` already applies the battery hold every
  poll. Export control follows it: work out the wanted state, write only on a change. One writer, one
  sequence, no locking. API calls and setting changes record what is wanted; the next poll applies it, so a
  change takes effect within one poll interval.
- B. A separate background service, timed to slot boundaries. More precise to the second, but a second
  writer on the same Modbus client (needs locking) with its own failure handling.
- C. SolaX remote power-control command (lapses on its own). Same command block as the battery hold, so the
  two would overwrite each other. Ruled out.

The owner chose A.

## Design

### Who controls export

One persisted value, the **controller** of export:

| Controller | Who decides | Set by |
|---|---|---|
| `Inverter` | Nobody: Gleanvolt does not write, the inverter's own (original) setting applies | The default; "Hand back to the inverter" |
| `Api` | The last API command (on/off) | An API on/off command while not `Price`; switching price control off |
| `Price` | The price rule below | The owner switching price control on (web UI or API settings) |

Rules (decided with the owner):
- API on/off commands are **refused while `Price`** (HTTP 409 with a message saying price control is on).
- The owner can switch price control on at any time, including while `Api`. Gleanvolt takes over at the next
  poll; the API client's last command is dropped.
- Switching price control off moves to `Api` and leaves export **as price control last set it**, until a
  client sends a command.
- **Hand back to the inverter** (web UI button, and an API call) writes the inverter's original setting back
  and moves to `Inverter`. This is the only time the original is restored.
- **Stopping Gleanvolt leaves export as it is.** No restore on shutdown (unlike Huawei's battery hold): with
  Gleanvolt not running nothing knows the price, and under price control export must stay off. The web UI
  next to the switch and the manual say so: switch control off and hand back before uninstalling.
- After a restart, the controller and its wanted state come back from disk and are reapplied on the first
  poll.

### The price rule (`Price`)

A pure function in Core: `(slot price or none, minimum price) → (on | off, reason)`.

- price ≥ minimum → on (reason `PriceAtOrAboveMinimum`)
- price < minimum → off (`PriceBelowMinimum`)
- no slot covers now → off (`NoPrice`)
- the covering slot is in a currency other than the site's (the owner changed it) → off (`NoPrice`) (my
  call, fail closed)

The current price is the stored slot covering "now" from `IExportPriceStore` (the store, not the provider's
connection: a published slot stays valid when the provider disconnects). The minimum is a decimal per kWh in
the site currency and may be negative or zero. Default when first enabled: 0 (my call: the obvious "never
pay to export").

If the owner removes the export price provider while `Price`, there are simply no prices: export off with
`NoPrice`, warning shown. The Grid export page stays visible in that state so it can be switched off.

### Inverter capability

`Gleanvolt.Devices.Abstractions`:

- `InverterCapabilities` gains `HasExportControl`.
- `IInverterDriver.ExportControl` → `IExportControl?`, present exactly when the flag is true.
- `IExportControl`:
  - `Task<ExportControlState> ApplyAsync(bool exportAllowed, CancellationToken)`: reconciles; writes only
    when the inverter's setting must change. Stores the original (via `IDriverStateStore`) before its first
    write; a store that fails means no write (as `HuaweiBatteryHold`).
  - `Task RestoreOriginalAsync(CancellationToken)`: writes the stored original back and forgets it.
  - No `ReleaseOnShutdownAsync` equivalent: nothing happens on shutdown.

"Export off" means the inverter's own zero-export (feed-in limit 0): the house, battery and car keep being
served, solar is throttled by the inverter.

**SolaX (X1/X3 Hybrid G4):** the export control user limit holding register (`0x0042` in protocol V3.21, W).
Off = 0, on = the stored original. To be confirmed against the protocol and on the Pi before anything else
is built on it; the result goes in DECISIONS.md.

**Huawei SUN2000:** active power control mode (`47415`, with `47416`/`47418` for the limits), off = "zero
power grid connection". Same confirmation; if it cannot be confirmed in this change, Huawei reports
`HasExportControl = false` and support follows separately.

Whether these registers are EEPROM-backed is not known. Writing only on a change keeps it to a handful a day
(a few price crossings). The driver spaces turning-off writes like `HuaweiBatteryHold.MinArmInterval`;
turning export back on is never delayed (builder's call on the exact interval).

**What "on" writes (my call, to protect a grid operator's cap):** the inverter's own original export limit,
never a value Gleanvolt picks.
- The original is read and stored before the first write. If the register already reads 0 with nothing
  stored (the owner runs zero export), price control and API "on" are refused with "the inverter is set to
  zero export; set its export limit first". "Off" is still allowed.
- With "on" wanted and nothing stored yet, the driver reads the register; non-zero means export is already
  on and nothing is written.
- While export is on, a non-zero reading that differs from the stored original (somebody changed the cap in
  the SolaX app or installer menu) becomes the new original, logged.

**Write permission (owner's choice: a separate switch).** Today the inverter's Modbus client is writable only
when `BatteryHold:Enabled` and not `BatteryHold:DryRun` (`GleanvoltHostingExtensions`), and
`BatteryHoldOptions` documents the hold as the only inverter writer. This changes to:
- New options `GridExport:Enabled` (default false) and `GridExport:DryRun` (default true), editable on
  Settings as well as in configuration, like the hold's.
- The client is writable when either feature is enabled and out of dry run. Each feature checks its own
  switch before writing, so the hold's switch never lets export control write and vice versa. Comments and
  `BatteryHoldOptions` docs that say the hold is the only writer are updated.
- With `GridExport:Enabled` false the Grid export page is not listed. With dry run on, the page and API
  status say "dry run: Gleanvolt would switch export off" and nothing is written.

### In the polling loop

After the battery hold in `PollingService`, every poll:

1. Controller `Inverter` → nothing.
2. Work out wanted: `Api` → the stored command; `Price` → the price rule.
3. `IExportControl.ApplyAsync(wanted)`; a failed write is logged and retried next poll, and the status shows
   it.
4. Publish an `ExportControlStatus` for the UI and API: controller, wanted (on/off), what was last written
   successfully, reason, current price and minimum, since when, last write error.

Persisted settings (controller, minimum price, last API command) live beside the charge settings
(`ChargeSettingsFile` or a sibling file, builder's call), written on change only.

### Web UI

A new page **Grid export** (`/grid-export`), in the navigation only when `GridExport:Enabled`, the inverter
has `HasExportControl`, and either an export price provider is configured or the controller is not
`Inverter` (otherwise it is not listed; Settings can mention why). Price control can be switched on only
with a provider configured; API control needs none.

```
Grid export
  Export now: OFF — price 0.12 CZK/kWh is below your minimum 0.50 CZK/kWh   (since 13:15)

  [x] Control export by price
      Minimum export price  [ 0.50 ] CZK/kWh
      Below it Gleanvolt switches export off on the inverter; at or above it, on.
      Without a price for the current slot, export is off.

  Controlled by: price  |  API client  |  the inverter
  [ Hand back to the inverter ]   Writes back the export setting the inverter had before Gleanvolt.
  Gleanvolt does not restore it when it stops.
```

- When export is off for `NoPrice`, a warning banner on the **Dashboard** and on this page: "No export price
  for now (last known slot ended 14:00): export is blocked." (my call: it costs money while nobody looks).
- Interactive (live), as the rest of Gleanvolt.Web; every string in `<Area>Text.resx` and `.cs.resx`; "export"
  stays "export" in Czech.

### REST API

- `GET /api/v1/grid-export`: the `ExportControlStatus` above. Always available; 404 when the inverter has no
  export control (builder's call on 404 vs. a status with `supported: false`; prefer the latter if the
  existing status endpoints do that).
- `PUT /api/v1/grid-export/settings`: `{ priceControl: bool, minimumPricePerKwh: decimal }`. Always allowed,
  same effect as the web UI.
- `POST /api/v1/grid-export/on` and `/off`: the client's command. 409 while `Price`. Moves `Inverter` → `Api`.
- `POST /api/v1/grid-export/release`: hand back to the inverter.
- Exact shapes follow the existing endpoint patterns; OpenAPI snapshot updated.

## What is left to the builder

Exact type and file names; where the persisted settings file lives; the spacing interval for writes; the
404-vs-flag choice above; how the status reaches the web UI (follow the battery hold's path).

## Verification on the Pi (after the first deploy)

- Register confirmation (above), before code relies on it; record in DECISIONS.md.
- With the meter blind on L3 (0x86 reads 0 W), check that zero export actually stops export on all phases
  and does not over-throttle solar.
- On a sunny midday with export off: does SolarGrid still raise the car's current? If yes, nothing more is
  needed; if not, that is a separate issue (non-goal here).

## Also to change

- Tests: the price rule (at, above, below, negative minimum, no slot); controller transitions (API refused
  while Price, takeover drops the command, off keeps state, release restores); driver write-on-change and
  original storage; API endpoints.
- `docs/HTTP_API.md`, the user manual en+cs (new page, screenshots, `screenshots:check`).
- `docs/DECISIONS.md` (registers, fail-closed and no-restore-on-shutdown), `docs/IMPLEMENTATION_LOG.md`.

## Revision 2026-12-07: setup moves from Settings to the Grid export tab

After testing locally, the owner asked for the Settings changes to be removed. Setting up and controlling export now
lives on the Grid export tab, the way the charge mode lives on Charging plan.

**What changes:**
- **Settings is back to how it was.** The `GridExport:Enabled`/`GridExport:DryRun` fields, their editor keys, resx
  strings, tests and manual text are removed from Installation → Inverter.
- **The tab is shown whenever there is something to control.** That means the inverter supports export control and
  either an export price feed is paired or the controller is not `Inverter`. It no longer waits for `Enabled`.
- **Enabling and dry run are on the tab.** The tab gets "Enable export control" and "Dry run" checkboxes, with the
  uninstall/no-restore warning beside them.
- **They take effect at the next poll, with no restart.** Both are persisted with the other export settings.
  `GridExport:Enabled`/`DryRun` in configuration only seed the first default (off / on).
- **The REST API gets the same switches.** `PUT /grid-export/settings` also takes `enabled` and `dryRun`.
- **The Dashboard warning links to the tab.** The "export may still be off" warning now links to `/grid-export`.

**Write permission becomes a runtime gate (owner's choice, approach A).**
- **Before:** the inverter's Modbus client was made read-only at startup unless a feature was live.
- **Now:** a write gate on the client checks, on every write, `hold live (config, as before) || (grid export Enabled &&
  !DryRun)`, reading the live settings. A refused write is logged and not sent, as the read-only client does today.
- **Battery hold is unchanged:** it keeps its config switch.
- **Driver dry run is decided per call:** export control's dry run is passed on each call instead of being fixed when
  the driver is built.
- **The cost accepted:** a write while export control is off is refused at the moment of writing, rather than made
  impossible from startup. Tests cover both directions.
- Disabling while export is off leaves it off, and the `MayStillBeOff` warning says to enable and hand back.

## Revision 2026-12-07 (2): a maximum export power the owner sets

**Why.** The owner wants to set the export power Gleanvolt switches to, not only "whatever the inverter had". Under
Gleanvolt's control (price or API), export **on** writes the owner's **maximum export power**, export **off** writes 0.

**Decided with the owner.**
- An edit box on the Grid export tab, in kW: **Maximum export power**.
- Its default is the inverter's current limit, taken the first time Gleanvolt applies export control (enabled, dry run or
  live), so no installation's cap is raised by surprise. On the owner's site that is 7.5 kW.

**My calls (stated to the owner, not objected to).**
- Range 0.1 kW up to the inverter's capacity (`Pv:InverterCapacityKw`) when set, else the register maximum (655.35 kW).
  Out of range is refused (`GridExportCommandResult.RefusedOutOfRange`; HTTP 400).
- While Gleanvolt controls export, its maximum wins: a limit changed in the SolaX app is overwritten at the next "on"
  poll. The tooltip says so.
- **Hand back** still writes the inverter's own original limit (as before Gleanvolt), not the maximum.
- An inverter that reads 0 with no stored original is still refused (`InverterAtZero`): somebody else zeroed it.
- This replaces "On never raises a cap": the owner can now raise it, on purpose, in the box.

**Driver.** `ApplyAsync(target, dryRun, maximumWatts, now, ct)`; `maximumWatts` null keeps the old "restore the
original" behaviour. The original is stored before *any* first write, not only before 0. A reading that equals the last
value Gleanvolt wrote (persisted) or the maximum asked for is not "a cap changed by someone else". The state reports the
limit and the original in watts so the coordinator can seed the default.

**API.** `GET /grid-export` gains `maximumExportPowerKw` (null until seeded); `PUT /grid-export/settings` takes it.

## Revision 2026-12-07 (3): the box is the inverter's export limit

**Why.** The owner wants to see the inverter's export limit in Gleanvolt and set it from there, as in the SolaX app,
accepting the risk. Gleanvolt keeps no hidden "original" any more: the **Maximum export power** is the limit.

**Decided with the owner.**
- The box shows the inverter's limit. **Save** (and `PUT /grid-export/settings` `maximumExportPowerKw`) writes it to the
  inverter at the next poll, like setting it in the SolaX app — whoever controls export, and even while export control
  is switched off. **Only dry run stops it** (then it is logged, not written).
- Under Gleanvolt's control (price, or an API command) export switches between 0 and this value. A Save while export is
  off is kept and written when export turns on.
- When Gleanvolt stops controlling (hand back, or export control switched off) and it had export at 0, it writes this
  value once, so the inverter is not left at 0. This replaces "restore the original".
- Tooltips on the tab explain this model; the old "Gleanvolt does not restore…" texts go.

**My calls.**
- A non-zero limit read from the inverter that differs from the maximum, with no Save pending, *is* the new maximum
  (someone set it in the SolaX app): Gleanvolt adopts it instead of fighting it. The pending Save is persisted, so a
  restart before the poll does not lose it.
- The inverter's reading is published every poll (`inverterLimitKw` in the status), also while export control is off
  (reads are always allowed), and shown on the tab as "Inverter's export limit now: … kW".
- Gleanvolt marks (driver state) that *it* set the limit to 0; that marker, not a stored original, drives the one-shot
  write on release and the `MayStillBeOff` warning (dry run on, or the write failed). The old `solax:exportLimitOriginal`
  and `solax:exportLimitWritten` keys are no longer used; a held original from an earlier build counts as the marker.
- With no maximum known (the inverter read 0 and nobody saved a value), "on" is refused as before (`InverterAtZero`),
  now telling the owner to set the maximum export power.
- The inverter write gate becomes: battery hold live, **or** grid export dry run off. Export control's Enabled no longer
  gates writes; the coordinator writes only what this section allows.

## Revision 2026-12-07 (4): one switch; the API is the tab

**Why.** The owner: the API can do what the Grid export tab can do, nothing more. Without separate API on/off commands,
"Enable export control" *is* price control.

**Decided with the owner.**
- **Enable export control** ticked: Gleanvolt switches export by price — 0 below the minimum or with no price for now,
  the maximum export power at or above it. Ticking it needs an export price feed (refused otherwise).
- Unticked: Gleanvolt does not switch export. If it had export off then, it writes the maximum once at the next poll.
  Afterwards the inverter's limit is what the owner saves.
- **Maximum export power** and its **Save** (tab and API alike) only while export control is unticked; while ticked the
  box shows the value, disabled, and an API change is refused (409). Dry run stops every write.
- Removed: the **Control export by price** checkbox, **Who controls export**, **Hand back to the inverter**, the
  `Api`/`Inverter`/`Price` controller and the API command state, `POST /grid-export/on|off|release`, the
  `priceControl` request field.
- Kept: the minimum price (editable any time), the inverter's live limit line, `GET /grid-export`,
  `PUT /grid-export/settings` with `enabled`, `dryRun`, `minimumPricePerKwh`, `maximumExportPowerKw`.

**My calls.**
- The persisted settings file may still hold the old controller/API-command fields: they are ignored on read. A file
  from an earlier build whose controller was `Price` with Enabled true behaves the same now.
- A Save pending from before Enable was ticked stays pending and is written at the next "on".
- The tab is shown when the inverter supports export control and an export price feed is configured, or while
  Gleanvolt still holds export off (so the owner can get back to it).
