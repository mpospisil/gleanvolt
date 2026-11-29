# gleanvolt-feeds: a repository for the data-feed plugins

Date: 2026-11-29. Repositories: gleanvolt (removal, deploy, tests, docs) and a new public repository,
`gleanvolt-feeds` (MIT). Size: a small change, step 1 of three.

## Intent

Plugins that only bring data into Gleanvolt, such as weather, the solar forecast and electricity prices, get
a repository of their own. It sits beside `gleanvolt-chargers` and `gleanvolt-cars` and is laid out the same
way. A feed fix then ships on its own tag, without a Gleanvolt release, and Gleanvolt stops building plugins
itself.

The name is `gleanvolt-feeds`, not `-forecasts`: spot prices (Spotovky.cz, planned) are actual prices, not a
forecast. The line between this repo and the other two is that a feed only supplies data and never controls a
device.

## The three steps

1. **This design:** create `gleanvolt-feeds` with OpenWeather and the two samples, and remove them from
   Gleanvolt.
2. **Later:** Solcast becomes a plugin (the Solcast version of #424 and #425) and moves to this repo. That
   needs its own decision first. Solcast is Gleanvolt's only real solar forecast, so as a plugin every owner
   would have to run and pair one more container before Forecasted and Targeted can plan, and a fresh install
   would have no forecast out of the box.
3. **Later:** the tariff contract learns per-slot prices, then a Spotovky.cz plugin is built here. Today the
   tariff kind refuses neighbouring windows on the same rate at different prices
   ([PROVIDERS.md, the tariff kind](../../PROVIDERS.md#the-tariff-kind)). "Actual cost" probably also means
   spot price plus distribution and fees, which is part of that design.

## Goals (step 1)

- `gleanvolt-feeds`, laid out like `gleanvolt-cars`:
  - one folder per plugin (`openweather/`, `solar-sample/`, `tariff-sample/`), each with its own `.slnx`,
    `src/`, `tests/` and README
  - root `Directory.Build.props`, `Directory.Build.targets` and `NuGet.config` (nuget.org plus the empty
    `artifacts/feed` local folder)
  - `plugins.json` listing only the released plugins (`openweather`, port 8096)
  - a shared `docker/Dockerfile`
  - `ci.yml`, and a `release.yml` that runs on `<name>-v<version>` tags
- OpenWeather ships from there:
  - its image keeps the name `ghcr.io/mpospisil/gleanvolt-plugin-openweather` (amd64 and arm64)
  - self-contained zips for win-x64, linux-x64 and linux-arm64
  - a GitHub Release with SHA256SUMS
- Each plugin references only nuget.org packages (`Gleanvolt.Providers.Client`, and
  `Gleanvolt.Providers.Testing` for tests) at the SDK version `gleanvolt-cars` uses.
- Gleanvolt's `plugins/` folder is gone. The `Gleanvolt.slnx` entries, the plugin job in
  `publish-image.yml` and the plugin zip steps in `release.yml` are removed.

## Non-goals

- Solcast and Spotovky.cz (steps 2 and 3).
- Moving OpenWeather onto the shared `Gleanvolt.Plugins.Hosting`. That needs a feed layer in the SDK and an SDK
  preview. It's worth doing in step 3, when a second real feed exists.
- Any change to the weather, tariff or solar-forecast contracts.

## Anti-goals

- An existing installation that stops getting weather after the upgrade. Same image name, same port, same
  `/data` volume, same `openweather` profile.
- Gleanvolt's hub tests losing their end-to-end coverage because their in-process clients left the repo.

## Approaches

- **A. Copy the gleanvolt-cars skeleton (chosen).** Known to work, one pattern across three repos, and Solcast
  and Spotovky become one folder and one `plugins.json` line each.
- **B. Move only the source; keep the build in Gleanvolt** (or use a git submodule). Rejected: plugin fixes
  stay tied to Gleanvolt releases, which is the problem this solves.
- **Scope:** weather, solar forecast and tariffs, everything Settings → Forecast & prices takes from a plugin.
  A weather-only repo was dropped because it has no room for Solcast or Spotovky.

## Gleanvolt side

- **Compose** (`deploy/docker-compose.yml`, `deploy/docker-compose.nas.yml`): the OpenWeather service's tag
  becomes `${OPENWEATHER_PLUGIN_TAG:-latest}` instead of `IMAGE_TAG`, like the charger and car plugins. The
  comment that says it ships with Gleanvolt's tag goes. Add `OPENWEATHER_PLUGIN_TAG` to `.env.example`.
  `deploy/_lib.sh` keeps `openweather` in `KNOWN_PLUGINS`.
- **Tests:**
  - `ExternalTariffHubTests` and `ExternalSolarForecastHubTests` use `SampleTariff` and `SampleForecast` as their
    clients. Small copies of those two classes move into `Gleanvolt.Hosting.Tests` as test fixtures.
  - `ExternalWeatherHubTests` uses the OpenWeather plugin with OpenWeatherMap faked. It gets a minimal fake
    weather source, written against `Gleanvolt.Providers.Client.Weather`.
  - `OpenWeatherPluginTests` moves to `gleanvolt-feeds/openweather/tests`.
  - `DockerfileTests` drops its check of the plugin's Dockerfile, and the same check goes into the feeds repo.
- **Screenshots:** `ProviderPageScreenshot` stops referencing the plugin project and renders the OpenWeather
  page's shape inline, as the car plugin's page already is. Run `screenshots:check`; the manual's weather pages
  (en and cs) keep their images.
- **Docs:**
  - `docs/PROVIDERS.md` "Shipped plugins" points to `gleanvolt-feeds`.
  - Update the README, `deploy/README.md` and `docs/NAS.md` where they name `plugins/`.
  - The manual's weather and installation/updating pages (en and cs) mention `OPENWEATHER_PLUGIN_TAG` where
    they pin versions.
  - Add a DECISIONS.md record and an IMPLEMENTATION_LOG.md entry.
- **winget:** `publish-winget.yml` keeps its anchor; no plugin zips come from Gleanvolt any more.

## Release order

1. Create `gleanvolt-feeds`, get CI green, and cut `openweather-v1.4.0` (**only after an explicit yes**).
   Starting above Gleanvolt's last tag (1.3.2) keeps the image's version tags moving forward.
2. Merge the Gleanvolt removal PR. Until Gleanvolt's next release, a deploy pinned to `IMAGE_TAG=1.3.2` still
   pulls the old OpenWeather image of the same tag, so nothing breaks in between.
3. The Pi: set `OPENWEATHER_PLUGIN_TAG` if it pins, and recreate the plugin container.

## Left to the builder

- Folder names for the samples (`solar-sample/`, `tariff-sample/` are suggestions), and the samples' ports
  (today they serve no page).
- Whether the shared Dockerfile can be copied from `gleanvolt-cars` as is, or needs the weather section and
  port parameterised.
- How much of the git history to carry over (a plain copy is fine; cars did that).
