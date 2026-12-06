# Export Price in the REST API Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The REST API carries the export price: price, earnings and currency on every energy interval,
earnings on every energy day, and the raw slots at a new `GET /api/v1/export-prices`.

**Architecture:** The pricing helper moves from Gleanvolt.Web to Gleanvolt.Core so the Energy page and the
API share one formula. The energy endpoints read the slots for their own range from `IExportPriceStore`
and price each interval on read; nothing is stored. A new endpoint lists the slots.

**Tech Stack:** .NET 10 minimal APIs, xUnit, the API test host in `tests/Gleanvolt.Api.Tests`.

**Spec:** `docs/superpowers/specs/2026-12-06-export-price-api-design.md`

## Global Constraints

- All changes additive: no existing field renamed, retyped or removed; new record parameters go last, with defaults (`= null` / `= 0`).
- Money is `decimal` (as `/tariff`); price per kWh may be negative; earnings negative when the price is.
- "No price" is `null`, never 0. An interval's three export fields are null together.
- An interval priced only if the slots cover all of [start, end) **and** the covering slots share one currency.
- A failing `IExportPriceStore` never fails `/energy/*`: the export fields come back null and a warning is logged.
- `/export-prices` default range: start of today to end of tomorrow, local time (`TimeProvider.LocalTimeZone`, DST-aware like `/energy/days`). Cap `ApiOptions.MaxQueryRange`; store failure → 503 `ApiResults.StoreUnavailable("export prices")`.
- Branch from `origin/main`; one PR, based on main.

## Review Focus

1. A day whose priced intervals are in two currencies → day `exportEarnings` null, not a sum (Task 3 test).
2. A day where the price store throws → 200 with intervals' energy intact and export fields null (Tasks 2 and 3 tests).
3. `/export-prices` on a clocks-change day (2026-10-25, Prague) → the default window is 49 h, not 48 (Task 4 test).
4. A slot that straddles the requested `from` → included (store returns overlap; endpoint must not filter by start) (Task 4 test).
5. An interval with zero export and no price must not count in `unpricedExportIntervals` (Task 3 test).

---

### Task 1: Move the pricing helper to Core and add `ValueFor`

**Files:**
- Move: `src/Gleanvolt.Web/Components/EnergyExportPrices.cs` → `src/Gleanvolt.Core/Models/EnergyExportPrices.cs` (namespace `Gleanvolt.Core.Models`, `public static class`)
- Move: `tests/Gleanvolt.Web.Tests/EnergyExportPricesTests.cs` → `tests/Gleanvolt.Core.Tests/Models/EnergyExportPricesTests.cs` (namespace `Gleanvolt.Core.Tests.Models`)
- Modify: `src/Gleanvolt.Web/Components/EnergyChartSeries.cs`, `src/Gleanvolt.Web/Components/Pages/Energy.razor` — usings only

**Interfaces:**
- Produces: `public sealed record ExportValue(decimal PricePerKwh, decimal Earnings, string Currency);` (same file) and
  `public static ExportValue? EnergyExportPrices.ValueFor(EnergyInterval interval, IReadOnlyList<ExportPrice> slots)`.
  `PriceFor` and `EarningsFor` keep their signatures, now public.

- [ ] **Step 1:** `git mv` both files, fix namespaces/usings, build. Run `dotnet test tests/Gleanvolt.Core.Tests --filter EnergyExportPricesTests` and `dotnet test tests/Gleanvolt.Web.Tests`. Expected: all pass, unchanged count.
- [ ] **Step 2: Write failing tests** in `EnergyExportPricesTests`:

```csharp
[Fact]
public void ValueFor_a_covered_interval_is_price_earnings_and_currency()
{
    var interval = Interval(T0, exportKwh: 0.4);   // local helper building an EnergyInterval over [T0, T0+15)
    var value = EnergyExportPrices.ValueFor(interval, [Slot(0, 15, 2.50m)]);
    Assert.Equal(new ExportValue(2.50m, 1.00m, "CZK"), value);
}

[Fact]
public void ValueFor_a_partly_covered_interval_is_null() =>
    Assert.Null(EnergyExportPrices.ValueFor(Interval(T0, 0.4), [Slot(0, 10, 2.50m)]));

[Fact]
public void ValueFor_slots_in_two_currencies_is_null() =>
    Assert.Null(EnergyExportPrices.ValueFor(Interval(T0, 0.4),
        [Slot(0, 5, 1m), new ExportPrice(T0.AddMinutes(5), T0.AddMinutes(15), 1m, "EUR")]));

[Fact]
public void ValueFor_a_negative_price_earns_negative() =>
    Assert.Equal(-0.2m, EnergyExportPrices.ValueFor(Interval(T0, 0.4), [Slot(0, 15, -0.5m)])!.Earnings);
```

- [ ] **Step 3:** Run the filter. Expected: FAIL (ValueFor/ExportValue not defined).
- [ ] **Step 4:** Implement `ValueFor`: the currencies of slots overlapping the interval must be exactly one, else null; then `PriceFor` → null stays null; earnings via `EarningsFor`.
- [ ] **Step 5:** Run Core and Web tests. Expected: PASS.
- [ ] **Step 6: Commit** `Move the export pricing to Core and add ValueFor`.

