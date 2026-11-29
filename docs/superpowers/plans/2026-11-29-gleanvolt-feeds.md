# gleanvolt-feeds Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build feed plugins (weather, solar forecast, tariff) on the shared plugin host the way car and charger plugins
are. Make a plugin's page openable at its own address. Move OpenWeather and the two samples into a new public
repository, `gleanvolt-feeds`.

**Architecture:**
- A thin SDK layer, `Gleanvolt.Feeds.Hosting`, sits on `Gleanvolt.Plugins.Hosting`, as `Gleanvolt.Cars.Hosting` does.
  It has one builder per feed kind, a `PluginFeed` base for the status, and a `FeedFrame` page.
- The page guard in `Gleanvolt.Providers.Client` sends a direct visit to Gleanvolt's `/external/<kind>/page`. That
  endpoint asks for the Gleanvolt login and comes back with a ticket, so there is no new secret.
- The new repo copies the `gleanvolt-cars` skeleton. Gleanvolt then drops `plugins/` and builds no plugin itself.

**Tech Stack:** .NET 10, ASP.NET Core, interactive server Blazor, SignalR provider SDK, xUnit, bUnit, GitHub Actions,
GHCR, nuget.org.

**Spec:** `docs/superpowers/specs/2026-11-29-gleanvolt-feeds-design.md`

## Global Constraints

- The image keeps its name: `ghcr.io/mpospisil/gleanvolt-plugin-openweather`. It keeps port 8096, the `/data` volume
  and the `openweather` compose profile.
- OpenWeather's provider id stays `openweather`, its configuration section stays `OpenWeather`, the API key file stays
  `api-key`, and the Data Protection application name stays `gleanvolt-plugin-openweather`. Together these mean an
  upgraded install keeps its key, its pairing and its page cookie keys.
- The key is still read from `OpenWeather:ApiKey`, then `OPENWEATHER_API_KEY`. A key saved on the page wins over both.
- The first release from the new repo is `openweather-v1.4.0`.
- The compose tag variable is `OPENWEATHER_PLUGIN_TAG`, defaulting to `latest`.
- The browser-address override is the configuration key `Gleanvolt:BrowserUrl`.
- The new package is `Gleanvolt.Feeds.Hosting`, MIT (`GleanvoltMitPackage`), with namespace `Gleanvolt.Feeds`.
- The new repository is `mpospisil/gleanvolt-feeds`, public, MIT, cloned at `~/git/gleanvolt-feeds`.
- **Stop and ask for an explicit yes before:**
  - creating the public repository
  - uploading the SDK preview to nuget.org
  - pushing any `*-v*` tag

  All three are permanent or outward-facing.
- No stacked PRs: each Gleanvolt PR is branched from `origin/main`. Check that a PR is still open before pushing to its
  branch.
- Every UI text goes in both `PageText.resx` and `PageText.cs.resx`. Mode names and "import" and "export" stay in
  English in Czech.
- Local `dotnet test` of the full solution: set `DOTNET_USE_POLLING_FILE_WATCHER=true`. CI runs Release.
- Don't run Gleanvolt locally with a Solcast key: every run spends one of the Pi's daily calls.
- Before each PR, add an `docs/IMPLEMENTATION_LOG.md` entry at the top, and build the PR body from it.

## Review Focus

1. **A ticket that fails must not loop.** A browser that arrives with a `gvticket` that doesn't verify (for example the
   plugin was re-paired and Gleanvolt signs with the old token) gets **403**, not another redirect. Otherwise the
   browser bounces between Gleanvolt and the plugin forever. Test: `ABadTicketIsRefusedNotRedirected` (Task 1).
2. **Only a top-level page visit is redirected.** That means a `GET` or `HEAD` asking for HTML. A `POST`, a fetch or
   `_blazor` without the cookie still gets 403; redirecting a `POST` would silently drop the form. Test:
   `OnlyAPageVisitIsRedirected` (Task 1).
3. **A plugin in the same compose stack knows Gleanvolt as `localhost:8090`.** The redirect must use the browser's own
   host name with Gleanvolt's port, so a phone opening `http://192.168.2.7:8096` goes to `http://192.168.2.7:8090/…`,
   not to `localhost`. Test: `AGleanvoltOnThisMachineIsReachedAtTheNameTheBrowserUsed` (Task 1).
