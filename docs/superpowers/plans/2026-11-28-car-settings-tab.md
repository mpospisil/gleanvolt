# Car Settings Tab Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for
> tracking.

**Goal:** The Car page becomes a manufacturer-neutral Settings tab at `/settings/car`, where an accepted
(remembered) car plugin is the car's feed, with no feed dropdown.

**Architecture:**
- `ConfiguredVehicleFeed.Service` becomes live. It returns the always-registered `ExternalVehicleFeed` only
  while the vehicle kind remembers a plugin (`VehicleHub.Kind.RemembersProvider = true`, the charger's #440
  mechanism). So every surface that already reads `ConfiguredVehicleFeed` follows it without changes of its
  own.
- The web UI drops the feed choice, the "Ask the car" block and the Running and Feed sections. It gains a
  "Battery level" section built like `ChargerProviderForm`.
- `CarFrame` stops drawing the reading.

**Tech Stack:** .NET 10, Blazor InteractiveServer, xUnit with bUnit, Astro Starlight manual.

**Spec:** `docs/superpowers/specs/2026-11-28-car-settings-tab-design.md`

## Global Constraints

- Branch `car-settings-tab` from `origin/main`. Never push to `main`. No stacked PRs.
- Every new UI string goes in both `CarText.resx` / `SettingsText.resx` / `SharedText.resx` and the matching
  `.cs.resx`, in plain, correct wording. In Czech, "import"/"export" and mode names stay in English.
- The UI text names no manufacturer. The one exception is the plugin's own name (`ProviderName`, or
  `replacement.Name` in the retired notice).
- An installation with no car plugin remembered behaves exactly as "charge only" does today: the API, the
  Overview, Health, `VehicleFeedAlert` and the Home Assistant entities.
- The Home Assistant discovery entities follow the feed at the next restart, not live.
- `Vehicle:External:Enabled` is ignored from now on. Nothing removes it from existing `.env` or overrides files.
- No release, tag, NuGet push or GHCR publish without the owner's explicit yes. That includes the
  `Gleanvolt.Cars.Hosting` SDK and the gleanvolt-cars plugins.
- Run the tests with `DOTNET_USE_POLLING_FILE_WATCHER=true` so inotify exhaustion doesn't make the registration
  tests flaky. CI builds Release, so run `-c Release` before the PR.

## Review Focus

1. **The remembered car plugin goes offline.** The status line says it is offline and since when. The last
   reading stays, % targets stay while that reading is fresh, and the iframe isn't drawn. (Task 4,
   `AnOfflinePluginSaysSinceWhenAndDrawsNoFrame`)
2. **The owner forgets the car plugin on the Plugins tab.** Without a restart: the Car tab shows the "no plugin"
   line, `ConfiguredVehicleFeed.Service` is null, and the held reading is cleared, so % targets turn back into
   kWh. (Task 2, `ForgettingTheCarPluginClearsTheReading`; Task 1, `ServiceFollowsTheRememberedPluginLive`)
3. **A second car plugin knocks while one is remembered.** Pairing is blocked with
   `PairingBlock.AnotherProvider`, as for the charger, and the remembered one stays the feed. (Task 2,
   `ASecondCarPluginIsBlockedWhileOneIsRemembered`)
4. **A connected plugin with no page of its own** (`PageUrl` null). The status line shows and there is no
   empty frame. (Task 4, `APluginWithoutAPageShowsOnlyTheStatus`)
5. **An old bookmark or link to `/car`, `/car#car-editor` or `/vehicle-portal`** lands on `/settings/car`.
   (Task 3, `OldCarAddressesRedirectToTheTab`)

---

### Task 1: `ConfiguredVehicleFeed` follows a live condition

**Files:**
- Modify: `src/Gleanvolt.Core/Models/ConfiguredVehicleFeed.cs`
- Test: `tests/Gleanvolt.Core.Tests/Models/ConfiguredVehicleFeedTests.cs` (create)

**Interfaces:**
- Produces:
  - `public sealed class ConfiguredVehicleFeed(IVehicleUpdateService? feed, Func<bool>? isActive = null)`
  - `IVehicleUpdateService? Service`: `feed` while `isActive` is null or returns true, otherwise null. Evaluated
    on every read.
  - `VehicleSourceHealth? Health => Service?.Health`
  - `static ConfiguredVehicleFeed None`
