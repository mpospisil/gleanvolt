# Export Price Feed (Gleanvolt side) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A new `export-price` external provider kind: Gleanvolt accepts 15-minute (5–60 min) export price slots from a plugin, stores them in the energy database, and shows export price and earnings on the Energy page.

**Architecture:** A contract in `Gleanvolt.Providers.Contracts`, pure publish rules in `Gleanvolt.Core`, a SignalR hub plus an hourly refresh worker in `Gleanvolt.Hosting` (patterned on the tariff kind in `src/Gleanvolt.Hosting/Tariff/External/`), storage as migration 2 of `SqliteEnergyIntervalStore`, the client connection in `Gleanvolt.Providers.Client` and a builder in `Gleanvolt.Feeds.Hosting`, and the Energy page joining slots to intervals by time-weighted overlap.

**Tech Stack:** .NET 10, ASP.NET Core SignalR, Microsoft.Data.Sqlite, Blazor (InteractiveServer), bUnit, xUnit, uPlot.

**Spec:** `docs/superpowers/specs/2026-12-05-export-price-feed-design.md` (read it first). The spotovky plugin is a separate plan in gleanvolt-feeds, written after this one lands.

## Global Constraints

- Kind id `export-price`; hub path `/providers/export-price`; contract `Major = 1`, `Minor = 0`.
- Publish rules: 1–2000 slots; currency equals `Tariff:Currency`; times in UTC; each slot 5–60 min; ordered, non-overlapping, gaps allowed; no slot ends more than 7 days after now; no slot starts more than 7 days before now; `|price| ≤ 1 000 000`. Any failure → nothing stored, every problem returned.
- The price is what the owner is paid per exported kWh; may be negative.
- Stored slots that have ended are never changed by a later publish.
- No `MajorMinorVersion` bump: the product line stays 1.4. No release, tag or package push.
- Every UI string in both `<Area>Text.resx` and `<Area>Text.cs.resx`; service problem text as `Phrase` with keys in `ServiceText.resx` and `ServiceText.cs.resx` (key dots become underscores). "export" stays "export" in Czech.
- No REST API, MQTT or Home Assistant exposure.
- Hosting tests: run with `DOTNET_USE_POLLING_FILE_WATCHER=true` (inotify limit).
- The PR is based on `main` (branch `feature/export-price-feed`, which tracks `origin/main`: push with `git push -u origin feature/export-price-feed`).

## Review Focus

1. **A day across a DST change** (92/100 quarter hours): slots match intervals by instant, never by "HH:mm" — tested in Task 5 with 2026-10-25 Prague.
2. **A republish after a slot has ended** (fee changed on the plugin, 15:00 ČNB re-publish) must leave ended slots exactly as stored — tested in Task 2.
3. **A source switching resolution** (quarter-hourly stored, hourly republished, or the reverse) must not leave overlapping rows — tested in Task 2.
4. **An interval only partly covered** (a gap, or the price feed connected mid-interval) shows no price and no earnings, not a pro-rated figure — tested in Task 5.
5. **No export-price plugin at all** — the Energy page looks exactly as before (no empty columns, no chart axis) — tested in Task 5.

---

### Task 1: Contract and publish rules

**Files:**
- Create: `src/Gleanvolt.Providers.Contracts/ExportPrice.cs`
- Create: `src/Gleanvolt.Core/Models/ExportPrice.cs`
- Create: `src/Gleanvolt.Core/Configuration/ExportPriceRules.cs`
- Modify: `src/Gleanvolt.Web/Resources/ServiceText.resx`, `ServiceText.cs.resx` (phrase keys)
- Test: `tests/Gleanvolt.Core.Tests/ExportPriceRulesTests.cs`

