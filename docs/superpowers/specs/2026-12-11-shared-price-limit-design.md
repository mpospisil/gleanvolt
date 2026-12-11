# One price limit for all modes — design

2026-12-11. Agreed in conversation; approach A.

## Why

On 2026-12-11 the Pi's car waited through a whole low-tariff afternoon in FastNoBattery. The tariff's low import
price is 3.574 CZK/kWh; the Fast tab's price limit field prefilled it formatted as `0.00`, so ticking the box
saved **3.57**, and 3.574 > 3.57 held every slot back. The status said "Import price 3.57 above 3.57, no price known
after 16:50", which hid both the rounding and the fact that nothing in the next 48 h passes.

Behind the bug is a design the owner does not want: three separate limits (Fast, SolarGrid, each Targeted request),
each with its own number field, that can disagree. He wants **one value**, a persistent number he types once on
Settings, and on each mode only a tick that says what the limit is.

## Goals

- One stored price limit value for FastNoBattery, SolarGrid and Targeted.
- It is set at the **top of Settings → Forecast & prices** (`/settings/forecast-prices`, the tab he calls "Solar
  forecast"), above Solcast, weather and the tariff: the highest-priority item there.
- It is a **typed, persistent number**. Changing the tariff does not move it.
- Each mode keeps its own **on/off tick** on its Plan tab, with a label stating the limit and where it is set; no
  number field on the Plan tabs.
- Prices keep their decimals end to end: what the owner types (e.g. 3.574) is what is stored, compared and shown.
- Wait messages that are true at a glance.

## Non-goals

- The limit following the tariff's low price automatically.
- Per-mode values, or a per-request value for Targeted.
- Any change to what the gate decides (`PriceGate`): at or under the limit charges, above or unknown waits.

## Anti-goals

- Any path (web, API, Home Assistant, MCP) that leaves two different limit values in force.
- A value shown to the owner that differs from the one compared (rounding on display or on save).

## Approaches considered

- **A. One shared value in the charge settings — chosen.** `charge-settings.json` holds one value plus a tick per
  mode; the controller combines a mode's tick with the shared value each poll. Most surfaces touched, but nothing left
  that can drift.
- **B. Store it in `tariff.json`.** Rejected: a tariff plugin that pushes the tariff would own the owner's charging
  decision.
- **C. Keep three values, Settings writes all of them.** Rejected: HA or the API could still change one alone, and
  they drift again — the thing being removed.

## Design

### Storage and core

- `charge-settings.json` gains `priceLimitPerKwh` (decimal, null while none is set). The per-mode entries
  (`fastNoBatteryPriceLimit`, `solarGridPriceLimit`) keep their `enabled`; on every save their `maxPerKwh` is written
  as the shared value too, so an older build started on the same file behaves the same.
- `IChargePriceLimitSettings` gets the shared value (read and set) and per-mode on/off. `LimitFor(mode)` keeps
  returning a `ChargePriceLimit(enabled, sharedValue)`, so `PriceGate`, `PollingService` and the strategies are
  unchanged.
- **Migration** (my call): when the file has no `priceLimitPerKwh`, seed it from the tariff's low import price
  (`ChargePriceLimitRules.FromLowTariffOnly`); without one, from Fast's saved `maxPerKwh`, then SolarGrid's. On the
  Pi this gives 3.574, not the 3.57 saved by mistake. Ticks are kept as they are.
- Range stays −100 to 100. Values are kept as entered, up to 4 decimals.
- **Clearing the value** (my call): refused while any mode's tick is on, with a message naming the modes, so a tick
  is never on with no limit behind it.

### Targeted

- A targeted request carries only on/off (`TargetedChargeConstraints.PriceLimit.Enabled`). The value is the shared
  one, read when the plan is built and at every replan, so changing it on Settings applies to a running target.
- An API or MCP request that still sends `priceLimit.maxPricePerKwh` (deprecated, one release) sets the shared value,
  logged with its source.

### Web UI

Settings → Forecast & prices, first section on the page (a new `PriceLimitForm`, saved on its own like the other
forms there):

```
Price limit   [ 3.574 ] CZK/kWh      Save
Modes you tick on the Plan page charge only while import costs at most this.
Your tariff's low rate is 3.574.
```

Plan → Fast, SolarGrid and Targeted (`PriceLimitOption` loses its text field):

```
[x] Price limit: charge only while import costs at most 3.574 CZK/kWh
    Set in Settings → Forecast & prices.
```

- With no value set the tick is greyed out and the line links to the Settings section.
- The existing "waiting until …" state line stays.
- Every new string in both `PlanText`/`SettingsText` `.resx` and `.cs.resx`.

### Prices on screen

- One formatter for prices: at least 2 decimals, up to 4, trailing zeros dropped (`0.00##`): 3.574 → "3.574",
  3.5 → "3.50". Used by the Settings field, the Plan label, `PriceWait`, and the overview narrative.
- `PriceWait`: when nothing in the known prices is at or under the limit, say so — "Import price 3.574 above 3.57;
  nothing at or under the limit in the next 48 h; waiting (Fast, price limit)." When the known prices end on another
  day, the time carries the date.

### API (`/charging/price-limit`)

- GET adds a top-level `maxPricePerKwh` (the shared value). The per-mode objects keep `enabled`, and their
  `maxPricePerKwh` echoes the shared value (deprecated).
- PUT accepts a top-level `maxPricePerKwh` and per-mode `enabled`. A per-mode `maxPricePerKwh` is still accepted for
  one release and sets the shared value; two different per-mode values in one request are a 400.
- `low-tariff-only` endpoints (already deprecated): on sets the mode's tick; when no shared value exists it seeds it
  with the low price.
- The OpenAPI copy in gleanvolt-mcp is regenerated afterwards.

### Home Assistant (MQTT discovery)

- New number `price_limit_max` (the shared value). Switches `fast_price_limit`, `solar_grid_price_limit`,
  `target_price_limit` stay as they are.
- `fast_price_limit_max`, `solar_grid_price_limit_max`, `target_price_limit_max` become deprecated aliases: state is
  the shared value, a command sets it. Removed in the release after next, like the low-tariff-only switches.
- `docs/HOME_ASSISTANT.md` table: a row for `price_limit_max`, the three old numbers marked deprecated.

### Other repos (follow-ups, separate PRs)

- **gleanvolt-ha:** one number entity for the shared value; per-mode switches unchanged.
- **gleanvolt-mcp:** `gleanvolt_set_price_limit` takes one value plus per-mode on/off; regenerate the OpenAPI copy.
- Both keep working against the new controller meanwhile through the deprecated per-mode fields.

### Docs

- Manual en + cs: `setting-up/solar-forecast.mdx` (the new section, first), `using/modes/fast.mdx`, `solar-grid.mdx`,
  `targeted.mdx`; screenshots regenerated, `screenshots:check` run.
- `docs/DECISIONS.md`: one shared limit replaces per-mode limits, and why (the 3.57/3.574 afternoon).
- `docs/IMPLEMENTATION_LOG.md` entry before the PR.

## Left to the builder

- Names of new types, members and resource keys.
- Where the price formatter lives (Core, so `PriceWait` can use it).
- Test layout. At least: the 3.574 round trip (field → store → gate allows the low slot), migration seeding,
  clearing refused while ticked, the API alias paths, the HA alias numbers, and the 48 h wording.