- `new ConfiguredVehicleFeed(service)` keeps working unchanged, so the tests and `WebUiHost`'s fallback don't
  change.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void WithoutAConditionTheFeedIsAlwaysTheService()
{ var feed = new FakeFeed(); Assert.Same(feed, new ConfiguredVehicleFeed(feed).Service); }

[Fact] public void ServiceFollowsTheRememberedPluginLive()
{
    var active = false; var feed = new FakeFeed();
    var configured = new ConfiguredVehicleFeed(feed, () => active);
    Assert.Null(configured.Service); Assert.Null(configured.Health);
    active = true;  Assert.Same(feed, configured.Service);
    active = false; Assert.Null(configured.Service);
}
```

(`FakeFeed` is a minimal `IVehicleUpdateService` in the test file. Reuse one from `Gleanvolt.Core.Tests` if it
exists.)

- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Core.Tests --filter ConfiguredVehicleFeedTests`. It should
  fail to compile, because the constructor takes one argument.

- [ ] **Step 3: Turn the record into the class above.**
  - Check `grep -rn "ConfiguredVehicleFeed" src tests` for any `with` expression or equality on the record, and
    fix whatever relied on it.
  - Rewrite the doc comment: the feed is the car plugin's, and it is active while a car plugin is remembered.

- [ ] **Step 4: Run** the filter again. It should pass.

- [ ] **Step 5: Commit**: `git commit -m "ConfiguredVehicleFeed follows a live condition"`

---

### Task 2: The vehicle kind remembers its plugin, and the feed is always registered

**Files:**
- Modify: `src/Gleanvolt.Hosting/Vehicles/External/VehicleHub.cs` (`Kind`, class doc)
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs:795` (the HA flag), `:812-826` (the `external`
  block), `:843` (`ConfiguredVehicleFeed`)
- Modify: `src/Gleanvolt.Hosting/Vehicles/VehicleUpdateWorker.cs`
- Modify: `src/Gleanvolt.Hosting/Vehicles/RetiredCarFeed.cs:212` (stop writing `ExternalEnabled`)
- Create: `src/Gleanvolt.Hosting/Vehicles/External/ForgottenCarPluginWatcher.cs`
- Modify: `VehicleStateHolder`, only if it has no way to clear what it holds
- Test: `tests/Gleanvolt.Hosting.Tests/` (the existing vehicle registration and hub tests, plus
  `ForgottenCarPluginWatcherTests.cs`)

**Interfaces:**
- Consumes: Task 1's `ConfiguredVehicleFeed(feed, isActive)`.
- Produces:
  - `VehicleHub.Kind` with `IsEnabled = _ => true` and `RemembersProvider = true`.
  - `ExternalVehicleFeed` and `IVehicleUpdateService` are registered always.
  - `ConfiguredVehicleFeed` is registered as
    `new(feed, () => remembered.Find(VehicleContract.Kind) is not null)`.
  - `ForgottenCarPluginWatcher : IHostedService` subscribes to `IExternalProviders.Changed`. When the
    `"vehicle"` kind's `RememberedProviderId` goes from non-null to null, it calls `VehicleStateHolder.Clear()`.
  - `VehicleStateHolder.Clear()`, added if it's missing, resets to the "no reading" state the holder starts in.

- [ ] **Step 1: Write the failing tests**
  - `NoCarPluginRememberedLooksLikeChargeOnly`: a host built with no overrides has:
    - `ConfiguredVehicleFeed.Service == null`
    - the HA discovery's `vehicleFeedConfigured` false
    - the status endpoint's vehicle source null
  - `TheFirstCarPluginIsRememberedAndBecomesTheFeed`: a `"vehicle"` hello attaches. Then
    `IRememberedProviders.Find("vehicle")` is that id, and `ConfiguredVehicleFeed.Service is ExternalVehicleFeed`.
  - `ASecondCarPluginIsBlockedWhileOneIsRemembered`: with `"vehicle"` remembered as `a`, a pairing request from
    `b` shows `PairingBlock.AnotherProvider`.
  - `ForgettingTheCarPluginClearsTheReading`: the holder has a reading. `ForgetAsync("vehicle")` runs, then
    `Changed` is raised. Afterwards the holder has no reading and `ConfiguredVehicleFeed.Service` is null.
  - `TheExternalFlagNoLongerDecidesTheFeed`: `Vehicle:External:Enabled=true` with nothing remembered gives
    `Service == null`, and `false` with a remembered plugin gives a feed.
  - Update the `RetiredCarFeed` tests: a migration still sets `Vehicle:RetiredFeedNotice` and no longer writes
    `Vehicle:External:Enabled`.

- [ ] **Step 2: Run**
  `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Hosting.Tests --filter "FullyQualifiedName~Vehicle|FullyQualifiedName~RetiredCarFeed|FullyQualifiedName~ForgottenCarPlugin"`.
  The new tests should fail.

- [ ] **Step 3: Implement**
  - Remove the `external` condition: register `ExternalVehicleFeed` unconditionally.
  - Remove `RetiredCarFeed.Moving` from the feed decision, but keep it for the notice.
  - `HaDiscovery`'s flag becomes `provider.GetRequiredService<ConfiguredVehicleFeed>().Service is not null`, read
    once at startup.
  - `VehicleUpdateWorker` takes `ConfiguredVehicleFeed` instead of `IEnumerable<IVehicleUpdateService>`. While
    `Service` is null it runs nothing and checks again on its existing stopped-feed interval.
  - `HomeAssistantMqttWorker` keeps capturing `Service` at construction. That matches the agreed
    next-restart behaviour for HA.
  - Register `ForgottenCarPluginWatcher` with `AddHostedService`.
  - Update the comments that say "the feed choice on /car is the switch".

- [ ] **Step 4: Run** the Step 2 filter, then the whole `Gleanvolt.Hosting.Tests` and
  `Gleanvolt.Api.Tests`. Everything should pass.

- [ ] **Step 5: Commit**:
  `git commit -m "The car kind remembers its plugin; a remembered car plugin is the feed"`

---

### Task 3: The Car tab, its place, and the old addresses

**Files:**
- Modify: `src/Gleanvolt.Web/Components/SettingsTab.cs` (add `Car` after `Installation`)
- Modify: `src/Gleanvolt.Web/Components/SettingsTabs.razor` (`(SettingsTab.Car, "/settings/car", SharedText.SettingsCar)`)
- Create: `src/Gleanvolt.Web/Components/Pages/CarSettings.razor` (`@page "/settings/car"`)
- Delete: `src/Gleanvolt.Web/Components/Pages/Car.razor`
- Create: `src/Gleanvolt.Web/Components/Pages/CarRedirect.razor` (`@page "/car"`, redirects to `/settings/car`
  with `replace: true`)
- Modify: `VehiclePortalRedirect.razor` (target `/settings/car`)
- Modify: `Layout/MainLayout.razor:50` (remove the Car `NavLink`)
- Modify: the links to `/car` in `OptionalSettings.cs:32`, `ExternalProvidersForm.razor:215`,
  `VehicleFeedAlert.razor:22`, `Health.razor:81` and `Dashboard.razor:422`. They become `/settings/car`, keeping
  any `#car-editor`.
