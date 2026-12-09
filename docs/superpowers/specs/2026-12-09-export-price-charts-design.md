# Export price charts: prices on Grid export, export and price on Energy

Date: 2026-12-09. Status: agreed in discussion, awaiting approval.

## Why

#520 put the export price on the Energy page's day chart as a fourth kind of line on a third axis (W, %, CZK/kWh).
The chart got harder to read, and the place where the owner looks at prices and sets up the price plugin
(Settings → Forecast & prices) sits apart from the page that acts on them (Grid export). The aim is simpler
charts: each one answers one question, and the prices sit beside the control that uses them.

## Goals

1. **Grid export page shows the prices.** An *Export price* section at the top of the page: a chart of today's
   and tomorrow's export prices, with the plugin's own page (its settings) below it, collapsed by default.
2. **The section moves.** It leaves Settings → Forecast & prices; Grid export is its only home.
3. **The Energy day chart goes back to what it was before #520.** No price line, no price axis.
4. **A second chart on the Energy page**, *Export and price*, shown on days with export prices: the energy
   exported per 15-minute interval and the export price over the day.
5. The Energy table stays as it is now (price and earnings columns, day earnings line, unpriced note).

## Non-goals

- No change to the export price store, the feed contract, the SDK or the REST API.
- No change to how grid export control decides (minimum, maximum, dry run).
- No price chart in Settings, on the Overview, or in the plugin itself.

## Anti-goals

- A site whose inverter cannot control export, or that runs without an inverter, must not lose its export
  price settings: the export price still drives the Energy page's earnings.
- A past day's chart must not show today's minimum price as if it had been in force then.

## Decisions

### Grid export page

- **Who sees it.** The nav link and the page show when an export price plugin is connected, whatever the
  inverter can do, *or* by today's rule (`GridExportNavLink.Shown`: supported and feed, enabled, or holding
  export off). "Plugin connected" is read from `IExternalProviders` for kind `export-price`, not from
  `GridExportStatus`, because without an inverter there is no poll and so no status.
- **Layout, top to bottom:**
  ```
  Grid export
  ── Export price ─────────────────────
  [ chart: today | tomorrow, CZK/kWh ]
  ▸ Plugin settings (<plugin name>)      ← <details>, closed by default
  ── Export control ───────────────────
  (current setup and status; or the not-supported line; or "no poll yet")
  ```
  The export price section renders independently of `GridExportStatus`: it does not wait for the first poll and
  shows when the inverter is unsupported. With no plugin connected the section shows the existing
  "no plugin" panel (`ExternalProviderPanel`), as Settings does today.
- **The chart:**
  - Midnight today to midnight tomorrow in the site's time zone; stepped line, one step per price slot.
  - A "now" marker.
  - Tomorrow empty until its prices arrive, with a note that they usually come in the early afternoon.
  - Price axis labelled with the feed's currency per kWh; when any price is below zero the axis includes zero,
    with a zero line.
  - **Minimum export price as a dashed line**, only while export control is enabled. It follows the setting
    live: changing the minimum below redraws it.
  - Hover: slot time and price.
  - Prices refresh while the page is open (the feed refreshes hourly; tomorrow appears in the afternoon) and
    the day rolls at midnight.
- **Moved, not copied.** `ExternalExportPricePanel` leaves `ForecastPrices.razor`.
  `ProviderSections` maps `export-price` to `/grid-export#export-price`. The grid export "no feed" line points
  to the section on the same page rather than to Settings.

### Energy page

- **Main chart:** the #520 additions come out by hand (not `git revert`: the same commit added the table):
  the `ExportPrice`/`HasExportPrice`/`ExportPriceUnit` fields and their computation in `EnergyChartSeries`, the
  price series and `price` scale/axis in `renderEnergyDayChart`, the `exportPrice` legend key in `ChartText`,
  and the tests that cover them. `HistoryText.SeriesExportPrice` is reused by the new chart if its wording fits,
  otherwise removed.
- **New chart "Export and price"**, below the main chart, shown only when the day has price slots (the same
  `_hasPrices` as the table columns):
  - Bars: `GridExportKwh` per interval, kWh, left axis. Same figure as the table's grid export column.
  - Stepped line: the export price per interval (`EnergyExportPrices.PriceFor`, matched by instant as now),
    right axis, currency/kWh; zero included when any price is negative.
  - No minimum-price line.
  - Hover: time, kWh exported, price, that interval's earnings (`EnergyExportPrices.EarningsFor`).
  - Mixed currencies on one day: price line drawn, the earnings in the hover shown as a dash, matching the table.

### Wording, docs

- "Export price", not "spot price": a plugin may report a fixed buyback rate.
- Every new string in both the `.resx` and the `.cs.resx` of its area (GridExportText, HistoryText).
- Manual en + cs: `using/grid-export.mdx` gains the price section and chart; `setting-up/export-price.mdx`
  points to Grid export instead of Settings; `using/energy.mdx` describes the new chart and drops the price
  line from the main chart; `setting-up/settings.mdx` loses the section. Screenshots regenerated and
  `screenshots:check` run.
- `docs/DECISIONS.md`: the export price section's home moves from Settings to Grid export, and the Grid export
  page now shows on a price plugin alone.
- `docs/IMPLEMENTATION_LOG.md` entry before the PR.

## Approaches considered

1. **A new uPlot chart for each page, fed by a small C# series record** (like `EnergyChartSeries`). **Chosen**:
   it is how every chart in the app is built, and the C# side is testable.
2. *Reuse the Forecast chart for prices.* Rejected: it is shaped around solar watts and weather; prices would
   need special cases in it.
3. *Let the price plugin draw its own chart in its page.* Rejected: every price plugin would need one, and the
   minimum line belongs to Gleanvolt, not the plugin.

## Left to the builder

- Names of the new series records, components and JS functions.
- How the Grid export chart is refreshed (provider event, timer, or both), as long as new prices and the
  midnight roll show without a reload.
- Colours and bar styling within the existing chart palette.
- The exact wording of the new strings (plain, correct, both languages).
