# gleanvolt-tesla Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A new repository, `gleanvolt-tesla`, with a Tesla Wall Connector charger plugin and a Tesla car plugin that
both reach the car over Bluetooth, through TeslaBleHttpProxy or an ESP32 running ESPHome.

**Architecture:** One shared library (`Gleanvolt.Tesla.Link`) defines `ITeslaLink` with two backends (proxy, ESPHome).
The charger plugin reads the Wall Connector's local `/api/1/vitals` and carries out Gleanvolt's commands on the car
through the link; the car plugin reads the car through the same link. Both are ordinary SDK 1.5.0 plugins built,
packaged and released exactly like gleanvolt-inverters'.

**Tech Stack:** .NET 10, `Gleanvolt.Chargers.Hosting` / `Gleanvolt.Cars.Hosting` / `Gleanvolt.Providers.Testing`
1.5.0 from nuget.org, Blazor pages, xUnit, Docker, ESPHome YAML.

**Spec:** [docs/superpowers/specs/2026-12-16-gleanvolt-tesla-design.md](../specs/2026-12-16-gleanvolt-tesla-design.md)
— read it first; this plan argues from it.

## Global Constraints

- Repository `~/git/gleanvolt-tesla`, later `mpospisil/gleanvolt-tesla`: public, MIT, `Directory.Build.props` with
  `GleanvoltSdkVersion` **1.5.0**, `TreatWarningsAsErrors`, net10.0. Scaffolding copied from `~/git/gleanvolt-inverters`
  (its folder-per-plugin layout is what the shared release workflow expects: `<name>/Gleanvolt.Plugin.<Project>.slnx`,
  `<name>/src/Gleanvolt.Plugin.<Project>/`).
- Plugins (`plugins.json`):
  `{ "name": "tesla-wallconnector", "project": "TeslaWallConnector", "section": "TeslaWallConnector", "port": 8112, "kind": "charger", "winget": false }`,
  `{ "name": "tesla", "project": "Tesla", "section": "Tesla", "port": 8113, "kind": "car", "winget": false }`.
- Shared library at `link/src/Gleanvolt.Tesla.Link/`, tests at `link/tests/Gleanvolt.Tesla.Link.Tests/`; both plugin
  solutions include it by `ProjectReference`.
- Proxy pinned **`wimaha/tesla-ble-http-proxy:2.5.0`**. ESPHome component **`yoziru/esphome-tesla-ble`** pinned by commit
  SHA in the YAML, **never copied into the repo** (AGPL-3.0).
- Key role **Charging Manager** on both backends (`role: CHARGING_MANAGER` in the YAML).
- Charger: minimum **5 A**, pause current 0, command budget **9 s**, reading from vitals only (never Bluetooth).
- Car: `PollInterval` **1 min**, `IdlePollInterval` **10 min**; never wakes the car; while asleep `FetchAsync` returns null.
- Every user-visible page string in `Resources/PageText.resx` **and** `PageText.cs.resx` (Czech), as the other plugins do.
- Status **Expected** everywhere (READMEs, tables, PRs); test fixtures labelled synthetic.
- **Ask the maintainer before** creating the public GitHub repo, pushing to it, or tagging any release.
- Gleanvolt repo: branch from `origin/main`, `docs/IMPLEMENTATION_LOG.md` entry before `gh pr create`, PR based on main.

## Review Focus

1. **A start on a charging car, a stop on a stopped one.** Tesla answers with a reason (`is_charging`, `complete`,
   `not_charging`) instead of success; that is the desired state, so it must count as done, not as a failed command
   Gleanvolt retries forever. → Task 2 test `Start_on_a_car_already_charging_is_done`, Task 3 equivalent.
2. **The Wall Connector unreachable while the car link works.** No command may go out on stale vitals (the wrong-car
   and no-flow rules both read them). → Task 5 test `A_command_without_fresh_vitals_fails_and_sends_nothing`.
3. **A plugin restart mid-pause.** The remembered pause is gone; a connected, idle car must read `Preparing` with
   `ChargingAllowed` null (Gleanvolt decides again), not `SuspendedEv` (car finished). → Task 5 test
   `After_a_restart_an_idle_connected_car_is_preparing_not_finished`.
4. **Setpoints outside the range.** 3 A is a pause (below 5), 40 A with an owner maximum of 16 is sent as 16. → Task 5
   tests `Three_amps_pauses` and `A_setpoint_above_the_maximum_is_clamped`.
