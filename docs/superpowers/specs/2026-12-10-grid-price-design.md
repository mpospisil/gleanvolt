# Grid prices: import and export prices, tariff or spot, and price rules for charging and export

Date: 2026-12-10. Status: approved 2026-12-10 (two export prices, low and high).

## Why

Owners buy and sell grid energy on different terms. Some pay a fixed two-rate tariff, some pay spot prices
plus distribution and a supplier fee, and many mix the two (a fixed import tariff and spot export, say). Today
Gleanvolt models these unevenly:

- **Import** is only a *rate*: the tariff (Table or a tariff plugin) says low or high, and the only control is
  the per-mode tick box *low tariff only*. Nothing compares an import price against anything, and no source
  delivers a spot import price at all.
- **Export** is only a *price*: the export-price plugin kind (Spotovky) publishes slots, and grid export
  control exports when the price is at or above a minimum. A fixed buy-back price has no source.

The aim: Gleanvolt knows the **final import price** and the **final export price** for every slot, whatever
contract produced them, and the owner chooses which price a rule judges by — the final price, or the raw spot
price without distribution and supplier fee. *Low tariff only* becomes one case of a more general rule: buy
grid energy only when the import price is at or below a limit. Grid export gets the mirror rule.

## Goals

1. **One plugin kind for priced slots, `grid-price`**, replacing `export-price`. Each slot carries an import
   and/or an export price, each as spot and final.
2. **Spotovky publishes import prices too**: spot plus the owner's import supplier fee.
3. **The tariff gains export prices**: a low and a high export price beside the import ones, on the Table and
   from a tariff plugin.