- Modify: `PvSystem.razor:29` (remove the car link line and its `SettingsText.CarLink` resx keys)
- Modify: `src/Gleanvolt.Web/Auth/SetupGate.cs:119` (allow `/settings/car` as well as `/car`)
- Modify: `SharedText.resx` / `SharedText.cs.resx`: add `SettingsCar` ("Car" / "Auto"). Remove `NavCar` if
  nothing else uses it.
- Test: `tests/Gleanvolt.Web.Tests/SettingsNavigationTests.cs`; rename `CarPageTests.cs` to
  `CarSettingsPageTests.cs`

**Interfaces:**
- Produces: `CarSettings.razor` renders, in this order:
  - `<SettingsTabs Current="SettingsTab.Car" />`
  - `<CarEditorForm />` (Task 5)
  - `<CarFeedSection />` (Task 4)

  Until Task 4 exists, Task 3 renders only the form.

- [ ] **Step 1: Write the failing tests**
  - In `SettingsNavigationTests`, add `[InlineData(SettingsTab.Car, "/settings/car")]`.
  - `TheTabsAreInSetupOrder`: the tabs' hrefs are `/settings`, `/settings/car`, `/settings/providers`,
    `/settings/forecast-prices`, `/settings/integrations`, `/settings/system`.
  - `OldCarAddressesRedirectToTheTab`: render `CarRedirect` and `VehiclePortalRedirect` with a bUnit
    `FakeNavigationManager`. Its `Uri` should end with `/settings/car`.
  - `TheTopMenuHasNoCarLink`: `MainLayout`'s nav has no `href="/car"`.
  - `CarSettingsPageTests.TheTabShowsTheCarForm`: `/settings/car` has `#car-editor` and the active tab is the
    Car tab.
  - Delete the `CarPageTests` cases about Ask the car, Running and Feed. They go with the page.

