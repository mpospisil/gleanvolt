# Export Price Charts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Take the export price off the Energy day chart, give the Energy page its own *Export and price* chart, and
move the export price section (with a new today/tomorrow price chart) from Settings to the Grid export page.

**Architecture:** Each chart is a C# series record (built and unit-tested on the server, serialised to camelCase JSON)
plus one uPlot render function in `wwwroot/js/charts.js`, the pattern `EnergyChartSeries` / `renderEnergyDayChart`
already uses. The export price section becomes one component, `ExportPriceSection`, rendered by the Grid export page;
the page and its nav link show whenever an export price plugin is paired.

**Tech Stack:** .NET 10, Blazor InteractiveServer, bUnit + xUnit, uPlot, Playwright screenshots (docs/manual).

**Spec:** `docs/superpowers/specs/2026-12-09-export-price-charts-design.md`

## Global Constraints

- Every new UI string in both `<Area>Text.resx` and `<Area>Text.cs.resx`; "import"/"export" stay untranslated in Czech.
- Say "export price", never "spot price".
- The Energy table (price and earnings columns, day earnings line, unpriced note) does not change.
- No change to the export price store, feed contract, SDK or REST API.
- "Plugin connected" means paired: `Find("export-price")?.RememberedProviderId is not null`, the rule grid export
  control already uses (`ExportPriceFeed.IsConfigured`).
- Tests: `dotnet test tests/Gleanvolt.Web.Tests` (set `DOTNET_USE_POLLING_FILE_WATCHER=true` locally); CI builds Release.
- Base branch: `feat/export-price-charts` (from `origin/main`); one PR to `main`.

## Review Focus

1. **A clocks-change day** (Prague, 2026-10-25, 25 hours; 2026-03-29, 23 hours): both new charts span the local
   day by instant; the repeated 02:00 hour gets its own two prices. Test in Tasks 2 and 3.
2. **Hourly price slots over 15-minute intervals:** each of the four intervals gets the hour's price on the Energy
   export chart. Test in Task 2.
3. **Tomorrow not published yet:** the Grid export chart still spans two days, tomorrow empty, the note shown;
   once tomorrow's slots arrive the note goes. Tests in Tasks 3 and 4.
4. **No inverter / no poll yet, plugin paired:** the nav link and the price section show; the export control
   part says "no poll yet" or "not supported" beneath it. Test in Task 5.
5. **Negative prices:** carried through unchanged (not clamped) and the price axis includes zero. Series test
   in Tasks 2 and 3; the axis is checked by the screenshot in Task 6, whose sample day includes a negative hour.

---

### Task 1: Energy day chart without the price line

**Files:**
- Modify: `src/Gleanvolt.Web/Components/EnergyChartSeries.cs` (drop `ExportPrice`, `HasExportPrice`, `ExportPriceUnit`
  and the `exportPrices` parameter of `From`)
- Modify: `src/Gleanvolt.Web/wwwroot/js/charts.js` (`renderEnergyDayChart`: drop the `hasExportPrice` series, the
  `price` scale and the price axis)
- Modify: `src/Gleanvolt.Web/Components/Pages/Energy.razor` (call `EnergyChartSeries.From` without `_slots`)
- Modify: `src/Gleanvolt.Web/Components/ChartText.cs` (keep the `exportPrice` key: Task 2 reuses it)
- Test: `tests/Gleanvolt.Web.Tests/EnergyChartSeriesTests.cs`

**Interfaces:**
- Produces: `EnergyChartSeries.From(IReadOnlyList<EnergyInterval> intervals, DateTimeOffset dayStart, DateTimeOffset dayEnd, TimeZoneInfo zone)`,
  as before #520.

- [ ] **Step 1:** Delete the three price tests in `EnergyChartSeriesTests` (the ones asserting `HasExportPrice`,
  `ExportPriceUnit`, `ExportPrice[...]`, including the clocks-change price test), then remove the fields, the
  parameter and the JS series/scale/axis. Compare against `git show f096373b -- <file>` so nothing else of #520 goes.
- [ ] **Step 2:** Run `dotnet test tests/Gleanvolt.Web.Tests --filter "EnergyChartSeriesTests|EnergyPageTests"`.
  Expected: PASS (the page tests for price columns still pass; the table is untouched).
- [ ] **Step 3:** Commit: `Energy chart: the export price line comes off the day chart`.

### Task 2: Energy page "Export and price" chart

