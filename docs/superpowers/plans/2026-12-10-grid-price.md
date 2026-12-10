# Grid Price Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the `export-price` plugin kind with a `grid-price` kind that carries import and export prices
(spot and final) per slot, then build the tariff pricing kinds, the price resolver and the grid energy rule on it.

**Architecture:** Five PRs, each on main. PR 1 (detailed below) renames the kind end to end and widens the slot,
the store and the API, while every consumer keeps working on export final prices through one projection
(`GridPrices.ExportFinal`). PRs 2–5 are outlined here and get their own detailed plan when started.

**Tech Stack:** .NET 10, ASP.NET Core minimal APIs, SignalR provider hubs, Blazor (interactive), SQLite
(Microsoft.Data.Sqlite), xUnit.

**Spec:** [docs/superpowers/specs/2026-12-10-grid-price-design.md](../specs/2026-12-10-grid-price-design.md)

## Global Constraints

- Kind id `grid-price`, hub path `/providers/grid-price`, `GridPriceContract.Major = 1`, `Minor = 0`.
- `export-price` is removed, not aliased; the paired Spotovky is re-paired once.
- Slot rules are today's: UTC, 5–60 min, ordered, no overlap, ≤ 7 days ahead and back, ≤ 2000 slots, site
  currency; plus a slot with neither direction is refused.
- `GET /api/v1/export-prices` stays for one release, answering with export final prices, marked deprecated.
- Every PR is based on main; no stacked PRs. Check the PR state before pushing.
- No SDK preview, plugin tag or release without Martin's explicit yes.
- Every UI/service string in both `<Area>Text.resx` and `<Area>Text.cs.resx`; import/export stay untranslated in Czech.
- Before `gh pr create`: an entry at the top of docs/IMPLEMENTATION_LOG.md; DECISIONS.md for the kind
  replacement; `npm run screenshots:check` in docs/manual; `dotnet test Gleanvolt.slnx -c Release`.
- Local test runs: `export DOTNET_USE_POLLING_FILE_WATCHER=true` (inotify limit makes registration tests flaky).

## Review Focus

1. **The Pi's schema v2 database upgrades without losing export price history**: every `export_prices` row
   becomes a `grid_prices` row with export final = old price and export spot null. (Task 3 test.)
2. **Import-only slots never reach export consumers**: the Energy page's earnings, the export chart and grid
   export control see only slots with an export price. (Task 2 test on `ExportFinal`.)
3. **A remembered `export-price` pairing in the saved provider state does not break startup or the Settings
   page** after the kind is gone. (Task 4 test.)
4. **A publish mixing import-only, export-only and both-direction slots is accepted**; one with a slot carrying
   neither is refused as a whole. (Task 1 rules tests, Task 2 rules and drift tests.)
5. **A newer publish replacing a not-yet-ended slot replaces both directions** (one provider owns the row),
   while an ended slot stays frozen. (Task 3 test.)

---

## PR 1: the `grid-price` kind (contract, SDK, store, hub, API)

Branch from origin/main: `feat/grid-price-kind`.

Deployment note for the PR body: until Spotovky moves to `grid-price` (PR 2, after an SDK preview), a site
running this build has no export prices, so grid export control holds export off (unknown price = off).
Don't move the Pi to this build before Spotovky's new version is ready.

### Task 1: Contract, SDK client, testing rules, feeds host

**Files:**
- Delete: `src/Gleanvolt.Providers.Contracts/ExportPrice.cs`
- Create: `src/Gleanvolt.Providers.Contracts/GridPrice.cs`
- Delete: `src/Gleanvolt.Providers.Client/ExportPrice/ExportPriceProvider.cs`
- Create: `src/Gleanvolt.Providers.Client/GridPrice/GridPriceProvider.cs`
- Modify: `src/Gleanvolt.Providers.Client/Gleanvolt.Providers.Client.csproj`, `src/Gleanvolt.Providers.Testing/Gleanvolt.Providers.Testing.csproj` (tag `export-price` → `grid-price`)
- Delete/Create: `src/Gleanvolt.Providers.Testing/ExportPriceDataRules.cs` → `GridPriceDataRules.cs`
- Modify: `src/Gleanvolt.Feeds.Hosting/FeedPluginHost.cs`, `PluginFeed.cs`, `README.md`; `src/Gleanvolt.Providers.Testing/README.md`
- Test: `tests/Gleanvolt.Providers.Tests/GridPriceRulesDriftTests.cs` (renamed from `ExportPriceRulesDriftTests.cs`), `tests/Gleanvolt.Hosting.Tests/FeedsHostingTests.cs`

**Interfaces:**
- Produces (namespace `Gleanvolt.Providers.Contracts.GridPrice`):
  - `static class GridPriceContract { const string Kind = "grid-price"; const int Major = 1; const int Minor = 0; const string HubPath = "/providers/grid-price"; }`
  - `interface IGridPriceHub : IProviderHub<GridPriceWelcome> { Task<PublishResult> Publish(GridPriceData data); }`
  - `interface IGridPriceClient : IProviderClient { Task RefreshRequested(RefreshRequest request); }`
  - `sealed record GridPriceWelcome : Welcome { string TimeZone; string Currency; }`
  - `sealed record GridSlotPrice(decimal SpotPerKwh, decimal FinalPerKwh)`
  - `sealed record GridPriceSlot(DateTimeOffset Start, DateTimeOffset End, GridSlotPrice? Import, GridSlotPrice? Export)`
  - `sealed record GridPriceData(DateTimeOffset IssuedAt, RequestId? InReplyTo, string Currency, IReadOnlyList<GridPriceSlot> Slots)`
