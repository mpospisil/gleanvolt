# Grid Export: the Box Is the Inverter's Limit — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The Maximum export power box is the inverter's export limit: read from it, written to it by Save (dry run only blocks), switched to 0 and back under control, and written back once when Gleanvolt stops controlling.

**Architecture:** The SolaX driver drops the stored original; it marks when it set 0 and writes a given limit on request. `GridExportSettings` gains a persisted pending Save and adopts non-zero readings. The coordinator reads every poll (also disabled) and decides the one write. The write gate becomes hold-live || export-dry-run-off.

**Tech Stack:** .NET 10, xUnit, bUnit, minimal APIs, Astro manual.

**Spec:** [docs/superpowers/specs/2026-12-07-grid-export-control-design.md](../specs/2026-12-07-grid-export-control-design.md), section "Revision 2026-12-07 (3)" (it overrides revision 2 where they differ).

## Global Constraints

- Same branch `design/grid-export-control`; no push.
- Watts (`int`) inside; kW (`decimal`) in UI/API; SolaX raw = tens of watts.
- Range for Save: 100 W .. `Pv:InverterCapacityKw`×1000 when set, else 655 350 W → `RefusedOutOfRange` / HTTP 400. Adopted readings are not range-checked.
- Dry run is the only thing that stops a Save write; in dry run every write is logged and simulated, never sent, and nothing is persisted in the driver state.
- "Off" writes stay spaced (existing spacing); writes only on change.
- Every UI string in both resx files; detail in `InfoTip`s; "export" untranslated in Czech.
- Hosting/API tests with `DOTNET_USE_POLLING_FILE_WATCHER=true`; Web tests `-c Release`.

## Review Focus

1. **Save while export control is disabled, dry run off:** written at the next poll; with dry run on: logged only, nothing sent. → Task 1 `Save_writes_while_disabled`, `Save_in_dry_run_writes_nothing`.
2. **Save while price control has export off:** nothing written now; the value is written when price turns export on. → Task 1 `Save_while_off_waits_for_on`.
3. **Release:** export off by Gleanvolt, owner unticks Enable (or hands back) → the next poll writes the maximum once, then no more writes; the marker is cleared. → Task 1 `Disable_while_off_writes_the_maximum_once`, `Hand_back_writes_the_maximum`.
4. **SolaX app change adopted, not fought:** not controlling or export on, reading 650 vs maximum 750, no Save pending → maximum becomes 6.5 kW, nothing written. With a Save pending (persisted across a restart) the Save wins. → Task 1 `App_change_is_adopted`, `Pending_save_survives_restart_and_wins`.
5. **Gate:** hold off + export dry run off → writes pass even with export control disabled; export dry run on + hold off → refused. → Task 1 `Gate_follows_export_dry_run`.

---

### Task 1: Driver, gate, settings, coordinator

