# Grid Export Maximum Power Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Export "on" under Gleanvolt's control writes an owner-set maximum export power (default: the inverter's current limit); "off" writes 0.

**Architecture:** The SolaX driver takes the maximum per call and keeps storing the original before its first write. `GridExportSettings` persists the maximum, seeded by the coordinator from what the driver reads. The Grid export tab and the REST API edit it.

**Tech Stack:** .NET 10, xUnit, bUnit, minimal APIs, Astro manual.

**Spec:** [docs/superpowers/specs/2026-12-07-grid-export-control-design.md](../specs/2026-12-07-grid-export-control-design.md), section "Revision 2026-12-07 (2)".

## Global Constraints

- Same branch `design/grid-export-control` (PR #526 open); no push.
- Internally watts (`int`); UI and API in kW (`decimal`). SolaX raw unit is tens of watts: raw = watts / 10, rounded to nearest.
- Range: 100 W .. `Pv:InverterCapacityKw`×1000 when set, else 655 350 W. Out of range → `GridExportCommandResult.RefusedOutOfRange`, HTTP 400.
- Default: null until the first poll that calls the driver; then seeded from the stored original if any, else the reading when > 0. Seeding never overwrites an owner-set value. A 0 reading seeds nothing.
- Hand back writes the stored original (unchanged). `InverterAtZero` behaviour unchanged.
- Every UI string in both resx files; detailed help in an `InfoTip` (as the rest of the page); "export" stays "export" in Czech.
- Hosting/API tests with `DOTNET_USE_POLLING_FILE_WATCHER=true`; Web tests with `-c Release`.

## Review Focus

1. **Gleanvolt's own write is not adopted as the original:** export on at maximum 6 kW over an original 7.5 kW, next poll reads 600 → original stays 750. → Task 1 `Own_maximum_is_not_adopted_as_the_original`.
2. **Maximum changed while on:** 6 → 5 kW, next poll reads 600, writes 500, original stays 750 (also across a restart, via the persisted last-written value). → Task 1 `Changed_maximum_is_written_and_original_kept`, `Last_written_survives_a_restart`.
3. **First write is "on", not "off":** no original stored, reading 750, maximum 600 → 750 stored before 600 is written; hand back writes 750. → Task 1 `Original_stored_before_the_first_on_write`.
4. **Owner value beats the seed:** owner sets 5 kW before the first poll → no seeding over it; restart keeps it. → Task 1 `Seed_does_not_overwrite_the_owner_value`.
5. **Capacity unknown/known:** `Pv:InverterCapacityKw` 15 → 15.1 kW refused; unset → 655.35 kW accepted, 655.36 refused. → Task 1 `Maximum_range_follows_inverter_capacity`.

---

### Task 1: Driver, settings, coordinator

**Files:**
- Modify: `src/Gleanvolt.Devices.Abstractions/IExportControl.cs`: `ApplyAsync(ExportTarget target, bool dryRun, int? maximumWatts, DateTimeOffset now, CancellationToken cancellationToken = default)`; `ExportControlState` gains `int? LimitWatts` (the limit after the call) and `int? OriginalWatts` (the original it holds), added as trailing parameters with defaults null.
- Modify: `src/Gleanvolt.Devices.Solax/SolaxExportControl.cs`: On with `maximumWatts` → desired raw = maximum; null → stored original (as now). Store the original before any first write when none is stored and reading > 0. Persist the last non-zero value written under `solax:exportLimitWritten` (dry run: in memory, like the other simulated state); forget it with the original on hand back. `AdoptChangedCap` ignores readings equal to the last written value or the requested maximum. Update the class doc.
- Modify: all `IExportControl` callers/fakes (Hosting, tests).
- Modify: `src/Gleanvolt.Core/Interfaces/IGridExportSettings.cs`: `int? MaximumExportWatts { get; }`, `GridExportCommandResult SetMaximum(int watts, string source)` (range per Global Constraints). `src/Gleanvolt.Core/Models/GridExport.cs`: `RefusedOutOfRange` in `GridExportCommandResult`; `GridExportStatus` gains `int? MaximumExportWatts` (trailing).
- Modify: `src/Gleanvolt.Hosting/GridExport/GridExportSettings.cs` (+ internal `SeedMaximum(int watts)` that sets only when null, logs, persists), `src/Gleanvolt.Hosting/Resume/ChargeSettingsFile.cs` (`GridExportMaximumWatts?`), `GridExportCoordinator.cs` (pass the maximum when the target is On; seed after the call from `OriginalWatts ?? (LimitWatts > 0 ? LimitWatts : null)`; publish it). Capacity comes from the PV options already bound in Hosting (`PvSystemOptions.InverterCapacityKw`); read it the way other Hosting code does.
- Tests: `tests/Gleanvolt.Devices.Solax.Tests/SolaxExportControlTests.cs`, `tests/Gleanvolt.Hosting.Tests/GridExportSettingsTests.cs`, `GridExportCoordinatorTests.cs` (extend the end-to-end test: maximum 6 kW on, off, on, hand back → 750).

- [ ] Step 1: failing tests named in Review Focus plus `On_writes_the_maximum`, `Off_still_writes_zero`, `Seeded_from_the_original_on_first_poll`, `Null_maximum_restores_the_original` (Solax, the old behaviour), `Set_maximum_persists`.
- [ ] Step 2: run them, confirm they fail.
- [ ] Step 3: implement.
- [ ] Step 4: full Solax, Hosting, Core, Infrastructure, Devices suites + `dotnet build -c Release` pass.
- [ ] Step 5: commit `Grid export: a maximum export power, seeded from the inverter's limit`.

### Task 2: Tab, API, manual, notes

**Files:**
- Modify: `src/Gleanvolt.Web/Components/Pages/GridExport.razor` + `GridExportText` resx pair: in the Price control section, after the minimum, a **Maximum export power** field (`#grid-export-maximum`, number, kW, step 0.1, `#grid-export-save-maximum` Save button), same layout as the minimum, editable while disabled like the minimum. Empty with a placeholder when not yet seeded. `InfoTip` (topic "the maximum export power"): when export is on Gleanvolt sets the inverter's export limit to this; when off, 0; it starts at the inverter's own limit; a limit changed in the SolaX app is overwritten while Gleanvolt controls export; hand back restores the inverter's original. Refusal message for out of range shows the allowed range. Czech: "Maximální výkon exportu".
- Modify: `src/Gleanvolt.Api/Contracts/GridExportContracts.cs` (`GridExportResponse` + `decimal? MaximumExportPowerKw`; request + `decimal? MaximumExportPowerKw = null`), `src/Gleanvolt.Api/Endpoints/GridExportEndpoints.cs` (apply after the minimum, before price control; out of range → 400), API tests, `OpenApiContract.json` (regenerate with `GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1`), `docs/HTTP_API.md`.
- Modify: manual `docs/manual/src/content/docs/{en,cs}/using/grid-export.mdx` (a short "Maximum export power" part) and screenshots (`npm run screenshots`, then `screenshots:check` clean). Screenshot fixture shows 7.5 kW.
- Modify: `docs/HOME_ASSISTANT.md` only if it lists grid export fields (check).
- Notes: `docs/DECISIONS.md` new record at top "The owner sets the export power Gleanvolt switches to" (replaces "On never raises a cap"; consequences); `docs/IMPLEMENTATION_LOG.md` top grid-export entry updated in place.
- Tests: `GridExportPageTests`: `Maximum_can_be_saved`, `Maximum_out_of_range_shows_the_range`, `Maximum_empty_until_seeded`, `Maximum_help_is_in_a_tip`; API: `Settings_set_maximum_export_power`, `Maximum_out_of_range_is_400`.

- [ ] Step 1: failing tests.
- [ ] Step 2: confirm they fail.
- [ ] Step 3: implement.
- [ ] Step 4: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release` (whole solution) and `npm run screenshots:check` pass/clean.
- [ ] Step 5: commit `Grid export tab: maximum export power; API, manual, notes`.
