# One price limit for all modes — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the per-mode price limit values with one shared, persistent value set at the top of Settings → Forecast & prices; each mode keeps only an on/off tick, and prices keep their decimals everywhere.

**Architecture:** `ChargePriceLimitSettings` (Hosting) holds one `MaxPerKwh` plus a tick per mode and keeps answering `LimitFor(mode)` with a combined `ChargePriceLimit`, so `PriceGate`, `PollingService` and the strategies do not change. Targeted resolves its tick against the same value. API, Home Assistant and the web UI write the one value; old per-mode value fields become aliases for one release.

**Tech Stack:** .NET 10, ASP.NET minimal APIs, Blazor interactive server, xUnit + bUnit, MQTT discovery, Astro manual.

**Spec:** `docs/superpowers/specs/2026-12-11-shared-price-limit-design.md`

## Global Constraints

- One value in force for FastNoBattery, SolarGrid and Targeted; no path may leave two different values in force.
- Value range −100 to 100 per kWh; kept as entered, up to 4 decimals.
- Prices shown with at least 2 and at most 4 decimals, trailing zeros dropped (`0.00##`): 3.574 → "3.574", 3.5 → "3.50".
- The Settings section is the **first** section of `/settings/forecast-prices`, above `SolcastAccountForm`.
- Every new UI string in both `<Area>Text.resx` and `<Area>Text.cs.resx`; "import"/"export" and mode names stay untranslated in Czech.
- Deprecated aliases (per-mode `maxPricePerKwh`, HA `*_price_limit_max` numbers) are removed in the release after next.
- Run tests with `DOTNET_USE_POLLING_FILE_WATCHER=true` (inotify limit on this machine); CI tests Release.
- Branch `shared-price-limit` (from origin/main); PR base is `main`.

## Review Focus

1. **Czech decimal comma:** an owner on the Czech UI types "3,574" in the Settings field → stored 3.574 (task 6 test).
2. **Older file with two different per-mode values and no tariff low price** (e.g. Fast 3.57, SolarGrid 3.00) → shared value seeded from Fast, a log line says so, SolarGrid's tick kept (task 2 test).
3. **A targeted request saved by an older build with its own `maxPerKwh`** (e.g. 2.50) → the running target compares with the shared value, not 2.50 (task 3 test).
4. **Changing the value while a mode is waiting** → the next `LimitFor` returns the new value; no restart (task 2 test).
5. **One API request with different per-mode values** → 400, nothing written (task 4 test).

---

### Task 1: Exact price text and true wait messages (Core)

**Files:**
- Create: `src/Gleanvolt.Core/Models/PriceText.cs`
- Modify: `src/Gleanvolt.Core/Strategies/PriceWait.cs`
- Test: `tests/Gleanvolt.Core.Tests/Models/PriceTextTests.cs`, `tests/Gleanvolt.Core.Tests/Strategies/PriceWaitTests.cs`

**Interfaces:**
- Produces: `public static class PriceText { public static string Format(decimal value, IFormatProvider? culture = null); }` — `0.00##`, invariant culture when `culture` is null.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("3.574", "3.574")] [InlineData("3.5", "3.50")] [InlineData("3", "3.00")] [InlineData("-0.1234", "-0.1234")]
public void Keeps_up_to_four_decimals(string value, string expected) =>
    Assert.Equal(expected, PriceText.Format(decimal.Parse(value, CultureInfo.InvariantCulture)));