**Interfaces:**
- Produces (contract, namespace `Gleanvolt.Providers.Contracts.ExportPrice`), shaped like `Tariff.cs`:
  - `static class ExportPriceContract { const string Kind = "export-price"; const int Major = 1; const int Minor = 0; const string HubPath = "/providers/export-price"; }`
  - `interface IExportPriceHub : IProviderHub<ExportPriceWelcome> { Task<PublishResult> Publish(ExportPriceData data); }`
  - `interface IExportPriceClient : IProviderClient { Task RefreshRequested(RefreshRequest request); }`
  - `sealed record ExportPriceWelcome : Welcome { string TimeZone; string Currency; }`
  - `sealed record ExportPriceSlot(DateTimeOffset Start, DateTimeOffset End, decimal PricePerKwh)`
  - `sealed record ExportPriceData(DateTimeOffset IssuedAt, RequestId? InReplyTo, string Currency, IReadOnlyList<ExportPriceSlot> Slots)`
- Produces (core, namespace `Gleanvolt.Core.Models`):
  - `sealed record ExportPrice(DateTimeOffset Start, DateTimeOffset End, decimal PricePerKwh, string Currency)`
  - `sealed record ExportPriceOrigin(string ProviderId, DateTimeOffset IssuedAt)`
  - `sealed record ExportPriceProblem(int? Slot, string Message, Phrase Phrase)`
- Produces: `static IReadOnlyList<ExportPriceProblem> ExportPriceRules.Check(IReadOnlyList<ExportPrice> slots, string? currency, string expectedCurrency, DateTimeOffset now)` with constants `MinSlot = 5 min`, `MaxSlot = 60 min`, `MaxAhead = 7 d`, `MaxBack = 7 d`, `MaxSlots = 2000`.

- [ ] **Step 1: Write the failing tests** in `ExportPriceRulesTests` (now = 2026-12-05T10:00Z, currency "CZK"):
  - `Accepts_quarter_hours_with_a_gap_and_a_negative_price` — slots 10:00–10:15 (1.20), 10:15–10:30 (−0.40), 11:00–11:15 (0.90) → empty.
  - `Refuses_another_currency` — currency "EUR" → one problem, `Phrase.Key == "ExportPrice.Currency"`.
  - `Refuses_no_slots` and `Refuses_more_than_2000` → `ExportPrice.Empty`, `ExportPrice.TooMany`.
  - `Refuses_a_slot_not_in_utc` (+01:00 offset) → `ExportPrice.NotUtc`.
  - `Refuses_a_slot_shorter_than_5_or_longer_than_60_minutes` → `ExportPrice.TooShort`, `ExportPrice.TooLong`.
  - `Refuses_overlap_and_disorder` — second slot starts 10:10 → `ExportPrice.Overlap`; second slot before first → `ExportPrice.Order`.
  - `Refuses_slots_beyond_7_days_either_way` — end now+7d+15min → `ExportPrice.TooFarAhead`; start now−7d−15min → `ExportPrice.TooFarBack`.
  - `Refuses_an_absurd_price` — 1 000 001 → `ExportPrice.Price`.
  - `Lists_every_problem_at_once` — wrong currency plus a non-UTC slot → 2 problems.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Core.Tests --filter ExportPriceRules` — Expected: FAIL (types not defined).
- [ ] **Step 3: Implement** the contract file, the core models and `ExportPriceRules.Check`, following `ExternalTariffRules.Check` (English message + `Phrase.Of(key, args…)`, slot numbers 1-based in messages). Add every `ExportPrice_*` key to both ServiceText resx files, worded like the `ExternalTariff_*` ones but saying "slot".
- [ ] **Step 4: Run** the same command — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "Export price kind: the contract and its publish rules"`.

### Task 2: Storage

