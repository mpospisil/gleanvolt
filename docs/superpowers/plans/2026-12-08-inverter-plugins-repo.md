# Inverter plugins (SolaX, Huawei) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The `solax-inverter` and `huawei-inverter` plugins in a new repo `gleanvolt-inverters`, on a new
`Gleanvolt.Inverters.Hosting` package, with the device pieces shared with the charger plugins through a new
`Gleanvolt.Devices.Hosting`.

**Architecture:** Three parts, one per repository, each its own PR (never stacked). Part A, in Gleanvolt, moves
the device pieces out of `Gleanvolt.Chargers.Hosting` into `Gleanvolt.Devices.Hosting`, adds the register snapshot to
it, adds `Gleanvolt.Inverters.Hosting` (host, `PluginInverter` base, page frame, state store) and an
`InverterPluginHarness` in `Gleanvolt.Providers.Testing`. Part B creates `gleanvolt-inverters`, laid out like
gleanvolt-chargers, and ports the SolaX and Huawei drivers into the two plugins. Each plugin's driver code moves as it
is, behind `PluginInverter`. Part C teaches gleanvolt-plugin-release the `inverter` kind.

**Tech Stack:** .NET 10, ASP.NET Core (Razor components), SignalR provider SDK, `Gleanvolt.Modbus`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-07-inverter-plugins-design.md` (rollout step 4; the device-pieces decision
is under "The plugins").

## Global Constraints

- Every new package is MIT, like the other SDK packages (`GleanvoltMitPackage`, LICENSE and README packed).
- The SDK version is a 1.5.0 preview. Pushing `1.5.0-preview.3` to nuget.org needs the user's explicit yes, and so
  does creating the public `mpospisil/gleanvolt-inverters` repo, any plugin tag and moving gleanvolt-plugin-release's
  `v1`. Until preview.3 is on nuget.org, the plugin repo builds against a locally packed SDK in `artifacts/feed`.
- Charger plugins must keep compiling unchanged with `using Gleanvolt.Chargers;` against SDK 1.5.
- Plugin ids `solax-inverter` (port 8107, section `SolaxInverter`) and `huawei-inverter` (port 8108, section
  `HuaweiInverter`); image `ghcr.io/mpospisil/gleanvolt-plugin-<name>`; kind `inverter`.
- The driver code moves with its behaviour unchanged. Tuning that was Gleanvolt's (hold command duration, retarget
  threshold, export-off spacing) becomes the plugin's own configuration with today's defaults.
- A command with `DryRun` set writes nothing to the inverter.
- Failsafe: SolaX hold ends on the inverter's own timer (stop renewing); Huawei hold is released after 2 minutes
  without a refresh (`GleanvoltWentQuietAsync`) and on the plugin's stop; the SolaX export marker persists in the
  plugin's state file and is handed back by the next contact.
- Huawei is labelled "expected, not verified" on its page and in its README.
- Plugin page text is English and Czech (`Words`), as in the charger plugins.
- Gleanvolt's repo rules: IMPLEMENTATION_LOG entry before each PR, DECISIONS record for the shared device layer.
- The commercial plans stay out of everything public.

## Review Focus

1. A command with `DryRun` arriving at a live plugin (hold and export, both plugins): no Modbus write reaches the
   fake server, and the result says what would have been done.
2. Huawei hold armed, then 2 minutes without a refresh, then the plugin stopped, then restarted after a crash with the
   original still in the state file: the original max discharge power is written back each time it is due, and only once.
3. SolaX export switched off, plugin restarted: `HoldsExportOff` is true in the next reading and the next `Maximum`
   (or `On`) writes the limit back.
4. A wrong or unreachable address: the read throws, the page shows the problem, the plugin keeps running and
   recovers when the address is fixed.
5. gleanvolt-chargers built against the locally packed SDK 1.5 with no source change: it compiles and its tests pass.

---

## Part A — Gleanvolt: the shared device layer and the inverter host (branch `feature/inverter-plugin-hosting`)

### Task 1: `Gleanvolt.Devices.Hosting`, the device pieces moved out of the charger host

**Files:**
- Create: `src/Gleanvolt.Devices.Hosting/` (csproj, LICENSE, README.md, `build/Gleanvolt.Devices.Hosting.targets`,
  `Components/_Imports.razor`, `DeviceText.cs`)
- Move (`git mv`): `src/Gleanvolt.Chargers.Hosting/{DeviceAddress.cs, ModbusDevice.cs, LanScan.cs, DeviceRecorder.cs,
  Components/RecordingSection.razor}` into it
- Modify: `src/Gleanvolt.Chargers.Hosting/{Gleanvolt.Chargers.Hosting.csproj, SharedText.cs,
  build/Gleanvolt.Chargers.Hosting.targets, PluginHost.cs}`; `src/Gleanvolt.Providers.Testing/*.csproj`,
  `FakeModbusServer.cs`; `Gleanvolt.slnx`; `.github/workflows/release.yml` (the three package lists)
- Test: `tests/Gleanvolt.Providers.Tests/DevicesHostingTests.cs`; existing `ChargersHostingTests` stay green unchanged

**Interfaces:**
- Produces: namespace `Gleanvolt.Devices.Hosting` with `DeviceAddress`, `ModbusDevice` (constructor unchanged),
  `NoAddressException`, `LanScan` (`SearchAsync` returns `IReadOnlyList<FoundDevice>`), `FoundDevice(DeviceAddress
  Address, string Description)`, `DeviceRecorder`, `RecordedExchange`, `RecordingHandler`, `RecordingSection`,
  `DeviceText` (the address, search and recording `Words` from `SharedText`, which keeps same-named aliases).
- `NoAddressException` message becomes "There is no address for the device: enter it on the plugin's page."
- `Gleanvolt.Chargers.Hosting.targets` adds `<Using Include="Gleanvolt.Devices.Hosting" />` and
  `<Using Include="Gleanvolt.Devices.Hosting.FoundDevice" Alias="FoundCharger" />`.

- [ ] **Step 1: Write the failing tests** in `DevicesHostingTests.cs`: `A_device_address_parses_as_before`
  (move two cases from ChargersHostingTests' theory, against `Gleanvolt.Devices.Hosting.DeviceAddress`),
  `A_search_result_is_a_found_device` (`LanScan.SearchAsync` against a `FakeModbusServer` on loopback returns a
  `FoundDevice` with that address), `No_address_names_the_device_not_the_charger`.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Providers.Tests -c Release --filter DevicesHostingTests` — Expected: build error, the namespace does not exist.
- [ ] **Step 3: Create the package and move the files** (`git mv`, namespace `Gleanvolt.Devices.Hosting`, rename
  `FoundCharger` → `FoundDevice`). Chargers.Hosting references it; its own code and `PluginFrame` import the namespace.
- [ ] **Step 4: Run** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx -c Release` — Expected: all green, ChargersHostingTests unchanged.
- [ ] **Step 5: Verify Review Focus 5.** `dotnet pack` the SDK projects with `-p:Version=1.5.0-preview.3-local` into
  `~/git/gleanvolt-chargers/artifacts/feed`, set that repo's `GleanvoltSdkVersion` to it **in the working tree only**,
  run `dotnet test Gleanvolt.Chargers.slnx -c Release` there — Expected: compiles with no source change, all green.
  Then `git -C ~/git/gleanvolt-chargers checkout Directory.Build.props` and empty the feed.
- [ ] **Step 6: Commit** "Devices.Hosting: the device pieces a charger plugin shares with any device plugin".

### Task 2: The register snapshot in `Gleanvolt.Devices.Hosting`

**Files:**
- Create: `src/Gleanvolt.Devices.Hosting/{RegisterSnapshotSpec.cs, RegisterSnapshot.cs, RegisterDump.cs,
  Components/SnapshotSection.razor, SnapshotEndpoint.cs}` — copies of `Gleanvolt.Devices.Abstractions`' three files
  (namespace `Gleanvolt.Devices.Hosting`), which stay in Gleanvolt until rollout step 6 removes them
- Test: `tests/Gleanvolt.Providers.Tests/RegisterSnapshotHostingTests.cs`

**Interfaces:**
- Produces: `RegisterSnapshotSpec`, `RegisterSnapshot.TakeAsync(IModbusClient, RegisterSnapshotSpec, CancellationToken)`
  and `RegisterDump` with the same public shape as in Devices.Abstractions; `SnapshotEndpoint.MapSnapshot(this
  WebApplication app, Func<IServiceProvider, (ModbusDevice Device, RegisterSnapshotSpec Spec)> source)` mapping
  `GET /snapshot` to a JSON download `<providerId>-snapshot.json`; `SnapshotSection` (a button linking to it, en+cs).

- [ ] **Step 1: Write the failing tests**: port the cases of `tests/Gleanvolt.Devices.Tests/RegisterSnapshotTests.cs`
  to the new namespace against `FakeModbusServer`; add `The_snapshot_endpoint_downloads_the_dump_as_json`.
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Providers.Tests -c Release --filter RegisterSnapshotHostingTests` — Expected: build error.
- [ ] **Step 3: Copy the three files, add the endpoint and section.**
- [ ] **Step 4: Run** the filter again — Expected: PASS.
- [ ] **Step 5: Commit** "Devices.Hosting: the register snapshot, for a device plugin's page".

### Task 3: `Gleanvolt.Inverters.Hosting`

**Files:**
- Create: `src/Gleanvolt.Inverters.Hosting/` — csproj (MIT, like Chargers.Hosting, references Devices.Hosting,
  Plugins.Hosting, Providers.Client, Modbus), LICENSE, README.md, `build/Gleanvolt.Inverters.Hosting.targets` (usings
  `Gleanvolt.Plugins`, `Gleanvolt.Devices.Hosting`), `PluginHost.cs`, `PluginInverter.cs`, `DeviceStateStore.cs`,
  `InverterText.cs`, `PluginSettingsExtensions.cs`, `Components/{_Imports.razor, PluginFrame.razor}`
- Modify: `Gleanvolt.slnx`, `.github/workflows/release.yml` (package lists)
- Test: `tests/Gleanvolt.Providers.Tests/InvertersHostingTests.cs`

**Interfaces:**
- Consumes: `IInverterSource`, `AddGleanvoltInverterProvider<T>`, `InverterProviderConnection`, `InverterWelcome`
  (from PR #529).
- Produces (namespace `Gleanvolt.Inverters`):
  - `PluginHost.CreateBuilder<TInverter>(string[] args, PluginInfo plugin) where TInverter : PluginInverter` — refuses
    a `PluginInfo` without `DefaultDevicePort`, as the charger's does; registers `DeviceRecorder`, `GleanvoltSession`,
    `TInverter` and `PluginInverter`, a `StatusReporter`, and `DeviceStateStore`. `PluginHost.Build(builder)` maps
    `/recording`, as the charger's does.
  - `abstract class PluginInverter : IInverterSource, IPluginStatus` with `LastReading`, `Status`, `StatusWords`,
    `Changed`, protected `Healthy(Words?)`, `Problem(Words, string code, bool needsOwner)`, `RaiseChanged()`,
    `RaiseDeviceChanged()`; abstract `Features`, `Device`, `ReadAsync`, `SetBatteryHoldAsync`, `SetExportAsync`,
    `GleanvoltWentQuietAsync`; virtual `StopAsync(CancellationToken)` called on host stop (the Huawei release).
  - `GleanvoltSession { InverterWelcome? Welcome }`.
  - `DeviceStateStore` — `string? Get(string key)`, `void Set(string key, string? value)`, on the plugin's data
    directory through `ProviderSecretStore` (file `state-<key>`), so it survives a restart and a container recreate.
  - `PluginSettings.Address` and `PluginSettings.UnitId` extensions (`host`, `unitId`).
  - `PluginFrame` — the Gleanvolt section (connection, token source, dry run from the welcome), the features, the
    device described, the last reading (PV, grid, battery, SOC, read at), and `ChildContent`/`Settings` slots as the
    charger's frame has.

- [ ] **Step 1: Write the failing tests** in `InvertersHostingTests.cs`: `An_inverter_plugin_without_its_devices_port_is_refused_at_start`,
  `The_state_store_survives_a_new_store_on_the_same_directory`, `A_problem_sets_the_status_and_raises_changed`,
  `Stopping_the_host_calls_the_inverters_stop` (a test `PluginInverter` counting `StopAsync`).
- [ ] **Step 2: Run** `dotnet test tests/Gleanvolt.Providers.Tests -c Release --filter InvertersHostingTests` — Expected: build error.
- [ ] **Step 3: Implement** the package, mirroring Chargers.Hosting file by file.
- [ ] **Step 4: Run** the filter — Expected: PASS.
- [ ] **Step 5: Commit** "Inverters.Hosting: write an inverter plugin in a few files".

### Task 4: `InverterPluginHarness` in `Gleanvolt.Providers.Testing`

**Files:**
- Create: `src/Gleanvolt.Providers.Testing/InverterPluginHarness.cs`
- Modify: `src/Gleanvolt.Providers.Testing/Gleanvolt.Providers.Testing.csproj` (reference Inverters.Hosting), README
- Test: `tests/Gleanvolt.Providers.Tests/InverterPluginHarnessTests.cs`

**Interfaces:**
- Produces: `InverterPluginHarness(PluginInfo plugin, IDictionary<string,string?>? configuration = null)` with
  `Settings`, `Recorder`, `Session`, `State` (`DeviceStateStore` in its own temp directory), `Modbus(TimeSpan? interval
  = null)`, `Task<InverterTestHub> ConnectAsync(PluginInverter inverter, bool attaches = true, TimeSpan? quietAfter = null,
  TimeProvider? time = null)`, `Connection`, static `Eventually`, `DisposeAsync` — `PluginHarness`'s shape for the inverter kind.

- [ ] **Step 1: Write the failing test** `A_sample_inverter_attaches_reads_and_obeys_commands_through_the_harness`
  (a tiny `PluginInverter` over `FakeModbusServer`: hello seen by the hub, `ReadAsync` returns its reading, a hold
  command reaches it).
- [ ] **Step 2: Run** `--filter InverterPluginHarnessTests` — Expected: build error.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** "Testing: a harness for inverter plugins".

### Task 5: Docs, notes and the PR

**Files:**
- Modify: `docs/PROVIDERS.md` (writing an inverter plugin; the shared device layer), the READMEs of Chargers.Hosting,
  Devices.Hosting, Inverters.Hosting, Providers.Testing; `docs/DECISIONS.md` (the shared device layer: found, decided,
  accepted); `docs/IMPLEMENTATION_LOG.md`; this plan and the spec land with the PR

- [ ] **Step 1: Full run** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx -c Release` — Expected: all green.
- [ ] **Step 2: Write the docs and notes; commit** "Notes: the shared device layer and the inverter plugin host".
- [ ] **Step 3: Push the branch and `gh pr create`** against main, the body from the log entry.
- [ ] **Step 4: Ask the user** whether to push SDK `1.5.0-preview.3` to nuget.org once the PR is merged. Do not push without the yes.

---

## Part B — the `gleanvolt-inverters` repository (local at `~/git/gleanvolt-inverters`)

### Task 6: The repository skeleton

**Files (new repo, copied from gleanvolt-chargers and adapted):** `LICENSE` (MIT), `README.md`,
`THIRD-PARTY-NOTICES.md`, `Directory.Build.props` (`GleanvoltSdkVersion` `1.5.0-preview.3`), `Directory.Build.targets`,
`NuGet.config` (nuget.org + `artifacts/feed`), `.gitignore`, `plugins.json` (two rows, kind `inverter`, `winget`
false), `docker/Dockerfile`, `.github/workflows/{ci.yml, release.yml, winget.yml}` (matrix of the two plugins),
`Gleanvolt.Inverters.slnx`

- [ ] **Step 1:** `git init` at `~/git/gleanvolt-inverters`, copy and adapt the files; pack the Part A SDK into
  `artifacts/feed` as `1.5.0-preview.3` (local only, git-ignored).
- [ ] **Step 2: Run** `dotnet restore Gleanvolt.Inverters.slnx` once the plugin projects exist (Task 7) — the skeleton is checked there.
- [ ] **Step 3: Commit** "The inverter plugins' repository".

### Task 7: `solax-inverter`

**Files:**
- Create: `solax/src/Gleanvolt.Plugin.SolaxInverter/` — `Program.cs`, csproj (references
  `Gleanvolt.Inverters.Hosting`), `SolaxInverter.cs`, `SolaxSearch.cs`, ported driver files (`SolaxInverterDriver.cs`,
  `BatteryDischargeControl.cs`, `SolaxExportControl.cs`, `InverterRegisterMap.cs`, `InverterRegister.cs`,
  `InverterControlRegister.cs`, `InverterPowerControlMode.cs`, `InverterPowerControlSetType.cs`,
  `PowerControlPayload.cs`, `SolaxModels.cs` from Discovery), `Pages/{Home.razor, AddressSection.razor,
  SearchSection.razor, _Imports.razor}`, `Resources` or `Words` texts, `README.md`
- Create: `solax/tests/Gleanvolt.Plugin.SolaxInverter.Tests/` — `SolaxInverterTests.cs`, `SolaxConformanceTests.cs`
  with the five fixtures and a ported `ReplayModbusClient`, `PageTextTests.cs`
- Create: `solax/Gleanvolt.Plugin.SolaxInverter.slnx`

**Interfaces:**
- `new PluginInfo("solax-inverter", "SolaX inverter", "SolaxInverter", Port: 8107, DefaultDevicePort: 502)`.
- `SolaxInverter : PluginInverter` — `Features` `(HasBatteryHold: true, HasPhaseOutput: true, HasExportControl: true)`;
  `Device` `("solax", <model from the serial number, or "">, "SolaX inverter", host, port, unitId)`, raised again when
  the address is saved; `ReadAsync` maps the driver's reading plus `HoldsExportOff`; `SetBatteryHoldAsync` and
  `SetExportAsync` call the ported controls with the command's `DryRun` (the controls take dry run per call instead of
  at construction); `GleanvoltWentQuietAsync` writes nothing (the hold lapses on the inverter's timer; the export
  marker stays). Settings: `holdCommandDuration`, `holdRetargetThreshold`, `exportOffSpacing` with today's defaults.
- The page has the address section, the search (SolaX inverters by serial number), the snapshot section and the
  recording section.

- [ ] **Step 1: Write the failing tests** in `SolaxInverterTests.cs`: `A_reading_carries_power_soc_and_phases`,
  `A_dry_run_hold_writes_nothing` (Review Focus 1), `A_live_hold_writes_the_power_control_block`,
  `Export_off_writes_zero_and_is_remembered_across_a_restart` (Review Focus 3), `Maximum_writes_the_limit_back`,
  `A_dry_run_export_writes_nothing`, `An_unreachable_inverter_is_a_problem_on_the_page_and_recovers` (Review Focus 4),
  `The_search_recognises_a_solax_inverter_by_its_serial`, `Going_quiet_writes_nothing`; port the conformance tests.
- [ ] **Step 2: Run** `dotnet test solax/Gleanvolt.Plugin.SolaxInverter.slnx -c Release` — Expected: build error.
- [ ] **Step 3: Port the driver files and write `SolaxInverter`, the search and the pages.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** "solax-inverter: the SolaX inverter as a plugin".

### Task 8: `huawei-inverter`

**Files:** as Task 7 under `huawei/`, with `HuaweiInverter.cs`, ported `HuaweiSun2000Driver.cs`,
`HuaweiBatteryHold.cs`, `HuaweiRegisterMap.cs`, the seven fixtures, and the topology setting.

**Interfaces:**
- `new PluginInfo("huawei-inverter", "Huawei SUN2000 inverter", "HuaweiInverter", Port: 8108, DefaultDevicePort: 502)`.
- `HuaweiInverter : PluginInverter` — `Features` `(HasBatteryHold: true, HasPhaseOutput: false, HasExportControl:
  false)`; `Device` `("huawei", <model or "">, "Huawei SUN2000", host, port, unitId)`; setting `topology`
  (`dongle`|`emma`, default `dongle`); `GleanvoltWentQuietAsync` and `StopAsync` release the hold
  (`ReleaseOnShutdownAsync`); the first read after a start reconciles a hold left in the state file, as the driver does today.
  `SetExportAsync` answers with an error "This inverter has no export control." (Gleanvolt never sends it).
- Page and README say "expected, not verified on hardware".

- [ ] **Step 1: Write the failing tests**: `A_reading_decodes_the_sun2000_registers`, `A_dry_run_hold_writes_nothing`,
  `A_live_hold_writes_zero_and_keeps_the_original`, `Two_quiet_minutes_write_the_original_back_once`,
  `Stopping_the_plugin_writes_the_original_back`, `A_hold_left_by_a_crash_is_released_on_the_first_read` (Review Focus 2),
  `Behind_an_emma_the_inverter_reads_through_it`; port the conformance tests (dongle and EMMA).
- [ ] **Step 2: Run** `dotnet test huawei/Gleanvolt.Plugin.HuaweiInverter.slnx -c Release` — Expected: build error.
- [ ] **Step 3: Port and implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** "huawei-inverter: the Huawei SUN2000 as a plugin (expected, not verified)".

### Task 9: Both images and the repository on GitHub

- [ ] **Step 1:** `docker build` each plugin locally (`docker/Dockerfile`, amd64) — Expected: both build.
- [ ] **Step 2:** `dotnet test Gleanvolt.Inverters.slnx -c Release` — Expected: all green.
- [ ] **Step 3: Ask the user** to create the public repo `mpospisil/gleanvolt-inverters` and push `main`. CI there is
  green only once SDK preview.3 is on nuget.org (Task 5, step 4).

---

## Part C — gleanvolt-plugin-release knows the `inverter` kind

### Task 10: The `inverter` kind in the shared release

**Files:** `packaging/build-deb.sh` (`--kind` accepts `inverter`), `install.sh` (rows `solax-inverter` and
`huawei-inverter`, repo `mpospisil/gleanvolt-inverters`, kind `inverter`, ports 8107/8108; the hint for an inverter
names `GLEANVOLT_PLUGINS`), `.github/workflows/ci.yml` (a second-package-of-the-kind check for `inverter`), README,
tests under `tests/`.

- [ ] **Step 1: Write the failing test** in the repo's existing test style: an `inverter` .deb builds, and a second
  one replaces the first.
- [ ] **Step 2: Run** the repo's tests — Expected: FAIL on `--kind must be charger, car or feed`.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5:** Commit on a branch and `gh pr create`. Moving `v1` and the first plugin tags wait for the user's yes.
