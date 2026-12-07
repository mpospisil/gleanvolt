# Grid Export Control Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Gleanvolt switches grid export on the inverter on or off, either by the export spot price against an owner-set minimum (failing closed when no price is known) or by an API client when price control is off.

**Architecture:** A new optional inverter capability `IExportControl` (beside the battery hold) with a SolaX implementation (Huawei gated on register confirmation). A pure price rule in Core; a persisted controller state (`Inverter` / `Api` / `Price`) in Hosting; a `GridExportCoordinator` called from `PollingService` right after the battery hold, so all inverter writes stay on one client in one sequence and are written only on change. Status flows through a Core holder to a new `/grid-export` web page, a Dashboard warning, and `/api/v1/grid-export` endpoints.

**Tech Stack:** .NET 10, xUnit, ASP.NET Core minimal APIs, interactive Blazor (Gleanvolt.Web), Modbus via `IModbusClient`, Astro user manual.

**Spec:** [docs/superpowers/specs/2026-12-07-grid-export-control-design.md](../specs/2026-12-07-grid-export-control-design.md)

## Global Constraints

- Branch from `origin/main`; one PR based on `main` (no stacked PRs). Do not push to `main`.
- Export is on or off only. No partial limits, no link to charge modes, no MQTT/HA entities, no SDK changes.
- Write the inverter only when its setting must change; never every poll.
- Stopping Gleanvolt never restores the original export setting. Only "hand back to the inverter" does.
- No price for the current slot under `Price` → export off, reason `NoPrice`, shown in the UI and on the Dashboard.
- "On" writes the inverter's stored original, never a value Gleanvolt picks; 0 is never stored as an original.
- `GridExport:Enabled` default `false`, `GridExport:DryRun` default `true`. Inverter client writable iff (`BatteryHold:Enabled && !BatteryHold:DryRun`) || (`GridExport:Enabled && !GridExport:DryRun`); each feature checks only its own switch.
- Every new UI string in `<Area>Text.resx` **and** `<Area>Text.cs.resx`; "export" stays "export" in Czech; mode names stay English.
- Run Hosting/API test projects with `DOTNET_USE_POLLING_FILE_WATCHER=true` (inotify limit).
- Every inverter write in this repo goes through the host's client; never open a socket.

## Review Focus

1. **Slot boundary:** a slot's `End` is exclusive; at exactly 14:00 the 13:45–14:00 slot no longer applies and the 14:00 slot does; a gap between slots is `NoPrice`. → Task 1 test `Slot_end_is_exclusive_and_a_gap_is_no_price`.
2. **Price store throws** (SQLite locked, disk full) under `Price` → export off with `NoPrice`, poll loop keeps running. → Task 4 test `A_failing_price_store_is_no_price`.
3. **Modbus write fails** (the inverter link drops) → status shows the error, wanted state unchanged, retried next poll. → Task 4 test `A_failed_write_is_reported_and_retried_next_poll`.
4. **Restart while export is off** (register reads 0, original stored) → original kept, 0 never overwrites it, "on" later writes the stored original. → Task 2 test `Restart_while_off_keeps_the_stored_original`.
5. **Owner sets `GridExport:Enabled=false` while export is off** → nothing writes any more, so the Dashboard warns that export may still be off at the inverter. → Task 4 test `Disabled_with_a_stored_original_warns_export_may_be_off`.

---

### Task 0: Confirm the SolaX export-limit register on the Pi

No code. Gate for Task 2's SolaX part.

**Files:**
- Modify: `docs/DECISIONS.md` (append a record)