**Files:**
- Create: `src/Gleanvolt.Core/Interfaces/IExportPriceStore.cs`
- Modify: `src/Gleanvolt.Infrastructure/Monitoring/SqliteEnergyIntervalStore.cs` (implements it; migration 2; `SchemaVersion = 2`)
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs:753-765` (register the same instance as `IExportPriceStore`)
- Modify: the place `EnergyMonitorWorker` calls `IEnergyIntervalStore.PruneAsync` (prune export prices with the same retention)
- Test: `tests/Gleanvolt.Infrastructure.Tests/SqliteExportPriceStoreTests.cs`

**Interfaces:**
- Consumes: `ExportPrice`, `ExportPriceOrigin` (Task 1).
- Produces:
  ```csharp
  public interface IExportPriceStore
  {
      /// Stores accepted slots under the merge rule; returns how many rows were written.
      Task<int> UpsertAsync(IReadOnlyList<ExportPrice> slots, ExportPriceOrigin origin, DateTimeOffset now, CancellationToken cancellationToken);
      /// Slots overlapping [from, to), oldest first.
      Task<IReadOnlyList<ExportPrice>> GetSlotsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
      Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken);
  }
  ```
- DI: `services.AddSingleton<SqliteEnergyIntervalStore>(…)`, then `IEnergyIntervalStore` and `IExportPriceStore` both resolve to it (one file, one write lock, one `InitializeAsync`).

Merge rule, in one transaction under `_writeLock`, per incoming slot:
1. If any stored slot overlapping it has `slot_end <= now` → skip it (history is frozen; no overlap with it may appear).
2. Otherwise delete stored slots overlapping it (all of them have not ended) and insert it.

Table `export_prices` exactly as in the spec, plus `CREATE INDEX ix_export_prices_end ON export_prices (slot_end)`.

- [ ] **Step 1: Write the failing tests** (temp file per test, like `SqliteEnergyIntervalStoreTests`):
  - `Migrates_a_version_1_file_and_keeps_its_intervals` — create a v1 store's file with one interval, open with the new build → interval still there, `user_version == 2`.
  - `Stores_and_reads_back_slots_in_order` — 3 slots → `GetSlotsAsync` returns them with prices and currency exact (decimal round trip of 1.2345 and −0.40).
  - `Replaces_a_slot_that_has_not_ended` — store 12:00–12:15 at 1.00 (now 10:00), upsert 1.10 → reads 1.10.
  - `Never_changes_a_slot_that_has_ended` — store 09:00–09:15 at 1.00 (now 09:00), upsert 2.00 at now 10:00 → reads 1.00.
  - `Fills_a_past_gap` — nothing stored for 08:00–08:15, upsert it at now 10:00 → stored.
  - `Hourly_replaces_future_quarters_without_overlap` — quarters 12:00–13:00 stored, upsert 12:00–13:00 hourly → exactly one row.
  - `Skips_an_incoming_slot_overlapping_an_ended_one` — 09:45–10:00 stored and ended, upsert hourly 09:00–10:00 at now 10:00 → only the quarter remains.
  - `Reads_slots_overlapping_the_range` — a slot 23:45–00:15 is returned for the day starting 00:00.
  - `Prunes_old_slots_with_the_retention` — slot 40 days old, retention 30 d → removed, count 1.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Infrastructure.Tests --filter SqliteExportPriceStore` — Expected: FAIL.
- [ ] **Step 3: Implement** migration 2 in the `Migrations` array, the three members, the DI change and the prune call. Times as UTC ISO text via the existing `Utc(...)` helper; prices as `REAL` read back with `GetDecimal`.
- [ ] **Step 4: Run** the Infrastructure tests in full (`dotnet test tests/Gleanvolt.Infrastructure.Tests`) — Expected: PASS, including the existing energy store tests.
- [ ] **Step 5: Commit** — `git commit -m "Export prices stored beside the energy intervals (schema v2)"`.

### Task 3: Client connection and feed builder (SDK)