4. **An upgraded OpenWeather keeps its key and its pairing.** A `/data` written by today's plugin (`api-key`, the
   paired token, `keys/`) is read by the new one without the owner doing anything. Test:
   `ADataDirectoryFromTheOldPluginKeepsItsKey` (Task 6).
5. **Gleanvolt's login must send the browser back.** An unauthenticated visit to `/external/weather/page` must land on
   `/login?ReturnUrl=%2Fexternal%2Fweather%2Fpage` and, after signing in, continue to that path. Test:
   `TheLoginSendsTheBrowserBackToThePluginPage` (Task 2).

---

## Part 1 — Gleanvolt PR 1: the SDK (branch `feeds-sdk` from `origin/main`)

### Task 1: The page guard redirects a direct visit to Gleanvolt

**Files:**
- Modify: `src/Gleanvolt.Providers.Client/ProviderPageMiddleware.cs`
- Modify: `src/Gleanvolt.Providers.Client/Weather/WeatherProvider.cs`, `SolarForecast/SolarForecastProvider.cs`,
  `Tariff/TariffProvider.cs`, `Vehicle/VehicleProvider.cs`, and the charger's `AddGleanvolt…Provider` under
  `Charger/`: each sets the page's kind
- Test: `tests/Gleanvolt.Providers.Tests/ProviderPageTests.cs`

**Interfaces:**
- Produces, on `ProviderPageOptions`:
  - `string? Kind { get; set; }`: the contract kind, for example `Weather.Kind` (`"weather"`). Null means no
    redirect, as today.
  - `Uri? GleanvoltBrowserUrl { get; set; }`: wins over the derived address when set.
- Produces: each `AddGleanvolt<Kind>Provider<TSource>` calls
  `services.Configure<ProviderPageOptions>(o => o.Kind ??= <Contract>.Kind)`.
- Behaviour: in `InvokeAsync`, after the ticket and cookie checks fail, do **one** of the following:
  - **redirect `302`** to `<gleanvolt>/external/<kind>/page`, when all of these hold:
    - the request is a `GET` or `HEAD`
    - its `Accept` contains `text/html`, or `Sec-Fetch-Mode` is `navigate`
    - it has **no** `gvticket` query parameter
    - `Kind` is set
  - **otherwise `Refuse`** (403, as today)
- How `<gleanvolt>` is worked out:
  - `GleanvoltBrowserUrl` when set
  - otherwise `credentials.Endpoint`, except when that endpoint is loopback: then the scheme and port come from the
    endpoint and the host comes from `context.Request.Host.Host`
  - the result is written as an authority with no path

- [ ] **Step 1: Write the failing tests** in `ProviderPageTests.cs`, using the existing paired-page setup of
  `ThePluginPageAnswers403WithoutATicket`:
  - `ADirectVisitIsSentToGleanvoltForATicket`: `GET /` with `Accept: text/html` and no cookie, endpoint
    `http://192.168.2.7:8090`, kind `weather`. Expect `302` with `Location ==
    "http://192.168.2.7:8090/external/weather/page"`.
  - `AGleanvoltOnThisMachineIsReachedAtTheNameTheBrowserUsed`: endpoint `http://localhost:8090`, request
    `Host: 192.168.2.7:8096`. Expect `Location == "http://192.168.2.7:8090/external/weather/page"`.
  - `AConfiguredBrowserUrlWins`: `GleanvoltBrowserUrl = http://gleanvolt.local:8090`. Expect
    `Location == "http://gleanvolt.local:8090/external/weather/page"`.
  - `ABadTicketIsRefusedNotRedirected`: `GET /?gvticket=1.forged` with `Accept: text/html`. Expect `403`.
  - `OnlyAPageVisitIsRedirected` (Theory): `POST /`; `GET /api/x` with `Accept: application/json`. Expect `403` each.
  - `WithoutAKindTheGuardStillRefuses`: `Kind = null`. Expect `403` (unchanged behaviour).
  - `UnpairedTheRootShowsTheWaitingView` stays as is, and must still pass.