**Files:**
- Create: `src/Gleanvolt.Web/Components/ExportDayChartSeries.cs`
- Modify: `src/Gleanvolt.Web/wwwroot/js/charts.js` (new `renderExportDayChart`, exported from the module)
- Modify: `src/Gleanvolt.Web/Components/Pages/Energy.razor` (second chart below the first)
- Modify: `src/Gleanvolt.Web/Components/ChartText.cs` (keys `exported`, `earnings` if the hover needs labels)
- Modify: `src/Gleanvolt.Web/Resources/HistoryText.resx` + `.cs.resx` (`ExportChartHeading` = "Export and price",
  `SeriesExported` = "Exported", `SeriesEarnings` = "Earnings"; `SeriesExportPrice` stays)
- Test: `tests/Gleanvolt.Web.Tests/ExportDayChartSeriesTests.cs`, `tests/Gleanvolt.Web.Tests/EnergyPageTests.cs`

**Interfaces:**
- Consumes: `EnergyExportPrices.PriceFor(start, end, slots)` and `EnergyExportPrices.EarningsFor(interval, price)`
  (existing).
- Produces:
  ```csharp
  internal sealed record ExportDayChartSeries(
      long[] Timestamps, double?[] ExportedKwh, double?[] PricePerKwh, double?[] Earnings,
      string PriceUnit, long DayStart, long DayEnd, string TimeZoneId)
  {
      // null when slots is empty: no chart on a day without prices.
      public static ExportDayChartSeries? From(IReadOnlyList<EnergyInterval> intervals, DateTimeOffset dayStart,
          DateTimeOffset dayEnd, TimeZoneInfo zone, IReadOnlyList<ExportPrice> slots);
  }
  ```
  Timestamps are interval starts plus the last interval's end (stepped paths, as `EnergyChartSeries`).
  `Earnings` is null for every row when the slots carry more than one currency. `PriceUnit` is `"<currency>/kWh"`.
  JS: `solaxCharts.renderExportDayChart(elementId, day, text)`; element `<div id="energy-export-chart" class="chart day">`.

- [ ] **Step 1: Write the failing series tests** in `ExportDayChartSeriesTests`:
  - `Is_null_without_prices` → `From(intervals, ..., [])` is null.
  - `Exported_is_the_tables_grid_export_figure` → `ExportedKwh[i] == intervals[i].GridExportKwh`.
  - `An_hourly_slot_prices_its_four_quarters` → one slot 10:00–11:00 at 1.20 CZK; the four intervals 10:00..10:45 all `1.20`, 11:00 null.
  - `Negative_prices_are_kept` → slot at −0.35 gives `PricePerKwh == -0.35`.
  - `Earnings_are_dashed_with_mixed_currencies` → slots in CZK and EUR: all `Earnings` null, prices still set.
  - `A_long_day_has_both_two_oclock_hours` → Prague 2026-10-25, slots per instant for both 02:00 hours with
    different prices; each interval carries its own.
- [ ] **Step 2:** Run `dotnet test tests/Gleanvolt.Web.Tests --filter ExportDayChartSeriesTests`. Expected: FAIL (type missing).
- [ ] **Step 3:** Implement `ExportDayChartSeries.From`.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5: Page tests** in `EnergyPageTests`:
  - `Draws_export_and_price_when_the_day_has_prices` → `#energy-export-chart` present, heading text "Export and price",
    and the JS call `solaxCharts.renderExportDayChart` recorded with `"energy-export-chart"` (same JSInterop pattern
    as `Draws_the_day_above_the_rows_it_is_drawn_from`).
  - Extend `Looks_as_before_without_prices` to assert no `#energy-export-chart` and no `renderExportDayChart` call.
  - `A_failing_price_store_leaves_the_energy_table` additionally asserts no export chart.
- [ ] **Step 6:** In `Energy.razor`: build `_exportChart = ExportDayChartSeries.From(...)` beside `_chart`; render
  `<h2>` + div only when it is not null; draw it in `OnAfterRenderAsync` under the same `_chartRendered` reset
  (dispose `energy-export-chart` when the day moves to one without prices).
- [ ] **Step 7:** In `charts.js`, `renderExportDayChart`: bars (`uPlot.paths.bars`, `--grid-flow` colour) on scale
  `kwh` left axis "kWh"; stepped price line on scale `price`, right axis labelled `day.priceUnit`; price scale range
  includes 0 when its minimum is below 0, with a zero rule drawn as in `renderEnergyDayChart`; legend values:
  kWh to 3 decimals, price to 2, earnings (a hidden series, `show: false` line but in the legend) to 2. Site time
  zone handling copied from `renderEnergyDayChart`. Height 240.
