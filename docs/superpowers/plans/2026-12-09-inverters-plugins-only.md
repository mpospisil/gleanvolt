# Inverters only as plugins — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Gleanvolt reaches the inverter only through an inverter plugin: the wizard and Settings lead to the plugin,
and the built-in SolaX and Huawei drivers, the inverter's Modbus client and the core's device search are gone.

**Architecture:** Rollout steps 3 and 6 of the spec, in one branch and one PR, because the address form they would
otherwise update in step 3 is deleted in step 6. #445 (the charger drivers' removal, DECISIONS 2026-11-24) is the
template throughout: the old settings are ignored with a warning that names the replacing plugin, not refused; the
deploy script runs that plugin for an upgraded `.env`; Gleanvolt opens no connection to the device; Settings shows the
connected plugin and a link to its page.

**Tech Stack:** .NET 10, Blazor Server (interactive), bunit, xUnit, Docker Compose + bash deploy scripts, Astro manual
(en + cs) with Playwright screenshots.

**Spec:** `docs/superpowers/specs/2026-12-07-inverter-plugins-design.md` (sections "Wizard and Settings",
"Rollout" steps 3 and 6, "Gleanvolt side" → "No inverter").

## Global Constraints

- The REST API is unchanged (user, 2026-12-08): `/site` keeps `Inverter` (non-null, empty strings and zeros before any
  plugin has connected) and `InverterDriver`, filled from the plugin's description. `/status` unchanged.
- Gleanvolt runs without an inverter (decision A): no inverter is a setup *requirement*; until a plugin reads, no
  mode starts and a running one is suspended (the existing `InverterAvailabilityMonitor`).
- Gleanvolt never pushes an address, a unit id or a topology to a plugin. It may *show* an old address as help.
- `Pv:Inverter:UnmeteredGridPhase` stays: it describes the grid meter's wiring, and Gleanvolt's estimate uses it.
- Every new UI string in both `<Area>Text.resx` and `<Area>Text.cs.resx`; grid "import/export" and mode names stay
  untranslated in Czech. UI changes update `docs/manual` en + cs and their screenshots; `screenshots:check` before the PR.
- No stacked PRs; IMPLEMENTATION_LOG entry and DECISIONS record before `gh pr create`.
- No plugin tag, NuGet push or release without the user's explicit yes. The compose services point at
  `ghcr.io/mpospisil/gleanvolt-plugin-{solax,huawei}-inverter`, which exist only after a plugin tag.
