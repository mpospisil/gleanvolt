# Grid Export Tab Revision Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move grid export setup (enable, dry run) off Settings and onto the Grid export tab, with runtime switches and a runtime inverter write gate.

**Architecture:** `GridExportSettings` gains persisted `Enabled`/`DryRun`, seeded from `GridExport:*` config. A new write-gate Modbus client replaces the startup-time read-only wrapper for the inverter and checks `holdLive || (Enabled && !DryRun)` on every write. Export dry run is passed per `ApplyAsync` call. The web tab and the API expose the two switches; every Settings change from this branch is reverted.

**Tech Stack:** .NET 10, xUnit, bUnit, minimal APIs, Astro manual.

**Spec:** [docs/superpowers/specs/2026-12-07-grid-export-control-design.md](../specs/2026-12-07-grid-export-control-design.md), section "Revision 2026-12-07".

## Global Constraints

- Same branch `design/grid-export-control` (PR #526 is open); no new branch; no push until the controller does it.
- `GridExport:Enabled` default false, `GridExport:DryRun` default true; config only seeds, the persisted value wins after the first change.
- Inverter write allowed iff (`BatteryHold:Enabled && !BatteryHold:DryRun`) || (grid export `Enabled && !DryRun`, read live). A refused write is logged at Warning and not sent (as `ReadOnlyModbusClient` does).
- The battery hold is unchanged. Changes take effect at the next poll; no restart.
- Settings (Installation → Inverter), `PvSystemSettingKeys`, `SettingsText` resx, `site.css` and the manual's settings pages return to their `origin/main` content, except for anything unrelated to grid export (there is none).
- Every UI string in both resx files; "export" stays "export" in Czech.
- Hosting/API tests run with `DOTNET_USE_POLLING_FILE_WATCHER=true`; Web tests with `-c Release`.

## Review Focus

1. **Switching Enabled off while export is off:** the gate closes and nothing can restore. Expect `MayStillBeOff` on the Dashboard, linking to `/grid-export`. → Task R1 test `Disabling_while_off_warns_and_writes_nothing`.
2. **Dry run turned on mid-flight:** the next poll writes nothing to the register or the state store. → Task R1 test `Dry_run_switched_on_at_runtime_stops_writes`.
3. **Battery hold live, grid export off:** hold writes still pass the gate, and export control writes nothing (its own switch). → Task R1 test `Gate_passes_for_the_hold_alone`.
4. **Restart:** persisted Enabled/DryRun win over config seeds. → Task R1 test `Switches_survive_a_restart_and_beat_the_config_seed`.
5. **Tab visibility with export control disabled:** the tab is still listed when a feed is paired, so the owner can enable it. → Task R2 test `Nav_link_shown_with_a_feed_even_when_disabled`.

---

### Task R1: Runtime switches and the write gate

**Files:**
- Modify: `src/Gleanvolt.Core/Interfaces/IGridExportSettings.cs`: add `bool Enabled { get; }`, `bool DryRun { get; }`, `GridExportCommandResult SetEnabled(bool on, string source)`, `GridExportCommandResult SetDryRun(bool on, string source)` (always `Accepted`).
- Modify: `src/Gleanvolt.Hosting/GridExport/GridExportSettings.cs`, `src/Gleanvolt.Hosting/Resume/ChargeSettingsFile.cs` (`SavedChargeSettings` + `GridExportEnabled?`, `GridExportDryRun?`). `Command` uses the runtime `Enabled`. Add `bool WritesLive => Enabled && !DryRun`.
- Create: `src/Gleanvolt.Infrastructure/Modbus/WriteGateModbusClient.cs`, `WriteGateModbusClient(IModbusClient inner, Func<bool> mayWrite, ILogger<WriteGateModbusClient> logger)`. It reads straight through; writes go through when `mayWrite()` is true, and are otherwise logged and dropped like `ReadOnlyModbusClient`; `ForUnit` keeps the gate.
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs`. The inverter client becomes `WriteGate(inner, () => holdLive || settings.WritesLive)`. Drop `ExportDryRun` from `InverterDriverOptions`. Resolve the circular dependency, because the settings need `IExternalProviders` and not the client; if the graph forces it, use a lazy `Func`.
- Modify: `src/Gleanvolt.Devices.Abstractions/IExportControl.cs`. `ApplyAsync(ExportTarget target, bool dryRun, DateTimeOffset now, CancellationToken)`. `src/Gleanvolt.Devices.Abstractions/IInverterDriverFactory.cs`: remove `ExportDryRun`. `src/Gleanvolt.Devices.Solax/SolaxExportControl.cs` + `SolaxInverterDriver.cs`: dry run comes from the call. Switching dry run off between calls drops the in-memory simulated state.
- Modify: `src/Gleanvolt.Hosting/GridExport/GridExportCoordinator.cs`. It uses `settings.Enabled`/`settings.DryRun` instead of `_options`; status and `StartupSummary` likewise.
- Modify: `.env.example` text: the values only seed the first default, and the tab changes them.
- Tests: `tests/Gleanvolt.Infrastructure.Tests/WriteGateModbusClientTests.cs`, `tests/Gleanvolt.Hosting.Tests/GridExportSettingsTests.cs`, `GridExportCoordinatorTests.cs` (including the end-to-end test, now flipping runtime switches), the registration tests in `PvSystemRegistrationTests.cs` (the client is a `WriteGateModbusClient`; refuses with nothing live; passes after `SetEnabled(true)`+`SetDryRun(false)`; passes for the hold alone), `tests/Gleanvolt.Devices.Solax.Tests/SolaxExportControlTests.cs` (dry run per call).

- [ ] **Step 1: Write the failing tests.** Use the names in Review Focus 1–4, plus: `Gate_refuses_with_nothing_live`, `Gate_passes_once_export_is_enabled_and_live`, `Gate_keeps_its_rule_for_another_unit`, `Enabled_and_dry_run_default_from_config`, `Command_refused_while_disabled_at_runtime`, `Dry_run_is_decided_per_call` (Solax).
- [ ] **Step 2:** Run them and confirm they fail: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Infrastructure.Tests tests/Gleanvolt.Devices.Solax.Tests tests/Gleanvolt.Hosting.Tests --filter "FullyQualifiedName~GridExport|FullyQualifiedName~WriteGate|FullyQualifiedName~SolaxExportControl|FullyQualifiedName~Registration"` (one project at a time if the CLI needs it).
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the same command, then the full suites of those projects plus `dotnet build -c Release`, and confirm they pass.
- [ ] **Step 5:** Commit `Grid export: runtime enable and dry run, inverter write gate`.

### Task R2: The tab, the API, and Settings put back

**Files:**
- Revert to `origin/main`: `src/Gleanvolt.Core/Models/PvSystemSettings.cs`, `src/Gleanvolt.Web/Components/PvSystemEditorForm.razor`, `src/Gleanvolt.Web/Resources/SettingsText.resx` + `.cs.resx`, `src/Gleanvolt.Web/wwwroot/css/site.css` (keep any rule the Grid export page itself still uses, moved where the page's styles live), `tests/Gleanvolt.Web.Tests/PvSystemEditorFormTests.cs`, `tests/Gleanvolt.Hosting.Tests/PvSystemEditorTests.cs`, `docs/manual/src/content/docs/{en,cs}/setting-up/settings.mdx`, `docs/manual/src/assets/screenshots/settings-installation.png` (and its fingerprint, via the screenshot run). Use `git checkout origin/main -- <file>`, then fix anything that no longer compiles.
- Modify: `src/Gleanvolt.Web/Components/Layout/GridExportNavLink.razor`. Shown = `Supported && (PriceFeedConfigured || Controller != Inverter)`, with no `Enabled`.
- Modify: `src/Gleanvolt.Web/Components/Pages/GridExport.razor` + `GridExportText` resx pair. At the top, an "Enable export control" checkbox and a "Dry run" checkbox (→ `SetEnabled`/`SetDryRun`), with help text. The Enabled help carries the uninstall/no-restore warning that was in Settings. Below them, the existing controls, which are disabled while not enabled, with a one-line note. Copy, en: "Enable export control" / "Dry run: decide and log, write nothing"; Czech in the same plain style.
- Modify: `src/Gleanvolt.Web/Components/GridExportWarning.razor` (or wherever the link is). The `MayStillBeOff` link goes to `/grid-export`; update the warning text to "…Enable it on the Grid export tab and hand export back to the inverter." (en + cs).
- Modify: `src/Gleanvolt.Api/Contracts/GridExportContracts.cs` (`GridExportSettingsRequest` + `bool? Enabled`, `bool? DryRun`), `src/Gleanvolt.Api/Endpoints/GridExportEndpoints.cs` (apply Enabled, then DryRun, then the minimum, then PriceControl; an empty body is 400), `tests/Gleanvolt.Api.Tests/*`, `OpenApiContract.json` (regenerate), `docs/HTTP_API.md`.
- Modify: `docs/manual/src/content/docs/{en,cs}/using/grid-export.mdx` (setup on the tab, not Settings) and screenshots (`npm run screenshots`, then `npm run screenshots:check` clean).
- Tests: `tests/Gleanvolt.Web.Tests/GridExportPageTests.cs`: `Nav_link_shown_with_a_feed_even_when_disabled`, `Enable_checkbox_calls_settings`, `Dry_run_checkbox_calls_settings`, `Controls_disabled_until_enabled`, `May_still_be_off_links_to_the_tab`. API: `Settings_set_enabled_and_dry_run`.

- [ ] **Step 1: Write the failing tests** named above.
- [ ] **Step 2:** Run them and confirm they fail: `dotnet test tests/Gleanvolt.Web.Tests -c Release --filter FullyQualifiedName~GridExport` and `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Api.Tests --filter FullyQualifiedName~GridExport`.
- [ ] **Step 3:** Revert the Settings files, then implement the tab, warning, API and manual.
- [ ] **Step 4:** Run the full Web (Release), Api and Hosting test projects and `npm run screenshots:check`, and confirm they pass and the check is clean. Confirm `git diff origin/main -- <reverted files>` is empty.
- [ ] **Step 5:** Commit `Grid export: setup on its tab; Settings as before` (the manual may be a second commit).

### Task R3: Notes and verification

- [ ] **Step 1:** `docs/DECISIONS.md`: a new record at the top, "The inverter write permission becomes a runtime gate". Cover what changed from the structural read-only client, why (owner: setup on the tab, no restart), and the consequence accepted (refused at write time, tested both ways; the hold is unchanged).
- [ ] **Step 2:** `docs/IMPLEMENTATION_LOG.md`: update the top grid-export entry in place (Settings → tab, runtime switches, write gate, files, Checked line). Also correct its "Nothing verified on hardware" to say the register write test passed on the owner's inverter and only the real export stop is unverified.
- [ ] **Step 3:** Run `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release` and `cd docs/manual && npm run screenshots:check`, and confirm all pass and the check is clean.
- [ ] **Step 4:** Commit `Notes: grid export setup on its tab, runtime write gate`.
