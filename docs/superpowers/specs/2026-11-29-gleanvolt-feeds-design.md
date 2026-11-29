# gleanvolt-feeds: feed plugins like the car and charger plugins, in a repository of their own

Date: 2026-11-29. Repositories: gleanvolt (the SDK's feed layer and page guard, the removal, deploy, tests,
docs) and a new public repository, `gleanvolt-feeds` (MIT). Step 1 of three.

## Intent

Plugins that only bring data into Gleanvolt, such as weather, the solar forecast and electricity prices, should
work like the car and charger plugins, and live in a repository of their own beside `gleanvolt-chargers` and
`gleanvolt-cars`:

- **On start:** a feed plugin starts on its own, finds Gleanvolt, shows the waiting view, and is paired when
  the owner clicks Accept.
- **Its own page:** each one has a page where the owner edits its configuration, such as API keys. Gleanvolt
  shows the page on Settings.
- **Opening the page directly:** the owner can also open the page straight at its own address, for example a
  bookmark of `http://pi:8096`.
- **Releases:** a feed fix ships on its own tag, without a Gleanvolt release, and Gleanvolt stops building
  plugins.

The name is `gleanvolt-feeds`, not `-forecasts`: spot prices (Spotovky.cz, planned) are actual prices, not a
forecast. What sets a feed apart from a charger or a car is that it only supplies data and never controls a
device.

## The three steps

1. **This design:**
   - the SDK gets a feed layer, and a page guard that lets a page be opened directly
   - `gleanvolt-feeds` is created with OpenWeather on that layer, plus the two samples
   - OpenWeather and the samples are removed from Gleanvolt