### Task 2: Price on `/energy/intervals`

**Files:**
- Modify: `src/Gleanvolt.Api/Contracts/EnergyContracts.cs` (`EnergyIntervalResponse`), `src/Gleanvolt.Api/Endpoints/EnergyEndpoints.cs`
- Modify: `tests/Gleanvolt.Api.Tests/Fakes.cs` (add `FakeExportPriceStore`), `ApiTestHost.cs` (register it as `IExportPriceStore`, expose `Prices`), `ReadEndpointTests.cs`

**Interfaces:**
- Consumes: `EnergyExportPrices.ValueFor`, `ExportValue` (Task 1).
- Produces: `EnergyIntervalResponse` gains trailing `decimal? ExportPricePerKwh = null, decimal? ExportEarnings = null, string? ExportCurrency = null`; `From(EnergyInterval, IReadOnlyList<ExportPrice> slots)`.
  `FakeExportPriceStore { List<ExportPrice> Slots; bool Fails; }` — `GetSlotsAsync` returns slots overlapping [from, to) oldest first, throws when `Fails`.
  Private helper in `EnergyEndpoints`: `static async Task<IReadOnlyList<ExportPrice>> SlotsOrNoneAsync(IExportPriceStore, DateTimeOffset, DateTimeOffset, ILogger, CancellationToken)` — returns `[]` and logs a warning on any non-cancellation exception.

- [ ] **Step 1: Write failing tests** (`Fixtures.Interval` exports 0.2 kWh):

```csharp
[Fact]
public async Task Energy_intervals_carry_the_export_price_and_earnings()
{
    var client = await _host.StartAsync();
    var start = Fixtures.Now.AddHours(-1);
    _host.Energy.Intervals.Add(Fixtures.Interval(start, solarKwh: 1));
    _host.Prices.Slots.Add(new ExportPrice(start, start.AddHours(1), 2.5m, "CZK"));

    var row = (await (await client.GetAsync("/api/v1/energy/intervals")).ReadAsync()).GetProperty("intervals")[0];

    Assert.Equal(2.5, row.Number("exportPricePerKwh"));
    Assert.Equal(0.5, row.Number("exportEarnings"), 6);
    Assert.Equal("CZK", row.Text("exportCurrency"));
}

[Fact]  // no slots → all three null, not 0
public async Task Energy_intervals_without_a_price_say_null() { /* assert JsonValueKind.Null on the three */ }

[Fact]  // _host.Prices.Fails = true → 200, solarWh intact, export fields null
public async Task Energy_intervals_survive_a_failing_price_store() { }
```

- [ ] **Step 2:** `dotnet test tests/Gleanvolt.Api.Tests --filter "FullyQualifiedName~Energy_intervals"`. Expected: the three new tests FAIL (property missing); existing ones pass.
- [ ] **Step 3:** Implement. The endpoint injects `IExportPriceStore` and `ILoggerFactory` (category `Gleanvolt.Api.Energy`), reads slots over the same [start, end) after the intervals, maps with `From(interval, slots)`. Add `<param>` docs for the three fields in the record's XML comment (they feed the OpenAPI descriptions).
- [ ] **Step 4:** Run the whole API test project except the contract test. Expected: PASS; `OpenApiContractTests` FAILS (expected until Task 5).
- [ ] **Step 5: Commit** `API: export price and earnings on energy intervals`.

### Task 3: Earnings on `/energy/days/{date}`

**Files:**
- Modify: `EnergyContracts.cs` (`EnergyDayResponse`), `EnergyEndpoints.cs`, `ReadEndpointTests.cs`

**Interfaces:**
- Consumes: `ValueFor` (Task 1), `SlotsOrNoneAsync`, `FakeExportPriceStore` (Task 2).
- Produces: `EnergyDayResponse` gains trailing `decimal? ExportEarnings = null, string? ExportCurrency = null, int UnpricedExportIntervals = 0`; `Aggregate(date, zoneId, from, to, intervals, slots)`.
  Rules: values = `ValueFor` per interval; currencies of the non-null values distinct count 0 → earnings and currency null; >1 → earnings and currency null; 1 → sum and that currency. `UnpricedExportIntervals` = intervals with `GridExportKwh > 0` and a null value.

- [ ] **Step 1: Write failing tests** on 2026-01-15 (local midnight `+01:00`, as the existing day test):
  - `Energy_day_sums_the_export_earnings`: two intervals at 10:00 and 11:00, one slot 10:00–12:00 at 2.5 CZK → `exportEarnings` 1.0, `exportCurrency` "CZK", `unpricedExportIntervals` 0.
  - `Energy_day_counts_exporting_intervals_without_a_price`: same intervals, slot 10:00–10:15 only → earnings 0.5, unpriced 1.
  - `Energy_day_ignores_unpriced_intervals_that_did_not_export`: add a third interval at 12:00 with `GridExportKwh = 0` (`Fixtures.Interval(...) with { GridExportKwh = 0 }`) and no slot → unpriced stays 0.
  - `Energy_day_in_two_currencies_has_no_total`: 10:00 slot CZK, 11:00 slot EUR → `exportEarnings` and `exportCurrency` null.
  - `Energy_day_survives_a_failing_price_store`: `Prices.Fails` → 200, `solarWh` 5000, `exportEarnings` null, unpriced 2.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~Energy_day"`. Expected: new tests FAIL.