// PriceWaitTests
[Fact] public void Shows_the_exact_price_and_limit()
{   // gate: not allowed, price 3.574, limit 3.57, NextChange null, KnownUntil Now+2h
    Assert.StartsWith("Import price 3.574 above 3.57", PriceWait.For(Input(gate), "Fast")!.Reason);
}
[Fact] public void Says_nothing_passes_when_the_known_prices_reach_48_hours()
{   // KnownUntil = Now.AddHours(48), NextChange null
    Assert.Contains("nothing at or under the limit in the next 48 h", reason);
    Assert.DoesNotContain("no price known after", reason);
}
[Fact] public void Dates_the_end_of_known_prices_on_another_day()
{   // KnownUntil = Now (12:00, 10 Dec) + 1 day 4 h → "no price known after 11 Dec 16:00"
    Assert.Contains("no price known after 11 Dec 16:00", reason);
}
```

(Use the decision's reason property as the existing tests do.)

- [ ] **Step 2: Run and see them fail** — `dotnet test tests/Gleanvolt.Core.Tests --filter "PriceText|PriceWait"` → compile error / FAIL.
- [ ] **Step 3: Implement** `PriceText.Format`; in `PriceWait.For` replace `Money` with `PriceText.Format`. Let `now = input.State.Timestamp`. When `NextChange` is null and `KnownUntil >= now.AddHours(47)` use `"; nothing at or under the limit in the next 48 h"`; else when `KnownUntil` is on another local date than `now`, format it `"d MMM HH:mm"` (invariant); else `"HH:mm"` as today.
- [ ] **Step 4: Run** the same filter → PASS, and the rest of `Gleanvolt.Core.Tests` stays green.
- [ ] **Step 5: Commit** — `Price limit messages show exact prices and say when nothing passes in 48 h`.

### Task 2: One shared value in the settings (Hosting)

**Files:**
- Modify: `src/Gleanvolt.Core/Interfaces/IChargePriceLimitSettings.cs`, `src/Gleanvolt.Core/Configuration/ChargePriceLimitRules.cs`, `src/Gleanvolt.Hosting/Tariff/ChargePriceLimitSettings.cs`, `src/Gleanvolt.Hosting/Resume/ChargeSettingsFile.cs`
- Modify fakes implementing the interface: `tests/Gleanvolt.Web.Tests/Fakes.cs`, `tests/Gleanvolt.Api.Tests/Fakes.cs`, `tests/Gleanvolt.Hosting.Tests/Fakes.cs`
- Test: `tests/Gleanvolt.Hosting.Tests/ChargePriceLimitSettingsTests.cs`

**Interfaces:**
- Produces on `IChargePriceLimitSettings`:
  - `decimal? MaxPerKwh { get; }` — the shared value, null while none is set.
  - `PriceLimitSetResult SetMax(decimal? maxPerKwh, string source)` — range-checked; null refused with `RefusedInUse` while any mode is on.
  - `PriceLimitSetResult SetEnabled(ChargeControlMode mode, bool enabled, string source)` — on refused with `RefusedNoLimit` while `MaxPerKwh` is null, `RefusedNoPriceSource` without a tariff.
  - `event Action? Changed` — raised after any accepted change (HA and web re-read on it).
  - `LimitFor(mode)` → `new ChargePriceLimit(enabled, MaxPerKwh)`.
  - Existing `Set(mode, limit, source)` stays as the alias: `limit.MaxPerKwh` non-null → `SetMax` first; then `SetEnabled(mode, limit.Enabled)`.
- `PriceLimitSetResult.RefusedInUse` (new member).
- `SavedChargeSettings.PriceLimitPerKwh` (`decimal?`, JSON `priceLimitPerKwh`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void One_value_applies_to_both_modes()
{   var s = Build(); s.SetMax(3.574m, "test"); s.SetEnabled(FastNoBattery, true, "test");
    Assert.Equal(new ChargePriceLimit(true, 3.574m), s.LimitFor(FastNoBattery));
    Assert.Equal(new ChargePriceLimit(false, 3.574m), s.LimitFor(SolarGrid)); }
[Fact] public void Keeps_four_decimals_across_a_restart()   // SetMax(3.574m) → new Build() → MaxPerKwh == 3.574m; file has "priceLimitPerKwh": 3.574
[Fact] public void A_changed_value_applies_without_a_restart() // SetMax(3.0m), then SetMax(3.6m) → LimitFor(Fast).MaxPerKwh == 3.6m; Changed raised twice
[Fact] public void Seeds_from_the_low_tariff_price_first()   // file: fastNoBatteryPriceLimit {enabled:true,maxPerKwh:3.57}; tariff low 2.10 → MaxPerKwh 2.10, Fast on
[Fact] public void Without_a_low_price_seeds_from_fast_then_solar_grid() // TariffSettings.None, file Fast 3.57 / SolarGrid 3.00 → 3.57, both ticks as saved
[Fact] public void Clearing_is_refused_while_a_mode_is_on()  // SetMax(null) with Fast on → RefusedInUse, value unchanged
[Fact] public void A_tick_needs_a_value()                    // fresh, no tariff low, SetEnabled(Fast,true) → RefusedNoLimit
[Fact] public void Every_save_writes_the_value_into_both_mode_entries_for_an_older_build() // file's fastNoBatteryPriceLimit.maxPerKwh and solarGridPriceLimit.maxPerKwh == shared
```

- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Hosting.Tests --filter ChargePriceLimitSettings` → FAIL.
- [ ] **Step 3: Implement.** Seeding order on load when `PriceLimitPerKwh` is null: `FromLowTariffOnly(tariff)?.MaxPerKwh` → saved Fast `MaxPerKwh` → saved SolarGrid `MaxPerKwh`; write the seeded value and log which source it came from. Ticks: from the saved per-mode `Enabled`, else the low-tariff-only flags as today. Keep `LowTariffOnlyWithoutPrices` behaviour. Update the fakes to the new members.
- [ ] **Step 4: Run** the filter, then `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test` for the whole solution → PASS.
- [ ] **Step 5: Commit** — `One price limit value shared by Fast and SolarGrid, kept to four decimals`.

### Task 3: Targeted uses the shared value

**Files:**
- Modify: `src/Gleanvolt.Hosting/Targeting/TargetedChargeProvider.cs` (`Resolve`, ctor), its registration in `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs`
- Test: the existing TargetedChargeProvider tests in `tests/Gleanvolt.Hosting.Tests` (grep `TargetedChargeProvider(`)

**Interfaces:**
- Consumes: `IChargePriceLimitSettings.MaxPerKwh` (task 2).
- Produces: `Resolve(ChargePriceLimit? limit)` → for `Enabled: true` returns `new ChargePriceLimit(true, shared.MaxPerKwh)` when it is set, else the low-tariff fallback as today; `Enabled: false`/null unchanged.

- [ ] **Step 1: Failing tests:** `A_running_target_compares_with_the_shared_value` (request `PriceLimit(true, 2.50m)`, shared 3.574 → `PriceLimit == (true, 3.574m)`); `A_new_shared_value_reaches_a_running_target` (SetMax(3.6m) → `PriceLimit.MaxPerKwh == 3.6m`).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement** — inject `IChargePriceLimitSettings?` (optional, like `_tariffEditor`).
- [ ] **Step 4: Run** Hosting tests → PASS.
- [ ] **Step 5: Commit** — `Targeted charges compare with the shared price limit`.

### Task 4: API

**Files:**
- Modify: `src/Gleanvolt.Api/Contracts/ControlContracts.cs`, `src/Gleanvolt.Api/Endpoints/ControlEndpoints.cs`, `src/Gleanvolt.Api/Contracts/TargetedContracts.cs`, `src/Gleanvolt.Api/Endpoints/PlanEndpoints.cs` (where a targeted request is accepted)
- Test: `tests/Gleanvolt.Api.Tests/ChargePriceLimitEndpointTests.cs` (create; reuse `ApiTestHost`)

**Interfaces:**
- `ChargePriceLimitsResponse(decimal? MaxPricePerKwh, ChargePriceLimitBody FastNoBattery, ChargePriceLimitBody SolarGrid, decimal? LowTariffPricePerKwh, string Currency)` — per-mode `MaxPricePerKwh` echoes the shared value.
- `ChargePriceLimitsRequest(decimal? MaxPricePerKwh = null, ChargePriceLimitBody? FastNoBattery = null, ChargePriceLimitBody? SolarGrid = null)`.
- `Refusal` maps `RefusedInUse` → 400 `"maxPricePerKwh: cannot be cleared while a mode has its price limit on."`

- [ ] **Step 1: Failing tests:**
  - `Put_top_level_value_sets_it_for_both` → GET shows 3.574 top-level and in both modes.
  - `Per_mode_value_still_sets_the_shared_one` (deprecated path) → fastNoBattery `{enabled:true,maxPricePerKwh:3.6}` → top-level 3.6.
  - `Different_per_mode_values_are_refused` → 400, GET unchanged.
  - `Targeted_request_value_sets_the_shared_one` → targeted request with `priceLimit {enabled:true,maxPricePerKwh:3.2}` → GET top-level 3.2.
  - `Low_tariff_only_on_seeds_the_value_only_when_none_is_set` → shared 3.6 set, PUT low-tariff-only fast:true → still 3.6, Fast on.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Api.Tests --filter ChargePriceLimitEndpoint` → FAIL.
- [ ] **Step 3: Implement.** Validate the whole request before writing (top-level, and every non-null per-mode value must equal each other and the top-level if both given). Update the OpenAPI descriptions: "one value for every mode; per-mode maxPricePerKwh is deprecated and sets it".
- [ ] **Step 4: Run** Api tests → PASS.
- [ ] **Step 5: Commit** — `API: one price limit value, per-mode values as deprecated aliases`.

### Task 5: Home Assistant

**Files:**
- Modify: `src/Gleanvolt.Hosting/HomeAssistant/HaDiscovery.cs`, `src/Gleanvolt.Hosting/HomeAssistant/HomeAssistantMqttWorker.cs`, `docs/HOME_ASSISTANT.md`
- Test: `tests/Gleanvolt.Hosting.Tests/HaDiscoveryTests.cs` and the worker's price-limit tests (grep `fast_price_limit_max` in tests)

**Interfaces:**
- `HaDiscovery.PriceLimitNumber = "price_limit_max"` (name "Price limit", step 0.001, min −100, max 100, unit `<currency>/kWh`).
- `fast_price_limit_max`, `solar_grid_price_limit_max`, `target_price_limit_max`: state = shared value; command → `SetMax`; discovery names end " (deprecated)".
- Targeted pending switch keeps only on/off (`_pendingPriceLimitMax` goes).

- [ ] **Step 1: Failing tests:** discovery publishes `price_limit_max` with step 0.001; a command `3.574` on `price_limit_max` → `MaxPerKwh == 3.574m` and all four numbers republish `3.574`; a command on `solar_grid_price_limit_max` → same shared value.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement**; republish all four numbers on `IChargePriceLimitSettings.Changed`. The deprecated low-tariff-only switches: on sets the mode's tick, seeding the value with the low price only when none is set (as the API's, task 4). Add the `price_limit_max` row to the entity table in `docs/HOME_ASSISTANT.md`; mark the three old numbers deprecated there.
- [ ] **Step 4: Run** Hosting tests → PASS.
- [ ] **Step 5: Commit** — `Home Assistant: one price limit number, the per-mode ones as aliases`.