**Files:**
- Create: `src/Gleanvolt.Providers.Client/ExportPrice/ExportPriceProvider.cs`
- Modify: `src/Gleanvolt.Feeds.Hosting/FeedPluginHost.cs` (add builder), `PluginFeed.cs` (doc comment lists the fourth source), `README.md` (fourth kind)
- Create: `src/Gleanvolt.Providers.Testing/ExportPriceDataRules.cs` (public, for plugin tests)
- Test: `tests/Gleanvolt.Hosting.Tests/FeedsHostingTests.cs` (one test), `tests/Gleanvolt.Providers.Tests/ExportPriceRulesDriftTests.cs` (this project references Providers.Testing and, through Infrastructure, Core)

**Interfaces:**
- Consumes: contract (Task 1).
- Produces, mirroring `Tariff/TariffProvider.cs` member for member:
  - `public interface IExportPriceSource { Task<ExportPriceData> GetPricesAsync(ExportPriceWelcome site, CancellationToken cancellationToken); }` — `InReplyTo` is filled in by the SDK.
  - `public sealed class ExportPriceProviderConnection : ProviderConnection<ExportPriceWelcome>` with `Task<PublishResult?> PublishNowAsync(CancellationToken cancellationToken = default)`; publishes after every welcome and on every `RefreshRequested`.
  - `public static IServiceCollection AddGleanvoltExportPriceProvider<TSource>(this IServiceCollection services, Action<ProviderOptions> configure) where TSource : class, IExportPriceSource`
  - `public static WebApplicationBuilder FeedPluginHost.CreateExportPriceBuilder<TFeed>(string[] args, PluginInfo plugin) where TFeed : PluginFeed, IExportPriceSource`
  - `public static class ExportPriceDataRules { public static IReadOnlyList<string> Check(ExportPriceData data, string expectedCurrency, DateTimeOffset now); }` in `Gleanvolt.Providers.Testing` — the same rules as `ExportPriceRules`, English messages only, as `VehicleReadingRules` mirrors the vehicle validator (the package cannot reference Core).

- [ ] **Step 1: Write the failing test** `An_export_price_feed_builds_with_its_kind` in `FeedsHostingTests`, modelled on the existing tariff builder test there: the built host resolves `ExportPriceProviderConnection` and its `ProviderPageOptions.Kind == "export-price"`. Also `ExportPriceRulesDriftTests.Testing_rules_agree_with_Gleanvolts` — a `[Theory]` over the Task 1 cases (valid, wrong currency, empty, not UTC, too short, too long, overlap, too far ahead/back, absurd price): the messages of `ExportPriceDataRules.Check(...)` equal those of `ExportPriceRules.Check(...)`.
- [ ] **Step 2: Run** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Hosting.Tests --filter FeedsHosting` and `dotnet test tests/Gleanvolt.Providers.Tests --filter ExportPriceRulesDrift` — Expected: FAIL.
- [ ] **Step 3: Implement** the three types, the builder and `ExportPriceDataRules` by copying the tariff shape; log "Published {Count} export price slots." / "Gleanvolt refused the export prices: {Problems}".
- [ ] **Step 4: Run** the same command — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "SDK: the export price source, connection and feed builder"`.

### Task 4: The hub, the kind and the hourly refresh