- Tests: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx -c Release`.
- `Pv:Inverter`'s device keys are **ignored with a warning, not retired** (refused): the spec lists them under
  "retired keys", but #445 settled that an old device setting which can no longer point the controller at the wrong
  device is a warning, and an upgraded `.env` still needs `INVERTER_HOST` for the plugin's container. Planner's call.

## Review Focus

1. **An upgraded 1.4 installation** (`INVERTER_HOST`/`Pv:Inverter:Host`, maybe `Pv:Inverter:Driver=huawei`, no
   inverter plugin): starts — not setup mode — logs one warning naming the plugin that replaces its driver, shows the
   no-inverter banner, starts no mode; `deploy.sh` runs that plugin with the address passed in. (Task 1, Task 6.)
2. **A Huawei battery left held by a 1.4 crash**: `data/inverter-state.json` still holds the original maximum
   discharge power, which the plugin can't see. Startup warns with the value to set back by hand. (Task 1.)
3. **Settings → Installation saved after the upgrade** drops the stale `Pv:Inverter` device keys from
   `pv-system.json` and keeps `UnmeteredGridPhase`. (Task 4.)
4. **`/site` before any plugin, and the wizard with none**: `Inverter` non-null and empty; the wizard's Next works,
   Finish lists the missing plugin as recommended, not required. (Tasks 2, 5.)
5. **The container builds no inverter Modbus client in any mode**, setup mode included. (Task 2.)

---

### Task 1: What replaced the built-in inverter drivers, and the warnings

**Files:**
- Create: `src/Gleanvolt.Core/Configuration/InverterPlugins.cs`
- Create: `src/Gleanvolt.Hosting/Configuration/RemovedInverterSettings.cs`
- Modify: the startup warnings where `RemovedChargerSettings.Warning` is logged (same call site)
- Test: `tests/Gleanvolt.Core.Tests/InverterPluginsTests.cs`, `tests/Gleanvolt.Hosting.Tests/RemovedInverterSettingsTests.cs`

**Interfaces:**
- Produces: `InverterPlugins.All` (`InverterPlugin(Name, Profile, Url)` for `solax-inverter`, `huawei-inverter`, in
  that order), `InverterPlugins.Replacing(string? driverId, string? host) → InverterPlugin?` (empty driver with a host →
  SolaX; `huawei` → Huawei; unknown → null); `RemovedInverterSettings.IsInverterDeviceKey(string key)`,
  `RemovedInverterSettings.Warnings(IConfiguration, string contentRoot) → IReadOnlyList<string>`.
- Mirrors `ChargerPlugins` / `RemovedChargerSettings` exactly in shape.

- [ ] **Step 1: Write the failing tests.**
  - `Replacing("", "192.168.2.10")` is `solax-inverter`; `Replacing("Huawei", null)` is `huawei-inverter`;
    `Replacing("", "")` and `Replacing("x", "h")` are null.
  - `IsInverterDeviceKey`: true for `Pv:Inverter:Driver|Topology|Model|Host|Port|UnitId` (any case), false for
    `Pv:Inverter:UnmeteredGridPhase` and `Pv:InverterCapacityKw`.
  - `Warnings`: none for an empty configuration; for `Pv:Inverter:Host=192.168.2.10` one warning containing
    `"Pv:Inverter is ignored"`, `"solax-inverter"` and `"GLEANVOLT_PLUGINS"`; for `BatteryHold:Duration=00:02:00` one
    naming `holdCommandDuration`, for `BatteryHold:TargetChangeThresholdWatts` one naming `holdRetargetThreshold`, for
    `BatteryHold:StatePath` one saying the plugin keeps its own state.
  - `Warnings` with a `data/inverter-state.json` under the content root holding a Huawei original (the file
    `DriverStateFile` writes today; copy a real one into the test from the Huawei hold's tests) returns a warning
    naming the stored watts and "set the maximum discharge power back"; a file without an original gives none.
- [ ] **Step 2: Run, expect FAIL** (types missing).
- [ ] **Step 3: Implement** both types; log each warning once at startup beside the charger's.
- [ ] **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `Inverters: what replaced the built-in drivers, and the startup warnings`.

### Task 2: The inverter is always a plugin's

**Files:**
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs` (inverter client, drivers, state store, `IInverterDriver`,
  hub/link/monitor/`IDescribedInverter` registration, `PvSystemResolver` call near line 1033, `InverterDriverFactory`)
- Modify: `src/Gleanvolt.Hosting/Inverters/ExternalInverterOptions.cs` (drop `UsePlugin`, `UsePluginIn`),
  `InverterHub.cs` (always mapped), `Configuration/PvSystemResolver.cs`, `Setup/SetupStatusEvaluator.cs`
- Modify: `src/Gleanvolt.Core/...PvSystemRules` and `PvSystemInfo`: no inverter driver, topology, host, port or unit id
  is resolved or required; `PvInverterOptions` keeps only `UnmeteredGridPhase` (the removed properties stay bindable
  only as far as `RemovedInverterSettings` needs to read them from `IConfiguration`, not from the options)
- Delete: `InverterDrivers.cs`, `DriverStateFile.cs`, `Setup/NotConfiguredModbusClient.cs` (if nothing else uses it),
  `Infrastructure/Modbus/WriteGateModbusClient.cs`, `ModbusClientKeys.Inverter`
- Test: `tests/Gleanvolt.Hosting.Tests/` — the existing UsePlugin tests become the default; new tests below