- [ ] **Step 2: Run and see them fail**

  Run: `dotnet test tests/Gleanvolt.Providers.Tests --filter "FullyQualifiedName~ProviderPageTests"`

  Expected: the new tests fail (403 instead of 302, or the property is missing); the old ones pass.

- [ ] **Step 3: Implement** the two options, the kind registration in each `AddGleanvolt…Provider`, and the redirect
  branch. Change `Refuse`'s text to `"Open this page from Gleanvolt."`, since a car page isn't the only one.

- [ ] **Step 4: Run** the same filter. Expected: all pass.

- [ ] **Step 5: Commit**: `git commit -m "Provider page: a direct visit is sent to Gleanvolt for its ticket"`

### Task 2: The shared host reads `Gleanvolt:BrowserUrl`; Gleanvolt's login comes back

**Files:**
- Modify: `src/Gleanvolt.Plugins.Hosting/PluginWebHost.cs`: `Build` passes `GleanvoltBrowserUrl` from
  `builder.Configuration["Gleanvolt:BrowserUrl"]` into `UseGleanvoltProviderPage(options => …)`, next to `Unpaired`.
  An empty value means none; a value that isn't an absolute `http(s)` URI throws `InvalidOperationException` at start,
  naming the key.
- Test: `tests/Gleanvolt.Providers.Tests/ProviderPageTests.cs` (host), and
  `tests/Gleanvolt.Hosting.Tests/ExternalProviderPageLoginTests.cs` (new, Gleanvolt side)
- Docs: `docs/PROVIDERS.md` § "The provider's own page": a direct visit is redirected for a ticket; describe
  `Gleanvolt:BrowserUrl`; the loop rule.

**Interfaces:**
- Consumes: `ProviderPageOptions.GleanvoltBrowserUrl` (Task 1).

- [ ] **Step 1: Write the failing tests:**
  - `TheHostPassesTheBrowserUrlToTheGuard`: a `PluginWebHost` app with `Gleanvolt:BrowserUrl=http://gleanvolt.local:8090`
    redirects to that host.
  - `ABrowserUrlThatIsNotHttpStopsTheStart`: `Gleanvolt:BrowserUrl=ftp://x`. `Build` throws, and the message contains
    `Gleanvolt:BrowserUrl`.
  - `TheLoginSendsTheBrowserBackToThePluginPage`: Gleanvolt with the UI login on and a fake weather provider with a
    page attached. An anonymous `GET /external/weather/page` returns `302` to
    `/login?ReturnUrl=%2Fexternal%2Fweather%2Fpage`. Posting the right password with that `ReturnUrl` returns `302` to
    `/external/weather/page`.

- [ ] **Step 2: Run them.** Expected: the host tests fail. If the login test passes already, keep it as a guard and say
  so in the commit message. If it fails, fix the login's redirect in `Login.razor` before going on.

- [ ] **Step 3: Implement**, then run both test projects. Expected: pass.

- [ ] **Step 4: Commit**: `git commit -m "Plugin host: Gleanvolt:BrowserUrl; the login returns to a plugin page"`

### Task 3: `Gleanvolt.Feeds.Hosting`, the feed layer

**Files:**
- Create: `src/Gleanvolt.Feeds.Hosting/Gleanvolt.Feeds.Hosting.csproj`. Copy `Gleanvolt.Cars.Hosting.csproj` with
  `RootNamespace` `Gleanvolt.Feeds`, `PackageId` `Gleanvolt.Feeds.Hosting`, description "Write a Gleanvolt weather,
  solar-forecast or tariff plugin in a few files…", and tags `gleanvolt;weather;forecast;tariff;plugin;provider`.