**Files:**
- Create: `src/Gleanvolt.Hosting/ExportPrice/ExportPriceHub.cs`
- Create: `src/Gleanvolt.Hosting/ExportPrice/ExportPriceRefreshWorker.cs`
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs` (register beside the weather kind, ~line 386)
- Test: `tests/Gleanvolt.Hosting.Tests/ExportPriceHubTests.cs`, `tests/Gleanvolt.Hosting.Tests/Fixtures/SampleExportPrice.cs`, `tests/Gleanvolt.Hosting.Tests/ProviderHubRegistrationTests.cs`

**Interfaces:**
- Consumes: `ExportPriceRules.Check` (Task 1), `IExportPriceStore` (Task 2), `IExportPriceSource` / `AddGleanvoltExportPriceProvider` (Task 3, used by the test fixture as the provider).
- Produces:
  - `public sealed class ExportPriceHub(ExternalProviderRegistry registry, ProviderHostInfo host, IExportPriceStore store, ITariffEditor editor, TimeProvider time) : ProviderHub<IExportPriceClient, ExportPriceWelcome>(registry, host), IExportPriceHub`
  - `public static ProviderKind Kind { get; } = new(ExportPriceContract.Kind, "Export price", 1, 0, ExportPriceContract.HubPath, _ => true) { RemembersProvider = true };`
  - Welcome: `TimeZone = TariffHub.IanaId(time.LocalTimeZone)`, `Currency = editor.Currency`.
  - `Publish`: `RequireAttached()`; map to core `ExportPrice` (currency from the data); `ExportPriceRules.Check`; on problems `Sessions.DataRefused(...)` and `PublishResult.Refused`; else `await store.UpsertAsync(slots, new ExportPriceOrigin(providerName-or-id, data.IssuedAt), time.GetUtcNow(), ct)`, `Sessions.DataAccepted(data.InReplyTo)`, `PublishResult.Ok`. A store exception → `PublishResult.Refused(["Gleanvolt could not store the prices."])` and a warning log; the hub never throws to the provider.
  - `internal sealed class ExportPriceRefreshWorker(IServiceProvider services, TimeProvider time) : BackgroundService` — every hour (via `time`) asks the attached provider through `IHubContext<ExportPriceHub, IExportPriceClient>` exactly like `HubTariffRequests.RequestRefreshAsync` (timeout 2 min); does nothing when no session is attached.

- [ ] **Step 1: Write the failing tests** in `ExportPriceHubTests`, built like `ExternalTariffHubTests` (TestServer, FakeTimeProvider at 2026-12-05T09:00Z Prague, a temp energy DB, the fixture `SampleExportPrice : IExportPriceSource` returning 8 quarter hours from 09:00Z at 1.00…1.70 CZK):
  - `A_provider_is_welcomed_with_the_zone_and_currency` — welcome has `Europe/Prague` and `CZK`.
  - `Published_slots_are_stored` — after the hello, `store.GetSlotsAsync(09:00, 11:00)` has 8 slots with the sample prices.
  - `A_refused_publish_stores_nothing_and_lists_the_problems` — fixture returns currency "EUR" → result refused with the currency message; store empty; registry status shows the refusal.
  - `The_hourly_refresh_asks_again` — advance time 1 h → fixture called a second time.
  - `Only_the_first_provider_is_let_in` — a second provider id's hello is refused while the first is remembered.
  - In `ProviderHubRegistrationTests.OneTokenOpensEveryKindsHubAndANewOneClosesThemAll`: add `ExportPriceContract.HubPath` to the old-token OK / new-token Unauthorized asserts.
- [ ] **Step 2: Run** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Hosting.Tests --filter "ExportPriceHub|ProviderHubRegistration"` — Expected: FAIL.
- [ ] **Step 3: Implement** the hub, the worker, and the registration: `services.AddExternalProvider<ExportPriceHub>(ExportPriceHub.Kind); services.AddHostedService<ExportPriceRefreshWorker>();`.
- [ ] **Step 4: Run** the full Hosting suite with the polling variable — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "Export price kind: the hub, its kind and the hourly refresh"`.

### Task 5: Energy page — price, earnings, chart

**Files:**
- Create: `src/Gleanvolt.Web/Components/EnergyExportPrices.cs`
- Modify: `src/Gleanvolt.Web/Components/EnergyChartSeries.cs` (add `double?[] ExportPrice`, `bool HasExportPrice`; `From(...)` takes the per-interval prices)
- Modify: `src/Gleanvolt.Web/Components/Pages/Energy.razor`
- Modify: `src/Gleanvolt.Web/wwwroot/js/charts.js` (`renderEnergyDayChart`)
- Modify: `src/Gleanvolt.Web/Resources/HistoryText.resx`, `HistoryText.cs.resx`
- Test: `tests/Gleanvolt.Web.Tests/EnergyExportPricesTests.cs`, `EnergyChartSeriesTests.cs`, `EnergyPageTests.cs` (+ a `FakeExportPriceStore` beside `FakeEnergyIntervalStore`)

**Interfaces:**
- Consumes: `IExportPriceStore.GetSlotsAsync` (Task 2).
- Produces:
  ```csharp
  internal static class EnergyExportPrices
  {
      /// The time-weighted price over [start, end), or null unless slots cover all of it.
      public static decimal? PriceFor(DateTimeOffset start, DateTimeOffset end, IReadOnlyList<ExportPrice> slots);
      /// GridExportKwh × price, or null when the price is null.
      public static decimal? EarningsFor(EnergyInterval interval, decimal? price);
  }
  ```
- Page: injects `IExportPriceStore`; `LoadAsync` reads slots for the day's `[from, to)`; a store failure for prices alone leaves the energy table up and hides the price columns. Price columns, day total and chart line appear only when the day has at least one slot. Currency shown in the column headers from the slots (`Export price (CZK/kWh)`, `Earnings (CZK)`); if the day's slots carry more than one currency, the day total of earnings reads "–".
- New `HistoryText` keys (en / cs): `ColExportPrice` "Export price ({0}/kWh)" / "Cena exportu ({0}/kWh)"; `ColEarnings` "Earnings ({0})" / "Výdělek ({0})"; `SeriesExportPrice` "Export price" / "Cena exportu"; `EarningsNote` "Earnings are an estimate: exported energy as the grid meter read it, times the export price." / "Výdělek je odhad: exportovaná energie podle elektroměru krát cena exportu."; `DayEarnings` "Earned from export: {0}" / "Výdělek z exportu: {0}".
- Chart: `exportPrice` drawn as a stepped line on its own scale `"price"` with a right-hand axis, `null` breaking the line; omitted when `hasExportPrice` is false.

- [ ] **Step 1: Write the failing tests:**
  - `EnergyExportPricesTests`: `Same_quarter_is_its_slot_price`; `An_hour_slot_prices_each_of_its_quarters`; `A_half_hour_interval_averages_two_quarters` (1.00 and 2.00 → 1.50); `A_partly_covered_interval_has_no_price`; `Earnings_are_export_times_price` (0.80 kWh × −0.50 → −0.40); `No_price_no_earnings`.
  - `EnergyChartSeriesTests`: `Export_price_is_carried_per_interval_and_null_where_missing`; `HasExportPrice_is_false_without_slots`; `The_DST_day_matches_by_instant` — 2026-10-25 Prague, 100 intervals, a slot on each of the two 02:00 local quarters (02:00+02:00 and 02:00+01:00) with prices 4.07 and 3.95 → each interval gets its own.
  - `EnergyPageTests`: `Shows_export_price_and_earnings_when_the_day_has_prices` (header contains "Export price (CZK/kWh)", a row shows the price and the earnings, the day total line shows); `Looks_as_before_without_prices` (markup contains neither "Export price" nor "Earnings"); `A_failing_price_store_leaves_the_energy_table`.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Web.Tests --filter "EnergyExportPrices|EnergyChartSeries|EnergyPage"` — Expected: FAIL.