- [ ] **Step 2: Run**
  `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Web.Tests --filter "FullyQualifiedName~SettingsNavigation|FullyQualifiedName~CarSettingsPage"`.
  The new tests should fail.

- [ ] **Step 3: Implement** the file changes above.
  - `CarSettings.razor` keeps the `@attribute [Authorize]` and `@rendermode InteractiveServer` that `Car.razor`
    has.
  - The page title is `SharedText.SettingsCar`.

- [ ] **Step 4: Run** the filter, then all of `Gleanvolt.Web.Tests`, and fix any link test that still expects
  `/car`. Everything should pass.

- [ ] **Step 5: Commit**: `git commit -m "The car moves to a Settings tab"`

---

### Task 4: The Battery level section

**Files:**
- Create: `src/Gleanvolt.Web/Components/CarFeedSection.razor`
- Modify: `CarText.resx` / `CarText.cs.resx`
- Modify: `CarSettings.razor` (render `<CarFeedSection />` after the form)
- Test: `tests/Gleanvolt.Web.Tests/CarFeedSectionTests.cs` (create)

**Interfaces:**
- Consumes:
  - `IExternalProviders.Find("vehicle")`, using `ProviderName`, `State`, `Since`, `LastDataAt`, `NeedsOwner`,
    `StatusSaid`, `RememberedProviderId` and `HasPage`
  - `IVehicleTelemetry.GetCurrentState()` for the SOC
  - `IRetiredCarFeed.Notice`
  - `ExternalProviderPage Kind="vehicle"`
- Produces:
  - `<section id="car-feed">`, with a heading and an `InfoTip`, built like `ChargerProviderForm`, holding:
    - `#car-feed-status`: one line, with class `error` when `NeedsOwner`
    - the plugin's page (from `ExternalProviderPage`)
  - or `#car-feed-none`, a line with a `ManualLink Page="setting-up/car"`
  - `#car-feed-retired`: the retired notice, moved here from `CarEditorForm`
  - It re-renders on `IExternalProviders.Changed` and `IRetiredCarFeed.Changed`, through `ViewerCulture.Wrap`.

The status line comes from these resx keys, with `{0}` as the plugin's name. Write the Czech equivalents too:

| Key | English |
|---|---|
| `FeedSectionHeading` | `Battery level` |
| `FeedSectionTip` | `A car plugin reads the car's battery level. Accept it under Settings → Plugins; its own page below is where you sign in to the car's account.` |
| `FeedStatusReading` | `{0}: connected, last reading {1} ({2})` (time, SOC) |
| `FeedStatusNoReading` | `{0}: connected, no reading yet` |
| `FeedStatusOffline` | `{0}: offline since {1}. The last reading is kept.` |
| `FeedStatusNeedsOwner` | `{0} needs you: {1}` (`StatusSaid`) |
| `FeedNone` | `No car plugin connected: charge targets are in kWh.` |
| `FeedNoneHow` | `How to add one` |

- [ ] **Step 1: Write the failing tests**, using the `Fakes.cs` providers fake:
  - `NoRememberedPluginSaysTargetsAreInKwh`: `#car-feed-none` is present, with no `#car-feed-status` and no
    iframe.
  - `AConnectedPluginWithAReadingSaysWhenAndHowFull`: `#car-feed-status` contains the plugin name, the local
    time of `LastDataAt` and `64 %`.
  - `AConnectedPluginWithoutAReadingSaysSo`
  - `AnOfflinePluginSaysSinceWhenAndDrawsNoFrame`: `State = Disconnected` gives the offline text and no
    `iframe`.
  - `APluginThatNeedsTheOwnerIsAnError`: `#car-feed-status` has class `error` and contains the `StatusSaid`
    text.
  - `APluginWithoutAPageShowsOnlyTheStatus`: `Connected`, `PageUrl` null, no iframe.
  - `TheRetiredNoticeShowsUntilAPluginIsRemembered`
  - `TheSectionIsInCzechForCzech`: one string from the cs.resx.

- [ ] **Step 2: Run**
  `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Web.Tests --filter CarFeedSectionTests`.
  The tests should fail.

- [ ] **Step 3: Implement** `CarFeedSection.razor` as the Interfaces block above describes.
  - Format times with the same helper that `ExternalProviderPanel` uses.
  - Format the SOC with `Units.Percent`.

