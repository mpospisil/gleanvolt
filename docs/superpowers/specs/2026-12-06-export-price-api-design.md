# Export price in the REST API — design

Date: 2026-12-06. Follows [the export price feed design](2026-12-05-export-price-feed-design.md), whose
phase 1 stored the price and showed it on the Energy page only.

## Why

The export price feed (spotovky, #520 / feeds#6) reaches the Energy page, but the REST API does not
expose it: `/energy/intervals` and `/energy/days/{date}` carry no price or earnings, and there is no way
to read the published slots. API clients — the MCP server, Home Assistant, the owner's scripts — should
see the same figures the Energy page shows, and tomorrow's prices as soon as they are published.

## Goals

- Every interval and every day in the API carries what its export was worth, computed exactly as the
  Energy page computes it.
- The raw price slots are readable, tomorrow's included.

Non-goals: storing prices on the interval rows; any change to the feed, the hub or the store; MQTT.
Anti-goal: a figure that disagrees with the Energy page, or a 0 where the truth is "no price".

## Approaches

- **A. Compute on read, shared with the web page (chosen).** The pricing helper moves to Core; the web
  page and the API both call it. One formula, no schema change; costs one small extra query per request.
- B. Store price and earnings on `energy_intervals` at record time (migration 3). Cheaper reads, but a
  price published after the interval never lands on it, 1.4.0 would roll back over an unknown schema,
  and the web page's calculation would be replaced rather than shared.
- C. Raw slots only. Every client would re-implement the "null unless fully covered" rule.

The owner chose A.

## Design

**Shared pricing.** `Gleanvolt.Web/Components/EnergyExportPrices` moves to Core as a public static class
(e.g. `Gleanvolt.Core.Models.EnergyExportPrices`), behaviour unchanged: `PriceFor(start, end, slots)` is
the time-weighted mean of the overlapping slots, null unless they cover the whole interval;
`EarningsFor(interval, price)` is `GridExportKwh × price`, null without a price, negative when the price
is. The Energy page and its chart series switch to it; their tests keep passing unchanged.

**Interval** (`EnergyIntervalResponse`, appended as optional parameters so existing construction
compiles):
- `exportPricePerKwh` — decimal?, per kWh in `exportCurrency`, may be negative.
- `exportEarnings` — decimal?, money in `exportCurrency`.
- `exportCurrency` — string?, ISO 4217, from the covering slots.
All three null together when there is no full price.

**Day** (`EnergyDayResponse`):
- `exportEarnings` — decimal?, the sum over the day's priced intervals; null when none is priced.
- `exportCurrency` — string?.
- `unpricedExportIntervals` — int, intervals with `GridExportKwh > 0` and no price, so a total that is
  missing part of the day says so.

**`GET /api/v1/export-prices?from=&to=`** — `ExportPriceSeriesResponse(from, to, count, slots[])`, each
slot `ExportPriceSlotResponse(start, end, pricePerKwh, currency)`, oldest first, slots overlapping the
range. With neither bound given: from the start of today to the end of tomorrow, local time (the
`/tariff` window, DST-aware via `time.LocalTimeZone`). With only one bound, the other follows from it as
`TryResolveRange` does today. Capped at `ApiOptions.MaxQueryRange` (31 days, 400 beyond); store failure →
503 via `ApiResults.StoreUnavailable("export prices")`; no slots → 200 with an empty list.

Both energy endpoints read slots with `IExportPriceStore.GetSlotsAsync` over their own range; a failing
price store does not fail the energy request — the export fields come back null and the warning is logged.

## Builder's calls

- An interval whose covering slots differ in currency gets no price (treated as uncovered); a day whose
  priced intervals differ in currency gets `exportEarnings` null. Single-currency in practice.
- Decimal in the JSON for money, as `/tariff` already does.
- Endpoint name, summary and description follow the existing `.WithName/.WithSummary/.WithDescription`
  pattern; tag with the energy endpoints.

## Also to change

- `tests/Gleanvolt.Api.Tests/OpenApiContract.json` snapshot, plus read-endpoint tests for: priced, partly
  covered (null), negative price, no slots, the default window, range over the cap.
- `docs/HTTP_API.md`: the new fields and endpoint.
- After merge: refresh the OpenAPI copy in `~/git/gleanvolt-mcp` (separate PR there, when asked).
- `docs/IMPLEMENTATION_LOG.md` entry before the PR.