- Create: `build/Gleanvolt.Feeds.Hosting.targets` (the `Gleanvolt.Plugins` using, as the car layer's does),
  `LICENSE` (MIT), `README.md`
- Create: `FeedPluginHost.cs`, `PluginFeed.cs`, `FeedConnection.cs`, `FeedText.cs`, `Components/FeedFrame.razor`,
  `Components/_Imports.razor`
- Modify: `Gleanvolt.slnx` (add the project); `.github/workflows/release.yml`: add `Gleanvolt.Feeds.Hosting` to the
  pack list (line ~181) and to the nuget.org push list (line ~818)
- Modify: `src/Gleanvolt.Plugins.Hosting/README.md`: add a third bullet for a feed plugin
- Test: `tests/Gleanvolt.Providers.Tests/FeedsHostingTests.cs`, and the bUnit test `FeedFrameTests.cs` in the same
  project; add the project reference.

**Interfaces:**
- Produces:

```csharp
namespace Gleanvolt.Feeds;

public static class FeedPluginHost
{
    public static WebApplicationBuilder CreateWeatherBuilder<TFeed>(string[] args, PluginInfo plugin)
        where TFeed : PluginFeed, IWeatherSource;
    public static WebApplicationBuilder CreateSolarForecastBuilder<TFeed>(string[] args, PluginInfo plugin)
        where TFeed : PluginFeed, ISolarForecastSource;
    public static WebApplicationBuilder CreateTariffBuilder<TFeed>(string[] args, PluginInfo plugin)
        where TFeed : PluginFeed, ITariffSource;
    public static WebApplication Build(WebApplicationBuilder builder); // PluginWebHost.Build(builder)
}

/// The status every feed shows on its page and reports to Gleanvolt.
public abstract class PluginFeed : IPluginStatus
{
    public ProviderStatus? Status { get; }
    public Words? StatusWords { get; }
    public DateTimeOffset? LastPublishedAt { get; }
    public event Action? Changed;
    protected void Healthy();                                    // ProviderStatus(true), no words
    protected void NeedsOwner(Words what, string code);          // NeedsOwner: true, Messages: what.All
    protected void Unhealthy(Words what, string code);
    protected void Published(DateTimeOffset at);                 // sets LastPublishedAt, raises Changed
    protected void RaiseChanged();
}

/// The kind's connection, without its welcome type, for the page.
public sealed class FeedConnection
{
    public bool IsAttached { get; }
    public event Action? Changed;   // on every welcome
}
```

- Each `Create…Builder`:
  - calls `PluginWebHost.CreateBuilder(args, plugin, (s, c) => s.AddGleanvolt<Kind>Provider<TFeed>(c))`
  - registers `TFeed` and `PluginFeed` as the SDK's source instance, as `CarPluginHost` does
  - registers `FeedConnection` over the kind's `…ProviderConnection`
  - registers `PluginStatusReporter<…Welcome>`
- `FeedFrame.razor`:
  - parameters `RenderFragment? ChildContent` (the feed's own view) and `RenderFragment? Settings`
  - renders `<h1>` with the plugin's name and `#status` (waiting, healthy, or `StatusWords`)
  - renders a `Gleanvolt` section: connected or `HostText.NotConnected`, `#last-published` with `HostText.Read` and the
    local time, and `#token-source`
  - then `ChildContent`, then `Settings`
  - marked up like `CarFrame.razor`, refreshing through `ViewerCulture.Wrap`
- `FeedText`: `StatusWaiting` ("Waiting for the first request from Gleanvolt." / "Čeká se na první požadavek
  Gleanvoltu."), `StatusHealthy` ("Publishing to Gleanvolt." / "Posílá data Gleanvoltu."), `LastPublished`
  ("Last sent" / "Naposledy odesláno").

- [ ] **Step 1: Write the failing tests** (`FeedsHostingTests`, the `TestHubs` builder with each kind's real hub
  from `Gleanvolt.Providers.Server`, as `ExternalWeatherHubTests` does):
  - `AWeatherFeedConnectsAndItsStatusReachesGleanvolt`: a test feed calls `NeedsOwner(..., "not-set-up")`; the hub's
    status for kind `weather` has `NeedsOwner == true`.
  - Same for `ASolarForecastFeed…` and `ATariffFeed…` (Theory over the three builders is fine).
  - `TheFeedIsTheSourceTheSdkAsks`: `services.GetRequiredService<IWeatherSource>()` is the same instance as
    `GetRequiredService<PluginFeed>()`.
  - `TheGuardKnowsTheKind`: `IOptions<ProviderPageOptions>.Value.Kind == "weather"` for the weather builder.
  - `FeedFrameTests.TheFrameShowsTheStatusTheLastPublishAndTheSettings`: bUnit, Czech culture. `#status` shows the
    `StatusWords` Czech text, `#last-published` is present after `Published(...)`, and the `Settings` fragment is
    rendered after `ChildContent`.

- [ ] **Step 2: Run them.** Run `dotnet test tests/Gleanvolt.Providers.Tests --filter "FullyQualifiedName~Feed"`.
  Expected: compile failure (the types don't exist yet).

- [ ] **Step 3: Implement** the files above.

- [ ] **Step 4: Run** the filter, then the full solution, Release:
  `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx -c Release`. Expected: all pass.

- [ ] **Step 5: Pack check.** Run `dotnet pack src/Gleanvolt.Feeds.Hosting -c Release -o artifacts/feeds-pack`.
  Expected: the `.nupkg` has an MIT license expression, the README, `build/` and `buildTransitive/` targets, and
  static web assets.

- [ ] **Step 6: Commit**: `git commit -m "Gleanvolt.Feeds.Hosting: feed plugins on the shared plugin host"`

### Task 4: Notes and PR 1

- [ ] **Step 1:** Add a `docs/DECISIONS.md` record. Include:
  - Feeds are a thin layer like cars.
  - A direct visit is redirected for a ticket: no plugin password, and a bad ticket is refused, never redirected.
  - The consequence: while Gleanvolt is down, the page opens only on a still-valid cookie.
- [ ] **Step 2:** Add a `docs/IMPLEMENTATION_LOG.md` entry at the top. Add the feed layer to `docs/PROVIDERS.md`
  § "Writing one in .NET".
- [ ] **Step 3:** Commit, push `feeds-sdk`, and run `gh pr create`. Build the body from the log entry.
- [ ] **Step 4 (gate):** After merge, **ask** before packing `1.3.3-preview.N` from `main` and uploading
  `Gleanvolt.Providers.*`, `Gleanvolt.Plugins.Hosting`, `Gleanvolt.Cars.Hosting`, `Gleanvolt.Chargers.Hosting` and
  `Gleanvolt.Feeds.Hosting` by hand. Note the preview number for Part 2.

## Part 2 — the `gleanvolt-feeds` repository

### Task 5: The skeleton

**Files (all in `~/git/gleanvolt-feeds`):**
- Copy from `~/git/gleanvolt-cars` and adapt names: `Directory.Build.props` (`GleanvoltSdkVersion` = the Part 1
  preview), `Directory.Build.targets`, `NuGet.config`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `docker/Dockerfile`
  (labels → `gleanvolt-feeds`; the comment's example → OpenWeather and 8096), `.github/workflows/ci.yml`,
  `.github/workflows/release.yml`
- Create: `plugins.json`: `[{ "name": "openweather", "project": "OpenWeather", "section": "OpenWeather", "port": 8096 }]`
- Create: `Gleanvolt.Feeds.slnx` (every plugin's projects), and `README.md` modelled on gleanvolt-cars' README:
  - a table of plugin, kind, service, image and port
  - "a solution per plugin"
  - "your own feed in your own repository", pointing to the sample and to the `Gleanvolt.Feeds.Hosting` README
  - opening the page from Settings or at its own address
- `.gitignore` from gleanvolt-cars

- [ ] **Step 1 (gate):** **Ask**, then run `gh repo create mpospisil/gleanvolt-feeds --public --license mit` and clone
  it to `~/git/gleanvolt-feeds`.
- [ ] **Step 2:** Add the files. The CI matrix is `openweather/OpenWeather`, `solar-sample/SolarForecastSample` and
  `tariff-sample/TariffSample`. The image job is for openweather only.
- [ ] **Step 3:** Commit with `git commit -m "The gleanvolt-feeds skeleton"`. Don't push until Task 6 builds.

### Task 6: OpenWeather on the feed layer

**Files:**
- Create: `openweather/Gleanvolt.Plugin.OpenWeather.slnx`
- Create: `openweather/src/Gleanvolt.Plugin.OpenWeather/` with:
  - `Gleanvolt.Plugin.OpenWeather.csproj`: `Microsoft.NET.Sdk.Web`, a `PackageReference` to `Gleanvolt.Feeds.Hosting`
    at `$(GleanvoltSdkVersion)`, `RequiresAspNetWebAssets`
  - `Program.cs`, `OpenWeatherFeed.cs`, `OpenWeatherClient.cs`, `OpenWeatherOptions.cs`, `ApiKey.cs`
  - `Pages/Home.razor`, `Resources/PageText.resx`, `Resources/PageText.cs.resx`
  - `README.md`, moved from Gleanvolt's `plugins/Gleanvolt.Plugin.OpenWeather/README.md`; update the "open the page"
    and Docker sections
- Create: `openweather/tests/Gleanvolt.Plugin.OpenWeather.Tests/`: tests ported from Gleanvolt's
  `OpenWeatherPluginTests.cs`, and the fixtures
- Delete: `PageText.cs`, `Words.cs` and `Components/App.razor`/`Routes.razor`, which the layer and `Directory.Build.targets`
  now provide

**Interfaces:**
- Consumes:
  - `FeedPluginHost.CreateWeatherBuilder<OpenWeatherFeed>(args, new PluginInfo("openweather", "OpenWeather", "OpenWeather", 8096))`
  - `PluginFeed`, and `FeedFrame` (Task 3)
- Produces:
  - `OpenWeatherFeed : PluginFeed, IWeatherSource`, keeping today's behaviour:
    - one read at most per `MinimumTimeBetweenReads` per site
    - `NeedsOwner` for no key, no location or a refused key
    - `Unhealthy` for a rate limit, a changed service, or unreachable
  - `ApiKey`, a wrapper over
    `new SavedSetting(files, "api-key", configuration, "OpenWeather:ApiKey")`, falling back to `OPENWEATHER_API_KEY`
    when that is empty. It is reported through the same `ApiKeySource` (Page, Environment, None). `Changed` calls
    `OpenWeatherFeed.KeyChanged()`.
- `Program.cs` is about 15 lines: the builder, `AddHttpClient<OpenWeatherClient>`, `ApiKey`, `FeedPluginHost.Build`,
  `Run`. Nothing else from today's 100 lines survives.

- [ ] **Step 1: Port the tests.** Copy `OpenWeatherPluginTests.cs` (all nine tests) into the new test project. The test
  `TheReadingIsMappedFieldForFieldAndPassesGleanvoltsChecks` used `Gleanvolt.Hosting.Weather` to validate the reading.
  Replace that with `HelloRules`-style contract checks from `Gleanvolt.Providers.Testing`, if there are weather rules.
  If there are none, assert the mapped fields alone and add a note to Task 9, where Gleanvolt's own validation keeps
  its check.
- [ ] **Step 2: Add the upgrade test** `ADataDirectoryFromTheOldPluginKeepsItsKey`: a temp data directory with an
  `api-key` file written by `ProviderSecretStore` (as the old plugin did). `ApiKey.Current` is that key and
  `Source == Page`.
- [ ] **Step 3: Add the page test** `ThePageShowsTheKeySectionInTheFeedFrame`: bUnit. `#status` is present, the
  key form is under `Settings`, and saving a key calls `KeyChanged` (the status leaves `not-set-up`).
- [ ] **Step 4: Run them.** Run `dotnet test openweather/Gleanvolt.Plugin.OpenWeather.slnx`. Expected: compile failures
  until the plugin is ported.
- [ ] **Step 5: Port the plugin**: the files listed above. Move the page texts into the resx files with the same
  English and Czech wording.
- [ ] **Step 6: Run the tests.** Expected: all pass. Then build the image:
  `docker build -f docker/Dockerfile --build-arg PLUGIN=OpenWeather --build-arg PORT=8096 -t gleanvolt-plugin-openweather:dev .`
  Expected: it builds, and `docker run --rm -p 8096:8096 gleanvolt-plugin-openweather:dev` serves the waiting view on
  `GET /`.
- [ ] **Step 7: Commit** with `git commit -m "OpenWeather on the feed layer"`.

### Task 7: The two samples, with pages

**Files:**
- Create: `solar-sample/` holding `Gleanvolt.Plugin.SolarForecastSample` (port 8104, provider id
  `solar-forecast-sample`, section `SolarForecastSample`)
- Create: `tariff-sample/` holding `Gleanvolt.Plugin.TariffSample` (port 8105, provider id `tariff-sample`, section
  `TariffSample`)
- Each sample gets `.slnx`, `src`, `tests`, `README`, `Pages/Home.razor` in `FeedFrame`, and resx files.
- Move `SampleForecast`, `HourlyPublisher`, `SampleTariff` and `MidnightPublisher` from Gleanvolt's `plugins/`.

**Interfaces:**
- `SampleForecast : PluginFeed, ISolarForecastSource`, with one page setting, `peakWatts`
  (`PluginSettings.Get("peakWatts")`), defaulting to the site's kWp × 1000 × `PeakShare`.
- `SampleTariff : PluginFeed, ITariffSource`, with two page settings, `lowPrice` and `highPrice`, numbers in the
  welcome's currency. Empty means `null` (the owner's shared price).
- Both call `Published(now)` after each publish.

- [ ] **Step 1: Tests:**
  - `ASavedPeakChangesTheNextForecast`
  - `SavedPricesArePublishedOnTheirWindows`
  - `AnEmptyPriceIsTheOwnersSharedPrice`
  - the samples' existing behaviour tests, if Gleanvolt's hub tests covered them: peak at solar noon; the midnight
    split
- [ ] **Step 2:** Run the tests and see them fail. Port the samples. Run the tests and see them pass, on both `.slnx`
  files.
- [ ] **Step 3: Commit** with `git commit -m "The solar-forecast and tariff samples, on the feed layer, with pages"`.

### Task 8: CI green, then the first release

- [ ] **Step 1:** Push `main`. Watch `ci.yml` with `gh run watch`. Expected: three build jobs and the openweather image
  job, all green.
- [ ] **Step 2 (gate):** **Ask**, then tag `openweather-v1.4.0` and push the tag. Watch `release.yml`. Expected:
  - the image `ghcr.io/mpospisil/gleanvolt-plugin-openweather:1.4.0` and `:latest` (amd64 and arm64)
  - three zips, and SHA256SUMS on the GitHub Release
- [ ] **Step 3:** Make the GHCR package public if it isn't already. It was public before, under Gleanvolt; check with
  `gh api`.

## Part 3 — Gleanvolt PR 2: removal (branch `feeds-move` from `origin/main`)

### Task 9: Gleanvolt's hub tests no longer need the plugins

**Files:**
- Create: `tests/Gleanvolt.Hosting.Tests/Fixtures/SampleTariff.cs` and `Fixtures/SampleForecast.cs`. These are the
  sample sources reduced to the `ITariffSource` and `ISolarForecastSource` implementation the tests construct, with
  no page.
- Create: `tests/Gleanvolt.Hosting.Tests/Fixtures/FakeWeatherSource.cs`: an `IWeatherSource` returning a fixed
  `WeatherData` with the fields `ExternalWeatherHubTests` asserts on.
- Modify: `ExternalTariffHubTests.cs`, `ExternalSolarForecastHubTests.cs` and `ExternalWeatherHubTests.cs`: the
  `using`s point to the fixtures. The tests themselves are unchanged, apart from the weather test's fixture values.
- Modify: `tests/Gleanvolt.Hosting.Tests/Gleanvolt.Hosting.Tests.csproj`: remove the three `plugins\…` references.
- Delete: `tests/Gleanvolt.Hosting.Tests/OpenWeatherPluginTests.cs`. Its tests now live in gleanvolt-feeds. Keep the
  Gleanvolt-validation check from Task 6 step 1 here, against `FakeWeatherSource`, if it was dropped there.

- [ ] **Step 1:** Make the edits. Run `dotnet test tests/Gleanvolt.Hosting.Tests --filter "FullyQualifiedName~External"`.
  Expected: the same tests pass, and the counts match before and after.
- [ ] **Step 2:** Commit with `git commit -m "Hub tests use their own fixtures, not the plugins"`.

### Task 10: `plugins/` leaves Gleanvolt

**Files:**
- Delete: `plugins/` (all six folders, including the leftover `bin`/`obj`-only ones)
- Modify: `Gleanvolt.slnx`: drop the three plugin projects
- Modify: `.github/workflows/publish-image.yml`: drop the `plugins` job and its header comment
- Modify: `.github/workflows/release.yml`: drop the steps "Publish the OpenWeather plugin…", "Zip the plugin (Linux)"
  and "Zip the plugin (Windows)", and any plugin zips in the release's file list or SHA256SUMS
- Modify: `.github/workflows/publish-winget.yml`: keep the anchor, but update its comment (no plugin zips any more)
- Modify: `tests/Gleanvolt.Hosting.Tests/DockerfileTests.cs`: drop `ShippedPluginDockerfile` and its assertions. Keep
  the generic data-directory checks if they apply to the controller.
- Modify: `tests/Gleanvolt.Web.Screenshots/Gleanvolt.Web.Screenshots.csproj` and `ProviderPageScreenshot.cs`: drop the
  project reference. Render the OpenWeather page's shape inline in `FeedFrame`'s markup, as the car page is rendered
  (the `Volkswagen` example around line 93).

- [ ] **Step 1:** Make the edits. Run
  `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx -c Release`. Expected: all pass.
- [ ] **Step 2:** Run `grep -rn "plugins/Gleanvolt.Plugin" --include=*.yml --include=*.cs --include=*.csproj --include=*.slnx .`
  Expected: no hits.
- [ ] **Step 3:** Commit with `git commit -m "OpenWeather and the samples move to gleanvolt-feeds"`.

### Task 11: Deploy, docs, manual, PR 2

**Files:**
- Modify: `deploy/docker-compose.yml:274-310` and `deploy/docker-compose.nas.yml:93-117`:
  - the image becomes `…openweather:${OPENWEATHER_PLUGIN_TAG:-latest}`
  - replace the comment about sharing `IMAGE_TAG` with the charger plugins' wording ("released on its own, from
    gleanvolt-feeds")
  - keep `OpenWeather__ApiKey` and the rest of the environment as is
  - add `Gleanvolt__BrowserUrl: ${OPENWEATHER_BROWSER_URL:-}` with a one-line comment
- Modify: `deploy/.env.example`: `OPENWEATHER_PLUGIN_TAG=` and `OPENWEATHER_BROWSER_URL=`, beside the other plugin tags
- Modify: `deploy/README.md`, `docs/NAS.md` and `README.md`, wherever they name `plugins/` or say OpenWeather ships with
  Gleanvolt's tag
- Modify: `docs/PROVIDERS.md` § "Shipped plugins": OpenWeather lives in gleanvolt-feeds
- Modify the manual, en and cs: `setting-up/weather.mdx`, `setting-up/plugins.mdx`, `installation/updating.mdx`,
  `installation/docker.mdx`, `installation/nas.mdx`. Each says that the page opens from Settings or at its own address,
  and documents `OPENWEATHER_PLUGIN_TAG`.
- Retake the weather screenshots, then run `screenshots:check`.
- Modify: `docs/DECISIONS.md` (the move, and the version jump to 1.4.0) and `docs/IMPLEMENTATION_LOG.md`

- [ ] **Step 1:** Make the edits. Run `docker compose -f deploy/docker-compose.yml --profile openweather config`.
  Expected: it is valid, and the image tag is `latest` with no `.env`.
- [ ] **Step 2:** Run `npm run screenshots:check` (in `docs/manual`). Expected: it passes after the retake.
- [ ] **Step 3:** Check that PR 1 is merged and `origin/main` is current. Commit, push `feeds-move`, and run
  `gh pr create`. Build the body from the log entry.

### Task 12: The Pi

- [ ] **Step 1:** After PR 2 merges and `openweather-v1.4.0` is published:
  `ssh martin@192.168.2.7`, then `docker compose pull gleanvolt-plugin-openweather && docker compose up -d gleanvolt-plugin-openweather`.
  Recreate only that container.
- [ ] **Step 2: Verify**, and report each result:
  - the plugin log shows it connected with the paired token (it didn't ask to be paired again)
  - the weather arrives in Gleanvolt within one refresh
  - the page opens from Settings → Plugins
  - in a fresh private window, `http://192.168.2.7:8096` goes to the Gleanvolt login and then back to the plugin
    page, showing the saved key's source as "Page"