### Task 6: Web UI — Settings section, tick-only Plan option, exact prices

**Files:**
- Create: `src/Gleanvolt.Web/Components/PriceLimitForm.razor`
- Modify: `src/Gleanvolt.Web/Components/Pages/ForecastPrices.razor` (first section), `src/Gleanvolt.Web/Components/Plan/PriceLimitOption.razor` (drop the text field), `src/Gleanvolt.Web/Components/Plan/TargetedTab.razor` (sends on/off only), `src/Gleanvolt.Web/Components/Units.cs` (`PricePerKwh` via `PriceText.Format` with `CultureInfo.CurrentCulture`), `src/Gleanvolt.Web/Resources/SettingsText.resx` + `.cs.resx`, `PlanText.resx` + `.cs.resx`
- Test: `tests/Gleanvolt.Web.Tests/PriceLimitFormTests.cs` (create), `FastTabTests.cs`, `SolarGridTabTests.cs`, `TargetedTabTests.cs`

**Interfaces:**
- Consumes: `IChargePriceLimitSettings.MaxPerKwh`, `SetMax`, `SetEnabled`, `Changed` (task 2); `PriceText.Format` (task 1).
- Element ids: `#price-limit-value`, `#price-limit-save`, `#price-limit-problem` (Settings); `#price-limit-{slug}` checkbox and `#price-limit-{slug}-label` (Plan).