- [ ] **Step 3: Implement** the helper, the series fields, the page and the chart change. Prices formatted with two decimals via the existing `Units` helpers' culture; the earnings note goes under the table only when prices are shown.
- [ ] **Step 4: Run** the full Web test suite in Release (`dotnet test tests/Gleanvolt.Web.Tests -c Release`) — Expected: PASS (Release catches resx gaps, as CI does).
- [ ] **Step 5: Commit** — `git commit -m "Energy page: export price, earnings and the price on the chart"`.

### Task 6: Settings section for the kind

**Files:**
- Create: `src/Gleanvolt.Web/Components/ExternalExportPricePanel.razor`
- Modify: `src/Gleanvolt.Web/Components/ProviderSections.cs` (`"export-price" => "/settings/forecast-prices#export-price-editor"`)
- Modify: `src/Gleanvolt.Web/Components/ExternalProvidersForm.razor` (`KindName`: `"export-price" => SettingsText.ExportPrice`)
- Modify: the Forecast & prices settings page that renders `WeatherForm` (add the section after it) and `PvSystem.razor:36`'s fragment map (`["export-price-editor"] = "/settings/forecast-prices"`)
- Modify: `src/Gleanvolt.Web/Resources/SettingsText.resx`, `SettingsText.cs.resx`
- Test: `tests/Gleanvolt.Web.Tests` — the test class that covers `ProviderSections`/`ExternalProvidersForm` (add cases)