- [ ] **Step 3:** Implement; the day endpoint reads slots over the day's [start, end) via `SlotsOrNoneAsync`. XML `<param>` docs for the three fields.
- [ ] **Step 4:** Run. Expected: PASS (contract test still failing).
- [ ] **Step 5: Commit** `API: export earnings on energy days`.

### Task 4: `GET /api/v1/export-prices`

**Files:**
- Create: `src/Gleanvolt.Api/Contracts/ExportPriceContracts.cs`, `src/Gleanvolt.Api/Endpoints/ExportPriceEndpoints.cs`
- Modify: `src/Gleanvolt.Api/GleanvoltApi.cs` (`group.MapExportPrices();` after `MapEnergy`), and the operation list `/api/v1/` reports if it is hand-kept (check `IndexEndpointTests`)
- Test: `tests/Gleanvolt.Api.Tests/ExportPriceEndpointTests.cs`

**Interfaces:**
- Produces: `public sealed record ExportPriceSlotResponse(DateTimeOffset Start, DateTimeOffset End, decimal PricePerKwh, string Currency)`;
  `public sealed record ExportPriceSeriesResponse(DateTimeOffset From, DateTimeOffset To, int Count, IReadOnlyList<ExportPriceSlotResponse> Slots)`.
  Endpoint `.WithName("getExportPrices")`, `.Produces<ExportPriceSeriesResponse>()`, problems 400 and 503.

- [ ] **Step 1: Write failing tests:**
  - `Export_prices_default_to_today_and_tomorrow`: clock `Fixtures.Now` (2026-01-15 14:00 +01:00) → `from` = 2026-01-15T00:00+01:00, `to` = 2026-01-17T00:00+01:00; a slot on 01-16 10:00 comes back, one on 01-17 00:00 does not.
  - `Export_prices_default_window_is_49_hours_over_the_autumn_change`: host with clock 2026-10-25 09:00 Prague (needs a `StartAsync` overload or settable `Now` on the host — use whatever the host offers; add a settable clock if it has none) → `to - from` = 49 h.
  - `Export_prices_include_a_slot_that_straddles_from`: `?from=10:30&to=12:00`, slot 10:00–11:00 → returned.
  - `Export_prices_refuse_a_range_wider_than_the_cap` → 400, detail contains "several requests".
  - `Export_prices_report_a_failing_store_as_unavailable` → 503.
  - `Export_prices_with_none_stored_is_an_empty_list` → 200, `count` 0.
  - `Export_prices_need_a_key` → 401 without the key (copy the pattern of an existing auth test).
- [ ] **Step 2:** Run `--filter ExportPriceEndpointTests`. Expected: FAIL (404).
- [ ] **Step 3:** Implement. Default range: when both bounds are null, compute local-midnight today and today+2 days with `zone.GetUtcOffset` as `/energy/days` does; otherwise `ApiResults.TryResolveRange(from, to, TimeSpan.FromDays(2), MaxQueryRange, now, …)`. Summary "The export price slots"; description says: slots overlapping [from, to), oldest first, as published by the export-price provider, tomorrow's once published; prices per kWh in each slot's currency, may be negative.
- [ ] **Step 4:** Run the API tests (contract still failing). Expected: rest PASS.
- [ ] **Step 5: Commit** `API: GET /export-prices lists the price slots`.

### Task 5: Contract, docs, log, PR

**Files:**
- Modify: `tests/Gleanvolt.Api.Tests/OpenApiContract.json`, `docs/HTTP_API.md`, `docs/IMPLEMENTATION_LOG.md`

- [ ] **Step 1:** `GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1 dotnet test tests/Gleanvolt.Api.Tests --filter OpenApiContractTests`, then `git diff tests/Gleanvolt.Api.Tests/OpenApiContract.json`. Expected: only additions (three interval fields, three day fields, the new path and two schemas).
- [ ] **Step 2:** `docs/HTTP_API.md`: extend the `/energy/intervals` and `/energy/days/{date}` rows with the export fields and the null rule; add a `GET /export-prices?from=&to=` row after them (default today+tomorrow, slots overlapping, may be negative).
- [ ] **Step 3:** Full suite: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release > <workspace>/suite.log 2>&1; tail -30`. Expected: all pass.
- [ ] **Step 4:** Implementation log entry at the top of `docs/IMPLEMENTATION_LOG.md` (what, why compute-on-read, the null and currency rules, files). Commit `Export price in the API: contract, docs, log`.
- [ ] **Step 5:** Check `gh pr list --head <branch>` state, push, `gh pr create` against main with a body built from the log entry. Afterwards, tell the owner the gleanvolt-mcp OpenAPI copy needs a refresh (separate PR, when asked).
