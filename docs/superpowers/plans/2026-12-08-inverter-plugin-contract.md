# Inverter plugin contract and Gleanvolt's side — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A new `inverter` provider kind in the SDK, and Gleanvolt reading and controlling its inverter through a plugin when `ExternalInverter:UsePlugin` is on — spec steps 1 and 2.

**Architecture:** Copy the charger plugin path (#435–#445): contract records in `Gleanvolt.Providers.Contracts`, a client
connection in `Gleanvolt.Providers.Client`, a fake hub in `Gleanvolt.Providers.Testing`, and in Gleanvolt a hub + link +
`ExternalInverterDriver : IInverterDriver`, so `EnergyStateReader`, the battery hold and `GridExportCoordinator` don't
change. A missing inverter suspends the running mode the way a missing charger does. The built-in drivers stay and
remain the default; later plans cover the wizard, the plugins repo, the Pi and the removal.

**Tech Stack:** .NET 10, ASP.NET Core SignalR, xUnit, the repo's TestServer harnesses.

**Spec:** `docs/superpowers/specs/2026-12-07-inverter-plugins-design.md`

## Global Constraints

- **Prerequisite:** `design/grid-export-control`'s remaining commits are merged to main. Branch this work from
  `origin/main` after that (`feature/inverter-plugin-contract`); never stack on another PR's branch.
- The export part of the contract mirrors main's `IExportControl` after that merge: `ExportTarget`
  `Unchanged|On|Off|Release|Maximum`; `ApplyAsync(target, dryRun, maximumWatts, now)`; `ExportControlState(ExportOn,
  Wrote, InverterAtZero, Error, LimitWatts, ReadWatts, RegisterWatts)`; `HoldsExportOff`. If any of that differs after
  the merge, follow main and keep the contract records field-for-field equal.
- Contract: `Kind = "inverter"`, `Major = 1`, `Minor = 0`, `HubPath = "/providers/inverter"`.
- The REST API does not change shape (user, 2026-12-08). `/site` keeps `Inverter` and `InverterDriver`.
- Gleanvolt never sends a plugin an address, unit id, topology or tuning value.
- Every new web UI string goes into both `<Area>Text.resx` and `<Area>Text.cs.resx`; service text as `Phrase`.
  "import"/"export" stay untranslated in Czech; mode names stay English.
- Run tests in Release with `DOTNET_USE_POLLING_FILE_WATCHER=true` (inotify limit).
- Nothing is published: no SDK push, no tag, no release without the user's explicit yes.
- Before `gh pr create`: a `docs/IMPLEMENTATION_LOG.md` entry on top and a `docs/DECISIONS.md` record (the reversal of
  "inverter drivers stay built in", 2026-11-23).

## Review Focus

1. A plugin that has said hello but not yet published: the poll's read waits `ReadTimeout` then fails; that tick makes no decision and nothing throws out of the loop.
2. The plugin drops while a battery hold is armed: Gleanvolt's release command fails; the failure is logged, the suspension still happens, and the next poll runs.
3. Gleanvolt restarts with a mode to resume and the plugin reconnects a few seconds later: no suspension inside the grace period, and the resume lands once readings arrive.
4. Two inverter plugins running (e.g. `solax-inverter` and `huawei-inverter`): the second is refused as `another-provider` until Forget.
5. A reading that is stale, from the future, has SOC outside 0–100 or a non-finite number: refused at the hub with the reason, and the read fails with it.

---

### Task 1: The contract

**Files:**
- Create: `src/Gleanvolt.Providers.Contracts/Inverter.cs`
- Create: `src/Gleanvolt.Providers.Contracts/InverterReadingRules.cs`
- Modify: `src/Gleanvolt.Providers.Contracts/Handshake.cs` (`ProviderHello`, `ProviderMethods`)
- Modify: `src/Gleanvolt.Providers.Contracts/README.md`
- Test: `tests/Gleanvolt.Providers.Tests/InverterContractTests.cs`

**Interfaces — Produces** (namespace `Gleanvolt.Providers.Contracts.Inverter`):
```csharp
public static class InverterContract { Kind, Major, Minor, HubPath }            // values in Global Constraints
public sealed record InverterFeatures(bool HasBatteryHold, bool HasPhaseOutput, bool HasExportControl);
public sealed record InverterDevice(string Driver, string Model, string Name, string Host, int Port, int UnitId);
public sealed record InverterHello(InverterFeatures Features, InverterDevice Device);
public sealed record InverterWelcome : Welcome { public bool DryRun { get; init; } public string TimeZone { get; init; } = ""; }
public sealed record PhasePower(double L1, double L2, double L3);
public sealed record InverterReading(DateTimeOffset ReadAt, double PvWatts, double GridWatts, double BatteryWatts,
    double BatterySocPercent, PhasePower? OutputPerPhase = null, bool HoldsExportOff = false, RequestId? InReplyTo = null);
public sealed record InverterHoldCommand(RequestId Id, bool Hold, double ActivePowerTargetWatts, bool DryRun, string Reason);
public sealed record InverterHoldResult(RequestId InReplyTo, string? Error, bool Held, double? ActivePowerTargetWatts,
    DateTimeOffset? ArmedAt, bool Wrote);
public enum InverterExportTarget { Unchanged, On, Off, Release, Maximum }
public sealed record InverterExportCommand(RequestId Id, InverterExportTarget Target, int? MaximumWatts, bool DryRun, string Reason);
public sealed record InverterExportResult(RequestId InReplyTo, bool? ExportOn, bool Wrote, bool InverterAtZero, string? Error,
    int? LimitWatts = null, int? ReadWatts = null, int? RegisterWatts = null, bool HoldsExportOff = false);
public interface IInverterHub : IProviderHub<InverterWelcome>
{ Task<PublishResult> Publish(InverterReading reading); Task Describe(InverterDevice device);
  Task HoldDone(InverterHoldResult result); Task ExportDone(InverterExportResult result); }
public interface IInverterClient : IProviderClient
{ Task RefreshRequested(RefreshRequest request); Task SetBatteryHold(InverterHoldCommand command);
  Task SetExport(InverterExportCommand command); }
public static class InverterReadingRules
{ public static readonly TimeSpan MaxAhead = TimeSpan.FromMinutes(5); public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);
  public const double MaxWatts = 1_000_000; public static IReadOnlyList<string> Check(InverterReading reading, DateTimeOffset now); }
```
`ProviderHello` gains a trailing `InverterHello? Inverter = null`. `ProviderMethods` gains `SetBatteryHold`,
`SetExport`, `Describe`, `HoldDone`, `ExportDone`. `PhasePower` exists because the contracts package doesn't reference
`Gleanvolt.Devices.Abstractions`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void The_contract_is_inverter_1_0_on_its_own_path() // Kind "inverter", Major 1, Minor 0, HubPath "/providers/inverter"
[Theory, InlineData(-0.1), InlineData(100.1), InlineData(double.NaN)]
public void A_state_of_charge_outside_0_to_100_is_refused(double soc)   // Check(...) has one problem naming the SOC
[Fact] public void A_reading_older_than_a_minute_or_five_minutes_ahead_is_refused()
[Fact] public void A_power_that_is_not_finite_or_above_a_megawatt_is_refused()      // PvWatts = +Inf; GridWatts = 1_000_001
[Fact] public void A_sound_reading_has_no_problems()   // negative GridWatts/BatteryWatts are valid (export, charging)
[Fact] public void A_1_0_charger_hello_without_the_inverter_field_still_deserialises() // System.Text.Json round trip, Inverter == null
```

- [ ] **Step 2: Run them and see them fail**
Run: `dotnet test tests/Gleanvolt.Providers.Tests -c Release --filter InverterContractTests` — Expected: compile errors (types missing).

- [ ] **Step 3: Add the records, the rules and the hello field** as listed; the rule messages are English sentences in the style of `ChargerReadingRules`.

- [ ] **Step 4: Run the tests** — same command, Expected: PASS.

- [ ] **Step 5: Document the kind** in the contracts README (a section like the charger's: hello, methods, failsafe rule from Task 2).

- [ ] **Step 6: Commit** — `git commit -m "Inverter plugin contract 1.0"`

---

### Task 2: The client connection (what a plugin uses)

**Files:**
- Create: `src/Gleanvolt.Providers.Client/Inverter/InverterProvider.cs`
- Modify: `src/Gleanvolt.Providers.Client/README.md`
- Test: `tests/Gleanvolt.Providers.Tests/InverterProviderTests.cs` (against Task 3's `InverterTestHub`; write Task 3 first if the executor prefers, the two commit together if needed)

**Interfaces:**
- Consumes: Task 1.
- Produces:
```csharp
public interface IInverterSource
{
    InverterFeatures Features { get; }
    InverterDevice Device { get; }
    event Action? DeviceChanged;                        // the connection calls Describe(Device) when raised
    Task<InverterReading> ReadAsync(CancellationToken cancellationToken);
    Task<InverterHoldResult> SetBatteryHoldAsync(InverterHoldCommand command, CancellationToken cancellationToken);
    Task<InverterExportResult> SetExportAsync(InverterExportCommand command, CancellationToken cancellationToken);
    // The failsafe: called once when no RefreshRequested has arrived for InverterProviderOptions.QuietAfter
    // (connected or not); called again only after refreshes have resumed and stopped again.
    Task GleanvoltWentQuietAsync(CancellationToken cancellationToken);
}
public sealed class InverterProviderOptions { public TimeSpan QuietAfter { get; set; } = TimeSpan.FromMinutes(2); }
public sealed class InverterProviderConnection : ProviderConnection<InverterWelcome> { /* as ChargerProviderConnection */ }
public static class InverterProviderServiceCollectionExtensions
{ public static IServiceCollection AddGleanvoltInverterProvider<TSource>(this IServiceCollection services,
      Action<ProviderOptions> configure, Action<InverterProviderOptions>? inverter = null) where TSource : class, IInverterSource; }
```
The connection answers `RefreshRequested` with `Publish(ReadAsync() with { InReplyTo = request.Id })`, carries out each
command and replies with `HoldDone`/`ExportDone` (an exception becomes a result whose `Error` is its message), and sends
`InverterHello(Features, Device)` in the hello. The quiet timer uses the injected `TimeProvider`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task The_hello_carries_the_features_and_the_device()        // hub.Hello.Inverter == new(features, device)
[Fact] public async Task A_refresh_is_answered_with_a_reading_in_reply_to_it()
[Fact] public async Task A_hold_command_is_carried_out_and_its_result_comes_back() // source saw the command; result.Held
[Fact] public async Task A_command_that_throws_comes_back_as_an_error_not_a_dropped_call()
[Fact] public async Task A_changed_device_is_described_again()                  // raise DeviceChanged -> hub.Descriptions.Last()
[Fact] public async Task Two_minutes_without_a_refresh_calls_the_failsafe_once() // FakeTimeProvider; advance 2 min -> 1 call; 4 min -> still 1
[Fact] public async Task Refreshes_that_resume_and_stop_again_call_the_failsafe_again()
```

- [ ] **Step 2: Run and see them fail** — `dotnet test tests/Gleanvolt.Providers.Tests -c Release --filter InverterProviderTests`
- [ ] **Step 3: Implement** following `ChargerProviderConnection`.
- [ ] **Step 4: Run the tests** — Expected: PASS.
- [ ] **Step 5: README** — the inverter section, with the failsafe rule ("what the plugin holds must end on its own: in `GleanvoltWentQuietAsync` and on the plugin's stop").
- [ ] **Step 6: Commit** — `git commit -m "Inverter provider connection for plugins, with the quiet failsafe"`

---

### Task 3: The testing hub (what a plugin author tests against)

**Files:**
- Create: `src/Gleanvolt.Providers.Testing/InverterTestHub.cs`, `InverterTestHubOptions.cs`, `TestInverterHub.cs`
- Modify: `src/Gleanvolt.Providers.Testing/README.md`
- Test: `tests/Gleanvolt.Providers.Tests/InverterTestHubTests.cs`

**Interfaces — Produces** (mirrors `ChargerTestHub`):
```csharp
public sealed class InverterTestHub : IAsyncDisposable
{
    public static Task<InverterTestHub> StartAsync(InverterTestHubOptions? options = null, CancellationToken cancellationToken = default);
    public Uri Endpoint { get; } public string Token { get; }
    public ProviderHello? Hello { get; } public bool IsAttached { get; }
    public InverterFeatures? Features { get; } public IReadOnlyList<InverterDevice> Descriptions { get; }
    public IReadOnlyList<InverterReading> Readings { get; } public IReadOnlyList<RefusedReading> Refusals { get; }
    public void Configure(ProviderOptions options);
    public Task<ProviderHello> WaitForHelloAsync(CancellationToken cancellationToken = default);
    public Task<InverterReading> ReadAsync(CancellationToken cancellationToken = default);   // sends RefreshRequested
    public Task<InverterHoldResult> SetBatteryHoldAsync(bool hold, double targetWatts = 0, bool dryRun = false, string reason = "test", CancellationToken cancellationToken = default);
    public Task<InverterExportResult> SetExportAsync(InverterExportTarget target, int? maximumWatts = null, bool dryRun = false, string reason = "test", CancellationToken cancellationToken = default);
}
```
The hub checks readings with `InverterReadingRules` and records refusals, as the charger's does. It sends no refresh on
its own, so a plugin test gets Gleanvolt's silence by not calling `ReadAsync`.

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public async Task A_plugin_on_the_SDK_attaches_and_reads()
[Fact] public async Task A_reading_breaking_the_rules_is_recorded_as_refused_with_the_reason()
[Fact] public async Task Commands_return_the_plugins_results()
```
- [ ] **Step 2: Run and see them fail.** - [ ] **Step 3: Implement.** - [ ] **Step 4: Run — PASS.**
- [ ] **Step 5: Commit** — `git commit -m "Inverter testing hub for plugin authors"`

---

### Task 4: Gleanvolt's hub and link

**Files:**
- Create: `src/Gleanvolt.Hosting/Inverters/InverterHub.cs`, `ExternalInverterLink.cs`, `ExternalInverterOptions.cs`
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs` (registration next to the charger's, ~line 708)
- Modify: `src/Gleanvolt.Hosting/Chargers/RememberedProviders.cs` only if it is charger-specific (it should take any kind)
- Test: `tests/Gleanvolt.Hosting.Tests/ExternalInverterTests.cs` (shape of `ExternalChargerTests`: TestServer + a plugin on the real SDK over a `FakeInverter : IInverterSource`)

**Interfaces — Produces:**
```csharp
public sealed class ExternalInverterOptions          // section "ExternalInverter"
{ public const string SectionName = "ExternalInverter";
  public bool UsePlugin { get; init; }                          // false: the built-in driver, as today
  public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(5);
  public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(10);
  public TimeSpan ReadingMaxAge { get; init; } = TimeSpan.FromSeconds(2);
  public TimeSpan UnavailableAfter { get; init; } = TimeSpan.FromMinutes(2);
  public string DescriptionPath { get; init; } = "data/inverter-plugin.json"; }
public sealed class InverterHub : ProviderHub<IInverterClient, InverterWelcome>, IInverterHub
{ public static ProviderKind Kind { get; }  // IsEnabled = UsePlugin; RemembersProvider = true
  /* Admit: refuse a hello without Inverter as RefusalCodes.Invalid */ }
public sealed class ExternalInverterLink
{ public bool IsAttached { get; } public InverterFeatures? Features { get; }
  public InverterDevice? Device { get; }   // the last one described, kept on disk at DescriptionPath with the plugin id
  public Task<InverterReading> ReadAsync(CancellationToken cancellationToken = default);
  public Task<InverterHoldResult> SetBatteryHoldAsync(bool hold, double targetWatts, bool dryRun, string reason, CancellationToken cancellationToken = default);
  public Task<InverterExportResult> SetExportAsync(InverterExportTarget target, int? maximumWatts, bool dryRun, string reason, CancellationToken cancellationToken = default); }
public sealed class InverterNotConnectedException : Exception   // in Gleanvolt.Devices.Abstractions, beside ChargerNotConnectedException
```
`ReadAsync` behaves as `ExternalChargerLink.ReadAsync`: a held reading younger than `ReadingMaxAge` is reused, otherwise
it sends a refresh and waits up to `ReadTimeout`; no plugin → `InverterNotConnectedException` at once; refused reading →
fails with the problems. A described device from a different plugin id replaces the stored one; the stored one is read
at start so `/site` has it before the plugin reconnects.

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public async Task A_plugin_reading_arrives_through_the_link()
[Fact] public async Task Without_a_plugin_a_read_fails_at_once_with_InverterNotConnected()
[Fact] public async Task A_plugin_that_said_hello_but_never_publishes_fails_the_read_after_the_timeout()   // Review Focus 1
[Fact] public async Task A_stale_or_impossible_reading_is_refused_and_the_read_fails_with_why()          // Review Focus 5
[Fact] public async Task A_second_inverter_plugin_is_refused_until_the_owner_forgets_the_first()        // Review Focus 4
[Fact] public async Task A_hello_without_the_inverter_field_is_refused_as_invalid()
[Fact] public async Task The_described_device_survives_a_restart_and_a_new_description_replaces_it()
[Fact] public async Task With_UsePlugin_off_the_inverter_hub_refuses_as_disabled()
```
- [ ] **Step 2: Run and see them fail** — `dotnet test tests/Gleanvolt.Hosting.Tests -c Release --filter ExternalInverterTests`
- [ ] **Step 3: Implement**; register `ExternalInverterOptions`, `ExternalInverterLink`, `services.AddExternalProvider<InverterHub>(InverterHub.Kind)`.
- [ ] **Step 4: Run — PASS**, then `ProviderHubRegistrationTests` and `SetupModeRegistrationTests` still pass.
- [ ] **Step 5: Commit** — `git commit -m "Inverter hub and link"`

---

### Task 5: ExternalInverterDriver and the choice of driver

**Files:**
- Create: `src/Gleanvolt.Hosting/Inverters/ExternalInverterDriver.cs` (with nested or sibling `ExternalBatteryHold`, `ExternalExportControl`)
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs` (the `IInverterDriver` registration ~line 298; the inverter keyed Modbus client ~line 256)
- Test: `tests/Gleanvolt.Hosting.Tests/ExternalInverterDriverTests.cs`

**Interfaces:**
- Consumes: `ExternalInverterLink` (Task 4); `IInverterDriver`, `IBatteryDischargeControl`, `IExportControl`, `BatteryHoldState`, `ExportControlState` (Devices.Abstractions).
- Produces: `public sealed class ExternalInverterDriver(ExternalInverterLink link, IOptions<BatteryHoldOptions> hold, ILogger<ExternalInverterDriver> logger) : IInverterDriver`.

Mapping: `Capabilities` from `link.Features` (all false until attached); `ReadAsync` maps `InverterReading` →
`InverterReading` (Devices), `PhasePower` → `PhaseWatts`; `ProbeAsync` → `Recognised = link.IsAttached`, `Reading =
SOC`. `BatteryHold.ApplyAsync(hold, target, now)` sends `DryRun = hold options' DryRun` and maps the result to
`BatteryHoldState`; an `Error` throws `InvalidOperationException(error)`. `ReleaseOnShutdownAsync` sends `Hold = false`
and swallows `InverterNotConnectedException`. `ExportControl.ApplyAsync(target, dryRun, max, now)` passes `dryRun`
through and maps the result to `ExportControlState` field for field; `HoldsExportOff` is the last result's, else the
last reading's. With `UsePlugin` on: `IInverterDriver` is `ExternalInverterDriver`, and the inverter keyed Modbus client
is a `NotConfiguredModbusClient`, so nothing in Gleanvolt opens a socket to the inverter.

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public async Task A_reading_maps_field_for_field_including_the_phases()
[Fact] public async Task Capabilities_are_the_plugins_features_and_none_before_it_attaches()
[Fact] public async Task The_hold_is_sent_with_the_hold_options_dry_run_and_its_state_comes_back()
[Fact] public async Task A_hold_the_plugin_could_not_apply_throws_with_its_reason()
[Fact] public async Task Releasing_on_shutdown_without_a_plugin_does_not_throw()                      // Review Focus 2
[Theory, MemberData(nameof(ExportTargets))]
public async Task Each_export_target_and_dry_run_reaches_the_plugin_and_its_state_comes_back(ExportTarget target, bool dryRun)
[Fact] public void With_UsePlugin_on_the_driver_is_external_and_the_inverter_client_refuses_every_call()  // resolve from the host's services
[Fact] public void With_UsePlugin_off_the_configured_built_in_driver_is_used_as_today()
```
- [ ] **Step 2: Run and see them fail.** - [ ] **Step 3: Implement.** - [ ] **Step 4: Run — PASS**, and the whole `Gleanvolt.Hosting.Tests` project.
- [ ] **Step 5: Commit** — `git commit -m "The inverter through a plugin behind ExternalInverter:UsePlugin"`

---

### Task 6: Setup without an inverter address, `/site` from the plugin

**Files:**
- Modify: `src/Gleanvolt.Core/Configuration/PvSystemRules.cs` (`Resolve`: a `bool inverterFromPlugin` parameter)
- Modify: `src/Gleanvolt.Hosting/Setup/SetupStatusEvaluator.cs` (passes `ExternalInverter:UsePlugin`)
- Modify: `src/Gleanvolt.Api/Contracts/SiteContracts.cs`, `src/Gleanvolt.Api/Endpoints/SiteEndpoints.cs`
- Test: `tests/Gleanvolt.Hosting.Tests/SetupStatusEvaluatorTests.cs`, `tests/Gleanvolt.Api.Tests/ReadEndpointTests.cs`

**Interfaces:**
- Consumes: `ExternalInverterLink.Device` (Task 4).
- Produces: `PvSystemRules.Resolve(..., bool inverterFromPlugin = false)` — with it true, a missing `Pv:Inverter` is no
  problem and `PvSystemInfo.Inverter` is a device with `Id` as today's default id, empty name/model/host, port 0, unit 0,
  and `InverterDriver = ""`. `SiteResponse.From(PvSystemInfo site, InverterDevice? plugin = null)` — with a device, `Inverter`
  is `new SiteDeviceResponse(site.Inverter.Id, d.Name, d.Model, d.Host, d.Port, d.UnitId)` and `InverterDriver = d.Driver`.
  The endpoint passes `ExternalInverterLink.Device` when `UsePlugin` is on. The response type is unchanged.

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public void With_the_inverter_plugin_chosen_no_inverter_address_is_required()      // SetupStatus.Usable with no Pv:Inverter
[Fact] public void Without_the_plugin_a_missing_inverter_address_is_still_required()
[Fact] public async Task Site_reports_the_inverter_the_plugin_described()   // Host "192.168.2.10", Port 502, UnitId 1, InverterDriver "solax"
[Fact] public async Task Site_before_any_plugin_has_described_its_inverter_has_empty_fields_not_null()
```
- [ ] **Step 2: Run and see them fail.** - [ ] **Step 3: Implement.** - [ ] **Step 4: Run — PASS**; the OpenAPI document test (if any) shows no change.
- [ ] **Step 5: Commit** — `git commit -m "Setup and /site with the inverter behind a plugin"`

---

### Task 7: Inverter availability: suspend, resume, refuse to start

**Files:**
- Create: `src/Gleanvolt.Core/Models/InverterAvailability.cs`, `src/Gleanvolt.Core/Interfaces/IInverterAvailability.cs`
- Create: `src/Gleanvolt.Hosting/Inverters/InverterAvailabilityMonitor.cs`
- Modify: `src/Gleanvolt.Hosting/PollingService.cs` (the read at ~line 234, `SuspendOrResumeAsync` ~line 569, `ResumeAsync` ~line 514)
- Modify: `src/Gleanvolt.Hosting/ChargeActions.cs` (~line 57), `src/Gleanvolt.Core/Models/ChargeControlStatus.cs`
- Test: `tests/Gleanvolt.Hosting.Tests/InverterAvailabilityMonitorTests.cs`, `tests/Gleanvolt.Hosting.Tests/InverterSuspensionLoopTests.cs` (shape of `ChargerSuspensionLoopTests`)

**Interfaces — Produces:**
```csharp
public enum InverterAvailabilityState { Available, NoPlugin, NeedsOwner, Error }
public sealed record InverterAvailability(InverterAvailabilityState State, string? Reason = null, Phrase? ReasonPhrase = null,
    DateTimeOffset? Since = null) { public static InverterAvailability Ready { get; } public bool Available { get; } }
public interface IInverterAvailability { InverterAvailability Current { get; } event Action? Changed; }
public sealed class InverterAvailabilityMonitor : IInverterAvailability
{ public InverterAvailability Observe(string? readError); }   // null = a good read; grace = ExternalInverterOptions.UnavailableAfter
```
Registered only with `UsePlugin` on. The monitor's `Assess` mirrors `ChargerAvailabilityMonitor`'s: refused plugin →
NeedsOwner with the refusal; not connected → NoPlugin; unhealthy status → Error/NeedsOwner; else the read error. Phrase
keys `Inverter.PluginRefused`, `Inverter.NoPlugin`, `Inverter.PluginUnhealthy`, `Inverter.Unreadable`, with English and
Czech text.

In `PollingService`: a failed `_energyStateReader.ReadAsync` with the monitor present calls `Observe(ex.Message)`; when
the result is unavailable and a mode other than Off runs, it suspends exactly as for the charger (`_suspended = (mode,
now)`, `ReleaseControl()`; a release that throws is logged, not propagated) and the loop goes on to its delay. A good
read calls `Observe(null)`; the existing resume runs only when the charger **and** the inverter are available, and the
log says which came back. A pending restart resume waits while the inverter is unavailable, as it does for the charger.
`ChargeActions.StartAsync` refuses while the inverter is unavailable (`ChargeActionResult.Failed` naming it).
`ChargeControlStatus` gains `InverterAvailability? Inverter` (null from a host that doesn't say), beside `Charger`.

- [ ] **Step 1: Write the failing tests**
```csharp
// InverterAvailabilityMonitorTests
[Fact] public void A_failure_shorter_than_the_grace_period_reads_available()
[Fact] public void Two_minutes_of_failures_read_unavailable_since_the_first()
[Fact] public void No_connected_plugin_reads_NoPlugin_and_a_refused_one_NeedsOwner_with_its_reason()
// InverterSuspensionLoopTests
[Fact] public async Task An_outage_shorter_than_the_grace_period_changes_nothing()
[Fact] public async Task A_long_outage_suspends_the_mode_releases_the_hold_and_the_inverter_coming_back_resumes_it()
[Fact] public async Task A_hold_release_that_fails_during_the_outage_does_not_stop_the_loop()        // Review Focus 2
[Fact] public async Task A_restart_resume_waits_for_the_plugin_and_lands_when_readings_arrive()     // Review Focus 3
[Fact] public async Task While_the_inverter_is_unavailable_no_mode_starts()
[Fact] public async Task A_suspended_mode_switched_off_does_not_resume()
```
- [ ] **Step 2: Run and see them fail.** - [ ] **Step 3: Implement.** - [ ] **Step 4: Run — PASS**, then `ChargerSuspensionLoopTests` unchanged and green.
- [ ] **Step 5: Commit** — `git commit -m "A missing inverter suspends the mode like a missing charger"`

---

### Task 8: The Overview says so

**Files:**
- Modify: `src/Gleanvolt.Web/Components/OverviewNarrative.cs` (where `ChargerAvailability` is told), `src/Gleanvolt.Web/Components/PluginHelp.cs`
- Modify: the Overview's `.resx` pair (`…Text.resx`, `…Text.cs.resx`)
- Modify: `docs/manual/en/…`, `docs/manual/cs/…` (the Overview page's "when Gleanvolt can't control" part)
- Test: `tests/Gleanvolt.Web.Tests/OverviewNarrativeTests.cs`, `tests/Gleanvolt.Web.Tests/PluginHelpTests.cs`

The narrative leads with the inverter when `status.Inverter` is unavailable (before the charger: without readings
nothing else is true), with the reason, and `PluginHelp` links to Settings → Plugins for NoPlugin/NeedsOwner as it does
for the charger. English: "No inverter plugin is connected, so Gleanvolt has no readings and controls nothing." Czech:
"Není připojen žádný plugin střídače, takže Gleanvolt nemá žádná data a nic neřídí."

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public void With_no_inverter_plugin_the_overview_says_so_first_with_a_link_to_the_plugins()
[Fact] public void An_inverter_unavailable_reason_is_told_in_the_viewers_language()   // cs culture -> the Czech sentence
[Fact] public void A_status_without_the_inverter_field_reads_as_today()
```
- [ ] **Step 2: Run and see them fail.** - [ ] **Step 3: Implement.** - [ ] **Step 4: Run — PASS**; `npm run screenshots:check` (docs/manual) passes or the changed screenshots are regenerated.
- [ ] **Step 5: Commit** — `git commit -m "The Overview says when no inverter plugin is connected"`

---

### Task 9: Notes and the pull request

**Files:**
- Modify: `docs/DECISIONS.md` (append: inverters move to plugins — found: 1.5 aims at full modularity; decided: per-device plugins, Gleanvolt runs without an inverter, `UsePlugin` only for the transition, built-ins gone before 1.5 ships; accepted: a stretch of main with both paths, Huawei unverified on hardware)
- Modify: `docs/IMPLEMENTATION_LOG.md` (new top entry: what was built, the refresh-as-heartbeat failsafe, files changed)

- [ ] **Step 1: Full test run** — `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx -c Release` — Expected: all green.
- [ ] **Step 2: Write the two notes.**
- [ ] **Step 3: Commit** — `git commit -m "Notes: inverters as plugins, step 1 and 2"`
- [ ] **Step 4: Push the branch and open the PR** with `gh pr create`, the body built from the log entry (architecture, not just files), ending with the Claude Code line.