**Interfaces:**
- The panel: `<section class="controls pv-editor" id="export-price-editor"><h2>@SettingsText.ExportPrice</h2><ExternalProviderPanel Kind="export-price" /><ExternalProviderPage Kind="export-price" Intro="@SettingsText.ExportPriceIntro" /></section>`.
- Keys (en / cs): `ExportPrice` "Export price" / "Cena exportu"; `ExportPriceIntro` "What you are paid for energy you send to the grid, from a plugin. Set your terms on its page below." / "Kolik dostáváte za energii poslanou do sítě, z pluginu. Podmínky nastavíte na jeho stránce níže."

- [ ] **Step 1: Write the failing tests** — `The_export_price_kind_opens_its_section` (`ProviderSections.SettingsPath("export-price") == "/settings/forecast-prices#export-price-editor"`); the plugins list names the kind "Export price" (and "Cena exportu" under cs); the Forecast & prices page renders `id="export-price-editor"`.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Web.Tests -c Release --filter "ProviderSections|ExternalProviders|ForecastPrices"` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the same command — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "Settings: a section for the export price plugin"`.

### Task 7: Docs, screenshots, PR

**Files:**
- Modify: `docs/PROVIDERS.md` (new "## The export price kind" after "The tariff kind": hub, welcome, publish JSON example, the rules from Global Constraints, the merge rule, what Gleanvolt does with it; add the kind to "Contract versions"); `src/Gleanvolt.Providers.Contracts/README.md` if it lists kinds
- Modify: `docs/DECISIONS.md` (record: a separate kind rather than the tariff's; the plugin applies the owner's terms; ended slots frozen; gaps allowed; one provider remembered)
- Modify: `docs/manual/src/content/docs/en/using/energy.mdx` and `cs/using/energy.mdx` (the price columns, earnings, the estimate caveat); the Forecast & prices settings page in en and cs (the new section)
- Modify: `tests/Gleanvolt.Web.Screenshots/HistoryScreenshots.cs` (seed a `FakeExportPriceStore` with a day of prices so the energy picture shows them) and, if the settings picture covers the tab, `SettingsScreenshots.cs`
- Modify: `docs/IMPLEMENTATION_LOG.md` (new entry at the top)

- [ ] **Step 1:** Write the docs above. Run `cd docs/manual && npm run build` — Expected: build succeeds.
- [ ] **Step 2:** Seed the screenshots, then `cd docs/manual && npm run screenshots` and `npm run screenshots:check` — Expected: check passes; commit the PNGs and `fingerprints.json`.
- [ ] **Step 3:** Full verification: `dotnet build -c Release` with no warnings, and `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release` — Expected: all pass.
- [ ] **Step 4:** Add the IMPLEMENTATION_LOG entry (implementation specifics, files changed, the frozen-history and partial-coverage rules, the grid-meter caveat), commit — `git commit -m "Export price kind: docs, manual and screenshots"`.
- [ ] **Step 5:** `git push -u origin feature/export-price-feed`, then `gh pr create --base main` with a body built from the IMPLEMENTATION_LOG entry explaining the architecture decisions, ending with the Claude Code attribution line. Report the PR URL; do not merge, tag or release.
