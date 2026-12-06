# Spotovky Export Price Plugin Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A feed plugin `spotovky` in `mpospisil/gleanvolt-feeds` that reads Czech day-ahead spot prices from
spotovky.cz, applies the owner's export terms (spot − fixed fee) and publishes the result to Gleanvolt's
`export-price` kind.

**Architecture:** Laid out like `openweather/`: a typed `HttpClient` for the REST API, a `PluginFeed` that is the
`IExportPriceSource`, a pure function for the export terms, a saved page setting for the fee, a background poller
for the afternoon publication, and a Blazor page in the feed frame. It is hosted by
`FeedPluginHost.CreateExportPriceBuilder<SpotovkyFeed>` from the `Gleanvolt.Feeds.Hosting` 1.5.0 previews.

**Tech Stack:** .NET 10, ASP.NET Core / Blazor (feed layer), xUnit, bUnit, `Microsoft.Extensions.TimeProvider.Testing`.

**Spec:** `docs/superpowers/specs/2026-12-05-export-price-feed-design.md` (section 6, the spotovky plugin; section 7,
versioning). The Gleanvolt side is merged (gleanvolt#520).

**Repository:** `~/git/gleanvolt-feeds` (branch `feature/spotovky`, from `origin/main`; one PR, based on `main`).

## Global Constraints

- SDK: `GleanvoltSdkVersion` = `1.5.0-preview.1` in the repo's `Directory.Build.props` (every plugin moves with it).
  Packed from gleanvolt `main` with `-p:BuildNumber=0 -p:VersionSuffix=preview.1 -p:ContinuousIntegrationBuild=true`.
  **Pushing it to nuget.org needs the owner's explicit yes for that upload**; no tag, no release, no stable version.
- Plugin identity: id `spotovky`, name `Spotovky`, configuration section `Spotovky`, port **8106**, project
  `Gleanvolt.Plugin.Spotovky`, image (later) `ghcr.io/mpospisil/gleanvolt-plugin-spotovky`.
- Source: REST `GET https://api.spotovky.cz/v2/prices/{yyyy-MM-dd}`, one call per day; days are **Europe/Prague**
  delivery days whatever the welcome's zone. Each publish carries yesterday, today and tomorrow.
- Response (v2): `{ version, date, resolution: "PT15M", complete, negative, rate, slots: [{ start, czk, eur, rank }] }`.
  `start` is ISO 8601 with offset; a slot ends at `start + resolution`. 92/96/100 slots on DST days: never assume 96.
  404 = no data for that day (normal for tomorrow before ~13:05). 400 = bad date.
- Currency: CZK → `czk` (CZK/kWh); EUR → `eur / 1000` (EUR/kWh). Any other welcome currency → `NeedsOwner` with
  `ProviderStatusCodes.NotSetUp` and the message that spotovky.cz prices only CZK and EUR.
- Export terms: `export price = spot − fee`. One setting `exportFee`, per kWh in the welcome's currency, default 0,
  never negative. Negative spot passes through (spot −0.50, fee 0.30 → −0.80). No percentage, no floor.
  Saving the fee republishes at once when attached.
- Polling: on every refresh request (the SDK does this); every 15 minutes from 13:00 to 15:30 Prague time while
  tomorrow is not `complete`; once after 15:00 Prague each day for the final ČNB rate.
- Page: today's and tomorrow's export prices, the terms, the status (feed frame), and the line
  "Prices: OTE-ČR via spotovky.cz".
- Every page string in `Resources/PageText.resx` and `PageText.cs.resx`. "export" stays "export" in Czech.
- `TreatWarningsAsErrors` is on; tests never reach the real service.

## Review Focus

1. **A DST day** (92 or 100 slots, repeated 02:00 with two offsets) must produce strictly ordered, non-overlapping
   UTC slots. Test in Task 2 and Task 3.
2. **Tomorrow 404 before 13:05** is not a failure: the feed stays healthy and publishes yesterday + today. Task 4.
3. **The service down with an earlier read in hand**: the feed publishes what it has and reports Unreachable; with
   nothing in hand it reports and throws, and Gleanvolt keeps its stored prices. Task 4.
4. **A fee typed with a comma** ("0,35") or negative ("-0.1"): the comma is accepted, the negative refused with a
   message, nothing saved. Task 5.
5. **The welcome's zone is not Prague** (an owner in Bratislava, or UTC in a container): days are still Prague
   delivery days. Task 4.

---

### Task 1: Preview SDK and the plugin skeleton

**Files:**
- Modify: `Directory.Build.props` (`GleanvoltSdkVersion` → `1.5.0-preview.1`, comment updated: 1.5 previews, the
  export-price kind, gleanvolt#520)
- Create: `spotovky/Gleanvolt.Plugin.Spotovky.slnx`, `spotovky/src/Gleanvolt.Plugin.Spotovky/{Gleanvolt.Plugin.Spotovky.csproj, Program.cs, SpotovkyOptions.cs, Say.cs, Properties/launchSettings.json, Pages/_Imports.razor, Resources/PageText.resx, Resources/PageText.cs.resx}`,
  `spotovky/tests/Gleanvolt.Plugin.Spotovky.Tests/Gleanvolt.Plugin.Spotovky.Tests.csproj`
- Modify: `Gleanvolt.Feeds.slnx` (a `/spotovky/` folder), `plugins.json` (row below)

**Interfaces:**
- Produces: `SpotovkyOptions { const string SectionName = "Spotovky"; string BaseUrl = "https://api.spotovky.cz/"; TimeSpan RequestTimeout = 10 s; TimeSpan MinimumTimeBetweenReads = 5 min; }`
  (5 minutes: the service caches today and tomorrow for 5 minutes). `Say.Of(string key) -> Words`, as in openweather.
- `plugins.json` row: `{ "name": "spotovky", "project": "Spotovky", "section": "Spotovky", "port": 8106, "kind": "feed", "winget": false }`

- [ ] **Step 1:** In Gleanvolt's clone (`/home/martin/git/solax-controller`, on `main` at or after f096373b),
  pack the eight MIT packages into the feeds repo's local folder:

```sh
for p in Gleanvolt.Providers.Contracts Gleanvolt.Providers.Client Gleanvolt.Providers.Testing Gleanvolt.Plugins.Hosting Gleanvolt.Chargers.Hosting Gleanvolt.Cars.Hosting Gleanvolt.Feeds.Hosting Gleanvolt.Modbus; do
  dotnet pack src/$p -c Release -p:BuildNumber=0 -p:VersionSuffix=preview.1 -p:ContinuousIntegrationBuild=true -o ~/git/gleanvolt-feeds/artifacts/feed
done
```

  Expected: eight `*.1.5.0-preview.1.nupkg` in `artifacts/feed/`.
- [ ] **Step 2:** Bump `GleanvoltSdkVersion`; run `dotnet test Gleanvolt.Feeds.slnx`. Expected: the existing plugins
  build and pass on the preview (proves 1.5 broke nothing for them).
- [ ] **Step 3:** Create the skeleton. `Program.cs`: `new PluginInfo("spotovky", "Spotovky", SpotovkyOptions.SectionName, Port: 8106)`,
  `FeedPluginHost.CreateExportPriceBuilder<SpotovkyFeed>`; a minimal `SpotovkyFeed : PluginFeed, IExportPriceSource`
  whose `GetPricesAsync` throws `NotImplementedException` (replaced in Task 4). csproj as openweather's
  (`RequiresAspNetWebAssets`, `UserSecretsId` `gleanvolt-plugin-spotovky`, `InternalsVisibleTo` the tests). Test
  project as openweather's. `launchSettings.json` on `http://localhost:8106`.
- [ ] **Step 4:** `dotnet build spotovky/Gleanvolt.Plugin.Spotovky.slnx` → 0 warnings, 0 errors.
- [ ] **Step 5:** Commit `Spotovky: the plugin skeleton, on the 1.5.0-preview.1 SDK`.

### Task 2: The spotovky.cz client

**Files:**
- Create: `spotovky/src/Gleanvolt.Plugin.Spotovky/SpotovkyClient.cs`, `SpotovkyDay.cs`
- Create: `spotovky/tests/Gleanvolt.Plugin.Spotovky.Tests/SpotovkyFixture.cs` (canned JSON + a stub handler keyed by
  request path, counting calls), `SpotovkyClientTests.cs`
- Modify: `Program.cs` (`AddHttpClient<SpotovkyClient>` with `BaseAddress` and `Timeout` from options)

**Interfaces:**
- Produces:
  - `sealed record SpotSlot(DateTimeOffset Start, DateTimeOffset End, decimal Czk, decimal EurPerMwh)`
  - `sealed record SpotovkyDay(DateOnly Date, bool Complete, IReadOnlyList<SpotSlot> Slots)`
  - `enum ReadFailure { Unreachable, RateLimited, ServiceChanged }`, `sealed class ReadFailedException(ReadFailure failure, string message) : Exception`
  - `SpotovkyClient(HttpClient http)`: `Task<SpotovkyDay?> GetDayAsync(DateOnly day, CancellationToken ct)` — GET
    `v2/prices/{day:yyyy-MM-dd}`; null on 404.

- [ ] **Step 1: Tests** (fixture JSON from the live 2026-12-05 response, trimmed to 4 slots, plus a 100-slot
  2026-10-25 built in the fixture with the repeated `02:00:00+02:00` / `02:00:00+01:00`):
  - `ReadsSlots`: day 2026-12-05 → 4 slots; first `Start == 2026-12-04T23:00Z`, `End == Start + 15 min`, `Czk == 6.32m`, `EurPerMwh == 259.22m`; `Complete == true`; request path `/v2/prices/2026-12-05`.
  - `NotPublishedIsNull`: 404 `{"error":"No data for 2026-12-07"}` → `null`.
  - `DstDayKeepsOrder`: 100 slots, every `Start` strictly increasing in UTC, each `End == next.Start`.
  - `ResolutionSetsEnd`: `"resolution":"PT60M"` → `End == Start + 60 min`.
  - Failures map: 429 → `RateLimited`; 500 and a handler throwing `HttpRequestException` or `TaskCanceledException` (timeout) → `Unreachable`; 400, invalid JSON, `version != 2`, a resolution that is not `PT<n>M`, a slot without `start` → `ServiceChanged`.
- [ ] **Step 2:** Run `dotnet test spotovky/Gleanvolt.Plugin.Spotovky.slnx --filter SpotovkyClientTests` → FAIL (no client).
- [ ] **Step 3:** Implement with `System.Text.Json` into private DTOs; decimals read as `decimal`. The timeout
  `TaskCanceledException` is `Unreachable` only when the caller's token is not cancelled.
- [ ] **Step 4:** Same command → PASS.
- [ ] **Step 5:** Commit `Spotovky: read a day of spot prices from spotovky.cz`.

### Task 3: The export terms

**Files:**
- Create: `spotovky/src/Gleanvolt.Plugin.Spotovky/ExportTerms.cs`, `ExportFee.cs`
- Test: `spotovky/tests/Gleanvolt.Plugin.Spotovky.Tests/ExportTermsTests.cs`, `ExportFeeTests.cs`

**Interfaces:**
- Produces:
  - `static class ExportTerms`: `static bool Supports(string currency)` (CZK, EUR, ordinal ignore-case);
    `static IReadOnlyList<ExportPriceSlot> Apply(IEnumerable<SpotovkyDay> days, string currency, decimal fee)` —
    UTC `Start`/`End`, ordered by start, `PricePerKwh = spot − fee` where spot is `Czk` (CZK) or `EurPerMwh / 1000` (EUR).
  - `sealed class ExportFee(PluginSettings settings)`: setting name `exportFee`; `decimal Current` (0 when unset or
    unreadable); `event Action? Changed`; `bool Save(decimal fee)` (throws `ArgumentOutOfRangeException` for < 0);
    `void Clear()`; `static bool TryParse(string? text, out decimal fee)` — point or comma, no sign allowed (a
    leading `-` is false), whitespace trimmed.

- [ ] **Step 1: Tests**
  - `CzkSubtractsFee`: czk 2.10, fee 0.30 → 1.80.
  - `NegativePassesThrough`: czk −0.50, fee 0.30 → −0.80.
  - `EurIsPerKwh`: eur 259.22, fee 0.01, currency `EUR` → 0.24922.
  - `ZeroFeeIsSpot`.
  - `ManyDaysOrdered`: today given before yesterday → output ordered, no overlaps, all `Offset == TimeSpan.Zero`.
  - `OutputPassesTheRules`: the 100-slot DST day through `Apply`, then `ExportPriceDataRules.Check` (from
    `Gleanvolt.Providers.Testing`, added to the test project) → no problems.
  - `Supports`: CZK, czk, EUR true; USD, "" false.
  - Fee: `TryParse("0,35")` → 0.35; `TryParse(" 0.35 ")` → 0.35; `TryParse("-0.1")`, `TryParse("abc")`, `TryParse("")` false;
    `Save(-1)` throws; a saved 0.4 reads back from a fresh `ExportFee` on the same data directory; `Changed` raised on save and clear.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `Spotovky: the export terms, spot minus a fixed fee`.

### Task 4: The feed and the afternoon poller

**Files:**
- Create: `spotovky/src/Gleanvolt.Plugin.Spotovky/SpotovkyFeed.cs` (replaces the Task 1 stub), `AfternoonPoller.cs`
- Modify: `Program.cs` (`AddSingleton<ExportFee>`, `AddHostedService<AfternoonPoller>`, options singleton)
- Modify: `Resources/PageText.resx` + `.cs.resx` (status texts below)
- Test: `SpotovkyFeedTests.cs`, `AfternoonPollerTests.cs`

**Interfaces:**
- Consumes: `SpotovkyClient.GetDayAsync`, `ExportTerms.Apply/Supports`, `ExportFee`.
- Produces:
  - `SpotovkyFeed(SpotovkyClient client, ExportFee fee, SpotovkyOptions options, TimeProvider time, ILogger<SpotovkyFeed> logger) : PluginFeed, IExportPriceSource`
    - `Task<ExportPriceData> GetPricesAsync(ExportPriceWelcome site, CancellationToken ct)`
    - `IReadOnlyList<ExportPriceSlot> LastPrices` (what was last returned, for the page), `string? LastCurrency`
    - `bool TomorrowComplete` (Prague tomorrow read and `complete`)
  - `static TimeZoneInfo SpotovkyFeed.Prague` (`Europe/Prague`)
  - `AfternoonPoller(ExportPriceProviderConnection connection, SpotovkyFeed feed, TimeProvider time, ILogger<AfternoonPoller> logger) : BackgroundService`,
    with the pure rule `static bool ShouldPublish(DateTimeOffset now, bool tomorrowComplete, DateOnly? rateDoneOn)`.
- PageText keys: `OnlyCzkEur` ("spotovky.cz has prices in CZK and EUR only; Gleanvolt uses {0}."), `Unreachable`
  ("spotovky.cz cannot be reached: {0}"), `RateLimited`, `ServiceChanged` ("spotovky.cz answered in a way this plugin
  does not understand; it may need an update."), `NoPrices` ("spotovky.cz has no prices for today yet.").

Behaviour the tests pin:
- Days are Prague's: yesterday, today, tomorrow of `now` in `Prague`.
- A day is read again only when its cached copy is older than `MinimumTimeBetweenReads`, except a cached
  **complete past** day, which is never read again. Tomorrow's 404 is cached as "none" for the same 5 minutes.
- The fee is applied on every call (a new fee needs no new read).
- Any read failure with slots still in hand → returns them, status `Unhealthy` with that failure's code. With no slot
  at all → status set as below, then throws `InvalidOperationException` with the status's English text (the SDK
  reports it; Gleanvolt keeps what it stored).
- All three days readable → `Healthy()`, `Published(now)`.

- [ ] **Step 1: Feed tests** (FakeTimeProvider; stub handler keyed by path):
  - `PublishesThreePragueDays`: now 2026-12-05T14:00Z, welcome `Europe/Prague`/`CZK`, all three days served →
    slots from 2026-12-03T23:00Z to 2026-12-06T23:00Z, `Currency == "CZK"`, status healthy.
  - `PragueDaysWhateverTheZone`: welcome `UTC`, now 2026-12-05T23:30Z (already 6 Dec in Prague) → requests for
    2026-12-05, 2026-12-06, 2026-12-07.
  - `TomorrowNotYetIsFine`: tomorrow 404 → yesterday + today published, healthy, `TomorrowComplete == false`.
  - `NoTodayAndNothingElse`: all three 404 → throws, status `Unhealthy`, text `NoPrices`.
  - `OtherCurrencyNeedsOwner`: welcome `USD` → throws, status needs owner, code `not-set-up`, no HTTP call.
  - `OutageWithCacheStillPublishes`: first call OK; advance 10 min; handler returns 500 → returns the earlier slots, status `unreachable`.
  - `OutageWithNothingThrows`: 500 on first call → throws, status `unreachable`.
  - `ReadsAtMostEveryFiveMinutes`: two calls 1 minute apart → each path requested once; after 6 minutes, today and
    tomorrow again, a complete yesterday not.
  - `FeeAppliesWithoutRead`: fee 0 then saved 0.30 → second call's prices 0.30 lower, no extra HTTP call.
- [ ] **Step 2: Poller rule tests** (`ShouldPublish`, Prague local times on a winter day):
  - 12:55, tomorrow incomplete → false. 13:00 → true. 15:30 → true. 15:31, incomplete, rate done today → false.
  - 14:00, tomorrow complete, rate not done → false. 15:00, complete, rate not done today → true.
  - 15:15, complete, rate done today → false. 16:00, complete, rate done yesterday → true (once after 15:00, catches a late start).
  - 10:00 the next morning, rate done yesterday → false.
- [ ] **Step 3:** Run → FAIL. **Step 4:** Implement. The poller wakes on 15-minute boundaries with
  `Task.Delay(…, time, token)`, calls `connection.PublishNowAsync()` when `ShouldPublish`, and records `rateDoneOn` =
  today (Prague) after a publish at or after 15:00 that returned an accepted result. Not attached → log at
  Information and try at the next boundary.
- [ ] **Step 5:** Run `dotnet test spotovky/Gleanvolt.Plugin.Spotovky.slnx` → PASS.
- [ ] **Step 6:** Commit `Spotovky: the feed, three Prague days per publish, and the afternoon poller`.

### Task 5: The page

**Files:**
- Create: `spotovky/src/Gleanvolt.Plugin.Spotovky/Pages/Home.razor`
- Modify: `Resources/PageText.resx` + `.cs.resx`
- Test: `spotovky/tests/Gleanvolt.Plugin.Spotovky.Tests/HomePageTests.cs`

**Interfaces:**
- Consumes: `SpotovkyFeed.LastPrices/LastCurrency/Changed`, `ExportFee`, `ExportPriceProviderConnection.IsAttached/Welcome/Welcomed/PublishNowAsync`.
- Element ids the tests use: `#fee-in-use`, `#fee` (input), `#fee-save`, `#fee-message`, `#prices-today`,
  `#prices-tomorrow`, `#attribution`.

Layout, in `FeedFrame` as the tariff sample's page:
- Content: a section "Export price" with the terms in words ("The spot price minus {fee} {currency}/kWh. Negative
  prices pass through.") and one `<details>` per day (today open, tomorrow closed) with a table of the slots in
  Prague local time and the price to 4 decimals; a day with no slots says "Not published yet" (tomorrow) instead of a
  table. Below, `#attribution`: "Prices: OTE-ČR via spotovky.cz" (Czech: "Ceny: OTE-ČR přes spotovky.cz").
- Settings: one field "Fixed fee" with the unit " ({currency} / kWh)" once welcomed, Save; empty saves 0 (clears the
  setting). An unreadable or negative value shows "Enter a fee of 0 or more, such as 0.35." and saves nothing.
  After a save, publish at once when attached (the tariff sample's `SaveAsync` pattern).

- [ ] **Step 1: bUnit tests**, built like openweather's `HomePageTests` (the host in process):
  - `ShowsFeeAndAttribution`: no fee → `#fee-in-use` contains "0"; `#attribution` text exact.
  - `SavesCommaFee`: input "0,35", click save → `ExportFee.Current == 0.35m`, `#fee-message` has class `ok`.
  - `RefusesNegativeFee`: "-0.1" → `#fee-message` has class `error`, `ExportFee.Current` unchanged.
  - `ListsTodayAndTomorrow`: feed primed with two days of slots → `#prices-today` has one row per slot (96);
    `#prices-tomorrow` has 96; with tomorrow empty, `#prices-tomorrow` contains the not-published text.
  - `CzechPage`: culture `cs` → attribution in Czech.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `Spotovky: the page, export terms and the day's prices`.

### Task 6: Docs, an end-to-end check, the PR

**Files:**
- Create: `spotovky/README.md` (what it does, the export terms and an example, running it: image/zip "after its
  first release", `dotnet run` for development, configuration `Spotovky:BaseUrl`, the known limitation that slots
  ended before 15:00 keep the preliminary CZK rate, attribution, "Gleanvolt 1.5.0 or later")
- Modify: root `README.md` (table row: `[Spotovky](spotovky/README.md) | export price | spotovky.cz | not released yet | 8106`;
  the "a weather, solar forecast or tariff" sentence gains "or an export price"; "Gleanvolt 1.4.0 or later" stays
  for the released plugins and the Spotovky row says 1.5), `THIRD-PARTY-NOTICES.md` only if a new package was added (none expected)

- [ ] **Step 1:** Write the docs.
- [ ] **Step 2:** `dotnet test Gleanvolt.Feeds.slnx -c Release` → all pass, 0 warnings.
- [ ] **Step 3: Live check against a local Gleanvolt** (spends no Solcast call only if Gleanvolt runs without a
  Solcast key: start it with `Solcast__ApiKey=` empty). Run Gleanvolt from `main`, then
  `dotnet run --project spotovky/src/Gleanvolt.Plugin.Spotovky`, accept the plugin in Settings → Plugins, and
  check: the plugin page lists today's prices; Gleanvolt's Energy page shows the export price column for today.
  One real request per day to spotovky.cz. Report what was seen; a screenshot of the plugin page goes in the PR.
- [ ] **Step 4:** Commit `Spotovky: README and the repository's plugin table`.
- [ ] **Step 5: Stop and ask the owner** to approve pushing the eight `1.5.0-preview.1` packages to nuget.org
  (CI restores from nuget.org; `artifacts/feed` is empty there). Only with that yes:
  `dotnet nuget push <pkg> --api-key "$NUGET_API_KEY" --source https://api.nuget.org/v3/index.json --skip-duplicate`
  for each, never printing the key. Then push the branch and `gh pr create --base main`. No tag, no release.

---

## Rulings in this plan (the owner may overrule)

- Prague delivery days regardless of the welcome's zone: spotovky.cz's days are Prague's.
- A source with nothing at all to publish sets its status and throws; the SDK reports the exception text, which
  overwrites the status's code on Gleanvolt's side until the next successful publish. Accepted for phase 1.
- `MinimumTimeBetweenReads` 5 minutes, matching the service's own cache for today and tomorrow.
- The page lists every slot (96 rows a day) inside a collapsed-by-default `<details>` for tomorrow; no chart.
- Port 8106, the next free one (8095–8105 are taken).
- The Gleanvolt-side plugin tables (`docs/PROVIDERS.md`, `deploy/README.md`) get the Spotovky row when it is
  released, not now.