- [ ] **Step 1:** Read-only: through Settings → inverter register snapshot (#319) or a one-off holding read from this machine against `192.168.2.10:502`, read holding `0x00B6` (export control user limit, read address in the community SolaX G4 map) and `0x0042`. Record raw values and units (W, or W×10 on some firmwares) against what the SolaX app shows.
- [ ] **Step 2:** Ask the owner before any write. With a yes: write `0` to `0x0042`, confirm export stops on all three phases (watch the inverter app, the meter is blind on L3), then write the original back and confirm export returns. Note whether an unlock write is needed.
- [ ] **Step 3:** Append a DECISIONS.md record: read and write addresses, scaling, unlock, observed behaviour on L3, and the consequence if anything differs from the spec (adjust Task 2's constants).
- [ ] **Step 4:** Commit: `git commit -m "Decisions: SolaX export-limit register confirmed on the inverter"`.

---

### Task 1: Core — price rule, models, status holder, settings seam

**Files:**
- Create: `src/Gleanvolt.Core/Models/GridExport.cs`
- Create: `src/Gleanvolt.Core/Strategies/GridExportPriceRule.cs`
- Create: `src/Gleanvolt.Core/Models/GridExportStatusHolder.cs`
- Create: `src/Gleanvolt.Core/Interfaces/IGridExportSettings.cs`
- Test: `tests/Gleanvolt.Core.Tests/GridExportPriceRuleTests.cs`

**Interfaces — Produces:**
```csharp
public enum GridExportController { Inverter, Api, Price }
public enum GridExportReason { Released, ApiCommand, KeptAsLastSet, PriceAtOrAboveMinimum, PriceBelowMinimum, NoPrice, InverterAtZero, MayStillBeOff }
public sealed record GridExportDecision(bool ExportOn, GridExportReason Reason);

public sealed record GridExportStatus(
    bool Enabled, bool Supported, bool DryRun, bool PriceFeedConfigured,
    GridExportController Controller, bool? ExportOn, GridExportReason Reason,
    decimal? PricePerKwh, decimal MinimumPricePerKwh, string Currency,
    DateTimeOffset? Since, string? LastWriteError, DateTimeOffset Timestamp);

public sealed class GridExportStatusHolder { GridExportStatus? Current; event Action<GridExportStatus>? Updated; void Set(GridExportStatus); }  // as ChargeControlStatusHolder

public static class GridExportPriceRule
{
    public static GridExportDecision Decide(IReadOnlyList<ExportPrice> slots, DateTimeOffset now, decimal minimumPerKwh, string siteCurrency);
}

public enum GridExportCommandResult { Accepted, RefusedPriceControl, RefusedNotAvailable, RefusedInverterAtZero, RefusedNoPriceFeed }
public interface IGridExportSettings
{
    GridExportController Controller { get; }
    decimal MinimumPricePerKwh { get; }
    bool? ApiCommand { get; }                 // null under Api = keep as last set
    GridExportCommandResult SetPriceControl(bool on, string source);
    GridExportCommandResult SetMinimum(decimal perKwh, string source);
    GridExportCommandResult Command(bool exportOn, string source);
    GridExportCommandResult Release(string source);
}
```

- [ ] **Step 1: Write the failing tests** in `GridExportPriceRuleTests`:
  - `At_the_minimum_export_is_on`: slot 0.50 CZK, min 0.50 → `(true, PriceAtOrAboveMinimum)`.
  - `Below_the_minimum_export_is_off`: −0.20 vs 0 → `(false, PriceBelowMinimum)`.
  - `A_negative_minimum_allows_a_less_negative_price`: −0.10 vs −0.50 → on.
  - `Slot_end_is_exclusive_and_a_gap_is_no_price`: slots 13:45–14:00 (−1) and 14:15–14:30 (5); at 14:00 → `(false, NoPrice)`; at 14:15 → on.
  - `No_slots_is_no_price`.
  - `A_slot_in_another_currency_is_no_price`: slot EUR, site CZK → `(false, NoPrice)`; currency comparison case-insensitive.
- [ ] **Step 2:** `dotnet test tests/Gleanvolt.Core.Tests --filter FullyQualifiedName~GridExportPriceRule` → FAIL (types missing).
- [ ] **Step 3:** Implement the types above. `Decide` picks the slot with `Start <= now < End`.
- [ ] **Step 4:** Same command → PASS.
- [ ] **Step 5:** Commit: `Core: grid export price rule, status and settings seam`.

---

### Task 2: Inverter capability and SolaX export control

**Files:**
- Modify: `src/Gleanvolt.Devices.Abstractions/IInverterDriver.cs` (capability flag, property)
- Create: `src/Gleanvolt.Devices.Abstractions/IExportControl.cs`
- Modify: `src/Gleanvolt.Devices.Abstractions/IInverterDriverFactory.cs` (`InverterDriverOptions`)
- Create: `src/Gleanvolt.Devices.Solax/SolaxExportControl.cs`
- Modify: `src/Gleanvolt.Devices.Solax/InverterRegisterMap.cs` (two addresses from Task 0), `SolaxInverterDriver.cs`, the SolaX factory's snapshot spec (include the read register)
- Modify: `src/Gleanvolt.Devices.Huawei/HuaweiSun2000Driver.cs` (`HasExportControl: false`, `ExportControl => null` for now)
- Modify: `tests/Gleanvolt.Devices.Testing/InverterDriverConformanceTests.cs` (flag ⇔ property)
- Test: `tests/Gleanvolt.Devices.Solax.Tests/SolaxExportControlTests.cs`

**Interfaces — Produces:**
```csharp
// InverterCapabilities gains a third positional parameter with a default:
public sealed record InverterCapabilities(bool HasBatteryHold, bool HasPhaseOutput, bool HasExportControl = false);
// IInverterDriver:
IExportControl? ExportControl => null;   // default interface member, present iff HasExportControl

public enum ExportTarget { Unchanged, On, Off, Original }
public sealed record ExportControlState(bool? ExportOn, bool Wrote, bool InverterAtZero, string? Error);
public interface IExportControl
{
    bool HoldsOriginal { get; }   // an original is stored, i.e. Gleanvolt has changed the setting
    Task<ExportControlState> ApplyAsync(ExportTarget target, DateTimeOffset now, CancellationToken cancellationToken = default);
}
// InverterDriverOptions gains:
public bool ExportDryRun { get; init; } = true;
public TimeSpan ExportOffSpacing { get; init; } = TimeSpan.FromMinutes(1);
```

`SolaxExportControl` behaviour (state key `solax:exportLimitOriginal`, via `IDriverStateStore`):
- reads the limit each call; `ExportOn` = reading > 0.
- `Off`: if reading > 0 and nothing stored → store reading, then write 0. Store failure → no write, `Error` set. Not within `ExportOffSpacing` of the last write.
- `On`: stored original → write it if the reading differs. Nothing stored and reading > 0 → no write. Nothing stored and reading 0 → no write, `InverterAtZero = true`.
- While on, a reading > 0 that differs from the stored original replaces it (logged).
- `Original`: stored → write it back, forget it. Nothing stored → nothing.
- `Unchanged`: read only; also adopts a changed non-zero cap as above.
- `ExportDryRun`: logs the write it would make, writes nothing, reports the would-be state.
- Write failures are caught into `Error`, not thrown.

- [ ] **Step 1: Write the failing tests** (`ReplayModbusClient` with a `Holding` dump, `InMemoryDriverStateStore`, `AssertWrites` as in `HuaweiBatteryHoldTests`):
  - `Off_stores_the_original_before_writing_zero` → state `"5000"`, writes `[0x0042: 0]`.
  - `On_writes_the_stored_original_back`.
  - `A_steady_state_writes_nothing` (two `Off` calls → one write).
  - `On_with_the_inverter_at_zero_and_nothing_stored_is_refused` → `InverterAtZero`, no writes.
  - `Restart_while_off_keeps_the_stored_original`: register 0, stored `"5000"`, `Off` → no write, stored still `"5000"`; then `On` → writes 5000.
  - `A_changed_cap_while_on_becomes_the_original`: stored 5000, reads 4000, `Unchanged` → stored `"4000"`, no write.
  - `Original_writes_back_and_forgets`.
  - `Turning_off_again_is_spaced_but_on_never_is`.
  - `Dry_run_writes_nothing`.
  - `A_store_that_fails_means_no_write`.
  - `A_failed_write_is_an_error_not_an_exception`.
- [ ] **Step 2:** `dotnet test tests/Gleanvolt.Devices.Solax.Tests --filter FullyQualifiedName~SolaxExportControl` → FAIL.
- [ ] **Step 3:** Implement; wire into `SolaxInverterDriver` (`SolaxCapabilities` gets `HasExportControl: true`; construct with `options.State ?? new InMemoryDriverStateStore()`, `options.ExportDryRun`, `options.ExportOffSpacing`).
- [ ] **Step 4:** `dotnet test tests/Gleanvolt.Devices.Solax.Tests tests/Gleanvolt.Devices.Huawei.Tests tests/Gleanvolt.Devices.Tests` → PASS (conformance included).
- [ ] **Step 5:** Commit: `SolaX: export control on the export-limit register`.

---

### Task 3: Hosting — options and persisted controller state

**Files:**
- Create: `src/Gleanvolt.Hosting/Configuration/GridExportOptions.cs`
- Create: `src/Gleanvolt.Hosting/GridExport/GridExportSettings.cs`
- Modify: `src/Gleanvolt.Hosting/Resume/ChargeSettingsFile.cs` (`SavedChargeSettings` gains `GridExportController?`, `GridExportMinimumPricePerKwh?`, `GridExportApiCommand?`)
- Test: `tests/Gleanvolt.Hosting.Tests/GridExportSettingsTests.cs`

**Interfaces:**
- Consumes: `IGridExportSettings`, `GridExportController`, `GridExportCommandResult` (Task 1); `IExternalProviders.Find(kind)`.
- Produces: `GridExportOptions { const SectionName = "GridExport"; bool Enabled; bool DryRun = true; }`; `GridExportSettings : IGridExportSettings` with ctor `(IOptions<GridExportOptions>, IExternalProviders, ILogger<GridExportSettings>, ChargeSettingsFile? file = null)` and an internal `bool InverterAtZero { set; }` the coordinator updates.

Transitions (each persisted via `file.Update`, each logged with `source`):
- `SetPriceControl(true)`: refused `RefusedNoPriceFeed` without an export-price provider (`IExternalProviders.Find(ExportPriceContract.Kind)` null), `RefusedInverterAtZero` when the coordinator last saw the inverter at zero with nothing stored; else `Controller = Price`, `ApiCommand = null`. Default minimum 0 when never set.
- `SetPriceControl(false)`: `Price → Api`, `ApiCommand = null` (keep as last set).
- `Command(on)`: `Price` → `RefusedPriceControl`; `!Enabled` → `RefusedNotAvailable`; else `Controller = Api`, `ApiCommand = on`.
- `Release`: `Price` → `RefusedPriceControl`; else `Controller = Inverter`, `ApiCommand = null`.
- `SetMinimum`: always accepted.

- [ ] **Step 1: Write the failing tests:** `Defaults_to_inverter_with_minimum_zero`; `Api_commands_are_refused_under_price_control`; `Price_control_takes_over_and_drops_the_api_command`; `Switching_price_control_off_keeps_export_as_last_set` (`Controller == Api`, `ApiCommand == null`); `Release_hands_back_to_the_inverter`; `Price_control_needs_an_export_price_feed`; `Settings_survive_a_restart` (new instance on the same `ChargeSettingsFile` path).
- [ ] **Step 2:** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Hosting.Tests --filter FullyQualifiedName~GridExportSettings` → FAIL.
- [ ] **Step 3:** Implement (thread-safe with a `Lock` like `SolarGridSettings`).
- [ ] **Step 4:** Same command → PASS.
- [ ] **Step 5:** Commit: `Hosting: grid export options and controller state`.

---

### Task 4: Coordinator, poll loop and write permission

**Files:**
- Create: `src/Gleanvolt.Hosting/GridExport/GridExportCoordinator.cs`
- Modify: `src/Gleanvolt.Hosting/PollingService.cs` (optional ctor param `GridExportCoordinator? gridExport = null`; call after `ApplyBatteryHoldAsync`)
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs` (bind options; registrations; `WriteProof` writability per Global Constraints; `ExportDryRun = gridExport.DryRun` into `InverterDriverOptions`; update the "only thing that ever writes" comment)
- Modify: `src/Gleanvolt.Hosting/Configuration/BatteryHoldOptions.cs` (doc comment: no longer the only writer)
- Modify: `.env.example` (`GridExport__Enabled`, `GridExport__DryRun`, commented)
- Test: `tests/Gleanvolt.Hosting.Tests/GridExportCoordinatorTests.cs`, plus one registration test in the existing hosting registration tests

**Interfaces:**
- Consumes: Tasks 1–3; `IExportPriceStore.GetSlotsAsync`, `ITariffEditor.Currency`, `IInverterDriver.ExportControl`.
- Produces: `GridExportCoordinator.ApplyAsync(DateTimeOffset now, CancellationToken) : Task<GridExportStatus>`; sets `GridExportStatusHolder`.

Per call: `!Enabled || ExportControl is null` → no write; status `Supported`/`Enabled` false and, if `HoldsOriginal`, reason `MayStillBeOff`. `Inverter` → `ExportTarget.Original` (no-op when nothing stored), reason `Released`. `Api` → `On`/`Off` from `ApiCommand`, or `Unchanged` (`KeptAsLastSet`) when null. `Price` → slots for `[now, now + 1 min)`, `GridExportPriceRule.Decide`; a throwing store → `NoPrice`. `Since` = when `ExportOn` last changed. Coordinator exceptions are caught in `PollingService` and logged; the loop continues.

- [ ] **Step 1: Write the failing tests** (fake `IExportControl` recording targets; fake price store):
  - `Price_below_minimum_turns_export_off` / `at_minimum_turns_it_on`.
  - `No_price_turns_export_off_and_says_why` → target `Off`, reason `NoPrice`.
  - `A_failing_price_store_is_no_price`.
  - `A_failed_write_is_reported_and_retried_next_poll` → `LastWriteError` set, second call targets `Off` again.
  - `Api_with_no_command_leaves_export_unchanged`.
  - `Inverter_controller_restores_the_original`.
  - `Disabled_with_a_stored_original_warns_export_may_be_off` → no `ApplyAsync`, reason `MayStillBeOff`.
  - Registration: `Inverter_client_is_writable_for_grid_export_alone` (hold disabled, GridExport enabled, not dry-run → not `ReadOnlyModbusClient`), and read-only when both disabled.
- [ ] **Step 2:** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Hosting.Tests --filter "FullyQualifiedName~GridExport|FullyQualifiedName~Registration"` → FAIL.
- [ ] **Step 3:** Implement and wire.
- [ ] **Step 4:** Same command, then the full `tests/Gleanvolt.Hosting.Tests` → PASS.
- [ ] **Step 5:** Commit: `Grid export applied in the poll loop; its own write switch`.

---

### Task 5: REST API

**Files:**
- Create: `src/Gleanvolt.Api/Endpoints/GridExportEndpoints.cs`, `src/Gleanvolt.Api/Contracts/GridExportContracts.cs`
- Modify: `src/Gleanvolt.Api/GleanvoltApi.cs` (`group.MapGridExport()`), `src/Gleanvolt.Api/Endpoints/ApiResults.cs` (`Conflict(string detail)` problem, 409)
- Modify: `tests/Gleanvolt.Api.Tests/ApiTestHost.cs` (fake `IGridExportSettings`, `GridExportStatusHolder`), `tests/Gleanvolt.Api.Tests/OpenApiContract.json`
- Modify: `docs/HTTP_API.md`
- Test: `tests/Gleanvolt.Api.Tests/GridExportEndpointTests.cs`

**Endpoints** (`.WithName/.WithSummary/.WithDescription` as elsewhere; enums as camel-case strings):
- `GET /grid-export` → `GridExportResponse` (all `GridExportStatus` fields); 200 always; before the first poll → `ApiResults.NotPolled()`.
- `PUT /grid-export/settings` body `GridExportSettingsRequest(bool? PriceControl, decimal? MinimumPricePerKwh)` → 200 with status; `RefusedNoPriceFeed` / `RefusedInverterAtZero` → 400.
- `POST /grid-export/on`, `/off`, `/release` → 200; `RefusedPriceControl` → 409 "Export is controlled by price; switch price control off first."; `RefusedNotAvailable` → 400.

- [ ] **Step 1: Write the failing tests:** `Status_reads_controller_reason_and_price`; `On_is_refused_with_409_under_price_control`; `Off_moves_control_to_the_api`; `Settings_switch_price_control_on`; `Price_control_without_a_feed_is_400`; `Release_is_refused_under_price_control`.
- [ ] **Step 2:** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Api.Tests --filter FullyQualifiedName~GridExport` → FAIL.
- [ ] **Step 3:** Implement; regenerate the snapshot with `GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1 dotnet test tests/Gleanvolt.Api.Tests` and read the diff (only the new paths and schemas); document the endpoints in `docs/HTTP_API.md`.
- [ ] **Step 4:** Full `tests/Gleanvolt.Api.Tests` → PASS.
- [ ] **Step 5:** Commit: `API: grid export status, settings and on/off`.

---

### Task 6: Web UI, Settings switch and manual

**Files:**
- Create: `src/Gleanvolt.Web/Components/Pages/GridExport.razor`, `src/Gleanvolt.Web/Resources/GridExportText.resx` + `.cs.resx` (follow the existing `<Area>Text` location)
- Modify: `src/Gleanvolt.Web/Components/Layout/MainLayout.razor` (nav link after Energy, shown when `Status.Enabled && Status.Supported && (Status.PriceFeedConfigured || Controller != Inverter)`), `SharedText` resx pair (`NavGridExport` = "Grid export" / "Export do sítě")
- Modify: `src/Gleanvolt.Web/Components/Pages/Dashboard.razor` + `DashboardText` resx pair (warning for `NoPrice` and `MayStillBeOff`)
- Modify: `src/Gleanvolt.Core/Models/PvSystemSettings.cs` (`PvSystemSettingKeys.GridExportEnabled = "GridExport:Enabled"`, `GridExportDryRun = "GridExport:DryRun"`, in `All`), the PV system editor form's Inverter section (two checkboxes, "applies after a restart" like the other fields)
- Modify: `docs/manual` en + cs pages (new Grid export page, Settings fields, the uninstall warning) and screenshots
- Test: `tests/Gleanvolt.Web.Tests/GridExportPageTests.cs`

Page content, live via `GridExportStatusHolder.Updated` (interactive, no static SSR), per the spec mock:
- status line: on/off, reason as a sentence with price, minimum and currency, since when; dry-run line when `DryRun`; `LastWriteError` when set.
- "Control export by price" checkbox (disabled with a reason when no feed) and minimum price input → `IGridExportSettings`.
- "Controlled by" (price / API client / the inverter) and "Hand back to the inverter" button (hidden under `Price`), with "Gleanvolt does not restore it when it stops."

Exact English copy for the two warnings (Czech equivalent in `.cs.resx`):
- `NoPrice`: "No export price for now: export is blocked."
- `MayStillBeOff`: "Grid export control is switched off, and the inverter may still have export off. Switch it back on and hand export back to the inverter."

- [ ] **Step 1: Write the failing tests** (bUnit, as other page tests): `Shows_no_price_warning`; `Price_checkbox_disabled_without_a_feed`; `Hand_back_hidden_under_price_control`; `Saving_the_minimum_calls_settings`; `Dashboard_warns_when_export_may_still_be_off`; `Nav_link_hidden_when_disabled`.
- [ ] **Step 2:** `dotnet test tests/Gleanvolt.Web.Tests --filter FullyQualifiedName~GridExport` → FAIL.
- [ ] **Step 3:** Implement page, nav, banner, Settings fields, resx pairs.
- [ ] **Step 4:** `dotnet test tests/Gleanvolt.Web.Tests -c Release` → PASS (CI tests Release; resx pairs complete).
- [ ] **Step 5:** Update the manual en + cs and screenshots; `cd docs/manual && npm run screenshots:check` → clean.
- [ ] **Step 6:** Commit: `Web: Grid export page, Dashboard warning, Settings switch, manual`.

---

### Task 7: Huawei export control (only if its registers are confirmed)

Gate: the owner has no Huawei; confirm `47415` (active power control mode; "zero power grid connection" value) from Huawei's Modbus interface definition and an existing integration (evcc / huawei-solar). If it cannot be confirmed, skip this task: Huawei keeps `HasExportControl: false`, and a follow-up issue is opened with `gh issue create`.

**Files:** `src/Gleanvolt.Devices.Huawei/HuaweiExportControl.cs`, `HuaweiRegisterMap.cs`, `HuaweiSun2000Driver.cs`; test `tests/Gleanvolt.Devices.Huawei.Tests/HuaweiExportControlTests.cs`.

Same `IExportControl` contract as Task 2; the stored original is the mode register value (key `huawei:activePowerControlModeOriginal`); "off" writes the zero-export mode value; behind an EMMA the EMMA owns export control → `HasExportControl` stays false for that topology (factory capability reported per topology if supported, otherwise false for the family).

- [ ] **Step 1:** Port the Task 2 test list to the mode register → FAIL.
- [ ] **Step 2:** Implement → `dotnet test tests/Gleanvolt.Devices.Huawei.Tests tests/Gleanvolt.Devices.Tests` PASS.
- [ ] **Step 3:** Commit: `Huawei: export control on the active power control mode`.

---

### Task 8: Notes, full verification, PR

**Files:** `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

- [ ] **Step 1:** DECISIONS.md: fail-closed on no price; no restore on shutdown; separate write switch; "on" writes the original only.
- [ ] **Step 2:** IMPLEMENTATION_LOG.md: entry at the top (implementation, Modbus quirks from Task 0, files changed).
- [ ] **Step 3:** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release` → all projects pass; `npm run screenshots:check` clean.
- [ ] **Step 4:** Commit, push the branch, `gh pr create` against `main` with a body built from the log entry (architecture decisions, not only files), ending with the attribution line.
- [ ] **Step 5:** After merge, on the Pi (local build, not a release; ask the owner before the deploy): enable with `GridExport:DryRun=true` first, watch a price crossing in the logs, then dry run off. Check whether SolarGrid still raises the car's current while export is off (spec's verification list).