- [ ] **Step 4: Run** the filter. It should pass.

- [ ] **Step 5: Commit**: `git commit -m "The Car tab's Battery level section"`

---

### Task 5: `CarEditorForm` without the feed choice, and the editor without feeds

**Files:**
- Modify: `src/Gleanvolt.Web/Components/CarEditorForm.razor`
- Modify: `src/Gleanvolt.Core/Interfaces/IEvEditor.cs` (remove `SaveFeed`)
- Modify: `src/Gleanvolt.Core/Models/EvSettings.cs`:
  - remove `Feed`, `RunningFeed` and `FeedIsPending`
  - remove the `VehicleFeed` enum and `VehicleFeeds`
  - remove `EvSettingKeys.ExternalEnabled`
- Modify: `src/Gleanvolt.Hosting/Configuration/EvEditor.cs`
- Modify: `CarText.resx` / `.cs.resx`: remove the keys nothing uses any more (`WhatReadsThisCar`, `FeedNote*`,
  `FeedChange`, `Manufacturer`, the Ask, Running and Feed keys left over from `Car.razor`)
- Test: `tests/Gleanvolt.Web.Tests/CarEditorFormTests.cs`, `tests/Gleanvolt.Web.Tests/Fakes.cs`,
  `tests/Gleanvolt.Hosting.Tests/EvEditorTests.cs`, `EvEditorRegistrationTests.cs`,
  `tests/Gleanvolt.Core.Tests/Models/EvSettingKeysTests.cs`

**Interfaces:**
- Produces: `EvSettings` without the feed members. `CarEditorForm` keeps:
  - `#car-editor`
  - the "saved, not applied" banner (fields only)
  - the fields
  - Save, Discard and the errors

  The save note (`CarSaveNote` and `CarReadOnly`) moves into an `InfoTip` beside the section's `<h2>`, as on
  `PvSystem.razor`. `CarFieldsNote` (the narrower range) stays above the fields.

- [ ] **Step 1: Update the tests first**
  - Delete the feed-choice cases.
  - Add `TheFormHasNoFeedChoice`: there is no `#car-feed` select.
  - Add `TheSaveNoteIsInATip`: `CarSaveNote` is inside the `InfoTip`, not in a top-level `<p>`.
  - Make `EvSettingKeysTests` drop `ExternalEnabled`.

- [ ] **Step 2: Run**
  `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Web.Tests tests/Gleanvolt.Hosting.Tests tests/Gleanvolt.Core.Tests --filter "FullyQualifiedName~CarEditor|FullyQualifiedName~EvEditor|FullyQualifiedName~EvSettingKeys"`.
  The tests should fail.

- [ ] **Step 3: Implement**
  - Remove the members.
  - Make `Save` the only save path.
  - Remove the `<select>`, the feed note and the feed pending item.
  - Move the save note into the tip.
  - `grep -rn "VehicleFeed\b\|VehicleFeeds\|ExternalEnabled\|SaveFeed" src tests` should find nothing outside
    the docs.

- [ ] **Step 4: Run** the full solution build and the three test projects:
  `dotnet build Gleanvolt.slnx -c Release` with no warnings-as-errors, then the tests. Everything should pass.

- [ ] **Step 5: Commit**: `git commit -m "No feed choice: the car form keeps only the car"`

---

### Task 6: `CarFrame` stops drawing the reading

**Files:**
- Modify: `src/Gleanvolt.Cars.Hosting/Components/CarFrame.razor`
- Modify: `Gleanvolt.Cars.Hosting`'s `CarText`/`HostText` words (remove the reading keys nothing uses any more:
  `Soc`, `ChargeState`, `Cable`, `Range`, `TimeToFull`, `CapturedAt`, `ReadNow`, `NoReadingYet`, `Read`, and
  the charge and plug words, if unused)
- Test: `tests/Gleanvolt.Providers.Tests/CarsHostingTests.cs`,
  `tests/Gleanvolt.Web.Screenshots/ProviderPageScreenshot.cs`

**Interfaces:**
- Produces: `CarFrame` renders `<h1>`, `#status`, the Gleanvolt section (`#car`, `#session` and
  `#token-source`), then `ChildContent`, then `Settings`.
  - Its `PluginCar`, `CarPoller` and `ChildContent`/`Settings` parameters don't change, so plugins compile
    unchanged.
  - Remove the `Car.Changed` subscription only if nothing else on the page still needs it.

