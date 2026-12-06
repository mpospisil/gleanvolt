# Export price feed — design

Date: 2026-12-05. Status: draft for the owner's approval; export terms and versioning decided by the owner.

## Intent

The owner sells surplus solar to the grid at a price that follows the Czech day-ahead spot market, in
15-minute slots. Gleanvolt knows how much was exported in every 15-minute interval
(`energy_intervals.grid_export_kwh`) but has no idea what that energy was worth. Phase 1 brings the
owner's **export price** into Gleanvolt, stores it in the database, and shows it — and what the export
earned — on the Energy page.

Later phases (not designed here) may let charge control weigh exporting against charging the car, or
stop exporting at negative prices. Phase 1 must not block those: the price is held per slot, up to
days ahead, in a form a strategy could read later.

## Goals

- A new external provider kind, **export price**, alongside tariff, solar forecast, weather, vehicle and
  charger: its contract in `Gleanvolt.Providers.Contracts`, its hub in Gleanvolt, its source in the
  `Gleanvolt.Feeds.Hosting` SDK.
- Gleanvolt stores every accepted price slot in SQLite and keeps it as history.
- The Energy page shows the export price and the export earnings per interval, a day total, and the
  price on the chart.
- A first plugin, **spotovky**, in `mpospisil/gleanvolt-feeds`, reading
  [spotovky.cz](https://spotovky.cz/dokumentace.html). The owner enters their export terms on the
  plugin's page; the plugin publishes the resulting export price, not the raw spot price.

## Non-goals (phase 1)

- Charge control, Battery hold, or any strategy reading the export price.
- Spot prices for **import**. The tariff kind stays as it is, with its Low/High rule.
- REST API endpoints, MQTT topics and Home Assistant entities for the export price. (The REST API
  ranks first when exposure comes; it is a later phase.)
- Backfilling history from before the plugin was first connected.
- Billing-grade figures. The page shows an estimate; see *Constraints*.

## Anti-goals

- Gleanvolt guessing a price. No slot published → no price shown, and the earnings read empty, never 0.
- A price changing history. Once a slot has ended and is stored, a later publish (for example after the
  owner edits the export terms) does not rewrite it. The Energy page shows what the price was.
- Coupling to one source. Nothing in Gleanvolt knows about spotovky.cz; the kind is source-agnostic.

## Constraints

- **Earnings are only as good as the export figure.** `grid_export_kwh` comes from the grid meter. On a
  site whose meter misses a phase (see `docs/UNMETERED_GRID_PHASE.md` — the owner's own site misses
  L3) export is under-read by about a third. The Energy page labels earnings as an estimate; the design
  does not try to correct it.
- **spotovky.cz** is a free hobby service with no SLA and no key. Prices are CZK/kWh without VAT
  (`slots[].czk`) and EUR/MWh (`slots[].eur`), 15-minute slots (92/96/100 per day across DST), history
  from March 2026 only. Tomorrow is published from about 13:05 Prague time (404 before), and today and
  tomorrow are republished at 15:00 with the final ČNB rate. Attribution (OTE-ČR, spotovky.cz) is
  requested, not required; the plugin page shows it anyway.
- **SDK release.** A new kind changes the public packages. The SDK packages take the product's
  version (`MajorMinorVersion` in `Directory.Build.props`, 1.5 since 2026-12-06), so they ship with a Gleanvolt
  release; see *Versioning* below. The plugin builds against preview packages in `gleanvolt-feeds/artifacts/feed/`
  until then. No release, tag or package push happens without the owner's explicit yes.
- **Repo conventions apply**: every UI string in `HistoryText.resx` and `HistoryText.cs.resx` ("export"
  stays "export" in Czech); `docs/manual` en+cs pages and screenshots updated and
  `screenshots:check` run; `docs/PROVIDERS.md` gets the kind's section; `docs/DECISIONS.md` a record;
  `docs/IMPLEMENTATION_LOG.md` an entry before each PR; PRs based on `main`, never stacked.

## Approaches considered

| | Approach | Trade-off | |
|---|---|---|---|
| **A** | **A new `export-price` provider kind** with its own hub, contract, SDK source and table. | A new SDK minor version before the plugin can ship from nuget.org. | **Chosen** |
| B | An export price on the existing tariff kind. | Reuses the hub, but the tariff is one selected source: an owner with a Table tariff could not also have a spot export feed. Its Low/High and same-rate rules would have to bend around data that is not a tariff. | Rejected |
| C | The plugin keeps its own price history and shows it on its page. | Nothing reaches Gleanvolt's database or the Energy page. | Rejected |

The owner chose A. The owner also decided that the **plugin** applies the export terms and publishes the
final export price (rather than publishing spot and letting Gleanvolt convert). Consequence accepted:
each future source plugin carries its own export-terms setting.

## Design

### 1. The contract (`Gleanvolt.Providers.Contracts/ExportPrice.cs`)

Namespace `Gleanvolt.Providers.Contracts.ExportPrice`, shaped like the tariff kind:

- `ExportPriceContract`: `Kind = "export-price"`, `Major = 1`, `Minor = 0`,
  `HubPath = "/providers/export-price"`.
- `IExportPriceHub : IProviderHub<ExportPriceWelcome>` with `Task<PublishResult> Publish(ExportPriceData data)`.
- `IExportPriceClient : IProviderClient` with `Task RefreshRequested(RefreshRequest request)`.
- `ExportPriceWelcome : Welcome` with `TimeZone` (IANA) and `Currency` (ISO 4217, the same setting the
  tariff uses: `Tariff:Currency`).
- `ExportPriceSlot(DateTimeOffset Start, DateTimeOffset End, decimal PricePerKwh)` — half-open, UTC.
- `ExportPriceData(DateTimeOffset IssuedAt, RequestId? InReplyTo, string Currency, IReadOnlyList<ExportPriceSlot> Slots)`.

The price is what the owner is **paid** per exported kWh, in the welcome's currency. It may be negative
(the owner pays to export).

Rules Gleanvolt checks on every publish (any failure → nothing changes, every problem listed in
English, as for the tariff):

- 1 to 2000 slots; `currency` equals the welcome's.
- Every time in UTC; each slot at least 5 and at most 60 minutes long.
- Slots in order and not overlapping. **Gaps are allowed** (unlike the tariff): a missing hour is "no
  price", which the page shows as such.
- No slot ends more than 7 days ahead; no slot starts more than 7 days back.

### 2. Gleanvolt: the hub and the kind

- `Gleanvolt.Hosting/ExportPrice/ExportPriceHub.cs` and the kind's registration, following the weather
  kind (`Gleanvolt.Hosting/Weather/`).
- **Enabled** whenever a provider of this kind has been accepted on Settings → Plugins; there is no
  built-in source and no selection to switch.
- **One provider at a time**: `RemembersProvider = true`, as for the charger and car — the first one
  that says hello owns the price history until the owner forgets it. Two feeds writing the same slots
  would make history depend on who published last.
- Gleanvolt sends `RefreshRequested` after each hello and then hourly. The plugin also publishes
  unprompted whenever its data changes.

### 3. Storage

- A new table `export_prices` in the **energy database** (the file `SqliteEnergyIntervalStore` owns),
  added as schema migration 2 so migrations stay in one list:

  ```sql
  CREATE TABLE IF NOT EXISTS export_prices (
      slot_start     TEXT PRIMARY KEY,   -- UTC
      slot_end       TEXT NOT NULL,      -- UTC
      price_per_kwh  REAL NOT NULL,      -- what the owner is paid; may be negative
      currency       TEXT NOT NULL,
      provider_id    TEXT NOT NULL,
      issued_at      TEXT NOT NULL,      -- the publish it came from
      stored_at      TEXT NOT NULL
  );
  ```
- A new `IExportPriceStore` in `Gleanvolt.Core/Interfaces`: `UpsertAsync(slots, origin, now)`,
  `GetSlotsAsync(from, to)`, `PruneAsync(retention)`.
- **Merge rule on publish**: a slot that **has not ended** at `now` is inserted or replaced. A slot that
  has ended is inserted only if nothing is stored for its start, so a late publish can fill a gap but
  never rewrites history. A stored slot that a new publish overlaps without matching its start (e.g.
  hourly replacing quarter-hourly) is deleted first, but only for slots that have not ended.
- Pruned with the energy rows, on `EnergyMonitor:RetentionDays`.
- Where the class lives (inside `SqliteEnergyIntervalStore` or a sibling sharing the file and the
  write lock) is the builder's call; the store's single-writer rule must hold.

### 4. Energy page

- `Energy.razor` loads the day's slots beside the intervals. An interval's price is the time-weighted
  average of the slots that overlap it. With 15-minute intervals and 15-minute slots that is 1:1; an
  hourly source covers four intervals; a longer `EnergyMonitor:Interval` averages several slots. An
  interval any part of which no slot covers has no price (and no earnings).
- **Table**: two new columns, *Export price* (currency/kWh) and *Export earnings*
  (`grid_export_kwh × price`). An interval with no slot shows "–", not 0.
- **Day total** above the table: export earnings for the day, and how many intervals had no price.
- **Chart**: the export price as a step line on a second y-axis, the line broken where there is no
  price. The arithmetic goes into `EnergyChartSeries` (tested), `charts.js` draws it.
- A note under the chart: earnings are an estimate from the grid meter's export reading.
- The page still works with no export-price provider: the columns and the line are hidden when the day
  has no slots at all.

### 4a. Settings

- `ProviderSections.SettingsPath` and `ExternalProvidersForm.KindName` get the new kind. Its section,
  which frames the plugin's page (where the export terms are edited), goes on the **Forecast & prices**
  tab beside the tariff. Strings in both resx files; the manual's en+cs Settings pages and their
  screenshots are updated.

### 5. SDK (`Gleanvolt.Providers.Client`, `Gleanvolt.Feeds.Hosting`)

- `Gleanvolt.Providers.Client/ExportPrice/ExportPriceProvider.cs`, as for the other kinds.
- `IExportPriceSource` lives in `Gleanvolt.Providers.Client/ExportPrice/ExportPriceProvider.cs`, like
  `ITariffSource`, with the same shape:
  `Task<ExportPriceData> GetPricesAsync(ExportPriceWelcome site, CancellationToken ct)` (not nullable;
  a source with nothing to publish throws or reports its status, as the tariff source does).
- `Gleanvolt.Feeds.Hosting`: `FeedPluginHost.CreateExportPriceBuilder<TFeed>(args, plugin)`. The host asks the source on every
  refresh request; the source can also push via an injected publisher for unprompted publishes (as
  the tariff sample's `MidnightPublisher` does).
- A shared contract test in `Gleanvolt.Providers.Testing` so any plugin can check its output against
  the publish rules.
- The README lists the fourth kind.

### 6. The spotovky plugin (`gleanvolt-feeds/spotovky/`)

- Laid out like `openweather/`: `Gleanvolt.Plugin.Spotovky.slnx`, `src/`, `tests/`, its own README,
  page texts in `Resources/PageText.resx` + `.cs.resx`, a row in `plugins.json` and the repo README.
- **Source**: REST `GET https://api.spotovky.cz/v2/prices/{yyyy-MM-dd}` for yesterday, today and
  tomorrow (404 for tomorrow before ~13:05 is normal, not an error). Not MQTT. Each publish carries
  every slot it has from the start of yesterday to the end of tomorrow; Gleanvolt's merge rule keeps
  history intact.
- **Polling**: on each refresh request; every 15 minutes from 13:00 to 15:30 Prague time until tomorrow
  is `complete`; once more after 15:00 for the final ČNB rate (the publish replaces future slots only).
  Known limitation, accepted: spotovky.cz also re-converts **today's** CZK prices at 15:00, and slots
  that ended before then keep the earlier rate (a small difference).
- **Currency**: CZK uses `slots[].czk` (CZK/kWh); EUR uses `slots[].eur / 1000` (EUR/kWh). Any other
  currency in the welcome → `NeedsOwner(..., NotSetUp)` with a message that spotovky.cz prices only CZK
  and EUR.
- **Export terms on the page** (the owner's decision, matching their contract):
  `export price = spot − fee`, one setting, the fixed fee per kWh in the welcome's currency (default 0,
  may not be negative). Negative spot prices pass through: the fee is subtracted from them too, so a
  spot of −0.50 with a fee of 0.30 publishes −0.80. No percentage, no floor. A change of the fee
  republishes at once (future slots only, by the merge rule).
- The page shows today's and tomorrow's export prices as a small table or chart, the terms, the status,
  and "Prices: OTE-ČR via spotovky.cz".
- Released later as `spotovky-v1.0.0` through gleanvolt-plugin-release, image
  `ghcr.io/mpospisil/gleanvolt-plugin-spotovky`; port: the next free one in the plugin port list.

### 7. Versioning (the owner's decision)

The owner moved the product line to **1.5** on 2026-12-06 (`MajorMinorVersion` bumped in PR #520).
Development and testing happen on 1.5: the SDK goes out as **1.5.0-preview.N** NuGet packages, and the
plugin builds against those. The owner tries it on the Pi with a local arm64 build (the Pi's
`IMAGE_TAG=1.4.0` pin is not moved). The official 1.5.0 release, and moving the plugin's
`GleanvoltSdkVersion` to a stable 1.5.0, happen only when everything is developed and tested and the
owner says so.

### 8. Order of work

1. Gleanvolt: contract, hub, store, Settings section, Energy page, SDK additions, docs — one PR (or
   two: kind + store, then the page), each based on `main`, with a dev sample publisher for testing
   without the plugin.
2. Publish 1.5.0-preview SDK packages; build the spotovky plugin
   against them (a PR in gleanvolt-feeds).
3. Try it on the Pi with a local build; ask the owner before any release.

## Calls made in this design (the owner may overrule)

- The kind's id `export-price`; the price is the final paid price, may be negative.
- Gaps between slots allowed; slots 5–60 minutes.
- One provider at a time (`RemembersProvider`).
- History frozen once a slot has ended; republishing only fills gaps.
- Storage in the energy database as migration 2, pruned with the energy rows.
- REST, not MQTT, for spotovky.cz; yesterday–tomorrow per publish.
- No API/MQTT/HA exposure in phase 1.
- An interval's price is the time-weighted average of its overlapping slots; partly uncovered → none.
- `IExportPriceSource` in `Providers.Client`, non-nullable, as `ITariffSource`.
- The kind's Settings section on the Forecast & prices tab.

## Deferred

- **Provisional prices.** A per-slot flag letting a source replace an estimate after its slot ends (US
  real-time markets that settle late; spotovky.cz's 15:00 re-conversion). The owner decided on
  2026-12-05 to leave it out of phase 1 and add it if needed; it would be a contract minor version
  (an optional field older providers omit).

## Left to the builder

- Class layout of the store; chart colours and axis formatting within the existing chart style;
  exact resource wording; test structure; the plugin's port number.