Copy (en; cs to match):
- Settings heading "Price limit"; help "Modes you tick on the Charging plan charge only while import costs at most this."; hint "Your tariff's low rate is {0}." (only when a low rate exists).
- Plan label "Price limit: charge only while import costs at most {0}" + "Set in Settings → Forecast & prices." (link to `/settings/forecast-prices#price-limit`); with no value: tick disabled, "Set a price limit in Settings → Forecast & prices first."

- [ ] **Step 1: Failing tests:**
  - `Saving_3_574_stores_3_574` (en) and `Czech_comma_is_accepted` (cs culture, "3,574" → 3.574m).
  - `Shows_the_low_rate_hint` → "3.574".
  - `Clearing_while_a_mode_is_on_shows_the_problem`.
  - `ForecastPrices` renders `PriceLimitForm` before `SolcastAccountForm` (markup order).
  - Fast tab: no `.price-limit-max` input; label contains "3.574 CZK/kWh"; ticking calls `SetEnabled(FastNoBattery, true)`; with `MaxPerKwh` null the checkbox is disabled.
  - Targeted tab: ticking sends `PriceLimit(true, null)`; label shows the shared value.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Web.Tests --filter "PriceLimit|FastTab|SolarGridTab|TargetedTab"` → FAIL.
- [ ] **Step 3: Implement.** Parse with current culture, then invariant. Remove now-unused resource keys from both resx files.
- [ ] **Step 4: Run** Web tests in Release (`-c Release`) → PASS.
- [ ] **Step 5: Commit** — `Web: the price limit is set once on Settings; modes tick it`.

### Task 7: Manual, screenshots, decision record

**Files:**
- Modify: `docs/manual/src/content/docs/{en,cs}/setting-up/solar-forecast.mdx` (new first section), `.../using/modes/{fast,solar-grid,targeted}.mdx`, `tests/Gleanvolt.Web.Screenshots/ChargingScreenshots.cs` (+ the settings screenshot for Forecast & prices), `docs/DECISIONS.md`

- [ ] **Step 1:** Update the en and cs pages: the limit is set on Settings; modes only tick it; the old per-mode value is gone.
- [ ] **Step 2:** Regenerate screenshots; run `npm run screenshots:check` in `docs/manual` → passes.
- [ ] **Step 3:** Append to `docs/DECISIONS.md`: found — a 2-decimal field saved 3.57 under a 3.574 low rate and blocked a low-tariff afternoon (2026-12-11); decided — one shared value on Settings, ticks per mode; consequences — per-mode API/HA values are deprecated aliases for one release; gleanvolt-ha and gleanvolt-mcp follow.
- [ ] **Step 4: Commit** — `Manual and decisions: one price limit on Settings`.

### Task 8: Log and PR

- [ ] **Step 1:** Full run: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release` → all green.
- [ ] **Step 2:** Add the top entry to `docs/IMPLEMENTATION_LOG.md` (what changed, the 3.57/3.574 finding, migration order, aliases, files).
- [ ] **Step 3:** Check `gh pr list --head shared-price-limit` and that main has not merged an earlier copy; push the branch; `gh pr create` with a body built from the log entry, ending with the Claude Code attribution line.
- [ ] **Step 4:** Open follow-up issues in gleanvolt-ha (one number entity) and gleanvolt-mcp (`gleanvolt_set_price_limit` takes one value; regenerate the OpenAPI copy).