2. **Later:** Solcast becomes a feed plugin (the Solcast version of #424 and #425) and moves here, with its
   API key and site id on its own page. That needs its own decision first. Solcast is Gleanvolt's only real
   solar forecast, so as a plugin every owner would have to run and pair one more container before Forecasted
   and Targeted can plan, and a fresh install would have no forecast out of the box.
3. **Later:** the tariff contract learns per-slot prices, then a Spotovky.cz plugin is built here. Today the
   tariff kind refuses neighbouring windows on the same rate at different prices
   ([PROVIDERS.md, the tariff kind](../../PROVIDERS.md#the-tariff-kind)). "Actual cost" probably also means
   spot price plus distribution and fees, and those fees would be set on its page.

## Where things are today

- **OpenWeather** ([plugins/Gleanvolt.Plugin.OpenWeather](https://github.com/mpospisil/gleanvolt-feeds/tree/main/openweather)):
  - about 700 lines; references `Gleanvolt.Providers.Client` as a project
  - it sets itself up in about 100 lines of `Program.cs`, with frame-ancestors fixed at startup and its own
    culture cookie, the way the car plugins did before the shared host
  - it has its own page with the API key (`ApiKeyStore` on the SDK's secret store)
  - it pairs by Accept (#464, #470)
  - it ships as `ghcr.io/mpospisil/gleanvolt-plugin-openweather` with Gleanvolt's tag (`IMAGE_TAG`), and as
    zips from `release.yml`
  - it runs as the `openweather` compose profile on port 8096, with its data in `/data`
- **Samples:** `Gleanvolt.Plugin.SolarForecastSample` and `Gleanvolt.Plugin.TariffSample` have no page. They
  are the in-process clients of `ExternalSolarForecastHubTests` and `ExternalTariffHubTests`.
- **The shared host:** `Gleanvolt.Plugins.Hosting` provides:
  - `PluginWebHost.CreateBuilder` and `PluginWebHost.Build`
  - the waiting view
  - `PageFraming`, which follows the pairing
  - `SavedSetting`, `PluginCulture` and `ViewerCulture`, and `Words`
  - Blazor's `App` and `Routes`

  `Gleanvolt.Cars.Hosting` (`CarPluginHost`, `PluginCar`, `CarFrame`) and `Gleanvolt.Chargers.Hosting` are thin
  layers on top of it.
- **The page guard:** `UseGleanvoltProviderPage` (in `Gleanvolt.Providers.Client`). A request with a valid
  `gvticket` gets the `gleanvolt-page-<providerId>` cookie (8 hours), and a request with that cookie is let
  through. Anything else gets **403**, except that an unpaired plugin shows the waiting view. Tickets come from
  Gleanvolt's `/external/<kind>/page`, behind its web login
  ([PROVIDERS.md, the provider's own page](../../PROVIDERS.md#the-providers-own-page)).

## Goals (step 1)

- **A feed layer, `Gleanvolt.Feeds.Hosting`** (MIT, on nuget.org), on `Gleanvolt.Plugins.Hosting`, the way
  `Gleanvolt.Cars.Hosting` is:
  - one host for the weather, solar-forecast and tariff kinds
  - a shared page frame, `FeedFrame`: the plugin's name, its connection and last-publish status, and a slot
    for the plugin's own settings sections
  - a feed's page and status look like a car plugin's
- **Opening the page directly,** in the shared page guard, so cars and chargers get it too:
  - a request with neither a ticket nor the cookie, from a paired plugin, no longer gets 403. It is redirected
    to Gleanvolt's `/external/<kind>/page`, which asks for the Gleanvolt login if needed and sends the browser
    back with a ticket.
  - A bookmark of the plugin's address therefore just works.
  - Gleanvolt's login stays the only one, and there is no new secret.
- **`gleanvolt-feeds`, laid out like `gleanvolt-cars`:**
  - one folder per plugin (`openweather/`, `solar-sample/`, `tariff-sample/`), each with its own `.slnx`,
    `src/`, `tests/` and README
  - root `Directory.Build.props`, `Directory.Build.targets` (PageText from resx) and `NuGet.config`
  - `plugins.json` listing only the released plugins (`openweather`, port 8096)
  - a shared `docker/Dockerfile`, `ci.yml`, and a `release.yml` that runs on `<name>-v<version>` tags
- **OpenWeather rebuilt on the feed layer:**
  - its API key form becomes its settings section in `FeedFrame`, and its texts move to `PageText.resx` and
    `PageText.cs.resx`
  - the key keeps its place in `/data`, so an upgraded install keeps its key
  - it ships as `ghcr.io/mpospisil/gleanvolt-plugin-openweather` (amd64 and arm64), as self-contained zips
    (win-x64, linux-x64, linux-arm64), and as a GitHub Release with SHA256SUMS
- **The samples on the feed layer,** each with a small page of its own (a setting or two, such as the
  simulated peak or the low and high prices, saved with `SavedSetting`). They are the templates Solcast and
  Spotovky.cz start from, and are not released.
- **Gleanvolt's `plugins/` folder is gone.** Its `Gleanvolt.slnx` entries, the plugin job in
  `publish-image.yml` and the plugin zip steps in `release.yml` are removed.

## Non-goals

- Solcast and Spotovky.cz (steps 2 and 3).
- Any change to the weather, tariff or solar-forecast contracts, or to how Gleanvolt uses their data.
- Changing where Settings shows a feed's page. It keeps today's links and frames.
- A login of the plugin's own.

## Anti-goals

- An existing installation that loses its weather or its OpenWeather key after the upgrade. Same image name,
  same port, same `/data` volume, same `openweather` profile.
- A plugin page, or a plugin's API key, that anyone on the LAN can open without the Gleanvolt login.
- A charger or car plugin that behaves differently after the guard change, other than now being openable
  directly.
- Gleanvolt's hub tests losing their end-to-end coverage because their in-process clients left the repo.
- A third copy of the host setup. Feeds use the shared host; nothing is copied from OpenWeather's
  `Program.cs`.

## Approaches

**The repository:**
- **A. Copy the gleanvolt-cars skeleton (chosen).** Known to work, one pattern across three repos, and Solcast
  and Spotovky become one folder and one `plugins.json` line each.
- **B. Move only the source and keep the build in Gleanvolt** (or use a git submodule). Rejected: plugin fixes
  stay tied to Gleanvolt releases.
- **Scope:** weather, solar forecast and tariffs, everything Settings → Forecast & prices takes from a plugin. A
  weather-only repo was dropped because it has no room for Solcast or Spotovky.

**The page:**
- **On the shared host, with a feed layer (chosen).** The owner wants feed plugins to work like the car and
  charger plugins, each with its own page for its configuration. Moving OpenWeather unchanged was rejected for
  that reason.

**Opening the page directly** (the owner wants this):
- **1. Redirect to Gleanvolt for the ticket (my call).** No new secret, and Gleanvolt's login is the only one.
  Cost: while Gleanvolt is down, the page opens only on a still-valid cookie.
- **2. A password per plugin.** Rejected: one more secret per plugin to set, store and reset, and pairing has no
  moment to set it.
- **3. Open on the LAN.** Rejected: API keys readable by anyone on the network, and the account-lockout risk
  the ticket guards against comes back.

## Decided

- The repository is `gleanvolt-feeds`, holding weather, solar forecast and tariffs (the owner).
- Feed plugins are like car and charger plugins, with their own page for their configuration (the owner).
- A plugin's page can be opened directly at its own address (the owner). It works by redirecting to Gleanvolt
  for the ticket (my call, above).
- OpenWeather's first release from the new repo is `openweather-v1.4.0`, above Gleanvolt's last tag (1.3.2),
  so the image's version tags keep moving forward (my call).

## The redirect, in detail

`UseGleanvoltProviderPage` already knows the provider id. It needs two more things:

- **Gleanvolt's browser address.** `ProviderCredentials` knows the endpoint the plugin connects to. A plugin in
  the same compose stack connects to `localhost:8090`, which is the wrong address for a browser on another
  machine. So when the endpoint is a loopback address and the plugin was opened by a LAN name, the redirect
  uses the request's own host name with Gleanvolt's port. That mirrors what Gleanvolt does for a loopback
  `pageUrl` today. `Gleanvolt:BrowserUrl` overrides this when set.
- **The kind.** The redirect goes to `/external/<kind>/page`, and each layer registers its kind.

The redirect is only for a top-level `GET` of a page (`Accept: text/html`), never for static files, `_blazor`
or a `POST`. Gleanvolt's frame opens the page with a ticket, so it isn't redirected then. A reload in the frame
after the cookie has run out (8 hours) has no ticket and is redirected like any visit: the frame goes to
Gleanvolt's `/external/<kind>/page` and comes back with a fresh ticket. A request with a ticket that doesn't
verify is refused, never redirected, so there is no loop.

A valid ticket on a top-level navigation (`Sec-Fetch-Dest: document`, or no `Sec-Fetch-Dest`) is taken out of
the address: the guard sets the cookie and answers 302 to the same path and query without `gvticket`, so a
reload or a bookmark made later holds no ticket that has run out. Inside a frame (any other `Sec-Fetch-Dest`)
the ticket stays, since a cross-site frame over http can't keep the `Lax` cookie.

**Gleanvolt side:** check that `/external/<kind>/page` behaves correctly when it is the redirect's target from
a browser that isn't signed in yet. Its login has to send the browser back there afterwards; check whether it
already does.

## Gleanvolt side

- **SDK:**
  - add `src/Gleanvolt.Feeds.Hosting` (packable, MIT, README) and add it to the nuget.org push list in
    `release.yml`
  - add the redirect to `UseGleanvoltProviderPage`, with tests in the SDK's tests
  - document the feed kinds' host in `docs/PROVIDERS.md`, and the direct-open behaviour under "The provider's
    own page"
- **SDK preview:** `gleanvolt-feeds` builds from a preview of the SDK on nuget.org (now `1.3.3-preview.N`),
  uploaded by hand like the earlier ones. It is permanent, so **only after an explicit yes**.
- **Compose** (`deploy/docker-compose.yml`, `deploy/docker-compose.nas.yml`):
  - the OpenWeather tag becomes `${OPENWEATHER_PLUGIN_TAG:-latest}` instead of `IMAGE_TAG`
  - add `OPENWEATHER_PLUGIN_TAG` to `deploy/.env.example`
  - the plugin's environment follows the shared host's settings (`Gleanvolt__Endpoint`, `Gleanvolt__PageUrl`,
    `Gleanvolt__FrameAncestors`)
  - `deploy/_lib.sh` keeps `openweather` in `KNOWN_PLUGINS`
- **Tests:**
  - small copies of `SampleTariff` and `SampleForecast` move into `Gleanvolt.Hosting.Tests` as fixtures for
    the tariff and solar-forecast hub tests
  - `ExternalWeatherHubTests` gets a minimal fake weather source against `Gleanvolt.Providers.Client.Weather`
  - `OpenWeatherPluginTests` moves to the new repo
  - `DockerfileTests` drops its check of the plugin's Dockerfile
- **Screenshots:** `ProviderPageScreenshot` renders OpenWeather's page shape inline, as it does the car
  plugin's. The page now looks different (`FeedFrame`), so the weather screenshots in the manual (en and cs)
  are retaken. Run `screenshots:check`.
- **Docs:**
  - the manual's weather, plugins, and installation and updating pages (en and cs): OpenWeather's page opens
    from Settings or at its own address, and `OPENWEATHER_PLUGIN_TAG`
  - `docs/PROVIDERS.md` "Shipped plugins" points to `gleanvolt-feeds`
  - update the README, `deploy/README.md` and `docs/NAS.md` where they name `plugins/`
  - add a DECISIONS.md record and an IMPLEMENTATION_LOG.md entry

## Order

1. **Gleanvolt PR 1 (SDK):** `Gleanvolt.Feeds.Hosting` and the redirect. Merge, then the SDK preview (after a
   yes).
2. **`gleanvolt-feeds`:** the repo, OpenWeather and the samples on the preview. Get CI green, then
   `openweather-v1.4.0` (after a yes).
3. **Gleanvolt PR 2 (removal):** `plugins/` goes, along with compose, tests, screenshots and docs. Until
   Gleanvolt's next release, a deploy pinned to `IMAGE_TAG=1.3.2` still pulls the old OpenWeather image of the
   same tag, so nothing breaks in between.
4. **The Pi:** recreate the OpenWeather container from the new image, then check that the key survived, the
   weather arrives, and the page opens both from Settings and at `http://192.168.2.7:8096`.

PRs 1 and 2 each go on their own branch from `main` (no stacked PRs).

## Left to the builder

- The samples' folder names (`solar-sample/` and `tariff-sample/` are suggestions), their ports (outside the
  taken 8090 to 8103), and exactly which settings they offer.
- Whether the shared Dockerfile can be copied from `gleanvolt-cars` as is, or needs the section and port
  parameterised.
- `FeedFrame`'s exact status lines, as long as they read like `CarFrame`'s.
- How much git history to carry over. A plain copy is fine; cars did that.