- Produces (namespace `Gleanvolt.Providers.Client.GridPrice`): `interface IGridPriceSource { Task<GridPriceData> GetPricesAsync(GridPriceWelcome site, CancellationToken ct); }`, `GridPriceProviderConnection` (same shape as today's connection), `AddGleanvoltGridPriceProvider<TSource>(this IServiceCollection, Action<ProviderOptions>)`.
- Produces: `GridPriceDataRules.Check(GridPriceData data, string expectedCurrency, DateTimeOffset now) : IReadOnlyList<string>`; `FeedPluginHost.CreateGridPriceBuilder<TFeed>(string[] args, PluginInfo plugin) where TFeed : PluginFeed, IGridPriceSource`.

Doc comments carry the spec's meanings: Import.FinalPerKwh = what the owner pays *before distribution*
(Gleanvolt adds the tariff's price for spot customers); Export.FinalPerKwh = what the owner is paid; either
may be negative; at least one direction per slot.

- [ ] **Step 1: Write the failing tests** in `tests/Gleanvolt.Providers.Tests/GridPriceDataRulesTests.cs`:
  `Import_only_slot_passes`, `Mixed_slots_pass` (import-only, export-only, both), `Slot_with_neither_direction_is_refused`
  (messages == `["Slot 1 has neither an import nor an export price."]`), `Absurd_import_spot_is_refused`
  (import spot 1 000 001 → `["Slot 1 has a price that cannot be right."]`).
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Providers.Tests --filter FullyQualifiedName~GridPriceDataRulesTests`. Expected: compile failure (types missing).
- [ ] **Step 3: Implement the contract, client, testing rules and feeds host** listed above. `GridPriceDataRules`
  messages, in order per slot: today's, then `"Slot {n} has neither an import nor an export price."`; the absurd
  check applies to every spot and final value present (`|value| > 1 000 000`), one message per slot. Delete
  `ExportPriceRulesDriftTests.cs` here; Task 2 brings it back as `GridPriceRulesDriftTests`.
- [ ] **Step 4: Update `FeedsHostingTests`** `[InlineData(ExportPriceContract.Kind)]` → `GridPriceContract.Kind` and the builder call.
- [ ] **Step 5: Run** the Step 2 filter and `dotnet build src/Gleanvolt.Feeds.Hosting`. Expected: PASS, build succeeds. (The full solution builds again after Task 4.)
- [ ] **Step 6: Commit** `Grid price kind: contract, SDK client, testing rules and feeds host`.

### Task 2: Core model, rules, feed and resources

**Files:**
- Delete/Create: `src/Gleanvolt.Core/Models/ExportPriceFeed.cs` → `GridPriceFeed.cs`; `src/Gleanvolt.Core/Configuration/ExportPriceRules.cs` → `GridPriceRules.cs`
- Create: `src/Gleanvolt.Core/Models/GridPrice.cs`
- Modify: `src/Gleanvolt.Core/Models/ExportPrice.cs` (keep `ExportPrice`; move `ExportPriceOrigin`/`ExportPriceProblem` to `GridPriceOrigin`/`GridPriceProblem` in `GridPrice.cs`)
- Modify: `src/Gleanvolt.Web/Resources/ServiceText.resx` + `ServiceText.cs.resx` (keys `ExportPrice_*` → `GridPrice_*`, new `GridPrice_NoDirection`)
- Test: `tests/Gleanvolt.Core.Tests/GridPriceRulesTests.cs` (renamed from `ExportPriceRulesTests.cs`), `tests/Gleanvolt.Core.Tests/Models/GridPricesTests.cs`

**Interfaces:**
- Produces (namespace `Gleanvolt.Core.Models`):
  - `sealed record GridSlotPrice(decimal? SpotPerKwh, decimal FinalPerKwh)` — spot nullable: migrated history has none
  - `sealed record GridPrice(DateTimeOffset Start, DateTimeOffset End, string Currency, GridSlotPrice? Import, GridSlotPrice? Export)`
  - `sealed record GridPriceOrigin(string ProviderId, DateTimeOffset IssuedAt)`; `sealed record GridPriceProblem(int? Slot, string Message, Phrase Phrase)`
  - `static class GridPrices { static IReadOnlyList<ExportPrice> ExportFinal(this IReadOnlyList<GridPrice> slots); }` — slots with an export price, as `ExportPrice(Start, End, Export.FinalPerKwh, Currency)`, order kept
  - `static class GridPriceFeed { const string Kind = "grid-price"; static bool IsConfigured(IExternalProviders providers); }`
- Produces (namespace `Gleanvolt.Core.Configuration`): `static class GridPriceRules` with today's constants and `Check(IReadOnlyList<GridPrice> slots, string? currency, string expectedCurrency, DateTimeOffset now) : IReadOnlyList<GridPriceProblem>`. Phrase keys `GridPrice.Currency`, `.Empty`, `.TooMany`, `.NotUtc`, `.TooShort`, `.TooLong`, `.Price`, `.Overlap`, `.Order`, `.TooFarAhead`, `.TooFarBack`, `.Store`, `.NoDirection`.

- [ ] **Step 1: Write the failing tests.** Port every `ExportPriceRulesTests` case to `GridPrice` slots with an
  export price. Recreate the drift test as `tests/Gleanvolt.Providers.Tests/GridPriceRulesDriftTests.cs`: every
  existing case, slots built as `new GridPriceSlot(start, end, null, new GridSlotPrice(price, price))`, plus
  "import only", "mixed", "no direction" and "absurd import"; it compares `GridPriceRules.Check` messages
  (slots mapped to Core `GridPrice`) with `GridPriceDataRules.Check`. Add:
  - `Slot_with_neither_direction_is_refused`: problems == `[(0, "Slot 1 has neither an import nor an export price.", Phrase GridPrice.NoDirection)]`
  - `Import_only_and_mixed_slots_pass`: no problems
  - `Absurd_import_spot_is_refused`: import spot 1 000 001 → one `GridPrice.Price` problem for slot 1
  - `GridPricesTests.ExportFinal_skips_import_only_slots_and_uses_final`: input [import-only, export(spot −1, final −1.3), both(export final 2)] → `[ExportPrice(s2, e2, -1.3m, "CZK"), ExportPrice(s3, e3, 2m, "CZK")]`
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Core.Tests --filter "FullyQualifiedName~GridPriceRules|FullyQualifiedName~GridPricesTests"`. Expected: compile failure.
- [ ] **Step 3: Implement** the types above; move the rules unchanged apart from the new check. Rename the
  resource keys in both files; `GridPrice_NoDirection` en "Slot {0} has neither an import nor an export price.",
  cs "Slot {0} nemá cenu pro import ani pro export." Fix every compile error in Core by switching to the new names.
- [ ] **Step 4: Run** the same filter and `dotnet test tests/Gleanvolt.Providers.Tests --filter FullyQualifiedName~GridPriceRulesDriftTests`. Expected: PASS.
- [ ] **Step 5: Commit** `Grid price kind: Core model, rules and resources`.

### Task 3: Store, schema v3 migration

**Files:**
- Delete/Create: `src/Gleanvolt.Core/Interfaces/IExportPriceStore.cs` → `IGridPriceStore.cs`
- Modify: `src/Gleanvolt.Infrastructure/Monitoring/SqliteEnergyIntervalStore.cs`
- Test: `tests/Gleanvolt.Infrastructure.Tests/SqliteGridPriceStoreTests.cs` (renamed from `SqliteExportPriceStoreTests.cs`)

**Interfaces:**
- Produces: `interface IGridPriceStore { Task<int> UpsertAsync(IReadOnlyList<GridPrice> slots, GridPriceOrigin origin, DateTimeOffset now, CancellationToken ct); Task<IReadOnlyList<GridPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct); Task<int> PruneAsync(TimeSpan retention, CancellationToken ct); }` — same merge rule and doc as today.
- Produces: `static class GridPriceStoreExtensions { static async Task<IReadOnlyList<ExportPrice>> GetExportSlotsAsync(this IGridPriceStore store, DateTimeOffset from, DateTimeOffset to, CancellationToken ct); }` (in `Gleanvolt.Core.Interfaces`), = `GetSlotsAsync(...).ExportFinal()`.
- `SchemaVersion = 3`. Migration step 3, one SQL batch:
  ```sql
  CREATE TABLE grid_prices (slot_start TEXT NOT NULL, slot_end TEXT NOT NULL, currency TEXT NOT NULL,
    import_spot REAL NULL, import_final REAL NULL, export_spot REAL NULL, export_final REAL NULL,
    provider_id TEXT NOT NULL, issued_at TEXT NOT NULL, stored_at TEXT NOT NULL);
  CREATE INDEX ix_grid_prices_start ON grid_prices (slot_start);
  INSERT INTO grid_prices (slot_start, slot_end, currency, export_final, provider_id, issued_at, stored_at)
    SELECT slot_start, slot_end, currency, price_per_kwh, provider_id, issued_at, stored_at FROM export_prices;
  DROP TABLE export_prices;
  ```
  Match the v2 step's column types and index naming if they differ from the above.

- [ ] **Step 1: Write the failing tests.** Port every existing store test. Add:
  - `Version_2_file_upgrades_keeping_export_prices`: build a v2 file with the v2 DDL (copy it from the migration
    list), insert two rows, `PRAGMA user_version = 2`; open the store; `GetSlotsAsync` returns both with
    `Export == new GridSlotPrice(null, price)`, `Import == null`; `PRAGMA user_version` is 3.
  - `Round_trips_import_and_export_spot_and_final`: one slot with import (2.0, 2.4) and export (1.5, 1.2).
  - `Newer_publish_replaces_both_directions_of_an_open_slot`: stored both-direction future slot; publish
    import-only over it → stored slot has `Export == null`.
  - `Ended_slot_stays_frozen` (existing behaviour, re-asserted with both directions).
  - `GetExportSlotsAsync_projects_export_final`.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Infrastructure.Tests --filter FullyQualifiedName~SqliteGridPriceStoreTests`. Expected: compile failure.
- [ ] **Step 3: Implement** `IGridPriceStore` on the store; nullable columns bind `DBNull.Value`; read with `IsDBNull`.
- [ ] **Step 4: Run** the filter, then `dotnet test tests/Gleanvolt.Infrastructure.Tests`. Expected: PASS.
- [ ] **Step 5: Commit** `Grid price kind: store and schema v3`.

### Task 4: Hosting and web consumers

**Files:**
- Delete/Create: `src/Gleanvolt.Hosting/ExportPrice/` → `src/Gleanvolt.Hosting/GridPrice/GridPriceHub.cs`, `GridPriceRefreshWorker.cs`
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs` (registration, `IGridPriceStore` singleton), `GridExport/GridExportCoordinator.cs`, `GridExport/GridExportSettings.cs`, `Monitoring/EnergyMonitorWorker.cs`
- Modify: `src/Gleanvolt.Web/Components/ExportPriceSection.razor`, `Layout/GridExportNavLink.razor`, `ProviderSections.cs`, `ExternalProvidersForm.razor`, `Pages/Energy.razor`, `Pages/PvSystem.razor` (only if it names the kind), `Resources/SettingsText.resx` + `.cs.resx`
- Test: `tests/Gleanvolt.Hosting.Tests/GridPriceHubTests.cs` (renamed), `Fixtures/SampleGridPrice.cs` (renamed), `GridExportCoordinatorTests.cs`, `GridExportSettingsTests.cs`, `ProviderHubRegistrationTests.cs`; `tests/Gleanvolt.Web.Tests/*` and `tests/Gleanvolt.Web.Screenshots/*` that build `ExternalProviderStatus("export-price", …)`

**Interfaces:**
- Consumes: Tasks 1–3.
- `GridPriceHub : ProviderHub<IGridPriceClient, GridPriceWelcome>, IGridPriceHub`; `Kind = new ProviderKind(GridPriceContract.Kind, "Grid price", Major, Minor, HubPath, _ => true) { RemembersProvider = true }`. `Publish` maps each contract slot to Core `GridPrice` (currency trimmed, upper-cased), checks `GridPriceRules`, stores with `GridPriceOrigin`, refuses with `GridPrice.Store` on a store failure.
- Export consumers call `GetExportSlotsAsync` and otherwise stay unchanged.
- `ProviderSections`: `"grid-price" => "/grid-export#export-price"`; the section's element ids stay. `ExternalProvidersForm`: `"grid-price" => SettingsText.GridPrice`; resource `GridPrice` en "Grid prices", cs "Ceny elektřiny" (replaces `ExportPrice`).

- [ ] **Step 1: Write the failing tests.** Port `ExportPriceHubTests` to `GridPriceHubTests`. Add:
  - `Publish_stores_import_and_export`: one both-direction slot → store holds it with both spot and final.
  - `Publish_refuses_slot_without_direction`: refused, store untouched, problem message as in Task 2.
  - `Remembered_export_price_provider_does_not_break_startup` (in `ProviderHubRegistrationTests` or wherever
    saved provider state is loaded): saved state naming kind `export-price` → host starts, `Find("grid-price")`
    has no remembered provider, `Find("export-price")` is null.
  - `GridExportCoordinatorTests`: `Import_only_slot_counts_as_no_price` → decision `NoPrice`, export off.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Hosting.Tests --filter "FullyQualifiedName~GridPrice|FullyQualifiedName~GridExport|FullyQualifiedName~ProviderHubRegistration"`. Expected: compile failure.
- [ ] **Step 3: Implement** the hub, worker, registration and consumer switches; replace every
  `"export-price"` literal in Web and test fakes with `"grid-price"` and display name `"Grid prices"`.
- [ ] **Step 4: Run** `dotnet test tests/Gleanvolt.Hosting.Tests` and `dotnet test tests/Gleanvolt.Web.Tests`. Expected: PASS.
- [ ] **Step 5: Commit** `Grid price kind: hub, worker and the export consumers`.

### Task 5: REST API

**Files:**
- Create: `src/Gleanvolt.Api/Contracts/GridPriceContracts.cs`, `src/Gleanvolt.Api/Endpoints/GridPriceEndpoints.cs`
- Modify: `src/Gleanvolt.Api/Endpoints/ExportPriceEndpoints.cs` (store type, projection, deprecated), `EnergyEndpoints.cs`, `GleanvoltApi.cs`
- Test: `tests/Gleanvolt.Api.Tests/GridPriceEndpointTests.cs`, `ExportPriceEndpointTests.cs`, `Fakes.cs`, `ApiTestHost.cs`, `ReadEndpointTests.cs`, `OpenApiContract.json`

**Interfaces:**
- `GET /api/v1/grid-prices?from&to`, name `getGridPrices`; same range defaults and errors as `/export-prices`.
- `sealed record GridSlotPriceResponse(decimal? SpotPerKwh, decimal FinalPerKwh)`
- `sealed record GridPriceSlotResponse(DateTimeOffset Start, DateTimeOffset End, string Currency, GridSlotPriceResponse? Import, GridSlotPriceResponse? Export)`
- `sealed record GridPriceSeriesResponse(DateTimeOffset From, DateTimeOffset To, int Count, IReadOnlyList<GridPriceSlotResponse> Slots)`
- Share the range helper (`TodayAndTomorrow` and the lone-`from` rule) between both endpoints instead of copying it.
- `/export-prices`: response shape unchanged, built from `GetExportSlotsAsync`; the OpenAPI operation has
  `deprecated: true` and its description starts "Deprecated: use /grid-prices; removed in the release after 1.5."

- [ ] **Step 1: Write the failing tests.**
  - `Grid_prices_default_to_today_and_tomorrow`, `Grid_prices_return_import_and_export`, `Grid_prices_refuse_bad_range` (400), `Grid_prices_store_failure_is_503`.
  - `Export_prices_skip_import_only_slots` and `Export_prices_operation_is_deprecated` (from the OpenAPI document).
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Api.Tests --filter "FullyQualifiedName~GridPrice|FullyQualifiedName~ExportPrice"`. Expected: compile failure / FAIL.
- [ ] **Step 3: Implement** the endpoint, contracts and deprecation; regenerate `OpenApiContract.json` the way its test says when it fails.
- [ ] **Step 4: Run** `dotnet test tests/Gleanvolt.Api.Tests`. Expected: PASS.
- [ ] **Step 5: Commit** `Grid price kind: /grid-prices, /export-prices deprecated`.

### Task 6: Docs, verification, PR

**Files:** `docs/PROVIDERS.md`, `docs/HTTP_API.md`, `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`, manual pages and screenshots that show the kind's name.

- [ ] **Step 1:** Update PROVIDERS.md (kind, slot shape, meanings of final per direction) and HTTP_API.md (`/grid-prices`, deprecation).
- [ ] **Step 2:** DECISIONS.md record: `export-price` replaced by `grid-price` while the SDK is in preview; no alias; Spotovky re-paired; migrated history has no spot.
- [ ] **Step 3:** Run `dotnet test Gleanvolt.slnx -c Release` → all pass; in `docs/manual` run `npm run screenshots:check`; regenerate and update en + cs pages if a pictured page changed.
- [ ] **Step 4:** IMPLEMENTATION_LOG.md entry at the top; commit `Grid price kind: docs`.
- [ ] **Step 5:** `gh pr list --head feat/grid-price-kind --state all` (not already merged), push, `gh pr create` with the body built from the log entry, including the deployment note above.

---

## PR 2: the SDK preview and Spotovky (outline)

After Martin approves an SDK preview (1.5.0-preview.4) carrying `grid-price`: gleanvolt-feeds' Spotovky implements
`IGridPriceSource`, adds an **import supplier fee** setting beside the export fee, and publishes per slot
`Import(spot, spot + importFee)` and `Export(spot, spot − exportFee)`. tariff-sample unchanged until PR 3.
Plugin release only with a yes.

## PR 3: tariff pricing kinds, export prices, resolver

Branch `feat/grid-price-tariff` from main. Charging rules do not change here (PR 4); what changes is where every
export price comes from, and that the import price is known and shown.

### Calls made for PR 3 (rulings on the spec)

- **`ExportPricing` defaults to `Spot` when `tariff.json` does not say**; `ImportPricing` defaults to `Fixed`. The spec
  says `Fixed` for both, but a site that exports on Spotovky today has no export prices in its tariff, and `Fixed`
  would read as "no export price" and turn grid export off after the upgrade. A site with neither a plugin nor
  export prices gets "no price" either way. Saved files always carry both values.
- The enum is `GridPricing { Fixed, Spot }`, the spec's names; Settings labels `Spot` as "from the grid price
  plugin".
- New `TariffSettings` fields are `init` properties with defaults, not positional, so every `new TariffSettings(…)`
  keeps compiling.
- **Past days.** The tariff timeline covers today and tomorrow. A day outside that is expanded on demand
  (`ITariffSchedule.TimelineFor(day)`: Table expands any day; External answers what its snapshot still holds),
  priced at today's fixed prices, as the spec's call says. The Energy page says so under the chart when the day is
  not today or tomorrow and a fixed price was used.
- **API PUT compatibility.** `importPricing`, `exportPricing`, `exportLowPricePerKwh`, `exportHighPricePerKwh` are
  optional on `PUT /api/v1/tariff/settings`. A request without `exportPricing` keeps the stored export pricing and
  export prices; one with it takes the export prices as sent, a null clearing one. A missing `importPricing` keeps
  the stored one. So a client written before these fields wipes nothing.
- The resolved timeline is a new endpoint, `GET /api/v1/grid-prices/timeline` (`getGridPriceTimeline`), for PR 5's
  clients; `GET /grid-prices` keeps answering the slots as stored.
- Spot lines on the charts wait for PR 4, which brings the spot basis; PR 3 draws final prices only (import and export).
- tariff-sample's export price needs the tariff contract's Minor 4 in an SDK preview: a follow-up feeds PR after
  Martin's yes for 1.5.0-preview.5, not part of this PR.

### Review Focus (PR 3)

1. **The Pi's upgrade keeps exporting**: an existing `tariff.json` without the new fields, with Spotovky paired,
   resolves export final from the plugin exactly as before. (Task 1 parse test, Task 4 coordinator test.)
2. **Import Spot never shows a partial price**: plugin price without a tariff rate, or a rate without a plugin
   slot, resolves to null, not to one half. (Task 3 test.)
3. **Edges that disagree**: 15-minute slots against a 22:00 tariff edge, and the 23- and 25-hour clock-change days,
   tile the range without gaps or overlaps. (Task 3 tests.)
4. **A plugin that went away** (no grid-price feed configured) leaves stored slots behind; Spot then resolves to
   unknown, as the coordinator does today. (Task 4 test.)
5. **An old API client's PUT** keeps the pricing kinds and export prices. (Task 6 test.)

### Task 1: Tariff settings gain pricing kinds and export prices (Core + settings file)

**Files:** `src/Gleanvolt.Core/Models/TariffTable.cs`, `src/Gleanvolt.Core/Models/TariffTimeline.cs`,
`src/Gleanvolt.Core/Configuration/TariffRules.cs`, `src/Gleanvolt.Hosting/Tariff/TariffSettingsFile.cs`,
ServiceText resx (en, cs); tests in `tests/Gleanvolt.Core.Tests` and `tests/Gleanvolt.Hosting.Tests`.

**Produces:**
- `public enum GridPricing { Fixed, Spot }` (Core.Models).
- `TariffSettings`: `GridPricing ImportPricing { get; init; } = Fixed`, `GridPricing ExportPricing { get; init; } = Spot`,
  `decimal? ExportLowPricePerKwh { get; init; }`, `decimal? ExportHighPricePerKwh { get; init; }`,
  `decimal? ExportPriceFor(TariffRate rate)`.
- Core `TariffWindow(TimeWindow Window, TariffRate Rate, decimal? PricePerKwh = null, decimal? ExportPricePerKwh = null)`.
- `TariffFields.ExportLowPrice = "exportLowPricePerKwh"`, `ExportHighPrice = "exportHighPricePerKwh"`,
  `ImportPricing = "importPricing"`, `ExportPricing = "exportPricing"`.
- `TariffRules.CheckPricing(TariffSettings settings)`: errors for a negative export price (`Tariff.NegativePrice`);
  warnings `Tariff.ImportSpotNeedsTariff` (Import Spot with provider None) and `Tariff.ExportFixedWithoutPrices`
  (Export Fixed with neither export price).
- `TariffSettingsFile.Check` runs `CheckPricing` for every provider, None included (warnings only for None).

Tests: `ParsesFileWithoutNewFieldsAsFixedImportSpotExport`, `RoundTripsPricingAndExportPrices`,
`NegativeExportPriceIsRefused`, `ImportSpotWithNoTariffWarns`, `FixedExportWithoutPricesWarns`,
`ExportPriceForPicksTheRate`.

### Task 2: Tariff contract Minor 4, the window's own export price

**Files:** `src/Gleanvolt.Providers.Contracts/Tariff.cs` (`TariffWindow.ExportPricePerKwh` nullable, `Minor = 4`),
`src/Gleanvolt.Providers.Testing` tariff rules (absurd-value check covers it),
`src/Gleanvolt.Core/Configuration/ExternalTariffRules.cs` (absurd check; joining needs equal export prices too),
`src/Gleanvolt.Hosting/Tariff/External/TariffHub.cs`, `ExternalTariffFile.cs` (`SavedWindow` gains a nullable
field; an older file reads as null). docs/PROVIDERS.md tariff section.

Tests: `HubKeepsWindowExportPrice`, `WindowsWithDifferentExportPricesAreNotJoined`, `OldSavedFileReadsWithoutExportPrice`,
`AbsurdExportPriceIsRefused`.

### Task 3: The resolver and the price timeline (Core)

**Files:** create `src/Gleanvolt.Core/Models/GridPriceTimeline.cs`, `src/Gleanvolt.Core/Strategies/GridPriceResolver.cs`.

**Produces:**
- `public sealed record ResolvedGridPrice(DateTimeOffset Start, DateTimeOffset End, string Currency, decimal? ImportFinal, decimal? ImportSpot, decimal? ExportFinal, decimal? ExportSpot)`.
- `public sealed record GridPriceTimeline(IReadOnlyList<ResolvedGridPrice> Slots)` with `ResolvedGridPrice? At(DateTimeOffset)`,
  `IReadOnlyList<ExportPrice> ExportFinal()` (the projection every export consumer already takes), and
  `static GridPriceTimeline Empty`.
- `GridPriceResolver.Resolve(IReadOnlyList<GridPrice> slots, TariffTimeline? tariff, TariffSettings settings, string currency, DateTimeOffset from, DateTimeOffset to) -> GridPriceTimeline`:
  edges are the union of slot and tariff window edges inside `[from, to)`; each stretch gets the spec's table;
  slots in another currency are ignored; a stretch with all four null is left out.

Tests (one per row of the spec's table, plus): `ImportFixedIsTheTariffPrice`, `ImportSpotAddsDistribution`,
`ImportSpotWithoutRateIsUnknown`, `ImportSpotWithoutSlotIsUnknown`, `ExportFixedUsesWindowPriceFirst`,
`ExportFixedFallsBackToRatePrice`, `ExportSpotIsTheSlot`, `SlotEdgesSplitAtTariffEdge`,
`ShortAndLongClockChangeDaysTile`, `OtherCurrencySlotsIgnored`, `ExportFinalProjectsOnlyKnownExport`.

### Task 4: The timeline source in Hosting; grid export on resolved prices

**Files:** `src/Gleanvolt.Core/Interfaces/ITariffSchedule.cs` (`TariffTimeline? TimelineFor(DateOnly day) => null`),
`src/Gleanvolt.Hosting/Tariff/TariffSchedule.cs`, create `src/Gleanvolt.Core/Interfaces/IGridPriceTimelineSource.cs`
(`Task<GridPriceTimeline> GetAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct)`) and
`src/Gleanvolt.Hosting/GridPrices/GridPriceTimelineSource.cs` (reads the store only while a grid-price feed is
configured; tariff windows per local day, today's from `Timeline`, others from `TimelineFor`; a store failure is
logged and resolves as no slots), `GridExportCoordinator.cs` (decides on `timeline.ExportFinal()`), DI registration.

Tests: `FixedExportEnablesExportWithoutPlugin`, `SpotExportWithoutFeedIsNoPrice`, `UpgradedSettingsKeepExportingOnPlugin`,
`PastDayUsesTableExpandedForThatDay`, `StoreFailureResolvesWithoutSlots`.

### Task 5: Web: tariff form, Energy chart, Grid export chart

**Files:** `TariffEditorForm.razor` (import pricing and export pricing radios; import price labels become
"Distribution, low/high tariff" with Spot; export low/high price inputs shown with Export Fixed; the warning
"No grid price plugin is connected" with a Spot direction and no configured grid-price feed),
`Energy.razor` + `ExportDayChartSeries.cs` (prices from the timeline source; an import final line; chart shown when
either price is known; the past-day note), `ExportPriceSection.razor` (timeline source; shown when export is Fixed
with a price, or a plugin is paired), SettingsText/EnergyText resx en + cs.

Tests (bUnit): `ImportSpotRelabelsPricesAsDistribution`, `ExportFixedShowsExportPrices`, `SpotWithoutPluginWarns`,
`EnergyChartDrawsImportPrice`, `PastDayNoteNamesFixedPrices`, `GridExportChartShowsFixedExport`.

### Task 6: API

**Files:** `TariffContracts.cs` (settings request/response gain the four fields, null keeps; `TariffNowResponse` and
`TariffWindowResponse` gain `ExportPricePerKwh`), `TariffEndpoints.cs`, `GridPriceContracts.cs` +
`GridPriceEndpoints.cs` (`GET /grid-prices/timeline`), `EnergyEndpoints.cs` and `ExportPriceEndpoints.cs` on the
timeline source, OpenApiContract.json regenerated, docs/HTTP_API.md.

Tests: `PutWithoutNewFieldsKeepsThem`, `PutSetsPricingAndExportPrices`, `TimelineAnswersResolvedPrices`,
`EnergyDayEarnsAtFixedExportPrice`, `DeprecatedExportPricesAnswersResolvedFinal`.

### Task 7: Docs, verification, PR

Manual en + cs (tariff page: pricing choices, export prices; grid export page: fixed export works without a
plugin), screenshots regenerated and `npm run screenshots:check`; DECISIONS.md (pricing kinds, Export default Spot,
past days); IMPLEMENTATION_LOG.md; `dotnet test Gleanvolt.slnx -c Release`; one fresh reviewer; PR.

## PR 4: grid energy rule and export price basis

Branch `feat/grid-energy-rule` from main. *Low tariff only* becomes one case of a per-mode grid energy rule; grid
export gets a final-or-spot basis; the charts draw spot when known.

### Calls made for PR 4 (rulings on the spec)

- **Low tariff keeps today's machinery.** A `LowTariff` rule is gated by the tariff timeline exactly as now (same
  "ignored" status with no tariff, same wait text). Only `MaxPrice` reads the price timeline, and only then does a
  poll read `IGridPriceTimelineSource` (from now to now + 48 h).
- **Unknown is forbidden, live and in the plan.** A `MaxPrice` gate with no price for now waits (reason `NoPrice`);
  Targeted forbids every stretch past the known prices, so a deadline beyond them shows as shortfall until the
  prices arrive. (Day-ahead prices arrive by early afternoon, so overnight targets are covered.)
- **The old "off" never wipes a price rule.** `low tariff only = false` (API, HA switch) sets `Any` only while the rule
  is `LowTariff`; with `MaxPrice` it changes nothing, since the switch already reads off. `true` sets `LowTariff`.
  (The spec maps false to Any outright; an automation switching an already-off switch off should not erase a limit.)
- **Saved settings stay readable both ways.** `charge-settings.json` gains a rule per mode; a file with only the old
  bools reads `true` as `LowTariff`. A save also writes the old bool (`true` exactly when `LowTariff`), so a rollback
  build keeps low tariff only.
- **Basis checks.** `MaxPrice` needs a limit (−100…100). `Spot` basis is refused while `ImportPricing = Fixed`;
  grid export's `Spot` basis is refused while `ExportPricing = Fixed` (there is no spot). Both refusals happen on save;
  a tariff changed later leaves the rule, and the price resolves unknown (waits / export off) with the status saying so.
- **Home Assistant** gets a select (Any / Low tariff / Max price) and a limit number per mode (Fast, SolarGrid, and
  the Targeted request being composed); the basis is set on the web or the API only. The three `*_low_tariff_only`
  switches stay, as aliases, for one release.
- `ILowTariffSettings` and `LowTariffOption.razor` are removed, not kept beside the new ones; the aliases live in the
  API and MQTT layers. `LowTariffStatus` stays on the status (deprecated, filled only for a `LowTariff` rule) so
  old clients keep reading it.

### Global constraints for PR 4

- `GridEnergyKind { Any, LowTariff, MaxPrice }`, `PriceBasis { Final, Spot }`,
  `GridEnergyRule(GridEnergyKind Kind, decimal? MaxPerKwh = null, PriceBasis Basis = PriceBasis.Final)` — the spec's names.
- Aliases (`/charging/low-tariff-only`, `lowTariffOnly` on Targeted requests and status, the HA switches) are marked
  deprecated in OpenAPI and docs, and removed in the release after next.
- docs/HOME_ASSISTANT.md's entity table gets every new entity; the manual (en + cs) and screenshots follow the UI.

### Review Focus (PR 4)

1. **An upgraded site with low tariff only on** (saved bool, or config seed) waits through high tariff exactly as
   before: rule `LowTariff`, same gate, same wait text, same status. (Tasks 2, 3.)
2. **Prices missing now** (plugin stopped) under `MaxPrice`: the car waits, the status says no price is known, nothing
   is bought. (Tasks 1, 3.)
3. **A Targeted request saved before the upgrade** with `lowTariffOnly: true` restores as `LowTariff`. (Task 3.)
4. **An old client or HA switch sending low tariff only = false** while the rule is `MaxPrice` leaves the limit in
   place. (Tasks 5, 7.)
5. **The wait's "until"** across a price edge and at the end of known prices: the time the price next falls to the
   limit, or "no price known after HH:mm". (Task 1.)

### Task 1: The rule, the gate and the wait (Core)

**Files:** create `src/Gleanvolt.Core/Models/GridEnergyRule.cs`, `src/Gleanvolt.Core/Models/GridGate.cs`,
`src/Gleanvolt.Core/Strategies/GridWait.cs`; delete `src/Gleanvolt.Core/Strategies/TariffWait.cs` and `TariffGate`
(in TariffTimeline.cs); modify `GridPriceTimeline.cs`, `ChargingControlDecision.cs`, the three controllers.
Tests: `tests/Gleanvolt.Core.Tests/GridGateTests.cs`, `GridWaitTests.cs`, the controllers' existing low-tariff tests.

**Produces:**
- `GridEnergyRule` with `static Any`, `static LowTariff`, `bool NeedsPrices => Kind == MaxPrice`.
- `GridGateReason { HighTariff, PriceAboveLimit, NoPrice }`.
- `GridGate(bool Allowed, DateTimeOffset? NextChange, GridGateReason? Reason, decimal? PricePerKwh, decimal? LimitPerKwh, DateTimeOffset? KnownUntil)`.
- `static GridGate? GridGate.For(GridEnergyRule rule, TariffTimeline? tariff, GridPriceTimeline prices, DateTimeOffset now)`:
  null for `Any`, and for `LowTariff` when the tariff does not cover now (the "ignored" case).
- `static IReadOnlyList<TimeWindow> GridGate.Forbidden(GridEnergyRule rule, TariffTimeline? tariff, GridPriceTimeline prices, DateTimeOffset from, DateTimeOffset to)`.
- `decimal? ResolvedGridPrice.Import(PriceBasis)`, `decimal? ResolvedGridPrice.Export(PriceBasis)`,
  `IReadOnlyList<ExportPrice> GridPriceTimeline.ExportPrices(PriceBasis)` (`ExportFinal()` = `ExportPrices(Final)`).
- `ChargingControlInput.Grid` (`GridGate?`) replaces `LowTariffOnly`; `GridWait.For(input, mode)` replaces `TariffWait.For`.

- [ ] Tests first (`GridGateTests`): `LowTariffMatchesTheOldTariffGate` (high now → not allowed, NextChange = the
  tariff's next change, reason HighTariff; low → allowed; no tariff → null); `MaxPriceAllowsAtOrBelowTheLimit` (price
  2.50, limit 2.50 → allowed); `MaxPriceAboveTheLimitWaitsUntilThePriceFalls` (4.12 until 13:00, then 2.10 → NextChange
  13:00, PricePerKwh 4.12); `MaxPriceWithNoPriceIsNotAllowed` (reason NoPrice); `NextChangeStopsAtTheEndOfKnownPrices`
  (above the limit through the last slot → NextChange null, KnownUntil = last slot's end); `SpotBasisJudgesTheSpotPrice`;
  `ForbiddenCoversEveryNotAllowedStretchAndEverythingUnknown`; `ForbiddenForLowTariffIsTheHighWindows`.
- [ ] `GridWaitTests`: the high-tariff text is today's ("High tariff until 22:00; waiting for low tariff (Fast, low
  tariff only)."); `PriceAboveLimit` → "Import price 4.12 above 2.50 until 13:00; waiting (Fast, at most 2.50)."; `NoPrice`
  → "No import price known; waiting (Fast, at most 2.50)."; with `KnownUntil` and no NextChange → "… no price known after
  23:59 …". The pause-or-stand-down choice stays `ChargerWait.For`.
- [ ] Run, watch RED; implement; rename the input field through the controllers; run Core tests GREEN; commit.

### Task 2: Per-mode settings (Hosting)

**Files:** create `src/Gleanvolt.Core/Interfaces/IGridEnergySettings.cs`, `src/Gleanvolt.Hosting/Tariff/GridEnergySettings.cs`;
delete `ILowTariffSettings.cs`, `LowTariffSettings.cs`; modify `ChargeSettingsFile.cs`, `GleanvoltHostingExtensions.cs`.
Tests: `tests/Gleanvolt.Hosting.Tests/GridEnergySettingsTests.cs` (replacing `LowTariffSettingsTests`).

**Produces:**
- `IGridEnergySettings { GridEnergyRule RuleFor(ChargeControlMode mode); GridEnergySetResult Set(ChargeControlMode mode, GridEnergyRule rule, string source); }`
  and `GridEnergyModes.All` (FastNoBattery, SolarGrid; replaces `LowTariffModes`).
- `GridEnergySetResult { Accepted, RefusedNoLimit, RefusedLimitOutOfRange, RefusedSpotBasisWithFixedImport }`; the
  check is a Core static `GridEnergyRules.Check(GridEnergyRule rule, TariffSettings tariff)` reused by Targeted.
- `SavedChargeSettings.FastNoBatteryGridEnergy`, `SolarGridGridEnergy` (`GridEnergyRule?`).

- [ ] Tests first: `OldSavedBoolReadsAsLowTariff`, `ConfiguredLowTariffOnlySeedsLowTariff`, `SavedRuleWinsOverTheSeed`,
  `SetMaxPriceRoundTripsThroughTheFile`, `SaveAlsoWritesTheOldBool` (true exactly when LowTariff),
  `MaxPriceWithoutALimitIsRefused`, `SpotBasisWithFixedImportIsRefused`, `NonGridModeThrows`.
- [ ] RED; implement (`GridEnergySettings` takes `ITariffEditor` for the basis check); GREEN; commit.

### Task 3: The poll, the status and Targeted

**Files:** `PollingService.cs`, `ChargingControlCoordinator.cs`, `ChargeControlStatus.cs`, `TargetedChargeConstraints.cs`,
`TargetedChargeProvider.cs`, `SavedChargeMode.cs`. Tests: `PollingServiceTests` (low tariff cases), `TargetedChargeProviderTests`,
`SavedChargeModeTests`, `TargetedChargeConstraintsTests`.

**Produces:**
- `GridEnergyStatus(GridEnergyKind Kind, bool Waiting, DateTimeOffset? Until, bool Ignored, GridGateReason? Reason, decimal? PricePerKwh, decimal? LimitPerKwh)`
  on `ChargeControlStatus.GridEnergy`; `LowTariff` still filled, only for a `LowTariff` rule.
- `TargetedChargeConstraints.GridEnergy` (`GridEnergyRule?`) replaces `LowTariffOnly`; `Of(bool sunOnly, GridEnergyRule? grid)`;
  `Normalized()` drops the rule under sun only; `WithGridForbidden(TariffTimeline?, GridPriceTimeline, DateTimeOffset from, DateTimeOffset to)`
  replaces `WithHighTariffForbidden`.
- `TargetedChargeProvider.Update(EnergyState state, GridPriceTimeline? prices = null)` keeps the last prices for `Preview`.

- [ ] Tests first: `LowTariffWaitIsUnchanged` (status and decision text as before); `MaxPriceWaitsAboveTheLimit`;
  `MaxPriceWithoutPricesWaitsAndSaysSo`; `PricesAreReadOnlyForMaxPrice` (the source is not asked under LowTariff/Any);
  `SavedRequestWithLowTariffOnlyRestoresAsLowTariff`; `TargetedMaxPriceForbidsExpensiveAndUnknownStretches`;
  `SunOnlyDropsTheGridRule`.
- [ ] RED; implement (the poll reads prices from `IGridPriceTimelineSource.GetAsync(now, now + 48 h)` only when the
  active rule `NeedsPrices`, and hands them to the gate and to `TargetedChargeProvider.Update`); GREEN; commit.

### Task 4: Grid export basis and spot lines

**Files:** `IGridExportSettings.cs`, `GridExportSettings.cs`, `ChargeSettingsFile.cs` (`GridExportPriceBasis`),
`GridExportCoordinator.cs`, `GridExport.cs` (status gains `PriceBasis`), `ExportDayChartSeries.cs`, `charts.js`,
`ExportPriceSection.razor`, `Energy.razor`, `GridExport.razor`, GridExportText/HistoryText resx.
Tests: `GridExportSettingsTests`, `GridExportCoordinatorTests`, `ExportDayChartSeriesTests`, `GridExportPageTests`, `EnergyPageTests`.

**Produces:** `PriceBasis IGridExportSettings.PriceBasis`; `GridExportCommandResult SetPriceBasis(PriceBasis basis, string source)`
with new `RefusedSpotBasisWithFixedExport`; `ExportDayChartSeries.ImportSpotPerKwh`, `ExportSpotPerKwh` (null when all null).

- [ ] Tests first: `PriceBasisDefaultsToFinalAndSurvivesARestart`, `SpotBasisWithFixedExportIsRefused`,
  `SpotBasisDecidesFromTheSpotPrice` (final 0.80 below a 1.00 minimum, spot 1.20 above → export on),
  `SpotBasisOnMigratedHistoryIsUnknown` (no spot → NoPrice → off), chart series with and without spot, the page's
  `#grid-export-basis` select (Spot disabled under fixed export).
- [ ] RED; implement; spot lines dotted in the series' colour; GREEN; commit.

### Task 5: API

**Files:** `ControlContracts.cs`, `ControlEndpoints.cs`, `TargetedContracts.cs`, `StatusContracts.cs`,
`GridExportContracts.cs`, `GridExportEndpoints.cs`, `OpenApiContract.json`, docs/HTTP_API.md.
Tests: `ControlEndpointTests`, `TargetedEndpointTests`, `StatusEndpointTests`, `GridExportEndpointTests`.

**Produces:**
- `GET`/`PUT /api/v1/charging/grid-energy` (`getGridEnergyRules`/`setGridEnergyRules`):
  `GridEnergyRuleDto(GridEnergyKind Kind, decimal? MaxPricePerKwh = null, PriceBasis? Basis = null)`,
  request `(GridEnergyRuleDto? FastNoBattery, GridEnergyRuleDto? SolarGrid)`, response
  `(GridEnergyRuleDto FastNoBattery, GridEnergyRuleDto SolarGrid, bool TariffKnown, GridPricing ImportPricing)`; a
  refusal is 400 naming the field, and fields before it are kept (as grid export's PUT does).
- `/charging/low-tariff-only` deprecated: GET true only for LowTariff; PUT true → LowTariff, false → Any only while LowTariff.
- Targeted request `gridEnergy` (wins over the deprecated `lowTariffOnly`); status `gridEnergy`; grid export settings
  `priceBasis` (request optional, response always).

- [ ] Tests first: `GridEnergyRoundTrips`, `MaxPriceWithoutLimitIs400`, `SpotBasisWithFixedImportIs400`,
  `OldFalseLeavesAMaxPriceRule`, `OldTrueSetsLowTariff`, `TargetedGridEnergyWinsOverLowTariffOnly`,
  `StatusCarriesGridEnergy`, `GridExportPriceBasisRoundTrips`.
- [ ] RED; implement; regenerate the OpenAPI snapshot (`GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1`); GREEN; commit.

### Task 6: Web

**Files:** create `src/Gleanvolt.Web/Components/Plan/GridEnergyOption.razor`; delete `LowTariffOption.razor`; modify
`FastTab.razor`, `SolarGridTab.razor`, `TargetedTab.razor`, `OverviewNarrative.cs`, PlanText/DashboardText resx (en + cs).
Tests: `GridEnergyOptionTests` (replacing the low-tariff option tests), `TargetedTabTests`, `OverviewNarrativeTests`.

**Produces:** `GridEnergyOption` with `Mode` (writes `IGridEnergySettings`) or `Value`/`ValueChanged` (Targeted's
request); ids `grid-energy-{slug}-any|-low-tariff|-max-price`, `-limit`, `-basis` (only while import is Spot), `-state`.

- [ ] Tests first: the three choices; Low tariff greyed without a tariff unless chosen (today's rule); the limit
  field shows only for Max price and blocks nothing until it parses; a refused save shows its reason; the state line
  for each reason ("Waiting: import price 4.12 above 2.50 until 13:00", "Waiting: no import price known");
  Targeted's sun only still disables the rule.
- [ ] RED; implement; GREEN; commit.

### Task 7: Home Assistant (MQTT)

**Files:** `HaDiscovery.cs`, `HomeAssistantMqttWorker.cs`, docs/HOME_ASSISTANT.md. Tests: `HaDiscoveryTests`, `HomeAssistantMqttWorkerTests`.

**Produces:** selects `fast_grid_energy`, `solar_grid_grid_energy`, `target_grid_energy` (options `Any`, `Low tariff`,
`Max price`) and numbers `fast_grid_energy_limit`, `solar_grid_grid_energy_limit`, `target_grid_energy_limit`
(−100…100, step 0.01, unit `<currency>/kWh`). Selecting Max price with no limit set keeps the old rule and republishes it.

- [ ] Tests first: discovery carries the six entities; a select command sets the rule; a number sets the limit
  (and the kind when Max price is selected); `OldSwitchOffLeavesMaxPrice`; switch state ON only for LowTariff.
- [ ] RED; implement; GREEN; add the rows to HOME_ASSISTANT.md (switches marked deprecated); commit.

### Task 8: Docs, verification, PR

Manual en + cs (Fast and SolarGrid pages: the rule; Targeted: the rule on a request; Grid export: basis; Energy: spot
lines), screenshots and `npm run screenshots:check`; CONFIGURATION.md (charge-settings fields, config seed);
DECISIONS.md (rule replaces low tariff only, aliases, unknown forbidden in the plan, old false leaves a limit);
IMPLEMENTATION_LOG.md; `dotnet test Gleanvolt.slnx -c Release`; one fresh reviewer; PR.

## PR 5: clients (outline)

gleanvolt-ha follows the new API (rule selects, limit number, grid prices); gleanvolt-mcp regenerates its
checked-in OpenAPI copy without spending a Solcast call and adds a grid-prices tool.