- [ ] **Step 8:** Run `dotnet test tests/Gleanvolt.Web.Tests --filter "ExportDayChartSeriesTests|EnergyPageTests"`. Expected: PASS.
- [ ] **Step 9:** Commit: `Energy page: an Export and price chart on days with prices`.

### Task 3: Today/tomorrow export price series

**Files:**
- Create: `src/Gleanvolt.Web/Components/ExportPriceChartSeries.cs`
- Modify: `src/Gleanvolt.Web/wwwroot/js/charts.js` (new `renderExportPriceChart`, exported)
- Test: `tests/Gleanvolt.Web.Tests/ExportPriceChartSeriesTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  internal sealed record ExportPriceChartSeries(
      long[] Timestamps, double?[] PricePerKwh, string PriceUnit,
      long DayStart, long TomorrowStart, long DayEnd, long Now,
      bool HasTomorrow, double? MinimumPerKwh, string TimeZoneId)
  {
      // The window: local midnight today to local midnight the day after tomorrow, in zone.
      public static (DateTimeOffset From, DateTimeOffset To) Window(DateTimeOffset now, TimeZoneInfo zone);

      // null when slots is empty. minimum is null while export control is off.
      public static ExportPriceChartSeries? From(IReadOnlyList<ExportPrice> slots, DateTimeOffset now,
          TimeZoneInfo zone, decimal? minimum);
  }
  ```
  Timestamps: each slot's start, a null price wherever consecutive slots leave a gap, and the last slot's end.
  `HasTomorrow`: any slot starts at or after `TomorrowStart`.
  JS: `solaxCharts.renderExportPriceChart(elementId, prices, text)`.

- [ ] **Step 1: Write the failing tests:**
  - `Window_is_today_and_tomorrow_in_the_site_zone` → now 2026-12-09 15:00 Prague: From = 2026-12-09 00:00+01, To = 2026-12-11 00:00+01.
  - `Window_on_a_short_day_is_47_hours` → now 2026-03-29 10:00 Prague: `To - From == 47h`.
  - `Is_null_without_slots`.
  - `HasTomorrow_is_false_until_tomorrows_slots_arrive` → only today's slots: false; add one slot tomorrow 00:00: true.
  - `A_gap_between_slots_breaks_the_line` → slots 10:00–11:00 and 12:00–13:00: a null price at 11:00.
  - `Minimum_is_carried_only_when_given` → `minimum: 0.50m` gives `0.5`; `null` gives null.
  - `Negative_prices_are_kept`.
- [ ] **Step 2:** Run `dotnet test tests/Gleanvolt.Web.Tests --filter ExportPriceChartSeriesTests`. Expected: FAIL.
- [ ] **Step 3:** Implement `Window` and `From`.
- [ ] **Step 4:** Same filter. Expected: PASS.
- [ ] **Step 5:** `renderExportPriceChart` in `charts.js`: x range `[DayStart, DayEnd]`; stepped price line,
  `--ink`; scale includes 0 when any price < 0, with a zero rule; dashed horizontal line at `minimumPerKwh` when not
  null (`--muted`, dash `[6, 4]`), labelled in the legend with the `minimum` key; a vertical "now" rule at `Now`;
  a faint vertical rule at `TomorrowStart`; site time zone as in `renderEnergyDayChart`; height 240.
- [ ] **Step 6:** Commit: `Export price chart: today and tomorrow, with the minimum`.

### Task 4: `ExportPriceSection`, moved off Settings