**Files:**
- Modify: `src/Gleanvolt.Devices.Abstractions/IExportControl.cs`: `ExportTarget` {Unchanged, On, Off, Release}: On = write `maximumWatts` (null → nothing to write → `InverterAtZero` when reading 0, else leave); Off = write 0 (spaced); Release = if the driver holds export off (its marker), write `maximumWatts` and clear the marker; otherwise read only. `bool HoldsOriginal` → `bool HoldsExportOff`. `ExportControlState`: drop `OriginalWatts`; keep `LimitWatts` (after the call). Update docs.
- Modify: `src/Gleanvolt.Devices.Solax/SolaxExportControl.cs`: marker key `solax:exportOff` set (persisted) before writing 0, cleared after a successful non-zero write; legacy `solax:exportLimitOriginal` present counts as the marker and is removed when cleared; drop `WrittenKey`, `AdoptChangedCap` and original storage. Dry run keeps marker/limit in memory as now. Rewrite the class doc.
- Modify: `src/Gleanvolt.Core/Interfaces/IGridExportSettings.cs` + `src/Gleanvolt.Hosting/GridExport/GridExportSettings.cs` + `ChargeSettingsFile.cs`: `SetMaximum` = Save (range check, sets the maximum and a persisted `GridExportMaximumPending` flag; allowed while disabled and under any controller). Internal `AdoptMaximum(int watts)` (only when no Save pending; logs), `ClearPendingMaximum()`. Drop `SeedMaximum` (adoption covers the first reading). `Release`/`SetPriceControl(true)` rules otherwise unchanged; `RefusedInverterAtZero` message now means "set the maximum export power first".
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs`: gate `() => holdLive || !gridExport.Value.DryRun`; remove `WritesLive` if unused.
- Modify: `src/Gleanvolt.Hosting/GridExport/GridExportCoordinator.cs`: every poll calls the driver (also disabled). Target: disabled or controller Inverter → `Release` if the driver holds export off, else `On` when a Save is pending, else `Unchanged`; Price/Api → On/Off as now (Api with no command → Unchanged, but a pending Save while export is on → On). Pass `maximumWatts` always. After the call: Save pending and the limit now equals the maximum (or the target was On and wrote) → `ClearPendingMaximum`; reading > 0, ≠ maximum, no pending → `AdoptMaximum`. `MayStillBeOff` = not controlling and the driver still holds export off after the call. `GridExportStatus` gains `int? InverterLimitWatts` (trailing).
- Tests: `SolaxExportControlTests.cs` (rewrite to the new model), `GridExportSettingsTests.cs`, `GridExportCoordinatorTests.cs` (end-to-end: price on/off at 7.5 kW, Save 6 kW while off then on → 600, disable while off → 600 once), `WriteGateModbusClientTests`/registration tests for the gate, fakes in all test projects. Api/Web only made to compile (Task 2 does them).

- [ ] Step 1: failing tests (Review Focus names + `Off_marks_and_writes_zero`, `On_writes_the_maximum`, `Legacy_original_counts_as_held_off`, `Status_reports_the_inverter_limit_while_disabled`).
- [ ] Step 2: run, confirm they fail.
- [ ] Step 3: implement.
- [ ] Step 4: whole solution `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release` passes.
- [ ] Step 5: commit `Grid export: the maximum is the inverter's limit; Save writes it, dry run only stops it`.

### Task 2: Tab, tooltips, API, manual, notes

**Files:**
- Modify: `src/Gleanvolt.Web/Components/Pages/GridExport.razor` + `GridExportText` resx pair. Move **Maximum export power** into its own section (after Price control, before Who controls export) with its box, **Save**, and a visible state line `#grid-export-inverter-limit` "Inverter's export limit now: {0} kW" (or "not read yet"). The box follows `Settings.MaximumExportWatts` live unless the owner is editing it. Save is enabled while export control is disabled; in dry run the message after Save says it was only logged. Rewrite tooltips to the new model: Enable (what Gleanvolt does; switching it off sets the inverter back to the maximum export power), Dry run (nothing is written, Save included), Maximum (it is the inverter's limit, Save writes it like the SolaX app, Gleanvolt switches between 0 and it, a change in the SolaX app shows here; risk: a grid operator's cap), Who controls export, Hand back (stops Gleanvolt switching export and sets the limit back to the maximum). Drop `NoRestore`, `HandBackHelp` old texts and any "original" wording in Web strings (Dashboard `GridExportMayStillBeOff*` included: now "…still off: untick dry run so Gleanvolt can set it back").
- Modify: API contracts/endpoints/docs: `GridExportResponse` + `inverterLimitKw`; `PUT` `maximumExportPowerKw` docs say it writes to the inverter (dry run excepted); `release` docs say it writes the maximum; `RefusedInverterAtZero` text; `OpenApiContract.json`; `docs/HTTP_API.md`.
- Modify: manual en+cs `using/grid-export.mdx` (new model; remove "original"), screenshots (`screenshots:check` clean; fixture shows 7.5 kW and the limit line).
- Notes: `docs/DECISIONS.md` new top record "The Maximum export power is the inverter's limit" (replaces the stored original and the Enabled write permission for export; consequences: Save writes while disabled, dry run is the only stop; app changes adopted; uninstall while off still leaves 0). `docs/IMPLEMENTATION_LOG.md` top entry updated in place.
- Tests: `GridExportPageTests` (`Maximum_has_its_own_section_and_inverter_line`, `Save_enabled_while_disabled`, `Save_in_dry_run_says_logged_only`, tooltip texts, no "original" text on the page), API (`Response_has_inverter_limit`, `Put_maximum_while_disabled_is_accepted`).

- [ ] Step 1–5 as in Task 1; commit `Grid export tab: the inverter's limit, Save, new tooltips; API, manual, notes`.