4. **The owner says how each direction is priced**: *fixed* (the tariff's prices are the whole price) or
   *spot* (the grid-price plugin's price, plus, for import, the tariff's price as distribution).
5. **Gleanvolt resolves the final import and export price** for any instant from those settings, in one place.
6. **A grid energy rule per mode** replaces *low tariff only*: any time, low tariff only, or at most a price,
   judged by the final or the spot price. FastNoBattery and SolarGrid wait through slots the rule forbids;
   Targeted plans around them.
7. **Grid export's minimum price** can be judged by the final or the spot price, and works with a fixed export
   price from the tariff, not only with a plugin.

## Non-goals

- Targeted choosing the *cheapest* slots. This step only forbids slots; cheapest-slot planning can come later
  on the same price timeline.
- Import cost on the Energy page (cost columns, cost per day). The import price is shown and resolved; costing
  history is a later step.
- A price rule for the house battery (charging it from the grid when cheap).
- More than two rates, or a different low/high schedule for export than for import.
- Any change to how the tariff's low/high *times* are entered or published.

## Anti-goals

- **The HDO times are never entered twice.** The low/high times live in Gleanvolt's tariff only; no plugin
  asks for them.
- **An unknown price never lets money out.** A slot whose price the rule needs but Gleanvolt does not know is
  forbidden for charging and off for export, and the status says why.
- **Existing automations keep working for one release.** The `low_tariff_only` API fields, endpoints and Home
  Assistant switches keep working as aliases of the new rule's *low tariff only* case.
- **A site with only a tariff and no plugin loses nothing.** Low tariff only behaves exactly as it does today.

## Constraints

- The SDK is on 1.5.0-preview.N and Spotovky is the only `export-price` implementation, so the kind can be
  replaced rather than versioned. Previews go out only when Martin says so.
- Every PR is based on main (no stacked PRs).
- UI text goes through resources, in English and Czech; import/export stay untranslated in Czech.
- The user manual (en + cs) and its screenshots, docs/HOME_ASSISTANT.md's entity table, DECISIONS.md and
  IMPLEMENTATION_LOG.md are updated with the PRs that change them.

## Approaches

### Who adds distribution to a spot import price

1. **The plugin.** Spotovky would hold the supplier fee, the distribution prices and the HDO times, and send
   the whole import price. Gleanvolt would take it as given. Rejected: the HDO times would live in two places
   and drift, and a drifted time means charging at the expensive rate.
2. **Gleanvolt (chosen).** The plugin sends spot plus supplier fee; Gleanvolt adds the tariff's price for the
   rate in force, which for a spot customer means distribution. The HDO times stay in one place, and the
   plugin's settings stay small.

### How import prices reach Gleanvolt

1. **Keep `export-price`, add a separate `import-price` kind.** Two pairings, two stores, two pages for what
   is usually one source.
2. **Add optional import fields to `export-price`** (a minor contract bump). Cheap, but the name then lies.
3. **One `grid-price` kind replacing `export-price` (chosen).** One plugin, one pairing, both directions per
   slot; the rename costs little while the SDK is in preview.

### Names

`grid-price` names what is priced: energy crossing the grid connection, either way. It separates cleanly from
**tariff**, which answers *when* (low/high times, plus fixed prices per rate). Rejected: `energy-price` (reads
as the energy part of a bill, the part without distribution), `spot-price`/`market-price` (the slot carries
the final price too, and a non-spot dynamic supplier fits it), plain `price` (collides with the tariff's).

## Design

### The `grid-price` contract (Gleanvolt.Providers.Contracts, SDK)

| Was | Becomes |
|---|---|
| kind `export-price`, hub `/providers/export-price` | kind `grid-price`, hub `/providers/grid-price`, Major 1, Minor 0 |
| `IExportPriceSource.GetPricesAsync` | `IGridPriceSource.GetPricesAsync` |
| `ExportPriceContract`, `IExportPriceHub`, `IExportPriceClient` | `GridPriceContract`, `IGridPriceHub`, `IGridPriceClient` |
| `ExportPriceWelcome`, `ExportPriceData`, `ExportPriceSlot` | `GridPriceWelcome`, `GridPriceData`, `GridPriceSlot` |
| `ExportPriceProviderConnection`, `AddGleanvoltExportPriceProvider<T>` | `GridPriceProviderConnection`, `AddGleanvoltGridPriceProvider<T>` |

```csharp
public sealed record GridSlotPrice(decimal SpotPerKwh, decimal FinalPerKwh);

/// Import, Export: at least one is set. Either may be negative.
public sealed record GridPriceSlot(DateTimeOffset Start, DateTimeOffset End, GridSlotPrice? Import, GridSlotPrice? Export);
```

- **Import.FinalPerKwh** is what the plugin knows the owner pays per kWh *before distribution*: for Spotovky,
  spot + the import supplier fee. **Export.FinalPerKwh** is what the owner is paid: for Spotovky, spot − the
  export fee (today's rule).
- The checks are today's `ExportPriceRules` (UTC, 5–60 min slots, order, no overlap, 7 days each way, 2000
  slots, currency), plus: a slot with neither direction is refused.
- `export-price` is removed, not aliased. The Pi's Spotovky has to be re-paired once after upgrading; the
  release notes say so.

### Storage and API (Gleanvolt)

- `export_prices` becomes `grid_prices` (schema v3): import spot/final and export spot/final columns, each
  nullable. Migration copies every stored export price into export **final** with export spot null (the raw
  spot was never stored), so Energy-page earnings history survives.
- `IExportPriceStore`, `ExportPriceHub`, `ExportPriceFeed`, `ExportPriceRules`, `ExportPriceRefreshWorker`
  become `IGridPriceStore`, `GridPriceHub`, `GridPriceFeed`, `GridPriceRules`, `GridPriceRefreshWorker`.
- REST: `GET /api/v1/grid-prices` returns the slots as stored. `GET /api/v1/export-prices` stays for one
  release, answering with each slot's resolved export final price, marked deprecated in the OpenAPI document.

### The tariff gains export prices and pricing kinds

`tariff.json`'s shared part (beside `LowPricePerKwh`/`HighPricePerKwh`) gains:

| Field | Meaning |
|---|---|
| `ImportPricing` | `Fixed` (default) or `Spot` |
| `ExportPricing` | `Fixed` (default) or `Spot` |
| `ExportLowPricePerKwh`, `ExportHighPricePerKwh` | what a kWh exported in low / high tariff earns, for `ExportPricing = Fixed`; nullable |

- With `ImportPricing = Spot`, the existing low/high import prices mean **distribution** (and any other per-kWh
  charge the owner pays on top of the plugin's price). The Settings labels change with the choice, so the
  owner sees "Distribution, low tariff" rather than "Price, low tariff".
- Export prices follow the same low/high times as import, on weekdays and weekends alike: the Table has one
  schedule, and the export prices are the two rates' prices on it.
- The tariff plugin contract's `TariffWindow` gains `ExportPricePerKwh` (nullable, Minor 3 → 4), the window's
  own export price, the way `PricePerKwh` is the window's own import price.
- Choosing `Spot` for a direction needs a paired grid-price plugin; Settings warns while none is paired, and
  the rule below treats the price as unknown.

### Resolving the price (one place, Core)

A `GridPriceResolver` (name the builder's call) answers, for an instant: import final, import spot, export
final, export spot — each nullable.

| Direction, pricing | Final | Spot |
|---|---|---|
| Import, Fixed | tariff price at the instant (`TariffTimeline.PriceAt`) | null |
| Import, Spot | slot `Import.FinalPerKwh` + tariff price at the instant; null if either is missing | slot `Import.SpotPerKwh` |
| Export, Fixed | tariff export price at the instant (window's own, else the rate's) | null |
| Export, Spot | slot `Export.FinalPerKwh` | slot `Export.SpotPerKwh` |

For Import Spot with tariff *None*, there is no rate and no distribution price: the final price is unknown and
Settings says a tariff is needed. (The owner whose distribution is flat enters a Table with no low periods and
the same price for both rates.)

The resolver also produces a **price timeline** (contiguous slots with all four values) for the charts, the
API and the gate below.

### The grid energy rule (charging)

> **Changed 2026-12-10 (Martin, before PR 4):** no rule kinds and no basis for charging. The rule is "charge only
> when the price is at or under the limit", judged by the resolved **final** import price; *low tariff only* is the
> limit set to the tariff's low price. See the plan's PR 4 calls. The text below is the original design.

Replaces `LowTariffOnly` / `ILowTariffSettings`:

```csharp
public enum GridEnergyKind { Any, LowTariff, MaxPrice }
public enum PriceBasis { Final, Spot }
public sealed record GridEnergyRule(GridEnergyKind Kind, decimal? MaxPerKwh = null, PriceBasis Basis = PriceBasis.Final);
```

- Per mode for **FastNoBattery** and **SolarGrid** (`IGridEnergySettings`, persisted like today's flags), and
  per request for **Targeted** (replacing `TargetedChargeConstraints.LowTariffOnly`; *sun only* stays as is).
- **Any**: no restriction. **LowTariff**: a slot is allowed when the tariff's rate is low — today's behaviour
  exactly. **MaxPrice**: a slot is allowed when the import price on the chosen basis is ≤ the limit; unknown
  is not allowed. `Spot` basis with `ImportPricing = Fixed` is refused when saved.
- `TariffGate` becomes `GridGate(bool Allowed, DateTimeOffset? NextChange, reason)`, built from the rule and
  the price timeline; `TariffWait` becomes `GridWait` with reasons that name what is waited for ("price 4.12
  above 2.50 until 13:00", "no price known after 23:59"). Targeted's `WithHighTariffForbidden` becomes
  "forbid every not-allowed slot".
- SolarGrid keeps today's meaning: while forbidden it waits, solar share included, exactly as low tariff
  only does now.

### Grid export

`IGridExportSettings` gains `PriceBasis` (default `Final`). `GridExportPriceRule` decides from the resolved
export price on that basis instead of from raw slots. Grid export control needs *a known export price* to
switch on: a grid-price plugin with export, or `ExportPricing = Fixed` with export prices entered. The Grid
export page's chart and the Energy page's earnings use the resolved export final price.

### Surfaces

- **Settings → tariff**: import pricing and export pricing choices; export low/high prices; labels per choice.
- **Mode settings** (where the low-tariff tick boxes are now): the rule as any / low tariff only / at most
  `[price]` judged by final or spot.
- **Grid export page**: basis choice beside the minimum; the chart shows final, and spot when known.
- **Energy page**: the import price line on the price chart (final, spot when known).
- **REST API**: new grid-energy-rule endpoints per mode and on Targeted requests; the low-tariff-only
  endpoints and fields stay for one release, mapping `true` to `LowTariff` and `false` to `Any`, and reading
  `true` only when the rule is `LowTariff`.
- **Home Assistant (MQTT)**: a select per mode (any / low tariff / max price) and a number for the limit; the
  `*_low_tariff_only` switches stay for one release as aliases. docs/HOME_ASSISTANT.md's table gets the rows.
- **gleanvolt-ha** and **gleanvolt-mcp** follow the API (the MCP's checked-in OpenAPI copy is regenerated).

### Spotovky (gleanvolt-feeds)

Implements `IGridPriceSource`. Settings: the existing export fee, plus an **import supplier fee**. Publishes
both directions per slot: import spot and spot + import fee, export spot and spot − export fee. Moves to the
SDK preview that carries `grid-price`. tariff-sample adds an example export price to its windows.

## Delivery order (separate PRs, each on main)

1. **Contract and plumbing**: `grid-price` kind, SDK, hub, store migration, `/grid-prices` + deprecated
   `/export-prices`. Grid export behaves as before, from export final.
2. **Spotovky** on the new SDK preview, with import prices (gleanvolt-feeds; after a preview Martin approves).
3. **Tariff and resolver**: pricing kinds, export prices on Table and tariff contract, the resolver and price
   timeline, Energy and Grid export charts on resolved prices, tariff-sample.
4. **Rules**: grid energy rule replacing low tariff only (gate, wait, Targeted, settings, API, MQTT, aliases),
   grid export price basis.
5. **Clients**: gleanvolt-ha and gleanvolt-mcp.

## Market check: do two prices per direction cover Czech and German contracts? (2026-12-10)

| Case | Final price per kWh | Covered by |
|---|---|---|
| CZ fixed import, D25d/D45d/D56d… | supplier VT/NT price + distribution VT/NT + flat per-kWh charges (system services, tax; POZE is 0 in 2026 and 2027) | Table, low/high import price |
| CZ spot import | spot + supplier fee + the above distribution and charges | plugin final + Table low/high as distribution |
| CZ export, fixed buy-back or spot − fee | no distribution on export; one price, or the supplier's spot formula | Table export price, or plugin final |
| CZ 2027 tariff structure | starts at VN/VVN; low voltage households keep VT/NT in 2027 | no change |
| DE single-rate or HT/NT import | flat or two-rate working price incl. network charge, taxes, levies, 19 % VAT | Table |
| DE dynamic import (mandatory offer since 2025) | (spot + fixed parts) × 1.19 | plugin final incl. VAT on spot + Table as distribution incl. VAT (VAT distributes, so adding works) |
| DE §14a module 3 import | **three** network-charge levels (NT/ST/HT), time windows fixed per quarter by the network operator, usually one daily schedule | not the Table; a tariff plugin can publish it today: each window carries its own `PricePerKwh`, NT as rate Low, ST/HT as High |
| DE EEG feed-in, plants since 25 Feb 2025 with a smart meter | fixed, but **zero in quarter hours with negative spot** | grid-price plugin computing export final (fixed or 0); the Table cannot know spot |

Findings: no Czech or German contract prices export differently on weekends, and weekday/weekend differences
live in the schedule, not the prices. **Two export prices are enough; four are not needed.** The Table stays
two-rate. Germany's three-level module 3 and the EEG negative-price rule are carried by plugins: a tariff plugin
with per-window prices, and a grid-price plugin whose export final already applies the owner's terms. So
`ExportPricing = Spot` really means *priced by the grid-price plugin*; the builder may name it accordingly.

## Calls made in writing this up (not discussed)

- Unknown price = forbidden for charging, off for export.
- Spot basis is refused with fixed import pricing; Import Spot with tariff None has no final price.
- Migrated history keeps export final only; the raw spot was never stored.
- A past day with no stored slots and fixed export pricing is priced at today's fixed export prices, and the
  Energy page says so (the same honesty rule as the export chart's minimum).
- The old low-tariff-only API, fields and HA switches live for one release as aliases.
- `export-price` is removed, not aliased; Spotovky is re-paired once.

## Left to the builder

- Class names inside Gleanvolt beyond those listed here (resolver, timeline types), and file layout.
- The exact wording of reasons and labels (through resources, en + cs).
- How the price timeline merges slot edges with tariff edges.
- Whether the rule's settings live in the existing charge-settings file or beside it.