**Files:**
- Create: `src/Gleanvolt.Web/Components/ExportPriceSection.razor`
- Delete: `src/Gleanvolt.Web/Components/ExternalExportPricePanel.razor`
- Modify: `src/Gleanvolt.Web/Components/Pages/ForecastPrices.razor` (remove `<ExternalExportPricePanel />`)
- Modify: `src/Gleanvolt.Web/Components/ProviderSections.cs` (`export-price` → `/grid-export#export-price`)
- Modify: `src/Gleanvolt.Web/Components/ChartText.cs` (key `minimum`)
- Modify: `src/Gleanvolt.Web/Resources/GridExportText.resx` + `.cs.resx` (`PriceHeading` = "Export price",
  `PluginSettings` = "Plugin settings ({0})", `TomorrowPending` = "Tomorrow's prices usually come in the early
  afternoon.", `NoPrices` = "No export prices for today yet.", `SeriesMinimum` = "Your minimum"); the
  `SettingsText.ExportPrice`/`ExportPriceIntro` strings move to GridExportText if nothing else uses them
- Test: `tests/Gleanvolt.Web.Tests/ExportPriceSectionTests.cs`, `tests/Gleanvolt.Web.Tests/ExternalProvidersFormTests.cs`
  (update the two path assertions to `/grid-export#export-price` and `/grid-export`)

**Interfaces:**
- Consumes: `ExportPriceChartSeries.Window/From` (Task 3); `IExportPriceStore`, `IExternalProviders`, `TimeProvider`.
- Produces: `<ExportPriceSection MinimumPerKwh="decimal?" />`, root `<section class="controls" id="export-price">`.
  Inside, in order: `<h2>`, `<ExternalProviderPanel Kind="export-price" />`, the chart
  `<div id="export-price-chart" class="chart">` (only when the series is not null; `#export-price-none` with
  `NoPrices` otherwise, while paired), `#export-price-tomorrow-pending` when `!HasTomorrow`, then
  `<details id="export-price-plugin">` (no `open`) with summary `PluginSettings` (plugin name) wrapping
  `<ExternalProviderPage Kind="export-price" .../>`, only when the provider has a page.

- [ ] **Step 1: Write the failing tests** (`ExportPriceSectionTests`, FakeExportPriceStore, FakeExternalProviders,
  FixedTimeProvider at 2026-12-09 10:00 Prague):
  - `Draws_todays_prices_and_says_tomorrow_is_pending` → chart div present, `renderExportPriceChart` called,
    `#export-price-tomorrow-pending` present.
  - `With_tomorrows_prices_the_pending_note_goes`.
  - `The_plugin_page_is_collapsed` → `#export-price-plugin` has no `open` attribute and contains the frame.
  - `Passes_the_minimum_to_the_chart` → `MinimumPerKwh = 0.50m`: the serialised series argument has `MinimumPerKwh == 0.5`;
    changing the parameter to null re-invokes the render with null.
  - `Refreshes_when_the_provider_publishes` → add tomorrow's slots to the store, raise `FakeExternalProviders.Changed`:
    pending note gone, render invoked again.
  - `Rolls_to_the_next_day_at_midnight` → advance the time provider past midnight and fire the refresh timer: the window
    starts on the new day. (Use a `FakeTimeProvider`-style advance if FixedTimeProvider cannot; the timer comes from
    `TimeProvider.CreateTimer`.)
  - `Without_a_plugin_shows_only_the_panel` → no chart, no details.
  - `Every_string_comes_from_a_resource` (same pattern as the Energy page test).
- [ ] **Step 2:** Run `dotnet test tests/Gleanvolt.Web.Tests --filter "ExportPriceSectionTests|ExternalProvidersFormTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement the component. Refresh: reload slots on `IExternalProviders.Changed` and on a
  `TimeProvider.CreateTimer` tick every 5 minutes (which also rolls the window at midnight); redraw only when the
  series changed or `MinimumPerKwh` changed (`OnParametersSet`). Dispose the timer, the handler and the JS chart.
  Remove the panel from `ForecastPrices.razor`, delete `ExternalExportPricePanel.razor`, update `ProviderSections`.
- [ ] **Step 4:** Same filter, plus `SettingsNavigationTests`. Expected: PASS.
- [ ] **Step 5:** Commit: `Export price section: a today/tomorrow chart, the plugin page collapsed, off Settings`.

### Task 5: Grid export page and nav link

**Files:**
- Modify: `src/Gleanvolt.Web/Components/Pages/GridExport.razor`
- Modify: `src/Gleanvolt.Web/Components/Layout/GridExportNavLink.razor`
- Modify: `src/Gleanvolt.Hosting/GridExport/ExportPriceFeed.cs` → move to `src/Gleanvolt.Core/Models/ExportPriceFeed.cs`,
  `public static`, kind as the literal `"export-price"` if Core does not reference `Gleanvolt.Providers.Contracts`
  (a test pins the literal to `ExportPriceContract.Kind`)
- Modify: `src/Gleanvolt.Web/Resources/GridExportText.resx` + `.cs.resx` (`ControlHeading` = "Export control";
  `NoFeed` = "No export price plugin is connected, so export control cannot be switched on. Connect one under
  Export price above.")
- Test: `tests/Gleanvolt.Web.Tests/GridExportPageTests.cs`, `tests/Gleanvolt.Hosting.Tests` (existing coordinator tests keep passing)

**Interfaces:**
- Consumes: `ExportPriceSection` (Task 4).
- Produces: `ExportPriceFeed.IsConfigured(IExternalProviders providers)` (public, Core);
  `GridExportNavLink.Shown(GridExportStatus? status, bool priceFeedConfigured)` =
  `priceFeedConfigured || (status is { Supported: true } && (status.PriceFeedConfigured || status.Enabled || status.HoldsExportOff))`.

- [ ] **Step 1: Write the failing tests** in `GridExportPageTests`:
  - `Prices_come_first_then_export_control` → `#export-price` precedes `#grid-export-setup` in the markup.
  - `Shows_the_prices_before_the_first_poll` → no status, plugin paired: `#export-price` present and the
    `NoPollYet` line below it.
  - `Shows_the_prices_when_the_inverter_cannot_control_export` → `Supported: false`: `#export-price` and `#grid-export-unavailable`.
  - `Passes_the_minimum_only_while_export_control_is_on` → enabled: section's `MinimumPerKwh == 0.50m`; disabled: null.
  - Nav: `The_link_shows_for_a_paired_price_plugin_without_an_inverter` → status null, plugin paired: link present;
    neither: absent. Keep the three existing nav tests passing.
  - Update the `NoFeed` text assertion to the new wording.
- [ ] **Step 2:** Run `dotnet test tests/Gleanvolt.Web.Tests --filter GridExportPageTests`. Expected: FAIL.
- [ ] **Step 3:** In `GridExport.razor`, render `<ExportPriceSection MinimumPerKwh="@(Settings.Enabled ? Settings.MinimumPricePerKwh : null)" />`
  right after `<GridExportWarning>`, outside the `_status` branches; add `<h2>@GridExportText.ControlHeading</h2>` above the
  status-dependent part. Inject `IExternalProviders` in the nav link, subscribe to `Changed`, re-render when `Shown` flips.
  Move `ExportPriceFeed` to Core and point `GridExportCoordinator` at it.
- [ ] **Step 4:** Run `dotnet test tests/Gleanvolt.Web.Tests` and `dotnet test tests/Gleanvolt.Hosting.Tests --filter GridExport`. Expected: PASS.
- [ ] **Step 5:** Commit: `Grid export: the export price on top, the page shown for a price plugin alone`.

### Task 6: Manual, screenshots, project notes

**Files:**
- Modify: `docs/manual/src/content/docs/{en,cs}/using/grid-export.mdx` (the price section, chart, minimum line, collapsed plugin settings)
- Modify: `docs/manual/src/content/docs/{en,cs}/setting-up/export-price.mdx` (set up under Grid export, not Settings)
- Modify: `docs/manual/src/content/docs/{en,cs}/using/energy.mdx` (main chart without price; the Export and price chart)
- Modify: `docs/manual/src/content/docs/{en,cs}/setting-up/settings.mdx` (Forecast & prices without the section)
- Modify: `tests/Gleanvolt.Web.Screenshots/GridExportScreenshots.cs` (sample prices today and tomorrow with one negative
  hour, export control on at 0.50), `HistoryScreenshots.cs` (energy day with prices, one negative hour),
  `SettingsScreenshots.cs` (drop `settings-export-price`)
- Modify: `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md` (new entry at the top)

- [ ] **Step 1:** Update the screenshot scenes, run `npm run screenshots` in `docs/manual`, look at each changed PNG
  (grid export, energy, settings tabs): price axis includes zero on the negative hour, minimum dashed, plugin settings closed.
- [ ] **Step 2:** Update the manual pages en + cs; remove references to the deleted `settings-export-price.png`.
- [ ] **Step 3:** Run `npm run screenshots:check` in `docs/manual`. Expected: no drift.
- [ ] **Step 4:** `DECISIONS.md` record: the export price section's home is Grid export; the page and nav show for a
  paired price plugin alone; the Energy page splits export/price into its own chart. Consequences: Settings → Forecast &
  prices no longer lists it; links point to `/grid-export#export-price`.
- [ ] **Step 5:** Full run: `dotnet build -c Release` and `dotnet test -c Release`. Expected: PASS.
- [ ] **Step 6:** `IMPLEMENTATION_LOG.md` entry, commit: `Export price charts: manual, screenshots, decisions, log`.
