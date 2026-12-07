# Grid Export: One Switch, the API Is the Tab — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** "Enable export control" is price control; the maximum export power is editable (tab and API) only while it is off; the controller concept and the API on/off/release commands go.

**Architecture:** Remove `GridExportController`, `ApiCommand`, `Command`, `Release`, `SetPriceControl` from settings, coordinator, API and web. Coordinator: enabled → price decision (On/Off, Maximum for a pending Save while on); disabled → Release if held off, else Maximum for a pending Save, else Unchanged. `SetEnabled(true)` needs a feed; `SetMaximum` refused while enabled.

**Tech Stack:** .NET 10, xUnit, bUnit, minimal APIs, Astro manual.

**Spec:** [docs/superpowers/specs/2026-12-07-grid-export-control-design.md](../specs/2026-12-07-grid-export-control-design.md), section "Revision 2026-12-07 (4)" (overrides earlier revisions where they differ).

## Global Constraints

- Same branch `design/grid-export-control`; no push.
- Dry run stops every write; writes only on change; "off" writes spaced; the driver (SolaxExportControl) behaviour is unchanged.
- `SetMaximum` while enabled → a new `GridExportCommandResult.RefusedWhileEnabled` → HTTP 409; `SetEnabled(true)` without a feed → `RefusedNoPriceFeed` → HTTP 400 (as price control was).
- Every UI string in both resx files; detail in `InfoTip`s; "export" untranslated in Czech; no texts left about API control, hand back or "who controls export".
- Hosting/API tests with `DOTNET_USE_POLLING_FILE_WATCHER=true`; Web tests `-c Release`.

## Review Focus

1. **Untick while off:** enabled, price below minimum, export at 0 → untick → next poll writes the maximum once, then nothing. → `Disable_while_off_writes_the_maximum_once` (keep/adapt).
2. **Save refused while enabled**, tab and API (409), accepted while disabled and written at the next poll (dry run: pending). → `Save_refused_while_enabled`, `Put_maximum_while_enabled_is_409`.
3. **Enable without a feed** refused (tab shows why, API 400); a feed that disappears while enabled → export off (`NoPrice`), as before. → `Enable_needs_a_price_feed`.
4. **Old settings file** with `GridExportController`/`GridExportApiCommand` fields loads without error and ignores them. → `Old_settings_file_loads`.
5. **Removed endpoints** `POST /grid-export/on|off|release` return 404/405, and the OpenAPI snapshot no longer lists them. → `Removed_endpoints_are_gone`.

---

### Task 1: Remove the controller; one switch (whole stack)

**Files:** `src/Gleanvolt.Core/Models/GridExport.cs` (drop `GridExportController`, reasons `Released`→ keep only those still produced; `ApiCommand`, `KeptAsLastSet` go; status loses `Controller`), `src/Gleanvolt.Core/Interfaces/IGridExportSettings.cs`, `src/Gleanvolt.Hosting/GridExport/{GridExportSettings,GridExportCoordinator}.cs`, `src/Gleanvolt.Hosting/Resume/ChargeSettingsFile.cs`, MQTT/HA code if it uses the controller or commands (grep `GridExport` in src), `src/Gleanvolt.Api/{Contracts/GridExportContracts.cs,Endpoints/GridExportEndpoints.cs}`, `OpenApiContract.json`, `docs/HTTP_API.md`, `src/Gleanvolt.Web/Components/Pages/GridExport.razor`, `GridExportWarning.razor`, `Layout/GridExportNavLink.razor` (visibility per spec), `GridExportText`/`DashboardText` resx pairs, all tests and fakes, manual en+cs `using/grid-export.mdx` + screenshots, `docs/DECISIONS.md` (new top record "One switch: export control is price control; the API mirrors the tab"), `docs/IMPLEMENTATION_LOG.md` (top entry in place).

Tab layout: Export control (Enable + ⓘ, Dry run + ⓘ) → status headline (+ dry run / error / warnings) → Minimum export price (+ ⓘ, Save) → Export limit (Maximum export power + ⓘ, Save disabled while enabled with a visible line "Untick Enable export control to change it.", inverter's limit line, dry-run "would set" line, pending line). Tooltips:
- Enable: Gleanvolt switches export by the export price: below the minimum, or with no price for now, it sets the inverter's export limit to 0; at or above it, to the maximum export power. Unticking it stops that; if Gleanvolt has export off then, it sets the limit back to the maximum export power at the next poll. If Gleanvolt is stopped or uninstalled while export is off, the inverter stays at 0: untick this first and wait for the next poll. Needs an export price feed.
- Dry run: Gleanvolt decides and logs, writes nothing to the inverter (Save included); a Save made now is written once dry run is unticked.
- Maximum export power: the inverter's export limit. While export control is off, Save writes it to the inverter at the next poll, like the SolaX app (also via the API); while on, Gleanvolt switches between 0 and this value and it cannot be changed. A change made in the SolaX app shows here. Take care with a limit set by the grid operator.

- [ ] Step 1: failing tests (Review Focus names + page tests `No_price_checkbox_controller_or_hand_back`, `Maximum_disabled_while_enabled`, tooltip texts).
- [ ] Step 2: confirm they fail.
- [ ] Step 3: implement.
- [ ] Step 4: whole solution `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release`; `npm run screenshots` + `screenshots:check` clean.
- [ ] Step 5: commit `Grid export: one switch for price control; the API mirrors the tab`.