- [ ] **Step 1: Change the tests**
  - Turn `TheCarPageShowsTheLastReading` into `TheCarPageDrawsNoReadingOfItsOwn`: there is no `id="reading"`,
    no `id="read-now"`, and `id="status"` is present.
  - Delete `BeforeAnyReadingThePageSaysSo`.
  - Keep the Czech and token-source tests.

- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Providers.Tests --filter CarsHostingTests`. It should fail.

- [ ] **Step 3: Remove the reading `<section>` and the read button.** Render `@ChildContent` directly after the
  Gleanvolt section, and update the component's comment.

- [ ] **Step 4: Run** the filter. It should pass.

- [ ] **Step 5: Commit**: `git commit -m "CarFrame leaves the reading to Gleanvolt"`

---

### Task 7: The manual, the screenshots and the project notes

**Files:**
- Modify: `docs/manual/src/content/docs/en/setting-up/car.mdx` and `cs/setting-up/car.mdx`
- Modify: `docs/manual/src/content/docs/en/setting-up/settings.mdx` and its cs twin (the new tab, in order)
- Modify: `tests/Gleanvolt.Web.Screenshots/SettingsScreenshots.cs:276-309`, which renders
  `CarSettings` at `/settings/car`:
  - `car-retired` → `#car-feed-retired`
  - `car-external` → `#car-editor`
  - `car-external-provider` → `#car-feed`
  - `car-external-page` → `#external-vehicle-page`
- Modify: `docs/manual/src/assets/screenshots/*.png` (regenerated)
- Modify: `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`

- [ ] **Step 1: Rewrite `car.mdx`** (en, then cs):
  - Settings → **Car**.
  - **The car** table: the battery-size example is neutral ("a little smaller than the brochure figure, e.g.
    77 of 82 kWh").
  - **The battery level**: accept a car plugin under Settings → Plugins, and it is the feed. Keep the plugin
    table from gleanvolt-cars and remove the dropdown steps.
  - Forgetting the plugin on the Plugins tab switches back to kWh.
  - "After upgrading" shrinks to one generic paragraph.
  - Remove `car-retired.png` from the page if the paragraph no longer needs it.
  - Grep the rest of `docs/manual/src/content` for `/car`, "Car page" and "What reads this car", and fix each
    one.

- [ ] **Step 2: Regenerate the screenshots** with the project's screenshot test run, then run
  `cd docs/manual && npm run screenshots:check`. Expected: no stale fingerprints.

- [ ] **Step 3: Build the manual** with `cd docs/manual && npm run build`. Expected: no broken links.

- [ ] **Step 4: Add a `DECISIONS.md` entry.** What was found: the page was a history of the feeds. What was
  decided: a remembered car plugin is the feed, as for the charger; the car is a Settings tab; HA follows at
  restart. Consequences accepted: `Vehicle:External:Enabled` is ignored, and a paired plugin after "nothing"
  becomes the feed.

- [ ] **Step 5: Commit**: `git commit -m "Manual and notes for the Car tab"`

---

### Task 8: Verify, log, and open the PR

- [ ] **Step 1:** Run
  `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx -c Release`. Expected: all tests pass.
- [ ] **Step 2:** See the tab without running the app (no Solcast call): headless Chrome over the screenshot
  render of `/settings/car`, with a plugin connected and with none. Check that it matches the spec's sketch.
- [ ] **Step 3:** Create the issue with
  `gh issue create -t "The car moves to a Settings tab; a remembered car plugin is the feed" -b "<the spec's Why and Design, short>"`.
- [ ] **Step 4:** Add the `IMPLEMENTATION_LOG.md` entry at the top. Cover:
  - the files changed
  - the live `ConfiguredVehicleFeed`
  - the vehicle kind remembering its plugin, and the `ExternalProviders:vehicle:RememberedId` key in the
    overrides file
  - HA following at restart
  - that the `CarFrame` change reaches plugins only with the next SDK version

  Commit it.
- [ ] **Step 5:** Check that no PR already exists for the branch (`gh pr list --head car-settings-tab`). Push,
  then `gh pr create` with a body built from the log entry: the architecture decisions, not just the files.
  End the body with the attribution line.
- [ ] **Step 6:** Stop. Releasing the SDK version and moving gleanvolt-cars to it is a separate step, after the
  owner's explicit yes (see Global Constraints).