5. **The wrong-car latch across a failed vitals read.** A vitals read that fails must not count as
   `vehicle_connected` going false; only a real false clears the latch. → Task 5 test
   `A_failed_vitals_read_does_not_clear_the_wrong_car_latch`.

---

### Task 1: Repository scaffold and the link contract

**Files:**
- Create in `~/git/gleanvolt-tesla/`: `Directory.Build.props`, `Directory.Build.targets`, `NuGet.config`, `.gitignore`,
  `.dockerignore`, `LICENSE` (MIT), `THIRD-PARTY-NOTICES.md` — copied from gleanvolt-inverters, wording adjusted.
- Create: `plugins.json` (Global Constraints), `Gleanvolt.Tesla.slnx` (all projects, as `Gleanvolt.Inverters.slnx`).
- Create: `link/src/Gleanvolt.Tesla.Link/Gleanvolt.Tesla.Link.csproj` (`Microsoft.NET.Sdk.Razor` from the start, since
  Task 6 adds a shared component; references `Gleanvolt.Plugins.Hosting` `$(GleanvoltSdkVersion)` for
  `PluginSettings`), `ITeslaLink.cs`, `TeslaLinkOptions.cs`, `TeslaLinkFactory.cs`.
- Test: `link/tests/Gleanvolt.Tesla.Link.Tests/TeslaLinkFactoryTests.cs` (csproj like Shelly's tests).
- Create: `link/tests/Shared/FakeTeslaLink.cs` — an `ITeslaLink` with settable `State`, `Asleep`, per-call failures and
  blocking, and `List<string> Calls` (`"Read"`, `"Wake"`, `"StartCharging"`, `"StopCharging"`, `"SetChargingAmps(<n>)"`).
  Not part of any project; the plugin test projects include it with
  `<Compile Include="../../../link/tests/Shared/FakeTeslaLink.cs" />`.

**Interfaces:**
- Produces (namespace `Gleanvolt.Tesla.Link`):
  ```csharp
  public enum TeslaChargingState { Unknown, Disconnected, Stopped, Starting, Charging, Complete }
  public sealed record TeslaChargeState(bool Asleep, double? BatteryPercent = null, int? ChargeLimitPercent = null,
      TeslaChargingState Charging = TeslaChargingState.Unknown, int? ChargeAmps = null, double? RangeKm = null)
  { public bool CableIn => Charging is not (TeslaChargingState.Disconnected or TeslaChargingState.Unknown); }
  public sealed record TeslaLinkCheck(bool Reachable, string? BackendVersion, string? Problem);
  public enum TeslaLinkFailure { NotSetUp, Unreachable, Refused, TimedOut, Rejected }
  public sealed class TeslaLinkException(TeslaLinkFailure failure, string message) : Exception(message)
  { public TeslaLinkFailure Failure { get; } = failure; }
  public interface ITeslaLink
  {
      Task<TeslaChargeState> ReadAsync(CancellationToken ct);     // never wakes; Asleep=true and the rest null when asleep
      Task WakeAsync(CancellationToken ct);
      Task StartChargingAsync(CancellationToken ct);              // "already charging/complete" is success
      Task StopChargingAsync(CancellationToken ct);               // "not charging" is success
      Task SetChargingAmpsAsync(int amps, CancellationToken ct);
      Task<TeslaLinkCheck> CheckAsync(CancellationToken ct);
  }
  public enum TeslaBackend { None, Proxy, EspHome }
  public sealed record TeslaLinkOptions(TeslaBackend Backend, Uri? ProxyUrl, string? Vin, Uri? EspHomeUrl,
      string? EspHomeUser, string? EspHomePassword);
  public sealed class TeslaLinkFactory  // reads TeslaLinkOptions from PluginSettings under the plugin's section
  { public TeslaLinkFactory(PluginSettings settings, IHttpClientFactory http, string section, TimeProvider time);
    public TeslaLinkOptions Options { get; }
    public ITeslaLink Create(); }
  ```
  Settings keys under the section: `Backend` (`proxy` | `esphome`), `ProxyUrl`, `Vin`, `EspHomeUrl`, `EspHomeUser`;
  `EspHomePassword` through the SDK's secret store, as Shelly's password. HTTP client names: `"tesla-proxy"`,
  `"tesla-esphome"`.

- [ ] **Step 1: Scaffold the repo** (`git init`, files above, an empty `link` solution entry) and run `dotnet build Gleanvolt.Tesla.slnx` — expected: build succeeds.
- [ ] **Step 2: Write the failing tests** in `TeslaLinkFactoryTests`:
  - `No_backend_chosen_gives_a_link_that_fails_NotSetUp`: `Create().ReadAsync` throws `TeslaLinkException` with `Failure == NotSetUp`.
  - `Proxy_without_a_VIN_is_NotSetUp`: `Backend=proxy`, `ProxyUrl` set, `Vin` empty → `NotSetUp`.
  - `Proxy_backend_is_chosen_by_the_setting` / `EspHome_backend_is_chosen_by_the_setting`: `Create()` is the right type (`ProxyLink` / `EspHomeLink`, stubs for now).
- [ ] **Step 3: Run** `dotnet test link/tests/Gleanvolt.Tesla.Link.Tests` — expected: FAIL (types missing).
- [ ] **Step 4: Implement** the contract types, `TeslaLinkOptions`, `TeslaLinkFactory` and stub `ProxyLink`/`EspHomeLink` (throwing `NotImplementedException` except where the tests need `NotSetUp`).
- [ ] **Step 5: Run the tests** — expected: PASS.
- [ ] **Step 6: Commit** `git commit -m "Scaffold gleanvolt-tesla and the car link contract"`.

---

### Task 2: The TeslaBleHttpProxy backend

**Files:**
- Create: `link/src/Gleanvolt.Tesla.Link/ProxyLink.cs`
- Test: `link/tests/Gleanvolt.Tesla.Link.Tests/ProxyLinkTests.cs`, `FakeProxy.cs` (an `HttpMessageHandler` recording requests and answering from canned JSON labelled synthetic, shaped as the proxy 2.5.0 README describes).

**Interfaces:**
- Consumes: Task 1's `ITeslaLink`, `TeslaLinkOptions`, `TeslaLinkException`.
- Produces: `internal sealed class ProxyLink(HttpClient http, TeslaLinkOptions options) : ITeslaLink`.

Requests (exact, VIN from options):
- Read: `GET /api/1/vehicles/{VIN}/body_controller_state`; if `vehicleSleepStatus` is `VEHICLE_SLEEP_STATUS_ASLEEP` → `new TeslaChargeState(Asleep: true)` and **no** further request. Else `GET /api/1/vehicles/{VIN}/vehicle_data?endpoints=charge_state` (never `wakeup=true`); map `response.response.charge_state`: `battery_level`, `charge_limit_soc`, `charging_state` (`Disconnected|Stopped|Starting|Charging|Complete|NoPower`→`Stopped`, else `Unknown`), `charge_amps`, `battery_range` (miles → km).
- `WakeAsync`: `POST .../command/wake_up?wait=true`. `StartChargingAsync`: `POST .../command/charge_start?wait=true`. `StopChargingAsync`: `.../charge_stop?wait=true`. `SetChargingAmpsAsync(n)`: `.../set_charging_amps?wait=true`, body `{"charging_amps":"<n>"}` (string).
- Errors: connection refused / DNS → `Unreachable`; HTTP 503 or `result:false` → `Rejected` with the proxy's `reason`, **except** reasons `is_charging`, `complete` (start) and `not_charging` (stop), which are success; `TaskCanceledException` from the caller's token → `TimedOut`.
- `CheckAsync`: `GET /api/proxy/1/version` → `Reachable`, `BackendVersion`.

- [ ] **Step 1: Write the failing tests** in `ProxyLinkTests`:
  - `Read_of_an_asleep_car_asks_only_the_body_controller` — `FakeProxy.Requests` has exactly one, `.../body_controller_state`; result `Asleep == true`.
  - `Read_of_an_awake_car_maps_charge_state` — canned `battery_level=62, charge_limit_soc=80, charging_state="Charging", charge_amps=11, battery_range=150` → `(false, 62, 80, Charging, 11, 241.4)` (range to 1 decimal).
  - `Read_never_asks_to_wake` — no request URL contains `wakeup`.
  - `Set_amps_posts_a_string_value_and_waits` — URL ends `set_charging_amps?wait=true`, body `{"charging_amps":"8"}`.
  - `Start_on_a_car_already_charging_is_done` — 503 with reason `is_charging` → no exception; same for stop with `not_charging`.
  - `A_refused_command_is_Rejected_with_the_reason` — 503 reason `vehicle unavailable` → `TeslaLinkException(Rejected)`, message contains the reason.
  - `An_unreachable_proxy_is_Unreachable`.
- [ ] **Step 2: Run** `dotnet test link/tests/Gleanvolt.Tesla.Link.Tests --filter ProxyLink` — expected: FAIL.
- [ ] **Step 3: Implement** `ProxyLink` per the request list above.
- [ ] **Step 4: Run** — expected: PASS.
- [ ] **Step 5: Commit** `git commit -m "Link: the TeslaBleHttpProxy backend"`.

---

### Task 3: The ESPHome backend and the ESP32 YAML

**Files:**
- Create: `link/src/Gleanvolt.Tesla.Link/EspHomeLink.cs`, `EspHomeEntities.cs`
- Create: `esphome/tesla-ble-gleanvolt.yaml`, `esphome/secrets.example.yaml`, `esphome/README.md`
- Test: `link/tests/Gleanvolt.Tesla.Link.Tests/EspHomeLinkTests.cs`, `FakeEspHome.cs`

**Interfaces:**
- Consumes: Task 1's contract.
- Produces: `internal sealed class EspHomeLink(HttpClient http, TeslaLinkOptions options, TimeProvider time) : ITeslaLink`;
  `internal static class EspHomeEntities` — one constant per entity the link uses (charger switch, charging-amps
  number, wake button, asleep binary sensor, battery level, charge limit, charging state, charge current, range), plus
  `static string Path(string domain, string entity)` that builds the `web_server` REST path.

Decisions:
- **Before writing code**, read `yoziru/esphome-tesla-ble` at the commit you pin and ESPHome's current `web_server`
  REST documentation. Record in `EspHomeEntities`' doc comment the commit SHA and whether REST paths address entities
  by object id or by name; the YAML gives each entity the name the constants use, so the two never drift.
- YAML: board `esp32dev` (classic ESP32, DevKitC V4), the component's generic ESP32 package, `role: CHARGING_MANAGER`,
  `web_server:` with `auth:` user/password from secrets, `external_components` with `ref: <SHA>`; secrets for Wi-Fi,
  VIN, the car's BLE MAC, the web password. An `esphome: min_version` matching the docs you read.
- Read: asleep sensor on → `Asleep: true`, nothing else read. Otherwise GET each sensor (`/sensor/<..>`, JSON
  `value`), charging state mapped by its text onto `TeslaChargingState`.
- Commands: `POST <switch>/turn_on|turn_off`, `POST <number>/set?value=<n>`, `POST <button>/press` (wake). **Confirm by
  read-back**: poll the entity every 500 ms until it shows the new value; caller's token expiry → `TimedOut`.
  Start when the switch already reads on, stop when it reads off: success without a POST.
- HTTP 401 → `Refused` ("the ESP32's web password"); connect failure → `Unreachable`.
- `CheckAsync`: GET `/` (or the version entity if the component has one) → `Reachable`.

- [ ] **Step 1: Write the failing tests** in `EspHomeLinkTests`:
  - `Asleep_reads_only_the_asleep_sensor`.
  - `Awake_read_maps_every_sensor` — canned values → expected `TeslaChargeState`.
  - `Set_amps_posts_then_waits_until_the_number_reads_back` — fake answers the old value twice, then 8 → completes after the third GET.
  - `Set_amps_that_never_reads_back_times_out` — token cancelled after 2 s on a `FakeTimeProvider` → `TimedOut`.
  - `Start_when_the_switch_is_already_on_posts_nothing`.
  - `A_wrong_password_is_Refused`.
  - `Paths_match_the_yaml` — every name in `EspHomeEntities` appears as a `name:` in `esphome/tesla-ble-gleanvolt.yaml` (test reads the file).
- [ ] **Step 2: Run** `dotnet test link/tests/Gleanvolt.Tesla.Link.Tests --filter EspHome` — expected: FAIL.
- [ ] **Step 3: Write the YAML and secrets example**; validate with `docker run --rm -v "$PWD/esphome:/config" ghcr.io/esphome/esphome config tesla-ble-gleanvolt.yaml` using the example secrets — expected: "Configuration is valid!".
- [ ] **Step 4: Implement** `EspHomeEntities` and `EspHomeLink`.
- [ ] **Step 5: Run the tests** — expected: PASS.
- [ ] **Step 6: Write `esphome/README.md`**: flash with ESPHome, set secrets, open `http://<esp32>/`, press **Pair BLE key**, tap the key card; the Home Assistant warning (HA can change the amps and fight Gleanvolt); the ESP32 takes one of the car's 3 phone-key slots; classic-ESP32 memory is unverified.
- [ ] **Step 7: Commit** `git commit -m "Link: the ESPHome backend and the ESP32 configuration"`.

---

### Task 4: Reading the Wall Connector

**Files:**
- Create: `tesla-wallconnector/Gleanvolt.Plugin.TeslaWallConnector.slnx` (plugin, its tests, the link and its tests)
- Create: `tesla-wallconnector/src/Gleanvolt.Plugin.TeslaWallConnector/Gleanvolt.Plugin.TeslaWallConnector.csproj` (as Shelly's: `Microsoft.NET.Sdk.Web`, `Gleanvolt.Chargers.Hosting`, `ProjectReference` to the link), `WallConnectorClient.cs`, `WallConnectorVitals.cs`
- Test: `tesla-wallconnector/tests/Gleanvolt.Plugin.TeslaWallConnector.Tests/WallConnectorClientTests.cs`, `FakeWallConnector.cs`

**Interfaces:**
- Produces:
  ```csharp
  public sealed record WallConnectorVitals(bool VehicleConnected, bool ContactorClosed, int? EvseState,
      double VehicleCurrentA, IReadOnlyList<(double CurrentA, double VoltageV)> Phases, double SessionEnergyWh);
  public sealed class WallConnectorClient  // host from PluginSettings key "Host" in section "TeslaWallConnector"
  { public const string HttpClientName = "wall-connector";
    public Task<WallConnectorVitals> GetVitalsAsync(CancellationToken ct); }  // throws WallConnectorException(NoAddress|Unreachable|NotAWallConnector)
  public static class VitalsMath { public static double PowerWatts(WallConnectorVitals v); public static bool Flowing(WallConnectorVitals v); }
  ```
- JSON fields: `vehicle_connected`, `contactor_closed`, `evse_state`, `vehicle_current_a`, `currentA_a`/`currentB_a`/`currentC_a`, `voltageA_v`/`voltageB_v`/`voltageC_v`, `session_energy_wh`. A phase counts when its voltage > 100 V. `PowerWatts` = Σ I·V over counted phases, never negative. `Flowing` = `ContactorClosed && VehicleCurrentA >= 1.0`.
- HTTP timeout **1.5 s** (the reading must answer within 5 s).

- [ ] **Step 1: Write the failing tests**: `A_three_phase_charge_reads_its_power` (10 A × 230 V × 3 = 6900 W), `A_single_phase_unit_counts_one_phase` (B/C at 0 V), `Flowing_needs_the_contactor_and_a_current`, `A_page_that_is_not_vitals_is_NotAWallConnector`, `No_address_is_NoAddress`.
- [ ] **Step 2: Run** — expected: FAIL.
- [ ] **Step 3: Implement** `WallConnectorVitals`, `VitalsMath`, `WallConnectorClient` (pattern: `ShellyRpcClient`).
- [ ] **Step 4: Run** — expected: PASS.
- [ ] **Step 5: Commit** `git commit -m "Wall Connector: read the vitals"`.

---

### Task 5: The Wall Connector charger — readings and commands

**Files:**
- Create: `tesla-wallconnector/src/Gleanvolt.Plugin.TeslaWallConnector/TeslaWallConnectorCharger.cs`, `TeslaWallConnectorOptions.cs`, `Program.cs`, `Properties/launchSettings.json`
- Test: `tesla-wallconnector/tests/Gleanvolt.Plugin.TeslaWallConnector.Tests/ChargerTests.cs` (uses the shared `FakeTeslaLink` from Task 1)

**Interfaces:**
- Consumes: `ITeslaLink`, `TeslaLinkFactory` (Task 1), `WallConnectorClient`, `VitalsMath` (Task 4), `PluginCharger` (SDK).
- Produces: `public sealed class TeslaWallConnectorCharger : PluginCharger` with
  `public const int MinCurrentAmps = 5;`, `public bool Paused`, `public bool Stopped`, `public bool WrongCarLatched`,
  `public string? LastCommand` (for the page); `Capabilities => new(5, options.MaxCurrentAmps, options.Phases)`.
- `TeslaWallConnectorOptions`: `MaxCurrentAmps` (page-set, default 16), `Phases` (page-set, 1 or 3, default 3),
  `CommandBudget` = 9 s, `RequestTimeout` = 1.5 s.
- `Program.cs`: `new PluginInfo("tesla-wallconnector", "Tesla Wall Connector", "TeslaWallConnector", Port: 8112, DefaultDevicePort: 80)`;
  registers options, `WallConnectorClient`, `TeslaLinkFactory` (section `TeslaWallConnector`), named HTTP clients with `RecordingHandler` as Shelly does.

Behaviour (the spec's "Wall Connector plugin" section, made exact):
- **Read**: vitals only. `vehicle_connected` false → `Available`, and clear `Paused`, `Stopped`, `WrongCarLatched`.
  A false→true edge also clears `Paused`/`Stopped`. `Flowing` while `Paused` or `Stopped` → clear them (the car
  started itself). Status: `Flowing` → `Charging`; connected, not flowing, `Paused || Stopped` → `SuspendedEvse`;
  connected, not flowing, allowed by the plugin and `SessionEnergyWh > 0` → `SuspendedEv`; otherwise `Preparing`.
  `CurrentAmps`: 0 while paused; while flowing and not last set by the plugin this session, `round(VehicleCurrentA)`;
  else the last setpoint. `ChargingAllowed`: the plugin's remembered value (null after a restart).
  `MaxCurrentAmps`: the option. `Mode`: `evse_state` as text. A failed vitals read → `Problem` and throw (as Shelly).
- **Every command** first reads fresh vitals (failure → throw, nothing sent), then runs under a token cancelled after
  `CommandBudget`; `TeslaLinkException` and the timeout surface as the exception message
  ("The car did not answer in time." for `TimedOut`).
- **Stop and pause** (`SetCurrent(<5)`, `SetChargingAllowed(false)`): set `Paused`/`Stopped`; if not `Flowing`, send
  nothing; else `StopChargingAsync`.
- **Start, resume, setpoint** (`SetCurrent(>=5)`, `SetChargingAllowed(true)`): if `WrongCarLatched` → throw
  "Another car is on the Wall Connector; the Tesla is not plugged in." without any link call. Else read the link; if
  `Asleep` → `WakeAsync` then read again. `!CableIn` → set `WrongCarLatched`, throw the same message. Then:
  `SetCurrent(n)`: `SetChargingAmpsAsync(min(n, Max))`, and if it was `Paused` and allowed, `StartChargingAsync`;
  clear `Paused`. `SetChargingAllowed(true)`: `StartChargingAsync` unless `Paused`; clear `Stopped`.
- `Reset()` (address changed) clears everything the class remembers.

- [ ] **Step 1: Write the failing tests** in `ChargerTests` (through `PluginHarness.ConnectAsync`, `ChargerLimits(5, 16, 3, 230)`; fakes for the Wall Connector and the link):
  - `A_charging_car_reads_Charging_with_its_power`.
  - `Pause_while_flowing_stops_the_car_and_reads_SuspendedEvse_at_0_A`.
  - `Pause_with_nothing_flowing_sends_nothing` — `FakeTeslaLink.Calls` empty.
  - `Resume_sets_amps_then_starts` — calls `["SetChargingAmps(8)", "StartCharging"]`.
  - `An_asleep_Tesla_is_woken_once_before_a_start` — `Calls` is `["Read", "Wake", "Read", "StartCharging"]`.
  - `A_Tesla_without_its_cable_in_latches_wrong_car_and_sends_nothing_more` — second start: no link calls at all, message names the other car.
  - `Unplugging_clears_the_wrong_car_latch`.
  - `A_failed_vitals_read_does_not_clear_the_wrong_car_latch` (Review Focus 5).
  - `A_car_that_starts_by_itself_reads_Charging_and_the_pause_is_forgotten` — paused, then vitals flowing at 11 A → `Charging`, `CurrentAmps == 11`, `Paused == false`, no link call.
  - `A_new_plug_in_forgets_a_stop`.
  - `A_command_without_fresh_vitals_fails_and_sends_nothing` (Review Focus 2).
  - `After_a_restart_an_idle_connected_car_is_preparing_not_finished` (Review Focus 3).
  - `Three_amps_pauses` and `A_setpoint_above_the_maximum_is_clamped` (Review Focus 4).
  - `A_car_that_never_answers_fails_in_time` — link blocks; with a `FakeTimeProvider` advanced past 9 s the command fails with "did not answer in time".
- [ ] **Step 2: Run** `dotnet test tesla-wallconnector/Gleanvolt.Plugin.TeslaWallConnector.slnx` — expected: FAIL.
- [ ] **Step 3: Implement** options, the charger and `Program.cs`.
- [ ] **Step 4: Run** — expected: PASS.
- [ ] **Step 5: Commit** `git commit -m "Wall Connector: readings and commands through the car"`.

---

### Task 6: The Wall Connector page and README

**Files:**
- Create: `tesla-wallconnector/src/Gleanvolt.Plugin.TeslaWallConnector/Pages/Home.razor`, `Pages/_Imports.razor`, `Pages/AddressSection.razor`, `Pages/CarLinkSection.razor`, `Resources/PageText.resx`, `Resources/PageText.cs.resx`
- Create: `link/src/Gleanvolt.Tesla.Link/Pages/LinkSettings.razor` (shared Razor component: backend choice, proxy URL + VIN, or ESP32 URL + user + password, a **Test** button calling `CheckAsync`, the link's state: reachable, asleep, battery) with its own `LinkText.resx` / `LinkText.cs.resx` — the link csproj becomes a Razor class library.
- Create: `tesla-wallconnector/README.md`
- Test: `tesla-wallconnector/tests/.../PageTextTests.cs` (as Shelly's: every key has a Czech value).

**Interfaces:**
- Consumes: Task 5's charger properties (`Paused`, `Stopped`, `WrongCarLatched`, `LastCommand`), `TeslaLinkFactory.Options`, `ITeslaLink.CheckAsync`.
- Produces: `LinkSettings` component with parameter `string Section`, reused by Task 7.

Page content: Wall Connector address with a test read (as Shelly's `AddressSection`), maximum current and phases,
`LinkSettings`, the last command and its outcome, a warning while `WrongCarLatched`. README follows Shelly's README's
sections: what it is, **Expected**, before you start (Gen 3 or Universal, fixed address, power sharing off, a Tesla
with Phone Key, one Tesla per installation, Gleanvolt's minimum current 5 A), choose a backend (link to
`esphome/README.md`; proxy setup: compose snippet from Task 8, pairing with the **Charging Manager** key, bind to
`127.0.0.1` when on the same machine, never expose to the internet), run it (Docker, .deb, zip), set it up, dry run
first, record a session and attach it to an issue, what's unknown (5 A floor, wake time).

- [ ] **Step 1: Write the failing test** `Every_page_text_has_a_Czech_translation` — expected FAIL until the resx exist.
- [ ] **Step 2: Build the page and components**, strings in both resx files.
- [ ] **Step 3: Run the plugin** with `dotnet run --project tesla-wallconnector/src/Gleanvolt.Plugin.TeslaWallConnector` and open `http://localhost:8112/` (headless Chrome screenshot is fine) — expected: the page renders in English and with `?culture=cs` in Czech, the waiting-for-Gleanvolt state shows.
- [ ] **Step 4: Run the tests** — expected: PASS.
- [ ] **Step 5: Write the README.**
- [ ] **Step 6: Commit** `git commit -m "Wall Connector: the page and the setup guide"`.

---

### Task 7: The car plugin

**Files:**
- Create: `tesla/Gleanvolt.Plugin.Tesla.slnx`, `tesla/src/Gleanvolt.Plugin.Tesla/` (`Gleanvolt.Plugin.Tesla.csproj` referencing `Gleanvolt.Cars.Hosting` and the link, `TeslaCar.cs`, `Program.cs`, `Pages/Home.razor`, `Pages/_Imports.razor`, `Resources/PageText.resx`, `PageText.cs.resx`, `Properties/launchSettings.json`), `tesla/README.md`
- Test: `tesla/tests/Gleanvolt.Plugin.Tesla.Tests/TeslaCarTests.cs`, `PageTextTests.cs` (shared `FakeTeslaLink` from Task 1)

**Interfaces:**
- Consumes: `ITeslaLink`, `TeslaLinkFactory`, `LinkSettings` (Tasks 1, 6); `PluginCar`, `CarPollOptions`, `CarPluginHarness` (SDK).
- Produces: `public sealed class TeslaCar : PluginCar` with `public int? ChargeLimitPercent` (for the page only).
- `Program.cs`: `new PluginInfo("tesla", "Tesla", "Tesla", Port: 8113)`; `CarPollOptions` defaults
  `PollInterval = 1 min`, `IdlePollInterval = 10 min` (overridable from the `Tesla` section).

`FetchAsync`: `link.ReadAsync`; `Asleep` → return **null**. Else
`new VehicleReading(now, SocPercent: BatteryPercent, RangeMetres: RangeKm*1000, ChargeState: map, PlugState: CableIn ? Connected : Disconnected)`;
`Charging`→`CarChargeState.Charging`, `Complete`→ the contract's "charged to its own limit", `Stopped`/`Starting`/`Disconnected`→ not charging, `Unknown`→ the contract's "does not say". Store `ChargeLimitPercent`. `TeslaLinkException(NotSetUp|Refused)` → `Problem(..., needsOwner: true)`; others fall to the base class's unreachable.

- [ ] **Step 1: Write the failing tests**: `An_awake_charging_Tesla_reads_its_battery_and_plug`, `An_asleep_Tesla_keeps_the_last_reading` (second fetch returns null; `LastReading` unchanged), `Reading_never_wakes_the_car` (`FakeTeslaLink.Calls` never contains `"Wake"`), `No_backend_set_up_asks_the_owner`, `The_charge_limit_shows_on_the_page_only`, `Every_page_text_has_a_Czech_translation`.
- [ ] **Step 2: Run** `dotnet test tesla/Gleanvolt.Plugin.Tesla.slnx` — expected: FAIL.
- [ ] **Step 3: Implement** `TeslaCar`, `Program.cs`, the page (`LinkSettings`, battery, charge limit, last read and its age).
- [ ] **Step 4: Run** — expected: PASS; `dotnet run` the plugin and see the page on 8113 in English and Czech.
- [ ] **Step 5: Write `tesla/README.md`** (as `gleanvolt-cars/volkswagen/README.md`: Expected, works with any charger plugin, backend setup pointing at the Wall Connector README's section, never wakes the car, the stale battery level while asleep).
- [ ] **Step 6: Commit** `git commit -m "Car plugin: the Tesla's battery and charging state over Bluetooth"`.

---

### Task 8: Images, CI, release wiring and the repo README

**Files:**
- Create: `docker/Dockerfile` (gleanvolt-inverters' Dockerfile; folder from the plugin name, `org.opencontainers.image.source` → gleanvolt-tesla), `docker/compose.example.yml`
- Create: `.github/workflows/ci.yml`, `release.yml`, `winget.yml` (gleanvolt-inverters' with the two plugins and the link test project in the build matrix)
- Create: `README.md`

`compose.example.yml`: `tesla-ble-proxy` (`wimaha/tesla-ble-http-proxy:2.5.0`, `privileged: true`, `network_mode: host`,
`/var/run/dbus` mounted, key volume, `httpListenAddress=127.0.0.1:8080` with a comment on opening it for pairing), and
both plugins (`ghcr.io/mpospisil/gleanvolt-plugin-tesla-wallconnector`, `...-tesla`, host network, a data volume each,
`Gleanvolt__Endpoint`). README: what the repo is, the two plugins with an **Expected** table, the two backends and when
to pick which, links to each plugin's README and `esphome/README.md`, images and pages table (ports 8112/8113),
licences (MIT; the proxy Apache-2.0 and the ESPHome component AGPL-3.0 are run by the owner, not included).

- [ ] **Step 1: Build both images locally**: `docker build -f docker/Dockerfile --build-arg PLUGIN=TeslaWallConnector --build-arg SECTION=TeslaWallConnector --build-arg PORT=8112 -t gv-twc .` and the same for `Tesla`/8113 — expected: both build.
- [ ] **Step 2: Validate the compose file**: `docker compose -f docker/compose.example.yml config` — expected: no error.
- [ ] **Step 3: Run the full suite**: `dotnet test Gleanvolt.Tesla.slnx -c Release` — expected: all pass.
- [ ] **Step 4: Write the README** and commit `git commit -m "Images, CI, release wiring and the README"`.
- [ ] **Step 5: Ask the maintainer** to create `mpospisil/gleanvolt-tesla` (public) and push `main`. After the yes: `gh repo create mpospisil/gleanvolt-tesla --public --source . --push`, then watch CI green with `gh run watch`. No tag, no release.

---

### Task 9: Gleanvolt's side

**Files (in `~/git/solax-controller`, a branch from `origin/main`):**
- Modify: `README.md` (~line 141, beside gleanvolt-chargers/gleanvolt-cars), `docs/SUPPORTED_EVS.md` (~line 79),
  `docs/manual/src/content/docs/en/devices/find-your-device.mdx` and its `cs/` twin: a pointer to gleanvolt-tesla,
  Expected, Bluetooth through the car.
- Modify: `docs/DECISIONS.md` — new record: the Wall Connector's local API only reads; Tesla is steered through the
  car over Bluetooth (proxy or ESP32), Charging Manager key, report-don't-enforce, one wake per visitor plug-in;
  consequences accepted (car keeps the last current if Gleanvolt goes away; stale battery while asleep).
- Modify: `docs/IMPLEMENTATION_LOG.md` — entry at the top before the PR.
- Include: this plan and the spec (already on `docs/tesla-plugins-design`; rebase that branch on `origin/main`).

- [ ] **Step 1: Make the doc changes** (English and Czech manual pages both).
- [ ] **Step 2: Build the manual** as its README says (or `npm run build` in `docs/manual`) — expected: no broken links.
- [ ] **Step 3: Commit, push the branch, `gh pr create`** against main with a body from the log entry (architecture, the Bluetooth route, the two backends, Expected status) — after checking with `gh pr list` that no PR for this branch was merged meanwhile.