**Interfaces:**
- Consumes: Task 1's `RemovedInverterSettings`.
- Produces: `IInverterDriver` is always `ExternalInverterDriver`; `IInverterAvailability` and `IDescribedInverter`
  always registered; the inverter hub always mapped (setup mode included: the wizard's step pairs it).

- [ ] **Step 1: Write the failing tests.**
  - `The_container_has_no_inverter_modbus_client` (as the charger's #445 test): no keyed `IModbusClient` for the
    inverter, in normal and in setup mode; `IInverterDriver` resolves to `ExternalInverterDriver`.
  - `A_configuration_with_an_inverter_address_starts_and_is_not_setup_mode`: `Pv:Inverter:Host` set, password set →
    `SetupStatus.Usable` true, no required problem from `Pv:Inverter`.
  - `No_inverter_is_recommended_not_required`: a fresh configuration's `SetupStatus` has no inverter entry in
    `MissingRequired`; the wizard's Finish shows "no inverter plugin connected" from Task 5, not from here.
  - `/site` before any plugin: `Inverter` is non-null with empty strings and zeros (keep or adapt the #529 test to run
    without `UsePlugin`).
  - The inverter hub answers in setup mode (a provider connecting with a token is accepted or paired).
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement.** Remove the switch everywhere (`grep -rn UsePlugin src` must show only charger history in
  comments); remove `ExternalInverter:UsePlugin` from tests' configuration; tests that built the built-in driver path
  are deleted, not ported (their behaviour lives in gleanvolt-inverters).
- [ ] **Step 4: Run the whole suite, expect PASS** apart from the projects Task 3 deletes.
- [ ] **Step 5: Commit** `The inverter is always a plugin's: no built-in driver, no inverter client`.

### Task 3: Delete the drivers, the device search and the snapshot

**Files:**
- Delete projects: `src/Gleanvolt.Devices.Solax`, `src/Gleanvolt.Devices.Huawei`, `src/Gleanvolt.Discovery`,
  `src/Gleanvolt.Discovery.Cli`, `tests/Gleanvolt.Devices.Solax.Tests`, `tests/Gleanvolt.Devices.Huawei.Tests`,
  `tests/Gleanvolt.Discovery.Tests`; their entries in `Gleanvolt.slnx`, project references, Dockerfiles'
  `COPY` lines (`DockerfileTests` will say which), `THIRD-PARTY-NOTICES` lines for the moved code
- Delete: `Hosting/Setup/DeviceDiscoveryService.cs`, `Hosting/DeviceSnapshot.cs`, `Core/Interfaces/IDeviceSnapshot.cs`,
  `Web/Components/DeviceDiscoveryPanel.razor`, `Web/Components/DeviceSnapshotPanel.razor`, `PvSystemEditor`'s
  `ProbeAsync`/"Test connection" for the inverter and its texts, the CLI's `discover` command and `CliPlatform.Discover`
- Modify: `Hosting/Cli/GleanvoltCli.cs` setup: the "Inverter" step becomes one line saying the inverter is set up with
  its plugin, with the manual's URL (`setting-up/inverter`); `Devices.Abstractions` keeps only what
  `ExternalInverterDriver`, `EnergyStateReader`, the hold and the export coordinator use (spec: builder's choice) —
  delete `IInverterDriverFactory`, `InverterDriverInfo`, `InverterTopology`, `ModbusDefaults`, `InverterDriverOptions`,
  `IDriverStateStore`, the register snapshot types if nothing in Gleanvolt uses them
- Test: CLI tests for setup's inverter line; `DockerfileTests`; `grep` checks below

- [ ] **Step 1: Write the failing test** `Setup_says_the_inverter_is_set_up_with_its_plugin` (CLI): the setup run
  prints the manual link and asks no inverter address. Run, expect FAIL.
- [ ] **Step 2: Delete and fix the build** until `dotnet build Gleanvolt.slnx -c Release` succeeds with no warnings.
- [ ] **Step 3: Verify nothing is left:** `grep -rniE "Devices\.(Solax|Huawei)|Gleanvolt\.Discovery|DeviceSnapshot|WriteGateModbusClient" src tests deploy --include=*.cs --include=*.razor --include=*.csproj --include=Dockerfile*`
  — Expected: no output (bin/obj excluded).
- [ ] **Step 4: Run the whole suite, expect PASS.**
- [ ] **Step 5: Commit** `Remove the built-in inverter drivers, the device search and the inverter snapshot`.

### Task 4: Settings → Installation shows the inverter plugin

**Files:**
- Create: `src/Gleanvolt.Web/Components/InverterProviderForm.razor` (shape of `ChargerProviderForm.razor`)
- Modify: `Pages/PvSystem.razor` (the form above `<ChargerProviderForm />`, `OfferSnapshot` gone),
  `PvSystemEditorForm.razor` (the Inverter group becomes "Grid meter" with only `UnmeteredGridPhase`; no driver
  drop-down, no topology), `Hosting/Configuration/PvSystemEditor.cs` (a save drops every `IsInverterDeviceKey` key from
  the overrides file, as the charger's #445 save does), `SettingsText(.cs).resx`
- Test: `tests/Gleanvolt.Web.Tests/` bunit tests; `tests/Gleanvolt.Hosting.Tests/PvSystemEditorTests.cs`

**Interfaces:**
- Consumes: `IExternalProviders.Find("inverter")`, `ExternalProviderPanel Kind="inverter"`,
  `ExternalProviderPage Kind="inverter"`; Task 1's `IsInverterDeviceKey`.

- [ ] **Step 1: Write the failing tests.**
  - bunit: with an inverter plugin connected the page shows `#inverter-editor` with the plugin's panel and page link;
    with none it shows the section with "No inverter plugin is connected" and a link to `setting-up/inverter`
    (the inverter, unlike the charger, is always shown: it is what Gleanvolt runs on).
  - bunit: the page has no inverter address, port, unit id, driver or topology field and no snapshot button;
    "Grid meter" shows `UnmeteredGridPhase`.
  - Editor: an overrides file with `Pv:Inverter:Host`, `Pv:Inverter:Driver` and `Pv:Inverter:UnmeteredGridPhase=T`,
    saved with any change → the file keeps `UnmeteredGridPhase` and nothing else under `Pv:Inverter`.
  - Resource test: every new key in both resx files.
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement.** Texts: `Inverter` (existing), `InverterTopic`, `InverterTip1` ("The inverter is read and
  controlled by its plugin; its address and settings are on the plugin's page."), `NoInverterPlugin`,
  `GroupGridMeter` — Czech for each.
- [ ] **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `Settings: the inverter is its plugin's, the grid meter keeps its own setting`.

### Task 5: The wizard's Inverter step connects the plugin

**Files:**
- Modify: `src/Gleanvolt.Web/Components/Pages/Wizard.razor` (Inverter step), `SetupText(.cs).resx`,
  `Hosting/Setup/SetupStatusEvaluator.cs` (a recommended `SetupArea.Inverter` problem while no inverter plugin is
  remembered), `SetupModeBanner.razor` if it names the inverter address
- Test: `tests/Gleanvolt.Web.Tests/WizardTests.cs` (or the existing wizard test file)

**Interfaces:**
- Consumes: `PairingRequestsList`, `ExternalProviderPanel Kind="inverter"`, `IRememberedProviders`, Task 1's
  `InverterPlugins.Replacing` for the help line.

- [ ] **Step 1: Write the failing tests.**
  - The Inverter step shows the intro "Install the plugin for your inverter and start it…", a link to
    `setting-up/inverter`, the pairing requests, and the token under "Connect it by hand" (as Finish shows for the
    charger).
  - With `Pv:Inverter:Host=192.168.2.10` configured (an upgraded install), the step shows "Your inverter was at
    192.168.2.10: enter it on the solax-inverter plugin's page." With `Pv:Inverter:Driver=huawei`, the Huawei plugin.
  - Once a plugin is connected, the step shows its panel (status, last reading, page link) instead of the pairing.
  - Next is enabled with no plugin; Finish lists "No inverter plugin is connected" under recommended with a link back
    to the Inverter step, and `Usable` is not affected.
  - Finish's charger block is unchanged.
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement** with en + cs texts.
- [ ] **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `Wizard: the Inverter step connects the inverter's plugin`.

### Task 6: Deploy runs the inverter plugin

**Files:**
- Modify: `deploy/docker-compose.yml` — services `gleanvolt-plugin-solax-inverter` (profile `solax-inverter`, port
  `${SOLAX_INVERTER_PORT:-8107}`, `SolaxInverter__Host: ${INVERTER_HOST:-}`, data `./plugins/solax-inverter`,
  `mem_limit ${SOLAX_INVERTER_MEM_LIMIT:-160m}`, image tag `${SOLAX_INVERTER_PLUGIN_TAG:-latest}`) and
  `gleanvolt-plugin-huawei-inverter` (profile `huawei-inverter`, port 8108, `HuaweiInverter__Host: ${INVERTER_HOST:-}`,
  `HuaweiInverter__Topology: ${PV_INVERTER_TOPOLOGY:-}`), shaped like `gleanvolt-plugin-solax`; the controller loses
  `Pv__Inverter__Driver/Topology/Model/Host/Port/UnitId` and keeps `Pv__Inverter__UnmeteredGridPhase`
- Modify: `deploy/_lib.sh` — `INVERTER_PLUGINS="solax-inverter huawei-inverter"` in `KNOWN_PLUGINS`; at most one
  (refusal text like the charger's); `debs_replacing` knows `gleanvolt-inverter-plugin`; the upgrade: `INVERTER_HOST`
  set and no inverter plugin → run the one for `PV_INVERTER_DRIVER` (`solax-inverter` when unset, `huawei-inverter`
  for `huawei`) and say so, as the charger block does
- Modify: `deploy/.env.example` (INVERTER_HOST now feeds the plugin; `GLEANVOLT_PLUGINS` example lists an inverter
  plugin; the model line goes), `deploy/README.md`
- Test: `bash -n deploy/*.sh`; `shellcheck deploy/*.sh` (if installed); `docker compose -f deploy/docker-compose.yml config -q`
  with `COMPOSE_PROFILES=solax-inverter`; a `DockerfileTests`-style test if one covers compose services

- [ ] **Step 1:** Edit compose and `_lib.sh`; Expected: `docker compose … config -q` exits 0 and lists the service.
- [ ] **Step 2:** Run `bash -n`; Expected: no output. Read the upgrade block aloud against the charger's: same order,
  same messages, the plugin names hyphenated.
- [ ] **Step 3: Commit** `Deploy: run the inverter plugin, and move an upgraded .env onto it`.
- Note: the Pi keeps its hand-started `gleanvolt-plugin-solax-inverter` container and `inverter-plugin-trial.yml`
  until the plugin is tagged (user's yes); a deploy before that must stop the trial container first, or compose's
  service of the same name fails on the container name.

### Task 7: Manual, skills, configuration docs, notes and the PR

**Files:**
- Create: `docs/manual/src/content/docs/{en,cs}/setting-up/inverter.mdx` (shape of `charger.mdx`: install the plugin
  by Docker profile, `.deb` one-liner or zip; pair; its page: address, search, test, snapshot)
- Modify: `setting-up/setup-wizard.mdx`, `partials/{en,cs}/wizard.mdx`, `setting-up/settings.mdx`,
  `setting-up/finding-devices.mdx` (the search is on each plugin's page now), `installation/*.mdx` lines that ask for
  the inverter address, `troubleshooting.mdx`, `glossary.mdx`, en and cs alike; screenshots via `npm run screenshots`
- Modify: `skills/gleanvolt-setup/SKILL.md`, `skills/gleanvolt-install/*.md` (inverter = plugin; checked by the manual build),
  `docs/CONFIGURATION.md` (`Pv:Inverter` device keys ignored, tuning keys moved to the plugin), `docs/HOME_ASSISTANT.md`
  only if an entity changed (none expected)
- Modify: `docs/DECISIONS.md` (record: built-in inverter drivers removed, the same rules as #445, the Huawei crash
  warning), `docs/IMPLEMENTATION_LOG.md`

- [ ] **Step 1:** Write the pages; run `npm run build` in `docs/manual` (it checks links and skills); Expected: pass.
- [ ] **Step 2:** `npm run screenshots` then `npm run screenshots:check`; Expected: pass, changed images committed.
- [ ] **Step 3:** Full suite: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx -c Release`; Expected: all pass.
- [ ] **Step 4:** Notes, commit, push, `gh pr create` with the body from the log entry.
