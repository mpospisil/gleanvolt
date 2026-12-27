# Implementation log

Reverse-chronological. Newest entry at the top.

---

## 2026-12-27 — A Targeted price limit with nothing to compare with no longer charges at any price (#583)

**The fault.** A Targeted request carries only that its price limit is on; the value is the shared limit, else the
tariff's low price. With `spot` import, one missing price or no tariff there is neither, and the limit resolved to
`null`, which the planner and the price gate both read as *no limit*. The car bought at any price.

**The fix, in two layers.**

- **Refused at the door.** The preview and both start calls answer 400, and Home Assistant's two switches stay off with a
  warning, through one rule: `ChargePriceLimitRules.HasSomethingToCompareWith`. Sun only still wins over the limit, so it
  is never refused for one. The web UI couldn't ask for it already.
- **On never reads as off.** `ChargePriceLimit.Applies` is now just `Enabled`. On without a value forbids every hour in
  the plan and holds the car back live. This covers a running charge whose tariff changes to `spot`, and a request
  resumed from an older build.

**Said, not hidden.** The wait has its own reason, `noLimit`, because "no import price is known" would send the owner to
the wrong setting. `priceLimit.limitPerKwh` in the status can be `null` for it. Both only add to the API, and the
contract and `openapi.json` are regenerated. `gleanvolt-ha` and `gleanvolt-mcp` read neither field.

**Left as it was.** A request that sends its own `maxPricePerKwh` without any tariff still starts, and waits because no
price is known. Fast and SolarGrid already refused to switch on without a value.

**Not tested on hardware**: the tests drive the poll loop with a fake charger.

**Files.** `ChargePriceLimit`, `PriceGate`, `PriceWait`, `ChargePriceLimitRules`, `ChargeControlStatus` (Core);
`TargetedChargeProvider`, `HomeAssistantMqttWorker` (Hosting); `PlanEndpoints`, `ControlEndpoints`, `StatusContracts`
(Api); `PriceLimitOption`, `OverviewNarrative` and their texts in both languages (Web); `docs/HTTP_API.md`,
`docs/HOME_ASSISTANT.md`, `docs/manual/public/openapi.json`; tests.

---

## 2026-12-27 — The HTTP API page is a complete reference, and openapi.json is published

**What.** `docs/HTTP_API.md` is rewritten. It starts with what every call has in common (the key, sending data, units,
errors), then has a section for each of the 33 operations: what it does and whether it writes to a device, the body or
parameters, a `curl` that can be copied, the JSON that comes back, a table of its fields, and the errors. The generated
OpenAPI document is committed as `docs/manual/public/openapi.json`, so the manual's workflow publishes it.

**How it stays right.** `ApiPage` reads the page, and `SchemaCheck` compares it with the generated document.
`HttpApiPageTests` sends every example request to a seeded test host (`DocsInstallation`) and checks that every
operation, object and list of values is described exactly once. Request bodies are compared with the schema too, because
the API ignores a field it doesn't know. The reader also reports what nothing would check, such as an indented block, and a
`curl` the shell would misread. With `GLEANVOLT_API_SAMPLES=<folder>` it also writes the
real responses to files, to copy from. `GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1` now regenerates `openapi.json` too.

**Corrected on the way.**

- The page described a price limit for each mode; there has been one for all modes since #558.
- The OpenAPI introduction said the energy history is in kWh (it is in Wh), named only a SolaX inverter, and said two
  endpoints write to hardware (start, stop, battery hold and the grid export settings can).

**API behaviour worth knowing**, now on the page:

- A `+` in a query string is a space, so a timestamp's offset has to be written as `%2B02:00`; otherwise the call is a 400
  without a body, like any value that can't be read.
- `PUT /battery-hold` and `PUT /charging/until-full` with an empty object count the missing value as `false`.
- `PUT /tariff/settings` removes the low and high price when they are left out, unlike the other settings calls.
- The status an action returns is from the last poll, so it can still show the mode from before.
- A failed stop still selects `off` and removes the request, while the car may go on charging.
- A failed start leaves the mode, but removes the Targeted request or Fast amount set before it.
- A Targeted `priceLimit` that is on, with no shared limit and no low price in the tariff (always so with `spot` import),
  limits nothing.
- An `editable` with a price limit comes back with `lowTariffOnly: true`, so `priceLimit: null` doesn't switch it off.
- `POST /charging/start` with `targeted` doesn't refuse limits that can't be met; `/charging/start/targeted` does.

**No change to any endpoint.** In `src/`, only the OpenAPI introduction and a comment changed.

**Files.** `docs/HTTP_API.md`, `docs/manual/public/openapi.json`, `README.md`, `docs/DECISIONS.md`,
`src/Gleanvolt.Api/GleanvoltApi.cs`, `src/Gleanvolt.Api/ApiOptions.cs`; in `tests/Gleanvolt.Api.Tests/`: `ApiPage.cs`,
`SchemaCheck.cs`, `ApiPageParserTests.cs`, `DocsInstallation.cs`, `HttpApiPageTests.cs`, `PublishedOpenApiTests.cs`,
`RepositoryFiles.cs`, `OpenApiContractTests.cs`.

---

## 2026-12-22 — The Windows image push retries

**What.** The Windows job in `publish-image.yml` now runs `docker push` up to five times, waiting 15, 30, 45 and
60 seconds between attempts, before it fails.

**Why.** From 2026-12-22 every Publish image run on `main` failed in the Windows job, at `docker push`, with GHCR
answering `unknown blob`. The base image (os.version 10.0.20348.6019) and the runner image (windows-2022
20261213.394.1) are the same as in the last good run on 2026-12-17, and nothing in the repo changed the Windows
build. Each failed attempt stopped at a different layer, and a rerun pushed five layers before failing, so the
error is intermittent on the registry's side. GitHub's status page listed no Packages incident. Because the
multi-arch manifest job needs the Windows job, these failures also left `main`'s `latest`/`sha-` tags unpublished,
even though both Linux images pushed.

**Hardware/registry quirk.** A repeated push is cheap: layers already on GHCR are reported as "Layer already
exists" and skipped, so each retry only uploads what the last one did not finish.

**Files.** `.github/workflows/publish-image.yml`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-12-22 — A picture for each charging mode, plainer mode pages, consolidated references

**What.** Each of the five charging modes has a chart of one model day: stacked areas for where the energy goes
(house, home battery, car from the sun, car from the grid, export) and the home battery level in a strip above, with
a one-line caption saying what the mode does. They open each manual mode page (en, cs; light and dark through
Starlight's theme switch), sit together in compact form on **Which mode should I choose?**, and head each
`docs/MODE_*.md` page (`<picture>` with `prefers-color-scheme`).

**The generator.** `docs/manual/scripts/mode-charts/` holds the model (`model.mjs`), the words (`strings.mjs`, en and
cs) and the drawing (`render.mjs`); `scripts/mode-charts.mjs` writes 50 SVGs: `src/assets/diagrams/mode-<mode>{,-small}{,-dark}.{en,cs}.svg`
and `docs/images/mode-<mode>{,-dark}.svg`. No new dependency. `npm run charts` writes them; `npm run charts:check`
(now the first step of `npm run build`) runs the 14 tests and fails on a stale chart. Output is deterministic: one
decimal at most.

**The model day.** 15-minute steps; a clear day with the surplus peaking at 6.5 kW at 13:00 (a hazy day at 3 kW for
Solar + grid); the house at 0.4 kW with breakfast and evening rises; a 9 kWh battery at 25 % at 05:00, charging at up
to 3 kW; a car between 4.1 and 11 kW. Tuned so the charts differ where the modes do: at the planned 40 % the battery was
full by 09:45 and Solar and Forecasted looked the same. Fast is drawn on a morning (07:00–09:00), because by the
afternoon the battery is full and "the battery stays out of it" was invisible. Targeted is plugged in at 14:00, books
the battery from its level then, and paces as the planner's Cheapest does (`TargetedChargePlanner.PaceOverWindow`):
what the sun ahead can't reach is added on top of the sun from now on, and any sun runs at the floor once the sun
can't finish alone, so the chart finishes in the evening and buys nothing at night. (The design asked for a grid block
just before departure; the final review caught that Cheapest doesn't do that, and the manual's "as late as possible"
was corrected with it.)

**Wording (manual, en and cs).** Each mode page opens with the caption sentence and the chart, then **When to choose
it**. Shorter sentences; *surplus* and *battery loan* link to the glossary; "SOC" only in on-screen field names; the
Solar + grid table in plain rows; Targeted's pacing in two plain bullets; Fast's price-limit paragraph rewritten.

**Consolidation (repo).** `docs/MODE_SOLAR.md` is new: the battery gate and its keys moved from `CHARGE_CONTROL.md`,
which keeps what every mode shares. The four other mode pages lost history (issue numbers, "once **Low tariff
only**", "as before") and their design essays, cut to the rule and a sentence of reason; those reasons were already in
`DECISIONS.md`. Every backticked key, default, path and entity name of the old pages is still in the new ones (checked
with `comm` against `origin/main`; only mode names in prose differ), and every `MODE_*.md#…` / `CHARGE_CONTROL.md#…`
link in the repo lands on a heading. Stale names fixed on the way: `WEB_UI.md`'s Targeted row and `CONFIGURATION.md`
said **Low tariff only**; the Solar + grid and Fast pages named the price-limit control "Charge only at or under" (the
UI says **Price limit**).

**Files.** `docs/manual/scripts/mode-charts.mjs`, `docs/manual/scripts/mode-charts/*`, `docs/manual/package.json`,
`docs/manual/src/assets/diagrams/mode-*.svg`, `docs/images/mode-*.svg`,
`docs/manual/src/content/docs/{en,cs}/using/modes/*.mdx`, `docs/MODE_SOLAR.md`, `docs/MODE_FORECASTED.md`,
`docs/MODE_SOLAR_GRID.md`, `docs/MODE_FAST_NO_BATTERY.md`, `docs/MODE_TARGETED.md`, `docs/CHARGE_CONTROL.md`,
`docs/WEB_UI.md`, `docs/CONFIGURATION.md`, `README.md`, `docs/DECISIONS.md`.

---

## 2026-12-17 — The plugin guide: PROVIDERS.md for plugin writers, with a picture

**Renamed.** The page is now `docs/WRITING_A_PLUGIN.md`, after its title. Every link in this repository moved with it
(the docs, the manual, the skills, the package READMEs). `docs/PROVIDERS.md` stays as a short "this page moved" page
with the old section headings, so the plugin repositories' links and the READMEs already published on nuget.org still
land. The README's "Add your own device" has the guide as its own bullet.

**What.** `docs/PROVIDERS.md` is now **Writing a plugin**, for developers, in plain English for readers whose first
language isn't English: one fact per sentence, terms explained once ("kind", "hub", "token", "pairing request",
"ticket"), "plugin" throughout ("provider" only inside code names). It opens with what a plugin is, a picture of how
one works (`docs/images/how-a-plugin-works*.svg`, light and dark), and **Start here**: per kind the package, the plugin
or sample to copy and the AI skill, then five steps. The reference follows in the same order as before; maintainer
details (the pairing waiting list, framing after pairing) moved to a last section.

**Cut and moved.** Issue numbers and history ("before #NNN", "removed in") are gone; the rules they explained stay.
How a shipped plugin runs (images, `linux/amd64`/`arm64`, the localhost endpoint, the release zips) is in
`deploy/README.md`'s Shipped plugins; the guide links there.

**Corrected.** Seven kinds, not five (grid price and inverter were missing from the opening table); the contract
table from the code (tariff 1.4); the shipped list from the plugin repos' main branches, unreleased ones marked
(Alfen, Tesla); the remark that the samples need a copied token (they pair); the protocol's method list gains the
inverter's (`Describe`, `HoldDone`, `ExportDone`, `SetBatteryHold`, `SetExport`).

**Checked.** Every backticked name of the old page is in the new page or in `deploy/README.md`, except two old
release tags. Every `PROVIDERS.md#…` link in this repo and the plugin repos lands on a heading: the kind headings,
`Pairing` and `Shipped plugins` kept their names; `The provider's own page` became `The plugin's own page`, and
`docs/VEHICLE.md` follows. Issue references 41 → 0; sentences over 30 words 55 → 1.

**Files.** `docs/PROVIDERS.md`, `docs/images/how-a-plugin-works.svg`, `…-dark.svg`, `deploy/README.md`,
`docs/VEHICLE.md`, `README.md`.

---

## 2026-12-17 — A picture of Gleanvolt, its plugins and your devices

**What.** One drawing for owners: the internet (optional grid prices, weather, solar forecast; the car maker's
cloud), the home computer with Gleanvolt and a plugin per role (inverter, charger, optional car, optional data
plugins), the web UI, and the devices (panels, inverter, home battery, grid, charger, car). No brand names: brands
grow, and the caption links to Find your device instead. The solar forecast is drawn straight
to Gleanvolt, which reads Solcast itself; only prices and weather arrive through plugins. Shown in the README under the plugins paragraph and above
the table on the manual's "How Gleanvolt connects to your devices", en and cs.

**How.** Hand-written SVG, the same conventions as the gleanvolt-tesla picture: real `<text>`, system fonts, a light
and a dark palette. The README picks one with `<picture>` and `prefers-color-scheme`. The manual shows both and hides
one with Starlight's `light:sl-hidden` / `dark:sl-hidden`, so it follows the site's own theme switch, not only the
system's; checked with the site theme set against the system theme. The Czech copies spread the internet row a
little for "Předpověď výroby".

**Legibility.** At the manual's ~650 px text column the labels are small, so each picture links to its full-size
SVG. `scripts/check-links.mjs` treated every link without `.html` as a folder; a path with a file extension now
resolves to that file, so a link to a picture is checked too.

**Files.** `README.md`, `docs/images/gleanvolt-and-your-devices.svg`, `…-dark.svg`,
`docs/manual/src/assets/diagrams/gleanvolt-and-your-devices{,-dark}.{en,cs}.svg`,
`docs/manual/src/content/docs/{en,cs}/devices/how-it-connects.mdx`, `docs/manual/scripts/check-links.mjs`.

---

## 2026-12-16 — gleanvolt-tesla: a Tesla Wall Connector and car, over Bluetooth

**Why.** Spec: `docs/superpowers/specs/2026-12-16-gleanvolt-tesla-design.md`; plan:
`docs/superpowers/plans/2026-12-16-gleanvolt-tesla.md`; decision in `DECISIONS.md` (same date).

**Built (new repository, `gleanvolt-tesla`).** `tesla-wallconnector` (charger, 8112) and `tesla` (car, 8113) over a
shared car link with two backends: TeslaBleHttpProxy 2.5.0 and an ESP32 with ESPHome. CI, images, release wiring and
the README. Both are **Expected**; every test is synthetic.

**Quirks.**
- The Wall Connector's local API reads only; commands go to the car over Bluetooth, with the Charging Manager key.
- An unreadable sleep status is Rejected and never triggers a `vehicle_data` request, so reading does not wake the car.
- An ESP32 that has not heard from the car is Unreachable, not an empty awake car.
- `ReadSettingsAsync` throws on a null `CurrentAmps` or `ChargingAllowed`, so the plugin always reports both.
- A stop reaches the Tesla only when it is the car charging; a 30 s grace follows the plugin's own stop; a start with
  no vehicle on the Wall Connector fails without contacting the car.

**This change.** Pointers to gleanvolt-tesla, marked expected, plus the decision record and this entry.

**Files.** `README.md`, `docs/SUPPORTED_EVS.md`, `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`,
`docs/manual/src/content/docs/{en,cs}/devices/find-your-device.mdx`, and the spec and plan.

---

## 2026-12-16 — Setup mode lets plugins pair once the password is set (#576)

**What happened.** A fresh Gleanvolt in setup mode took a plugin's knock while it had no password, then redirected
every `/providers/*` request to `/wizard` once the owner set one. The plugin's collect poll never got its token, so
an **Accept** in the UI never reached it; after the wizard and a restart, pairing worked at once.

**Why.** `SetupGate` has two gates. The password gate lets `/api` and `/providers` through (programs behind their
own key or token, #386); the setup-mode gate let only `/api` through. With no password, `passwordFirst` skips the
setup-mode gate, which is why the first knock worked.

**Fixed.** The setup-mode gate lets `/providers` through beside `/api`. Test: in setup mode with a password, the
knock, the collect poll and a hub negotiate are not redirected.

**The client's log.** `SocketsHttpHandler` follows a 302 on a POST, so the plugin never saw one: it got the sign-in
page's HTML with 200, failed to read it as JSON, and logged "Found no Gleanvolt to pair with yet" (and "Lost
Gleanvolt … while waiting for the owner" from the poll), though a Gleanvolt had answered. `ProviderPairing` now
tells a redirect apart, a 3xx not followed or a final address other than the one asked, and says "Gleanvolt at …
redirected the pairing request to …; is its setup finished?" at Information once, then Debug. Matters for plugins
built on the next SDK that meet a 1.5.0 Gleanvolt; the server fix alone needs no plugin update.

**Files.** `src/Gleanvolt.Web/Auth/SetupGate.cs`, `src/Gleanvolt.Providers.Client/ProviderPairing.cs`,
`tests/Gleanvolt.Web.Tests/WebUiSetupGateTests.cs`, `tests/Gleanvolt.Providers.Tests/ProviderPairingTests.cs`.

---

## 2026-12-16 — A skill for writing a charger plugin (gleanvolt-charger-plugin)

**Why.** Every charger is behind a plugin since 1.4, and the chargers README promised a skill like the inverter one.
Spec: `docs/superpowers/specs/2026-12-16-charger-plugin-skill-design.md`; plan:
`docs/superpowers/plans/2026-12-16-charger-plugin-skill.md`.

**Built.** `skills/gleanvolt-charger-plugin/`: `SKILL.md` (11 steps, three routes: here, elsewhere, documentation
only) and two references: `charger-interface.md` (which interfaces are usable and where each starts, the A-Z Crystal
and Tesla Gen 3 as dated dead ends, the status map to OCPP, the map and command worksheets) and `at-the-device.md`
(two rounds for a person at the charger, with a car).

**Charger quirks the skill teaches.**
- A charger that falls back on its own (Alfen's validity time and safe current) needs its state rewritten on
  Gleanvolt's reads, which come every poll whether a mode runs or not (as long as the inverter reads too); never from the plugin's own timer, never in
  dry run, nothing before the first command.
- `suspendedEv` and `finishing` mean the car is done: a waiting or held car is `preparing` or `suspendedEvse`.
- A charger with no pause below its minimum, or no start/stop, gets go-e's remembered pause.
- Many chargers serve one client; the page ports of every plugin repo share one machine, and sample plugins' ports
  are only in the READMEs' tables.

**Tested.** A baseline without the skill (it took the committed design doc, but still mapped a waiting car to
`suspendedEV` and copied the power-based Huawei plugin for an amps charger), then five scenarios with fresh agents:
the Eve on documentation only, the A-Z Crystal and the Tesla (both stop at step 2), an owner in a hurry with a KEBA
(declined, order kept), and an X3-EVC listed as expected (verify, no new plugin). All five passed; their gaps became
fixes: a verify-only path, dated dead ends and an issue search, other documented protocols (UDP), the poll interval,
contradictions in the maker's document as maintainer decisions, exact status names, and the port rule. The plan's
port for the Eve, 8103, was a sample plugin's; it is 8111.

**Final review** (a fresh reviewer against the code). Fixed: the lent computer's dry run was a `.env` key the compose
file ignores (`CHARGE_CONTROL_DRY_RUN` is the one), so round 1 would have run live; modes start on **Charging plan**,
not Overview; **Settings → Car** needs a restart; `PluginHarness` has no dry run (the skill now starts a
`ChargerTestHub` for it); dry run is read from `GleanvoltSession.Welcome`; the whole-repo `.slnx` and both README
tables; giving the charger back after a test; a README sentence on what **Off** does when a stop is held.
**Hardware quirk of Gleanvolt itself:** a Gleanvolt without an inverter reading never reads the charger (the poll
skips the cycle) and starts no mode. The skill borrows the owner's inverter plugin for the test, stopped on their
real Gleanvolt; a simulated inverter is gleanvolt-inverters#4.

**The Alfen trial** (2026-12-16, a fresh session with only the skill, documentation only). It built
gleanvolt-chargers#17, merged: Alfen's *Modbus for ACE* guide as the source, evcc only as a cross-check (its driver
is all rights reserved, so no code was copied), port 8111, everything **expected**, synthetic test data, and the
dry-run guard proven by breaking it on purpose. Its PR lists six decisions for the maintainer (the guide's word order
and address offset, what 0 A does, the applied maximum, B2 read as `preparing`, phase detection). What it hit:
- **A Gleanvolt bug, gleanvolt#576:** in setup mode, once the password is set, `/providers/pairing` is redirected to
  `/wizard`, so the owner's **Accept** never reaches the plugin. The skill now starts the plugin after the wizard,
  the car and the restart, with a `curl` check (400 ready, 302 still in setup mode).
- The page opens from **Settings → Plugins**, not at its own address; the hello-and-page check of the
  documentation-only route needs no inverter.
- No plugin checked dry run before `alfen/`; it is now the example (`session.Welcome is { DryRun: false }`), and the
  starting point for a charger that falls back on its own.
- Alfen's applied maximum follows the plugin's setpoint, so reporting it as `maxCurrentAmps` would cap Gleanvolt for
  good; the skill now says when to leave it out.

**Files.** `skills/gleanvolt-charger-plugin/**`, `skills/README.md`, `docs/manual/src/content/docs/{en,cs}/devices/
add-your-own.mdx`, `docs/RELEASING.md`, `docs/DECISIONS.md`, this log, the spec and the plan.

---

## 2026-12-16 — Plugin skills: the PVPC trial's fixes, and a test Gleanvolt from the zip (#572)

**Why.** A fresh session with only `gleanvolt-grid-price-plugin` 1.0.0 built the PVPC plugin
(gleanvolt-feeds#14). This takes in what it hit, plus the maintainer's decision that plugin skills test without
Docker.

**Found in the trial.**
- The skill's `docker run` had no restart policy. Gleanvolt's Restart exits with 75 (`HostShutdown.RestartExitCode`),
  so the test Gleanvolt stopped after setup.
- While the test Gleanvolt was down, the unpaired plugin knocked on the production Gleanvolt, twice.
  `Gleanvolt:Endpoint` only starts the search (PROVIDERS.md, Pairing).
- Inside Docker's network the test copy advertised itself as `gleanvolt.local`, the same name as the real one. On the
  host network (the zip) it takes `gleanvolt-2.local`.
- There was no bill to check the formula against. The session checked it from the regulator's figures instead: the
  PVPC's step at the punta→llano boundary against the BOE's 2026 tolls and charges.
- It asked about the supplier, though a regulated price doesn't depend on it.
- After pairing, the plugin's own address only says "Open this page from Gleanvolt", and the session didn't know
  that a grid price plugin's page opens on **Grid export**.
- The maintainer asked for a link to the source's own page, with its charts.
- The ESIOS token is optional: import works without it.
- REE updates tomorrow's prices again about half an hour after first publishing them. Gleanvolt's hourly request
  picks that up.

**Changed.**
- `gleanvolt-grid-price-plugin` 1.1.0:
  - a test Gleanvolt from the zip, in a restart loop, with Docker as the alternative;
  - the knock rule;
  - a check without a bill;
  - a regulated price is the same for every supplier;
  - a token-only part is optional;
  - where the page opens;
  - a link to the source;
  - an overnight run over one publication;
  - cleanup.
- `gleanvolt-inverter-plugin` 1.1.0: the same test Gleanvolt "here", with the battery hold's settings on its command
  line, and fixed export prices as the quickest way to get an export price. The "elsewhere" route is unchanged.
- The skills README gains a guideline; DECISIONS.md gains a record.

Checked: the linux-x64 zip runs as described: port 8190, `--Controller:TimeZone`, the setup page, `gleanvolt-2.local`
next to the real one, and a clean exit on SIGTERM. The Windows zip's program is `win-x64/Gleanvolt.Worker.exe`.

**Files.**
- `skills/gleanvolt-grid-price-plugin/SKILL.md`
- `skills/gleanvolt-inverter-plugin/SKILL.md`
- `skills/README.md`
- `docs/DECISIONS.md`

---

## 2026-12-14 — The grid price plugin skill, and the whole-price pattern (#572)

**Why.** A grid price plugin for Spain's PVPC, to be released before the spring solar season, written by a fresh agent
session that follows a new skill, the way the inverter skill was planned. This change is the skill and the
documentation it relies on; the plugin comes from the trial, as a pull request on gleanvolt-feeds that stays unmerged
until the maintainer decides.

**Found.**
- PVPC is published with the network tolls and charges already in it (ESIOS archive 70, `TEUPCB`). Gleanvolt's spot
  import adds the tariff's distribution, so PVPC fits only with distribution set to 0. It is valid today:
  `TariffRules.CheckPrices` rejects only negative prices, so no code change is needed.
- REE's open API (`apidatos.ree.es`) serves the hourly PVPC price and the 15-minute spot price without a token.
- The export price for simplified compensation (ESIOS indicator 1739) needs a free ESIOS token. It is published daily
  at 20:20 Madrid time for the next day: one national hourly series, which can be slightly negative. So export control
  can act on it.
- PVPC has five zones (Península, Canarias, Baleares, Ceuta, Melilla); the Canary Islands are an hour behind.

**Decided.** A second import pattern for grid price plugins: the whole energy price, with the owner's distribution at 0.
Each plugin's README says which pattern it follows. Recorded in DECISIONS.md.

**The skill.** Nine fixed steps:
1. Covered already?
2. The owner's contract: the import pattern and the real export rule, checked against a bill.
3. The price source, on a worksheet; it stops if the export price is known only after the fact.
4. Set up.
5. Start from Spotovky.
6. Check slot by slot against the official publication on a **separate local Gleanvolt** in Docker (never the
   owner's: Gleanvolt takes one grid price plugin and never rewrites a recorded price), and then the resolved prices on
   `/api/v1/grid-prices/timeline`: distribution not counted twice, and the export sign kept. Export control's dry run
   can't be checked there: with no inverter plugin it decides nothing.
7. Fixtures for clock changes, negative prices, a missing tomorrow and errors.
8. The repo's standard.
9. The pull request.

Its rules forbid invented prices and keep the export sign. The owner types tokens only on the plugin's page.

**Files.**
- `skills/gleanvolt-grid-price-plugin/SKILL.md` and `references/price-source.md`
- `skills/README.md`
- `docs/PROVIDERS.md`
- `docs/CONFIGURATION.md`
- `docs/DECISIONS.md`
- the manual's Prices and Add your own device pages (en, cs)
- the design and the plan in `docs/superpowers/`

---

## 2026-12-14 — DECISIONS: the plugin-first docs' reference corrected

**Why.** The 2026-12-14 decision cited #563–#567 for the plugin-first documentation; #563–#566 are unrelated (the docs
went to main as direct commits). **Files.** `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-12-14 — The manual: publish documentation written after a release as that release's

**Why.** The plugin-first documentation landed after 1.5.0, but `/v1.5/` and `/latest/` are built from the tag, so
readers of the released manual didn't see it and the new `/latest/…/devices/add-your-own/` links were dead. Decision:
DECISIONS.md, 2026-12-14.

**How.** `.github/workflows/docs.yml`: the manual run has a `ref` input. With it, both jobs check out that commit
instead of the tag, and the build job first checks the tag exists, is an ancestor, and that nothing under `src/`,
`deploy/`, `tests/Gleanvolt.Web.Screenshots/` or `tests/Gleanvolt.Web.Tests/` changed since it. The gh-pages commit
message now names the commit built (it named the dispatching commit, also wrong for a plain tag rebuild).

**Verified.** actionlint; the guard's diff run locally: main vs v1.5.0 passes (only docs, scripts and one test
removed), main vs v1.4.0 is refused (274 files under `src/`). After merge: run *Manual* with tag `v1.5.0`, ref `main`.

**Files.** `.github/workflows/docs.yml`, `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-12-13 — Documentation: plugins first, the review's minors

**Why.** The whole-change review of the plugin-first documentation left minor findings.

**How.** The manual says *accept* (not "let it in") and "small programs, one for each device" (en + cs); the Czech
*Add your own device* names PROVIDERS.md "příručka pro psaní pluginů"; `skills/README.md` says one plugin skill
exists; `docs/SUPPORTED_PV_SYSTEMS.md` asks again for only the serial's first characters and the DSP/ARM firmware.
In the plugin repositories: the EMMA deploy setting (gleanvolt-inverters#3), a blank line (gleanvolt-chargers#16).

**Verified.** Manual build (links, skills), screenshots check, `DocLinkTests`.

---

## 2026-12-13 — Documentation: plugins first

**Why.** The documentation read as a SolaX controller. Since 1.5 every device connects through a plugin, which is the
main benefit: anybody can connect their own inverter, charger or car. The docs now say so first, and lead builders
(a .NET developer, or anyone with an AI agent and Gleanvolt's skills) and owners to the right page. Design:
`docs/superpowers/specs/2026-12-13-plugin-first-docs-design.md`; decision: DECISIONS.md, 2026-12-13.

**How.**
- **Manual (en + cs):** a new sidebar group *Devices and plugins* after Welcome, with
  `devices/how-it-connects`, `devices/find-your-device` (one row per kind, linking each plugin repository's list) and
  `devices/add-your-own` (with an AI agent, in .NET, test on the real device, hand it in). Welcome leads with
  plugins and drops the brand lists; preparing-devices keeps its one-line-per-brand table, alphabetical, each row
  linking the plugin's page, and loses the brand sections (moved to the plugin READMEs); the inverter, charger and
  car pages' *Which plugin* tables become a link to Find your device; Plugins links Add your own device; the glossary
  gains *Plugin*.
- **README:** a new opening paragraph on plugins, an *Add your own device* section, and *Devices with a plugin
  today* (one line per kind, linking its repository) in place of the copied hardware tables.
- **Reference pages:** `SUPPORTED_INVERTERS.md`, `SUPPORTED_CHARGERS.md`, `HUAWEI_SETUP.md` point to the plugin
  repositories; `SUPPORTED_PV_SYSTEMS.md` keeps the status meanings, what Gleanvolt needs, connecting, helping and
  the sources; `SUPPORTED_EVS.md` part 2 points to gleanvolt-cars and keeps the credential rule; `CHARGER_SETUP.md`
  gains the safeguards bullet; `BATTERY_HOLD.md` links the Huawei plugin's page.
- **Removed:** `tests/Gleanvolt.Hosting.Tests/DocIncludeTests.cs` and `scripts/sync-doc-includes.sh`; no page has
  include blocks any more.
- **skills/README.md:** a line on what the plugin skills are for, linking Add your own device.
- **Plugin repositories** (separate pull requests, merged first): gleanvolt-inverters#3, gleanvolt-chargers#15,
  gleanvolt-cars#10, gleanvolt-feeds#13 restructure each README (the plugins, other authors, your device isn't
  here?) and take the device setup that left Gleanvolt's docs.

**Quirks.** The manual publishes `main` to `/next/` and a release to `/latest/`; the plugin READMEs and the README link
`/latest/.../devices/add-your-own/`, which answers from the next release on. The wiki change waits for that release.

**Verified.** `npm run build` in `docs/manual` (every link in 90 pages, the skills' manual links);
`npm run screenshots:check` (unchanged); `dotnet test -c Release` (DocLinkTests cover the shrunk pages).

---

## 2026-12-12 — Skills: gleanvolt-install and gleanvolt-setup 1.5.1

**Why.** #532 moved both skills to 1.5 for the inverter plugins. What 1.5 added afterwards was missing:
Spotovky (spot import and export prices, gleanvolt-feeds), the site's currency (#524), and the price pages
(#558, #560). The install skill's examples also still named 1.4.0 releases, and two lines still put the
device search in the wizard.

**How.**
- **gleanvolt-install:**
  - offers `spotovky` beside `openweather`, with its repository (gleanvolt-feeds), its port (8106) and its
    Windows program, and hands over to the Prices page;
  - the examples name 1.5.0 releases;
  - "the setup wizard can't find the inverter" and "the wizard's device search" now say the plugins.
- **gleanvolt-setup:**
  - asks for the currency, written to the setup file as `Tariff:Currency`; the example passes
    `setup --validate` on 1.5.0;
  - points prices to the tariff or to Spotovky, which are not in the file;
  - adds Spotovky to the plugins section, with the import-price choice and its distribution prices as the
    Prices page describes them;
  - adds the currency to the wizard's Site step;
  - links the price limit and the prices in the closing report.
- Both skills go to `metadata.version` 1.5.1. `gleanvolt-min` stays 1.5.

**Verified.** `node scripts/check-skills.mjs` (frontmatter, limits, every manual link). The setup file example
was validated with the 1.5.0 `setup --validate`. A fresh agent session on the skill test Pi was not run (see
RELEASING.md, "Agent skills"); that is the step before uploading to Agensi.

**Files.** `skills/gleanvolt-install/SKILL.md`, `skills/gleanvolt-setup/SKILL.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-12-12 — Release notes for 1.5

**Why.** Before cutting 1.5.0: the notes `release.yml` writes still described 1.4. They named only the charger
plugins, called the 1.4 charger removal the breaking change, and said nothing about #532, which removes the built-in
inverter drivers.

**How.** The notes' Plugins section lists every plugin family by its `GLEANVOLT_PLUGINS` name and repository
(inverters, chargers, cars, feeds). It states 1.5's breaking change: the old `Pv:Inverter` device keys are ignored with
a startup warning, the deploy scripts move a Pi onto the plugin, and the search and snapshot moved to each plugin's
page. It also gives a one-line list of 1.5's other changes. No winget claim, because some plugin winget packages are
still in review. `RELEASING.md`'s list of plugin repositories gains gleanvolt-inverters.

**Files.** `.github/workflows/release.yml`, `docs/RELEASING.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-12-12 — Manual: the HA integration's one Price limit (gleanvolt-ha 0.5.0)

**Why.** gleanvolt-ha 0.5.0 (gleanvolt-ha #11) replaces Fast, SolarGrid and Target max price with one **Price limit**
number, following #558, and removes the three from the registry. The manual's Home Assistant page still named them.

**How.** The page's price limit bullet (en, cs) now names **Price limit** / **Cenový limit** as the one value, the
mode switches as its on/off, links the Price limit page, needs integration 0.5.0, and says the three old numbers are
gone, so automations and dashboards that used them need the new one.

**Files.** `docs/manual/src/content/docs/{en,cs}/setting-up/home-assistant.mdx`.

---

## 2026-12-12 — MODE_TARGETED: the price limit is one value

**Why.** `docs/MODE_TARGETED.md` still described #382's per-request price limit ("Charge only at or under", a Home
Assistant **Target price limit** number), left out of #558 and noted in the manual PR #560.

**How.** The price limit paragraph now says what `TargetedChargeProvider.Resolve` does: a request carries only its
on/off, the value is the one set on Settings (`price_limit_max`, `maxPricePerKwh`), read at every replan; a started
request with its own value sets the one value, and a preview with one plans with it (#561); with no value set, on means the tariff's low price, or no limit while
the tariff has no import prices.

**Files.** `docs/MODE_TARGETED.md`.

---

## 2026-12-12 — A quote with its own price limit plans with it (#561)

**Why.** Since #558 the price limit is one value for every mode and a running targeted request carries only its on/off.
A started request sent with its own `maxPricePerKwh` makes that the shared value (`TargetedRequests.AdoptPriceLimitValue`)
and plans with it, but a preview with the same value planned with the stored one: `Resolve` returns the shared value
whenever one is set. With 4.80 stored, a quote under 2.10 promised every hour and the start then kept to the low one.

**How.** `TargetedChargeProvider.Preview` builds the plan with `ResolveQuote`: a limit that is on and carries a value
plans with that value; anything else goes through `Resolve` as before. Nothing is stored by a preview. A running
request still follows the shared value at every replan, so a new value on Settings reaches it.

**Docs.** `docs/HTTP_API.md`'s `priceLimit` bullet described the pre-#558 behaviour; it now says how a request relates
to the one value, and what a preview and a start do with their own.

**Not here.** gleanvolt-mcp#35 tells the model a quote's `maxPricePerKwh` is ignored while a value is set; true until
this ships, and its recommended route (set the value, then quote with the limit on) works either way.

**Files.** `src/Gleanvolt.Hosting/Targeting/TargetedChargeProvider.cs`,
`tests/Gleanvolt.Hosting.Tests/TargetedChargePreviewTests.cs`, `docs/HTTP_API.md`.

---

## 2026-12-12 — Manual: price pages re-split, Assist (MCP), plugin release links

**Why.** #536–#559 changed how prices work, and the manual's price text was patched along the way: the price limit
and the import/export choices sat in **Grid tariff**, the **Grid prices** page came before it in the menu, and some
wording was out of date. The MCP server (gleanvolt-mcp 1.0.0) lets Home Assistant's Assist control Gleanvolt, and the
manual didn't mention it. Plugin pages linked to repos but rarely to their releases. Design:
`docs/superpowers/specs/2026-12-12-manual-prices-mcp-releases-design.md`.

**How.**
- **Prices, three pages in setup order** (en, cs): **Grid tariff** holds only the low/high hours and the tariff
  plugin; **Prices** (slug `setting-up/export-price` kept, so links don't break) holds the import price (fixed, or spot
  plus distribution) and the export price (plugin, or fixed) and connecting Spotovky; **Price limit** (new,
  `setting-up/price-limit`) holds what it is, how to set it, what is compared and how each mode uses it. The Fast,
  Solar + grid and Targeted pages keep only their mode's behaviour and link to it.
- **Wording fixed.** "Charge only at or under" / "Nabíjet jen při ceně nejvýše" → **Price limit**; Fast said the
  plugin's price plus distribution applies "with a grid price plugin", which is only true with spot import; the tariff
  plugin section no longer offers spot prices as its example (they come from a grid price plugin).
- **Assist (MCP)** (new, `setting-up/assist-mcp`, en, cs): a separate `docker run` with writes on, chosen over an `mcp`
  compose profile (a compose/script change that NAS and Windows wouldn't get) and over host networking with loopback
  trust (only works when Home Assistant runs in Docker on the same host). Checked against Home Assistant's MCP page:
  the integration is **Model Context Protocol Client** (2025.2+), the agent option is **AI tools**, and it re-reads
  the tool list every 30 minutes, so the page says to reload the integration after recreating the server. A caution
  box says Home Assistant can't send a token, so anyone on the network can use the server.
- **Releases.** **Plugins** gets a "Where to get plugins" table (chargers, inverters, cars, feeds, mcp); charger,
  inverter and car pages link to their repo's releases.

**Not done.** `docs/MODE_TARGETED.md:80` still says "Charge only at or under"; the gleanvolt-mcp README's tool table
describes per-mode price limits (out of date since #558).

**Files.** `docs/manual/astro.config.mjs`; under `docs/manual/src/content/docs/{en,cs}/`: `setting-up/price-limit.mdx`
and `setting-up/assist-mcp.mdx` (new), `setting-up/{grid-tariff,export-price,settings,plugins,charger,inverter,car,home-assistant}.mdx`,
`using/modes/{fast,solar-grid,targeted}.mdx`, `using/energy.mdx`; link text in `using/grid-export.mdx` and
`installation/{docker,nas,linux,windows,updating}.mdx` (en).

---

## 2026-12-11 — Spot import has its own distribution prices

**Why.** On Settings → Forecast & prices, switching the import price from **Fixed, from the tariff** to **Spot**
relabelled the two boxes as distribution but kept their values: one stored pair meant the whole price on Fixed and the
distribution on Spot. A low-tariff price of 1 CZK/kWh showed up as a distribution of 1. Decision record: same date.

**How.**
- **Core.** `TariffSettings` gains `DistributionLowPerKwh`/`DistributionHighPerKwh`, and `ImportLowPerKwh`/
  `ImportHighPerKwh`, the pair the import pricing uses. `PricesIn` answers that pair, so `TariffSchedule`,
  `GridPriceResolver`, `ChargePriceLimitRules` and Home Assistant are unchanged. `TariffRules.CheckPrices(settings)`
  checks only the pair in use, against `TariffFields.DistributionLow/High` on Spot.
- **File.** `tariff.json` writes `distributionLowPerKwh`/`distributionHighPerKwh`. A file without them on Spot import
  reads its low/high price as the distribution, and keeps it as the fixed price too.
- **API.** `TariffSettingsRequest`/`Response` carry the distribution. A PUT takes it only with `importPricing`, as it
  takes export prices only with `exportPricing`. `GET /tariff`'s `lowPricePerKwh`/`highPricePerKwh` are the pair in
  use, as before. OpenAPI contract regenerated.
- **Web.** `TariffEditorForm` shows the fixed pair on Fixed and the distribution pair (`#tariff-distribution-low/high`)
  on Spot, each with its own text and parse check; switching shows each pricing's own values.

**Not done.** The MCP server's `set_tariff` sends low/high and no `importPricing`, so on Spot import it now sets the
fixed price, not the distribution; its tool text and contract copy need a follow-up in `gleanvolt-mcp`.

**Files.** `src/Gleanvolt.Core/Models/TariffTable.cs`, `src/Gleanvolt.Core/Configuration/TariffRules.cs`,
`src/Gleanvolt.Hosting/Tariff/TariffSettingsFile.cs`, `src/Gleanvolt.Api/Contracts/TariffContracts.cs`,
`src/Gleanvolt.Api/Endpoints/TariffEndpoints.cs`, `src/Gleanvolt.Web/Components/TariffEditorForm.razor`, tests in Core,
Hosting, Api and Web, `tests/Gleanvolt.Api.Tests/OpenApiContract.json`, `docs/CONFIGURATION.md`, `docs/HTTP_API.md`,
the manual's grid-tariff and export-price pages (en, cs).

---

## 2026-12-11 — One price limit for every mode, set on Settings

**Why.** On the Pi a FastNoBattery charge waited through a whole low-tariff afternoon. The tariff's low import price is
3.574 CZK/kWh. The Fast tab's price limit field prefilled it formatted to two decimals, so ticking the box saved 3.57,
and the gate held every slot because 3.574 > 3.57. The status read "Import price 3.57 above 3.57, no price known after
16:50": both numbers rounded, and the time was the end of the 48-hour horizon with no date. The owner wanted one value
for every mode, typed once on Settings, with each mode keeping only its tick. Design:
`docs/superpowers/specs/2026-12-11-shared-price-limit-design.md`; plan: `docs/superpowers/plans/2026-12-11-shared-price-limit.md`.

**How.**
- **Core.** `PriceText.Format` writes a price with 2–4 decimals (`0.00##`). `PriceWait` uses it, and when the known
  prices reach the 48 h horizon with nothing under the limit it says "nothing at or under the limit in the next 48 h".
  A horizon end on another day carries its date.
- **Settings.** `IChargePriceLimitSettings` gains `MaxPerKwh`, `SetMax`, `SetEnabled` and `Changed`; `LimitFor(mode)` still
  answers a `ChargePriceLimit`, so `PriceGate` and the strategies are unchanged. `charge-settings.json` gets
  `priceLimitPerKwh`; every save also writes the value into the per-mode entries and the old flags, for an older build.
- **Migration.** Runs only when an earlier build left something: a per-mode value, or a low-tariff flag with no limit
  saved. The value becomes the tariff's low import price, else Fast's, else SolarGrid's. A fresh install has no value.
  A cleared value stays cleared.
- **Clearing** is refused (`RefusedInUse`) while Fast or SolarGrid is ticked, or while a running Targeted charge has its
  tick on. A finished target's request stays set, so only a running one counts.
- **Targeted.** A request carries its on/off; `TargetedChargeProvider.Resolve` compares with the shared value at every
  replan, so a new value reaches a running target, and a request saved with its own value no longer uses it.
- **API.** `/charging/price-limit` has a top-level `maxPricePerKwh` and `clearMaxPricePerKwh`. A per-mode value is a
  deprecated alias that sets the one value; different values in one request are a 400. A started targeted request's
  value, sent with the limit on, becomes the one value; a preview sets nothing.
- **Home Assistant.** New number `price_limit_max` (step 0.001). The per-mode and target numbers are deprecated aliases
  that show and set it; the target number now applies at once instead of being held for **Activate target**. Number
  states keep four decimals.
- **Web.** `PriceLimitForm` is the first section of Settings → Forecast & prices. `PriceLimitOption` on the Plan tabs
  is a tick and a label stating the value, with a link to Settings; greyed out with no tariff or no value.
  `Units.PricePerKwh` no longer rounds to the hundredth.

**Found on the way.** The Home Assistant number states were written with `0.##`, so Home Assistant showed the same
rounded 3.57. The first form parsed with the handler's culture, which in a live circuit need not be Czech, so "3,574"
could be refused; it now replaces the comma, as the tariff form does.

**Review.** A fresh reviewer read the whole branch. Fixed: clearing while a running target held the value, the comma,
and a targeted request with its limit off changing every mode's value. Deferred as minor: the PUT can write part of a
request before a 400 (a clear refused after a tick change, or no tariff); a form's unsaved typing can be replaced
when a tick changes elsewhere; the migration log doesn't mention a dropped SolarGrid value; Home Assistant's step is
0.001 against four kept decimals.

**Not here.** gleanvolt-ha (one number entity) and gleanvolt-mcp (`gleanvolt_set_price_limit` with one value, the
OpenAPI copy regenerated) follow in their own repos; until then they work through the aliases.

**Files.**
- Core: `Models/PriceText.cs` (new), `Strategies/PriceWait.cs`, `Interfaces/IChargePriceLimitSettings.cs`,
  `Configuration/ChargePriceLimitRules.cs`.
- Hosting: `Tariff/ChargePriceLimitSettings.cs`, `Resume/ChargeSettingsFile.cs`, `Targeting/TargetedChargeProvider.cs`,
  `HomeAssistant/HaDiscovery.cs`, `HomeAssistant/HomeAssistantMqttWorker.cs`.
- Api: `Contracts/ControlContracts.cs`, `Endpoints/ControlEndpoints.cs`, `Endpoints/PlanEndpoints.cs`.
- Web: `Components/PriceLimitForm.razor` (new), `Components/Plan/PriceLimitOption.razor`, `Components/Pages/ForecastPrices.razor`,
  `Components/Units.cs`, `Resources/PlanText(.cs).resx`, `Resources/SettingsText(.cs).resx`.
- Tests across Core, Hosting, Api, Web and Screenshots; `tests/Gleanvolt.Api.Tests/OpenApiContract.json`.
- Docs: `docs/HOME_ASSISTANT.md`, `docs/DECISIONS.md`, the manual (en, cs: grid tariff, settings, fast, solar-grid,
  targeted, choosing, updating, home-assistant) and its screenshots, with `settings-price-limit.png` new.

## 2026-12-11 — A skill for writing an inverter plugin (`gleanvolt-inverter-plugin`)

**Why.** Every inverter Gleanvolt doesn't support needs a plugin, and the people who own one are mostly not
developers. The skill lets their agent write it, prove it on the device and open a pull request on
gleanvolt-inverters. Its first real use is a friend's GoodWe GW10K-ET, through two lendings of a Pi. Design:
`docs/superpowers/specs/2026-12-11-inverter-plugin-skill-design.md`; plan: `docs/superpowers/plans/2026-12-11-inverter-plugin-skill.md`.

**How it was tested.** A skill is tested on agents, not code. A fresh agent with no skill planned the GoodWe job
first (the baseline), and made nine mistakes:
- it planned its own Python probe beside the plugin;
- it would have built on GoodWe's UDP 8899;
- it misread what Gleanvolt does without a charger;
- it had no dry run and no write-back of a lasting setting;
- it would have called the hold done;
- it guessed the page port from one repo;
- it had no Czech text, fixtures or `plugins.json`;
- it asked for access to the friend's network instead of planning rounds;
- it guessed the repo layout wrong.

Then four fresh agents with only the skill planned four cases:
- GoodWe at a friend's place;
- a dongle that only answers on UDP 8899, with Home Assistant also reading;
- an owner pushing to turn the hold on with a wrong battery sign;
- a SolaX X3-Hybrid G4 that's already listed.

All four followed the order and avoided the baseline's mistakes. Each found gaps, which were fixed:
- a model listed as expected gets a verify path;
- both states are re-checked after a fix;
- the dongle is settled before the computer leaves;
- the export part comes from solax-inverter;
- the search behind **Find the inverter** is adapted;
- cross-building and `docker save`/`load` are spelled out;
- ports are read from all four repos.

A second GoodWe run found more:
- whose consent counts at a friend's inverter;
- the season, since winter may delay the sunny rounds for weeks;
- Docker on the lender's machine;
- the unit id when sources disagree;
- that the export "maximum" is the owner's original limit and must never be a bigger one;
- a readings re-check before round 2 switches anything;
- logs over a long loan.

**What the code showed.** The export design of 2026-12-07 had a **Hand back to the inverter** button. Today's UI has
none: unticking **Enable export control** sends `Release`, which writes the maximum back
(`GridExportCoordinator.cs`). The skill, the handout, the spec and the plan say that. The plan first assumed the
battery hold couldn't be asked for; the final review found **Charging plan → Battery discharge hold**, which holds by
hand without a car (`PollingService.cs`, `_batteryHold.Hold || auto`). The skill now verifies the hold with it, and
the round 2 handout has an optional hold part. The review also found: CI's matrix and the root solution must list a
new plugin; the export limit the plugin reads must be compared with the app before Gleanvolt writes it back; the
elsewhere route must ask what else reads the inverter; the button is **Search**; `PageUrl` for a plugin on another
machine; and the handouts no longer say to unplug the computer to stop a write.

**Files.**
- New: `skills/gleanvolt-inverter-plugin/SKILL.md` and its `references/at-the-device.md` and
  `references/register-map.md`.
- Changed: `skills/README.md` (the row; `references/` allowed), `docs/RELEASING.md` (how this skill is checked),
  `docs/DECISIONS.md`.
- The design and the plan.

Not yet on Agensi: that waits for the GoodWe trial and for 1.5.

---

## 2026-12-11 — /tariff's descriptions name JSON fields, not C# members

**Why.** The OpenAPI document renders a `<see cref>` in a doc comment as the member's C# type and name. Three of
`/tariff`'s descriptions came out as "per kWh in string TariffResponse.Currency", "(the windows', decimal?
TariffResponse.LowPricePerKwh and decimal? TariffResponse.HighPricePerKwh)" and "(see GridPricing
TariffResponse.ImportPricing)". Two came with #553; the first dates from #265. They reached gleanvolt-mcp's
contract copy in its #30.

**How.** Those crefs in `TariffContracts.cs` became `<c>` with the JSON name (`currency`, `windows`, `now`,
`unavailable`, `lowPricePerKwh`, `highPricePerKwh`, `importPricing`), and `Spot` became `spot`, the value as sent.
Text only: the shape-only `OpenApiContract.json` does not change.

**Left as is.** Three enum descriptions from Core still name C# members (`EvChargerStatusExtensions.IsCarKnownDisconnected`,
`VehicleSourceState.Degraded`, `WeatherSource.External`). Their crefs serve the code they sit in, and they render
without the type prefix.

**Files.** `src/Gleanvolt.Api/Contracts/TariffContracts.cs`.

---

## 2026-12-10 — The manual caught up with 1.5; Spotovky gets an install path (#541, #542, #543, #545, #546, #547, #548, #551)

**Why.** Two agents compared the manual with the code deployed on the Pi (`sha-b4f0a8f`) and filed what disagreed.
These are the documentation findings, plus the deploy gap for the only released grid price plugin.

**What changed.**
- **#542, deploy:**
  - `spotovky` is in `KNOWN_PLUGINS`, and both compose files have a `gleanvolt-plugin-spotovky` service under the
    `spotovky` profile. Port 8106, `SPOTOVKY_PLUGIN_TAG`, `plugins/spotovky`; the NAS init container chowns it.
  - `.env.example`, deploy/README.md and docs/NAS.md describe it.
  - Linux uses the existing installer's `--repo mpospisil/gleanvolt-feeds --port 8106`, so gleanvolt-plugin-release
    needs no new release.
- **#542, manual:**
  - The install steps for every platform, on the grid prices page and the install pages.
  - privacy.mdx names spotovky.cz and drops "Nothing else is ever contacted".
  - index.mdx lists spot prices among what uses the internet.
- **#541 and #551:**
  - A new *After a restart* section on charging-plan.mdx: the charger is paused first, and which modes resume
    however long Gleanvolt was off (Targeted, Fast with a departure, Forecasted Until full) and which only within
    12 hours. A mode's battery hold comes back; a manual hold doesn't. The charge is split into two sessions.
  - settings.mdx, setup-wizard.mdx, first-charge.mdx, troubleshooting.mdx, battery-hold.mdx and sessions.mdx follow.
    They no longer say "comes back with charging off".
- **#543:**
  - The export-price page is titled *Grid prices* (the slug is kept, so links hold). It says what the import price
    does to the price limit.
  - The plugin lists name the inverter.
  - The Energy table's price columns appear with a fixed export price too.
- **#545:** home-assistant.mdx lists the price-limit entities (gleanvolt-ha 0.4.0) in place of the low-tariff-only
  switches.
- **#546:**
  - Forget is on the Inverter, Charger, Car and Grid prices rows.
  - "Only one charger plugin" became "One plugin of each kind".
  - inverter.mdx says how to change the inverter plugin.
- **#547:** accepting a plugin needs sign-in unless `Web:RequireAuthentication=false`.
- **#548:**
  - the wizard has no Car step; only the password is required; Settings → Installation → Inverter;
  - no banner on every page; Solcast about every 3 h by day;
  - `BatteryHold__DryRun=false`; export control by plugin capability; the Grid export menu rule;
  - the export limit among what Gleanvolt sets; the None tariff provider; the car needs no choice;
  - car plugins instead of a Home Assistant car feed; forecast plugins; one `GLEANVOLT_PLUGINS` separator;
  - and the Czech-only gaps in cs/settings.mdx: the screenshot, the restart sentence, a dead link, the inverter.

**Quirks.**
- The Pi runs Spotovky as a container started by hand, under the same container name the compose service uses.
  Before adding `spotovky` to the Pi's `GLEANVOLT_PLUGINS`, remove that container. Its data is already in
  `/opt/gleanvolt/plugins/spotovky`.
- The manual builds with every link resolving, and `screenshots:check` passes.

**Files.** `deploy/_lib.sh`, `deploy/docker-compose.yml`, `deploy/docker-compose.nas.yml`, `deploy/.env.example`,
`deploy/README.md`, `docs/NAS.md`, `docs/DECISIONS.md`, and en and cs manual pages: index, privacy, troubleshooting,
installation/{docker,nas,linux,windows,updating}, setting-up/{export-price,plugins,settings,setup-wizard,inverter,car,
grid-tariff,solar-forecast,home-assistant}, using/{charging-plan,sessions,energy,battery-hold,grid-export,forecast,
overview}, how-it-works/basics, and partials/first-charge.

---

## 2026-12-10 — Plugin texts and startup lines that said the wrong thing (#546, #549, #550)

**Why.** These are three small findings from comparing the manual with the deployed code, all in what Gleanvolt
says rather than what it does.

**What changed.**
- **#546:** when Accept is greyed because a plugin of the same kind is remembered, the text said "another charger
  plugin" for every kind: inverter, car and grid price too. It now says "another plugin of this kind" (en and cs).
- **#549:**
  - The blind-meter warning ("this inverter does not report its output per phase") was logged at start, before an
    inverter plugin had said what it can do, so it was false for solax-inverter. It is now said once, at the first
    reading without per-phase output.
  - The grid export startup line says support is known once the plugin connects, instead of "does not support it".
  - Two log lines became whole sentences: the charger plugin's current and allow/stop lines, which started in lower
    case outside dry run; and the night forecast refresh, which said "around first light" when the six-hour cap
    made it come earlier.
- **#550:** the Overview's grid export warnings said "Grid export tab"; it is a page. Fixed in en and cs, in the
  API descriptions and comments, and in the manual's quotes.

**Quirks.**
- The issue also said the `export-price` remembered plugin was not carried over to `grid-price`. That was decided in
  #536 (the plan's "removed, not aliased; Spotovky re-paired once"), and `GridPriceHubTests` pins it. A carry-over
  was tried and reverted, and the issue says so.
- The screenshots check passes: none of the changed strings is in a picture.

**Files.** `src/Gleanvolt.Web/Resources/SettingsText*.resx`, `src/Gleanvolt.Web/Resources/DashboardText*.resx`,
`src/Gleanvolt.Infrastructure/EnergyStateReader.cs`, `src/Gleanvolt.Hosting/Inverters/ExternalInverterDriver.cs`,
`src/Gleanvolt.Hosting/GridExport/GridExportCoordinator.cs`, `src/Gleanvolt.Hosting/Chargers/ExternalChargerDriver.cs`,
`src/Gleanvolt.Hosting/SolarForecastRefreshWorker.cs`, API descriptions, tests, and
`docs/manual/src/content/docs/{en,cs}/using/grid-export.mdx`.

---

## 2026-12-10 — Under spot import, the price now is the whole price (#544)

**Why.** Under spot import the tariff's prices are only the distribution. Three places still showed
`TariffTimeline.PriceAt()` as what a grid kWh costs: the Overview's tariff line, the MQTT `grid_price` sensor and
`GET /tariff`'s `now.pricePerKwh`. Step 5 had moved only gleanvolt-ha to `/grid-prices/timeline`.

**What changed.**
- `GridPriceTimelineSourceExtensions.PriceAtAsync` (Core) reads one moment from `IGridPriceTimelineSource`.
- Overview: the page reads the resolved price at most once a minute, or again when the stretch ends, and
  `TariffNarrative.Describe` shows it in place of the tariff's own. An unknown price is left out.
- MQTT: `HomeAssistantMqttWorker` resolves the price on each publish and passes it to `HaDiscovery.StateJson`.
  An unknown price leaves `grid_price` absent, so Home Assistant reads it as unknown.
- API:
  - `GET /tariff`'s `now.pricePerKwh` is the resolved import final.
  - A new `importPricing` field says when the tariff's own prices (windows, low and high) are distribution only.
  - The deprecated `PUT /charging/low-tariff-only` under spot import now says to use `/charging/price-limit`. It
    used to say "Enter the tariff's prices first" to an owner whose prices were entered.
- Docs: HOME_ASSISTANT.md (Grid price) and HTTP_API.md (`GET /tariff`). The OpenAPI contract gained `importPricing`.

**Quirks.**
- Under fixed import the resolved price is the tariff's own, so nothing changes for the Pi, which uses fixed import.
- The windows' prices stay the tariff's on purpose: `/tariff` describes the tariff, and the whole price per stretch
  is on `/grid-prices/timeline`.
- gleanvolt-mcp keeps a copy of the OpenAPI document. The new field is additive, so its copy can follow at its next
  regeneration.

**Files.** `src/Gleanvolt.Core/Interfaces/GridPriceTimelineSourceExtensions.cs`, `src/Gleanvolt.Web/Components/TariffNarrative.cs`,
`src/Gleanvolt.Web/Components/Pages/Dashboard.razor`, `src/Gleanvolt.Hosting/HomeAssistant/HaDiscovery.cs`,
`src/Gleanvolt.Hosting/HomeAssistant/HomeAssistantMqttWorker.cs`, `src/Gleanvolt.Api/Contracts/TariffContracts.cs`,
`src/Gleanvolt.Api/Endpoints/TariffEndpoints.cs`, `src/Gleanvolt.Api/Endpoints/ControlEndpoints.cs`, tests, the
OpenAPI contract, `docs/HOME_ASSISTANT.md`, `docs/HTTP_API.md`.

---

## 2026-12-10 — The charger is paused on shutdown again (#540)

**Why.** Every stop, restart or update during a charge left the car charging under the last setpoint. The pause on
shutdown failed with `ChargerNotConnectedException` (Pi logs, 2026-11-28 and 2026-12-09), because SignalR had already
closed the charger plugin's connection.

**What changed.**
- `BeforeConnectionsClose` (new, Hosting) registers work on `ApplicationStopping` once the host has started, so it
  runs before SignalR's own callback closes the connections.
- `PollingService`:
  - takes `IHostApplicationLifetime` and registers its shutdown through the hook;
  - stops its loop (bounded at 10 s), writes the mode file, pauses the charger and releases the battery hold;
  - leaves `StopAsync` running the same work, once, for a host without a lifetime.
  - The battery hold's release now has its own 10 s deadline instead of the host's token.
- Tests (`ExternalChargerTests`, on the real charger hub with a plugin on the ordinary SDK):
  - once the host is stopping, a pause fails, which is the bug;
  - work registered through the hook pauses the charger through the plugin.

**Quirks.**
- `IHostApplicationLifetime.StopApplication` runs every `ApplicationStopping` callback on the calling thread, in
  reverse order of registration. SignalR registers its callback while the pipeline is built, which is before
  `ApplicationStarted`, so a callback registered from `ApplicationStarted` runs first.
- The docs already promised the pause (docker.mdx, settings.mdx, updating.mdx, the UI's restart text), so the manual
  needed no change.

**Files.** `src/Gleanvolt.Hosting/BeforeConnectionsClose.cs`, `src/Gleanvolt.Hosting/PollingService.cs`,
`tests/Gleanvolt.Hosting.Tests/ExternalChargerTests.cs`, `docs/DECISIONS.md`.

---

## 2026-12-10 — Grid prices, step 5: the clients follow the price limit

**Why.** Step 5 of the [grid price plan](superpowers/plans/2026-12-10-grid-price.md). Steps 1–4 changed the API
that gleanvolt-ha and gleanvolt-mcp call. This step makes those two clients use it. This repo changes only its
documentation of the integration.

**What changed.**
- **gleanvolt-ha #9.** On an installation whose `/status` carries `priceLimit`, the integration creates:
  - **Fast/SolarGrid price limit** switches and **Fast/SolarGrid max price** numbers, which read and write
    `/charging/price-limit`;
  - **Target price limit** and **Target max price**, sent as `editable.priceLimit`;
  - **Grid price** from `/grid-prices/timeline`, with distribution included, and a new **Export price**;
  - `max_price_per_kwh` on the service actions.

  These replace the low-tariff-only switches. Older installations keep the switches. Manifest 0.4.0.
- **gleanvolt-mcp #29.**
  - `gleanvolt_set_price_limit` replaces `gleanvolt_set_low_tariff_only`.
  - `gleanvolt_grid_prices`, which reads the timeline, replaces `gleanvolt_export_prices`.
  - `gleanvolt_tariff` reads the price limits.
  - The targeted tools take `maxPricePerKwh`.
- **Docs.** HOME_ASSISTANT.md, the sections on the integration and its entity table.

**Quirks.**
- A limit sent as on with no price means the low tariff's price, or a 400 when the tariff has none. Both clients
  therefore send each mode's whole limit: the HA switch sends the stored max, and the MCP set tool reads the limits
  and then writes them. A bare `enabled: true` would otherwise replace the owner's max price.
- Both clients gate on the field, not the version, as the charger-availability entities did: a build from main
  reports `x.y.0-dev`. The Pi pins 1.4, so its behaviour has to stay as it is. The MCP server still sends
  `lowTariffOnly` as it is, not as a `priceLimit`, because 1.4 would silently ignore a `priceLimit`.
- The contract copies were regenerated with a temporary `ApiTestHost` fact in `Gleanvolt.Api.Tests`, so no Solcast
  call was spent. The fact was then removed.
- HA tests run in `python:3.13` under Docker with a cached venv volume, because the machine has only Python 3.10.
- Fixed a test from step 4. `TariffRegistrationTests` used the default `data/charge-settings.json` under the test's
  content root, which every run shares. Step 4 made the first run save the converted limit as Off, so every later
  local run read that file and lost the upgrade note. CI was unaffected because each run starts from a fresh
  checkout. The test now gives the file its own temp path.

**Files (this repo).** `docs/HOME_ASSISTANT.md`, `docs/superpowers/plans/2026-12-10-grid-price.md`,
`docs/IMPLEMENTATION_LOG.md`, `tests/Gleanvolt.Hosting.Tests/TariffRegistrationTests.cs`.

---

## 2026-12-10 — Grid prices, step 4: low tariff only becomes a price limit; export price basis

**Why.** Step 4 of the [grid price plan](superpowers/plans/2026-12-10-grid-price.md). With every import price resolved
(step 3), "low tariff only" became one question about price. The owner chose a single rule over the design's rule
kinds: charge only while the **final import price** is at or under a limit; low tariff only is the limit at the low
tariff's price.

**What changed.**
- **Core.** `ChargePriceLimit(Enabled, MaxPerKwh)`; `PriceGate.For(limit, prices, now)` joins the stretches at or
  under the limit and answers allowed, the next change, and why (`AboveLimit`, `NoPrice`); `PriceGate.Forbidden`
  gives a Targeted plan its forbidden windows (above the limit or unpriced). `PriceWait` is the wait text and
  `ChargerWait` rule for Fast, SolarGrid and Targeted ("Import price 4.80 above 2.10 until 22:00"; "no price known
  after HH:mm"). `ChargePriceLimitRules` checks a limit (needs a max on, within ±100 even while off, needs a tariff)
  and converts low tariff only. `ChargeControlStatus.PriceLimit`; `lowTariff` is filled from it. Targeted constraints
  carry `PriceLimit` (sun only drops it). `GridPriceTimeline.ExportPrices/ImportPrices(PriceBasis)`.
  `TariffGate`, `TariffWait` and `ILowTariffSettings` are gone.
- **Hosting.** `ChargePriceLimitSettings` replaces `LowTariffSettings`: a saved limit wins, else the old saved bool or
  the config seeds the low price (persisted), else an upgrade note. Saving writes the old bool too, for a rollback.
  The poll reads 48 hours of resolved prices every cycle, gates the mode, and hands them to the Targeted plan.
  A Targeted request saved with `lowTariffOnly` loads as on with no price, read as the low price at plan time.
  HA: `fast_price_limit`/`solar_grid_price_limit`/`target_price_limit` switches and `_max` numbers; the old
  switches are aliases. Grid export: `PriceBasis` (saved), refused as spot under fixed export prices; the coordinator
  compares with the basis in force and reports it.
- **API.** `GET`/`PUT /charging/price-limit`; `/charging/low-tariff-only` deprecated (OpenAPI flag); Targeted
  `editable.priceLimit` (range-checked; wins over `lowTariffOnly`); status `priceLimit`; grid export `priceBasis`.
- **Web.** `PriceLimitOption` (Fast, SolarGrid, Targeted) replaces `LowTariffOption`: the box is prefilled with the
  low price, refusals are said under it, the state line names the price. Grid export: **Compare with** (final/spot),
  and the chart draws the price on that basis. Energy: dotted spot lines when the prices carry them.
- **Docs.** HTTP_API.md (with the behaviour changes), HOME_ASSISTANT.md, CONFIGURATION.md, the three mode docs,
  DECISIONS.md; manual en + cs (Fast, SolarGrid, Targeted, choosing, grid tariff, grid export, energy, updating) and
  screenshots.

**Quirks.**
- `HaDiscovery`'s static fields initialise in order: `PriceLimitControls` must sit above `NumberObjectIds`, which reads
  it, or the type initialiser throws (every HA test failed until it moved).
- A limit with no known price now waits; low tariff only with no tariff used to charge at any hour.
- The gleanvolt-ha integration still uses the low-tariff aliases; step 5 moves it.
- The review found two upgrades that would never charge: a tariff with only the low price entered (it prices
  nothing), and import priced by Spot (the tariff's low price is distribution). The low-tariff limit now needs both
  prices and Fixed import everywhere it is read, and a conversion that finds none is saved off.

**Verification.** `dotnet test Gleanvolt.slnx -c Release`: all suites pass. `npm run screenshots:check`: passes.

**Files.** `src/Gleanvolt.Core/{Models/ChargePriceLimit.cs,Models/PriceGate.cs,Models/ChargeControlStatus.cs,Models/TargetedChargeConstraints.cs,Models/GridPriceTimeline.cs,Models/GridExport.cs,Models/TariffTimeline.cs,Models/ChargingControlDecision.cs,Strategies/PriceWait.cs,Strategies/{Fast,SolarGrid,Targeted}ChargingController.cs,Configuration/ChargePriceLimitRules.cs,Interfaces/IChargePriceLimitSettings.cs,Interfaces/IGridExportSettings.cs}`
(deleted `Strategies/TariffWait.cs`, `Interfaces/ILowTariffSettings.cs`),
`src/Gleanvolt.Hosting/{Tariff/ChargePriceLimitSettings.cs,PollingService.cs,ChargingControlCoordinator.cs,Targeting/TargetedChargeProvider.cs,Resume/*,HomeAssistant/*,GridExport/*,GleanvoltHostingExtensions.cs}`
(deleted `Tariff/LowTariffSettings.cs`),
`src/Gleanvolt.Api/{Contracts/*,Endpoints/{ControlEndpoints,GridExportEndpoints,PlanEndpoints}.cs}`,
`src/Gleanvolt.Web/{Components/Plan/PriceLimitOption.razor,Components/Plan/*Tab.razor,Components/OverviewNarrative.cs,Components/ExportDayChartSeries.cs,Components/ExportPriceSection.razor,Components/ChartText.cs,Components/Pages/{Dashboard,Energy,GridExport}.razor,Resources/*,wwwroot/css/site.css,wwwroot/js/charts.js}`
(deleted `Components/Plan/LowTariffOption.razor`), and the tests beside each.

---

## 2026-12-10 — Grid prices, step 3: the tariff's pricing kinds and the price resolver

**Why.** Step 3 of the [grid price plan](superpowers/plans/2026-12-10-grid-price.md): the owner says how each direction
is priced, and every consumer gets the same final import and export price per slot.

**What changed.**
- **Core.** `GridPricing { Fixed, Spot }`; `TariffSettings.ImportPricing` (Fixed), `ExportPricing` (Spot) and the
  export low/high prices; `TariffRules.CheckPricing` (a negative export price is an error; Spot import or Fixed
  export without a tariff, and Fixed export without prices, are warnings). `TariffWindow` carries an optional
  export price. `GridPriceResolver.Resolve` cuts at every slot and window edge (compared by UTC ticks), drops
  slots in another currency and stretches with no price at all, and flags `UsesTariffPrices`.
  `ITariffSchedule.TimelineFor(day)`, `IGridPriceTimelineSource`, and `GridPriceFeed.ExportPriceConfigured`.
- **Contracts.** `Tariff` 1.4: `TariffWindow.ExportPricePerKwh`. `ExternalTariffRules` checks it for absurd values,
  refuses neighbours on one rate with different export prices, and joins only equal ones. The hub and
  `external-tariff.json` carry it.
- **Hosting.** `TariffSettingsFile` reads and writes the four fields (an unknown kind falls back to the default).
  `GridPriceTimelineSource` reads the store when a direction is Spot, takes each local day's windows (the current
  timeline where it reaches, else `TimelineFor`), and logs store failures instead of throwing. Grid export control
  reads export finals from it and runs on Fixed export prices without a plugin; `GridExportSettings` reads the tariff,
  so switching export control on (page, API, HA) is accepted on fixed export prices too. Where the current
  timeline reaches a day only partly (an external tariff pushed yesterday), the rest of that day comes from
  `TimelineFor(day)`.
- **Web.** Settings → Forecast & prices: a Fixed/Spot choice per direction; import prices are labelled distribution
  under Spot; export prices appear under Fixed, and are checked only then, so a hidden bad value never
  blocks Save. A warning shows only for Spot import without a plugin; the default
  Spot export without a plugin gets a quiet hint. Energy: the chart is "Export and prices" and draws the import
  price dashed; a past day priced from the tariff carries a note. The Grid export section and its "no price" text
  cover fixed prices.
- **API.** `GET /api/v1/grid-prices/timeline` (resolved prices per stretch). The tariff settings request and response
  carry the pricing fields; a PUT without `importPricing` keeps it, and one without `exportPricing` keeps all export
  settings. `/tariff` and its windows report the export price. The energy day and `/export-prices` use the
  resolver. OpenAPI regenerated.
- **Docs.** CONFIGURATION.md, PROVIDERS.md, HTTP_API.md, DECISIONS.md; manual en + cs (grid tariff, export price, grid
  export, energy) and screenshots `energy`, `settings-tariff`, `settings-tariff-external`.

**Quirks.**
- The resolver ignores slots in a currency other than the site's; a currency change loses earlier export prices.
- The tariff sample plugin can't send export prices until an SDK preview carries `Tariff` 1.4.

**Verification.** `dotnet test Gleanvolt.slnx -c Release`: all suites pass. `npm run screenshots:check`: passes.

**Files.** `src/Gleanvolt.Core/{Models/TariffTable.cs,Models/TariffTimeline.cs,Models/GridPriceTimeline.cs,Models/GridPriceFeed.cs,Models/GridExport.cs,Strategies/GridPriceResolver.cs,Configuration/TariffRules.cs,Configuration/ExternalTariffRules.cs,Interfaces/ITariffSchedule.cs,Interfaces/IGridPriceTimelineSource.cs}`,
`src/Gleanvolt.Providers.Contracts/Tariff.cs`,
`src/Gleanvolt.Hosting/{GridPrices/GridPriceTimelineSource.cs,GridExport/GridExportCoordinator.cs,Tariff/*,GleanvoltHostingExtensions.cs}`,
`src/Gleanvolt.Web/{Components/TariffEditorForm.razor,Components/ExportPriceSection.razor,Components/ExportDayChartSeries.cs,Components/ChartText.cs,Components/Pages/Energy.razor,wwwroot/js/charts.js,Resources/*}`,
`src/Gleanvolt.Api/{Contracts/*,Endpoints/*}`, and the tests beside each.

---

## 2026-12-10 — Grid prices, step 1: the `grid-price` kind replaces `export-price`

**Why.** Gleanvolt needs the final import and the final export price for every slot, whatever the owner's contract
is, and needs to let a rule judge by the final or the spot price
([design](superpowers/specs/2026-12-10-grid-price-design.md),
[plan](superpowers/plans/2026-12-10-grid-price.md)). This first step widens the plugin kind, the store and the API.
The tariff's pricing kinds, the price resolver and the grid energy rule (which replaces *low tariff only*) follow.

**What changed.**
- **Contract and SDK.** `Gleanvolt.Providers.Contracts.GridPrice`: `GridPriceContract` (`grid-price` 1.0,
  `/providers/grid-price`), `GridPriceSlot(Start, End, Import?, Export?)` and `GridSlotPrice(SpotPerKwh,
  FinalPerKwh)`. Also renamed: `IGridPriceSource`, `GridPriceProviderConnection`,
  `AddGleanvoltGridPriceProvider`, `FeedPluginHost.CreateGridPriceBuilder` and `GridPriceDataRules`, which
  adds the new "neither an import nor an export price" check.
- **Core.** `GridPrice` and `GridSlotPrice`, where spot is nullable because migrated history has none.
  `GridPriceRules` is `ExportPriceRules` plus the no-direction check, with the absurd-price check applied to every
  value present. `GridPriceFeed`, and `GridPrices.ExportFinal`, the one projection every export consumer
  reads through. `IGridPriceStore` and its `GetExportSlotsAsync` extension. The service text keys moved from
  `ExportPrice_*` to `GridPrice_*` (en + cs).
- **Store.** Schema v3: a `grid_prices` table (import and export, spot and final, all nullable), filled from
  `export_prices`. The old table is kept, though nothing writes it any more, so that a v2 build started on the
  file after a rollback still finds it. The version is read again under the write lock, so the energy monitor
  and an early reader starting together migrate once. Both cases are tested on a hand-built v2 database.
- **Hosting.** `GridPriceHub` (the display name is "Grid price") and `GridPriceRefreshWorker` live in
  `Gleanvolt.Hosting.GridPrices`. The namespace is plural because a `GridPrice` namespace would hide the Core
  type in every `Gleanvolt.Hosting.*` file. Grid export control, the energy monitor's pruning, the Energy page
  and the Grid export section read the store through the export projection. An old `ExternalProviders:export-price`
  remembered id is harmless and is ignored.
- **Web.** The plugins list names the kind "Grid prices" ("Ceny elektřiny"). The Grid export section keeps its
  element ids, so anchors and the manual's links still land.
- **API.** `GET /api/v1/grid-prices` returns import and export per slot. The range rules are shared with
  `/export-prices` (`PriceRange`). `/export-prices` answers with export final prices and is marked deprecated
  in the OpenAPI document. `OpenApiContract.json` was regenerated: the diff only adds the new operation and its
  three schemas.
- **Docs.** PROVIDERS.md (the grid price kind), HTTP_API.md, DECISIONS.md, the package READMEs, and the manual's
  plugins page (en + cs). Screenshots were regenerated: `settings-external-providers`, plus the `grid-export`
  fingerprint.

**Quirks.**
- Contract and Core both have a `GridSlotPrice`. Files that import both alias one of them.
- Until Spotovky moves to `grid-price` (gleanvolt-feeds, after an SDK preview), a site on this build has no export
  prices and grid export control holds export off. Don't move the Pi to this build before then.

**Verification.** `dotnet test Gleanvolt.slnx -c Release`: all suites pass. `npm run screenshots:check`: passes after
regeneration.

**Files.** `src/Gleanvolt.Providers.Contracts/GridPrice.cs`, `src/Gleanvolt.Providers.Client/GridPrice/`,
`src/Gleanvolt.Providers.Testing/GridPriceDataRules.cs`, `src/Gleanvolt.Feeds.Hosting/`,
`src/Gleanvolt.Core/{Models/GridPrice.cs,Models/GridPriceFeed.cs,Models/ExportPrice.cs,Configuration/GridPriceRules.cs,Interfaces/IGridPriceStore.cs}`,
`src/Gleanvolt.Infrastructure/Monitoring/SqliteEnergyIntervalStore.cs`, `src/Gleanvolt.Hosting/GridPrices/`,
`src/Gleanvolt.Hosting/{GleanvoltHostingExtensions.cs,GridExport/*,Monitoring/EnergyMonitorWorker.cs}`,
`src/Gleanvolt.Web/{Components/*,Resources/ServiceText*.resx,Resources/SettingsText*.resx}`,
`src/Gleanvolt.Api/{Contracts/GridPriceContracts.cs,Endpoints/GridPriceEndpoints.cs,Endpoints/ExportPriceEndpoints.cs,Endpoints/EnergyEndpoints.cs,GleanvoltApi.cs}`,
and the tests beside each.

---

## 2026-12-10 — Export price charts: the review's minors after #534

**Why.** The minors deferred from #534's final review. Checking the first one in headless Chrome found a worse bug
beside it: on the Energy page's *Export and price* chart any gap in the day turned every bar into a hairline.

**What changed.**
- *Bars at a gap* (`charts.js`). uPlot sizes bars by the narrowest spacing between points that have a value, and
  counts `null` as a value, so the closing points a second apart at a gap set the width of every bar. The bar
  series now passes `undefined` on those points, which uPlot leaves out. Seen before and after in a scratch page;
  JS has no test suite here.
- *A priced quarter before an unpriced one* (`ExportDayChartSeries`). Gets a closing point a second before the next
  quarter starts, holding its price, so the price line reaches the slot's end instead of stopping at its start.
- *An empty day* (`Energy.razor`). Moving to a day with nothing recorded now disposes both uPlot instances; they
  used to stay alive, resize listeners and all, after their elements were gone.
- *Overlapping price loads* (`ExportPriceSection`). Each load takes a number; one that a newer load has overtaken
  is dropped when it answers, so a slow answer cannot put back the prices a newer one replaced. The test holds one
  store query open with a gate in `FakeExportPriceStore`.
- *Nav link* (`GridExportNavLink`). The status and provider events now update the state and compare on the
  dispatcher, against the answer last rendered, instead of each comparing on its own thread. No test reproduces the
  race deterministically; the existing link tests cover the behaviour.
- *49-hour window.* A test for the autumn clocks-change day; the code was already right.

**Files.** `src/Gleanvolt.Web/wwwroot/js/charts.js`, `Components/ExportDayChartSeries.cs`,
`Components/ExportPriceSection.razor`, `Components/Layout/GridExportNavLink.razor`, `Components/Pages/Energy.razor`;
tests in `EnergyPageTests`, `ExportDayChartSeriesTests`, `ExportPriceChartSeriesTests`, `ExportPriceSectionTests`,
`Fakes.cs`; `docs/manual/src/assets/screenshots/fingerprints.json` (charts.js is in every fingerprint; no picture
changed).

---

## 2026-12-09 — Export price charts: prices on Grid export, export and price on Energy

**Why.** #520 drew the export price on the Energy day chart as a third axis, and the export price plugin's section
sat on Settings, away from the page that acts on the price. The owner asked for simpler charts: each answers one
question, and the prices sit beside the control that uses them. Spec and plan:
`docs/superpowers/specs/2026-12-09-export-price-charts-design.md`, `docs/superpowers/plans/2026-12-09-export-price-charts.md`.

**What changed.**
- **Energy day chart** (`EnergyChartSeries.cs`, `charts.js`): #520's price line, scale and axis reversed exactly.
- **Energy, *Export and price*** (`ExportDayChartSeries.cs`, `renderExportDayChart`, `Energy.razor`): shown on days
  with price slots. Bars are `GridExportKwh` per interval (the table's figure); the price is
  `EnergyExportPrices.PriceFor`, matched by instant, so the repeated 02:00 hour gets two prices and an hourly slot
  prices all four quarters. Earnings ride in the legend only, and are null on a day in more than one currency, as the
  table's day total is.
- **Grid export, *Export prices*** (`ExportPriceSection.razor`, `ExportPriceChartSeries.cs`, `renderExportPriceChart`):
  local midnight today to midnight the day after tomorrow (47–49 h on clocks-change days); a gap where the feed has
  no slot; a "now" rule, a faint rule at tomorrow, the minimum dashed while export control is on; a note until
  tomorrow's slots arrive. Reloaded on `IExternalProviders.Changed` and on a 5-minute `TimeProvider` timer, which also
  rolls the window at midnight; redrawn only when the drawing changed. The plugin's page sits in a closed `<details>`.
- **Moved off Settings**: `ExternalExportPricePanel.razor` deleted; `ProviderSections` and the PvSystem old-anchor map
  point to `/grid-export`; `SettingsText.ExportPriceIntro` became `GridExportText.PriceIntro`.
- **Grid export page and link** (`GridExport.razor`, `GridExportNavLink.razor`): the price section first, outside the
  poll-status branches, so it shows before the first poll and on an inverter that cannot switch export. The link
  shows for a paired price plugin alone and follows pairing live; it resolves `IExternalProviders` optionally, as
  it already did the status holder, since the layout wraps every page. `ExportPriceFeed` moved from Hosting to Core
  (public, with the kind as a literal pinned to `ExportPriceContract.Kind` by a Hosting test).
- **Wording**: the minimum section's heading is now *Minimum price* beside the new *Export prices*; the "no feed"
  line points to the section above instead of Settings.
- **Docs**: manual en + cs (`using/energy`, `using/grid-export`, `setting-up/export-price`, `setting-up/settings`);
  screenshots regenerated (`grid-export`, `energy`; `settings-export-price` removed), the Grid export scene with a
  paired plugin and two days of prices dipping below zero; `DECISIONS.md` record.

- **Review fixes**: the Grid export chart compares a reload with what it last *drew*, not with the previous load, so
  the "now" rule follows the clock while the page stays open; and a slot before a gap in the feed closes at its end
  with its own price and breaks a second later, because uPlot clips a gap back to the last non-null point and took
  the whole slot with it.

**Deferred minors.** On the Energy export chart a priced quarter right before an unpriced one is clipped the same way
(prices stopping mid-day only); the Energy page keeps the export uPlot instance when moving to an empty day (as the
main chart does); two overlapping price loads can land out of order; the nav link compares state outside the
dispatcher; no test of the 49-hour Grid export window.

**Kept.** The Energy table, the store, the feed contract, the SDK and the REST API are untouched.

---

## 2026-12-09 — Inverters as plugins: the review's minors after #532

**Why.** The minors deferred from #532's final review. Two of them were real startup bugs: a leftover value
was meant to be ignored, but it stopped the binder instead.

**What changed.**
- **Leftovers that would not bind no longer stop startup** (`Core/Models/PvSystemOptions.cs`,
  `Hosting/Configuration/BatteryHoldOptions.cs`). `PvDeviceOptions` is gone. `PvInverterOptions` keeps only
  `UnmeteredGridPhase`, so an old `Pv:Inverter:Port` such as `dongle` or a `UnitId` of `one` is no longer
  bound. Before this, the binder threw "Failed to convert configuration value" at startup. `BatteryHold`
  loses `StatePath`, `Duration` and `TargetChangeThresholdWatts` for the same reason. `RemovedInverterSettings`
  still reads `StatePath` straight from configuration for a 1.4 Huawei crash record.
- **The warnings** (`RemovedInverterSettings.cs`):
  - The plugin warning now says how to install the plugin for any install. The deploy-script hint is now the
    example, no longer the only way.
  - The Huawei crash message names the state file's full path.
  - `Worker/Program.cs` logs these warnings in setup mode too, where an upgraded install can land.
- **The CLI's manual link** (`Hosting/Cli/GleanvoltCli.cs`) goes through `ManualLinks.For`, so it points at
  this build's version folder. The manual is published per version only.
- **Settings:**
  - A group whose every field is folded under Advanced no longer leaves its heading behind
    (`PvSystemEditorForm.razor`). The Installation tab had kept an empty "Grid meter" heading.
  - The Inverter tab's no-plugin warning shows its own manual link only when the panel has no state to show
    (`InverterProviderForm.razor`). While the plugin waits, the panel's prominent link is the one link.
- **Docs:**
  - `installation/updating` (en, cs) has a "coming from 1.4" paragraph. For Docker: add the inverter plugin
    to `COMPOSE_PROFILES`. For a NAS: paste the new compose file, because the old one has no inverter plugin
    service. The NAS has no scripts, so a note is the whole fix there.
  - The smoke test no longer passes device addresses and its wording matches. API contract docs and crefs
    no longer name the removed options.
  - Screenshots regenerated: the Installation tab, and the fingerprints for Charger and Inverter.

**Kept.** `RetiredConfigurationKeys`' `("Solax:Inverter", "Pv:Inverter")` entry stays, as the charger's
`Pv:Chargers:0` entry does: older key spellings still reach the warning.

**Tests.** New, each watched fail first where it pinned a change:
- `AnOldInverterConnectionThatWouldNotBindIsIgnoredLikeTheRest`
- `The_holds_old_tuning_is_not_bound_so_any_leftover_value_is_ignored`
- `The_warning_says_how_to_install_the_plugin_anywhere_not_only_with_the_deploy_scripts`
- `Discover_links_the_manual_for_this_version`
- `A_group_whose_every_field_is_folded_under_advanced_shows_no_heading`
- `Without_a_plugin_state_to_show_the_warning_links_the_manual_itself`

The no-plugin test now asserts a single visible manual link. `Worker/Program.cs`'s move has no test:
the Worker has no test project. Full suite: 3,846 passed.

---

## 2026-12-09 — Inverters only as plugins: the built-in drivers, the device search and the snapshot go (inverters as plugins, steps 3 and 6)

**Why.** Rollout steps 3 and 6 of the inverter plugins spec (`docs/superpowers/specs/2026-12-07-inverter-plugins-design.md`),
in one PR as the user chose: the Settings and wizard path for the plugin, and the removal of everything the plugin
replaces. Plan `docs/superpowers/plans/2026-12-09-inverters-plugins-only.md`. Decision record of the same date.

**What changed.**
- **Startup warnings** (`Hosting/Configuration/RemovedInverterSettings.cs`, `Core/Configuration/InverterPlugins.cs`):
  `Pv:Inverter` device keys name the replacing plugin (`solax-inverter` for an empty or `solax` driver with a host,
  `huawei-inverter` for `huawei`) and the address to enter on its page; the hold tuning keys name the plugin setting;
  a Huawei original left in `data/inverter-state.json` names the watts to set back in FusionSolar. Logged by
  `Worker/Program.cs` after the charger's. `appsettings.json` lost the two hold tuning defaults so the warning fires
  only when someone set them.
- **The inverter is always the plugin's** (`GleanvoltHostingExtensions`): `ExternalInverterDriver`, the availability
  monitor and the hub are registered unconditionally, in setup mode too; no keyed Modbus client. `PvSystemRules.Resolve`
  no longer resolves drivers, topologies or an inverter address; the site's inverter is an empty `PvDeviceInfo`
  (`/site` fills it from the plugin's description, as before). `SetupStatusEvaluator` no longer requires an inverter.
- **Deleted:** `Gleanvolt.Devices.Solax`, `.Devices.Huawei`, `.Discovery`, `.Discovery.Cli` and their four test projects;
  `InverterDrivers`, `DriverStateFile`, `NotConfiguredModbusClient`, `WriteGateModbusClient`, `ModbusClientKeys`,
  `DeviceDiscoveryService`, `DeviceSnapshot`, the probe (`IPvSystemEditor.ProbeAsync`, `DeviceProbeResult`), the
  snapshot panel; `Devices.Abstractions`' driver factory, options, topology, `IDriverStateStore` and snapshot copy;
  `tests/Gleanvolt.Devices.Tests` and `.Devices.Testing`. Both Dockerfiles, the slnx and `release.yml`'s package list
  (now seventeen) follow.
- **Settings** (`InverterProviderForm.razor`, `PvSystem.razor`): an **Inverter** section like the charger's, with the
  plugin's panel and page, and a warning linking the manual while none is connected. The device fields are gone; the
  unmetered grid phase is in a **Grid meter** group (under Advanced on Settings). A save drops any `Pv:Inverter` device
  key from the overrides file. `PluginHelp` sends a missing or failing inverter plugin to `setting-up/inverter`.
- **Wizard** (`Wizard.razor`): the Inverter step pairs the plugin (pairing requests, "connect it by hand" with a token),
  shows the connected plugin's panel and page (where the address is entered), and an upgraded install's old address and plugin (`PreviousInverter`); Finish
  recommends an inverter plugin while none is connected.
- **Setup file and CLI:** a setup file with an inverter device key is refused (`Config.SetupInverterKey`); interactive
  `setup` asks nothing about the inverter; `discover` prints where the search went and exits 1.
- **Deploy:** `docker-compose.yml` and `docker-compose.nas.yml` gain both inverter plugin services (the controller loses
  its inverter device variables); `_lib.sh` knows `INVERTER_PLUGINS`, refuses two, and moves an `.env` with
  an upgraded installation onto the plugin — `INVERTER_HOST`/`PV_INVERTER_DRIVER` from `.env`, or, winning as at
  runtime, the `Pv:Inverter` the 1.4 wizard saved in `data/pv-system.json` (read by `overridden_inverter`, tested in
  `tests/deploy/overridden-inverter.sh`), handing the plugin that address and topology; `.debs` providing
  `gleanvolt-inverter-plugin` replace the Docker one. The packaged `gleanvolt.env` no longer asks for an inverter
  address; `BatteryHold:StatePath` (set by the `.deb` unit) draws no warning, as it is still read for the Huawei check.
- **Docs:** manual `setting-up/inverter` (new, en+cs), the wizard, finding-devices (each plugin's search), settings,
  troubleshooting and the four install guides (an inverter plugin step; the `inverter-table` partial), screenshots
  (`settings-inverter` new, `wizard-search` gone); both skills; CONFIGURATION, PROVIDERS, DISCOVERY (a pointer now),
  HUAWEI_SETUP, BATTERY_HOLD, SUPPORTED_*, TROUBLESHOOTING, WEB_UI, RELEASING, CONTRIBUTING, THIRD-PARTY-NOTICES
  (the SolaX register-map attribution left with the drivers).

**Hardware notes.** None new: nothing here talks to a device. The Pi runs the solax-inverter plugin in dry run since
2026-12-09 (`inverter-plugin-trial.yml`); its container has the name compose now uses, so it is stopped before the
first deploy of this file. The SolaX dongle may not take a second Modbus client, which is why the switch is a plain
one, never a shadow run.

**Tests.** Replaced, not only deleted: the SolaX export end-to-end tests in `GridExportCoordinatorTests` run against an
`IExportControl` fake with `SolaxExportControl`'s gate, restart and marker semantics; `EnergyStateReader` tests use a
`FakeInverter`; new tests cover the warnings, the plugin always registered (no Modbus client, setup mode included), the
Settings section, the wizard step and Finish, a save dropping the old keys, the refused setup file and the `discover`
pointer. Full suite green (Release).

---

## 2026-12-08 — The shared device layer and the inverter plugin host (inverters as plugins, step 4, part A)

**Why.** The SolaX and Huawei inverter plugins (next, in `gleanvolt-inverters`) need a host like the charger plugins
have, and the device pieces the charger host carries. Decided with the user: share them in a package of their own
(`docs/DECISIONS.md`, same date). Plan `docs/superpowers/plans/2026-12-08-inverter-plugins-repo.md`, part A.

**Architecture.**
- **`Gleanvolt.Devices.Hosting`** (new, MIT): `DeviceAddress`, `LanScan` (`FoundDevice`), `ModbusDevice`,
  `DeviceRecorder` and `RecordingHandler`, `RecordingSection`, `DeviceText`, moved from `Gleanvolt.Chargers.Hosting`
  with `git mv`; and the register snapshot copied from `Gleanvolt.Devices.Abstractions`: `GET /snapshot`, answered by
  the plugin's `IRegisterSnapshotSource`, and a `SnapshotSection`.
- **`Gleanvolt.Chargers.Hosting`** references it. Charger plugins compile unchanged: the package's `.targets` adds
  `using Gleanvolt.Devices.Hosting` and `FoundCharger` as an alias of `FoundDevice`, `SharedText` aliases the moved
  words, and a thin `Gleanvolt.Chargers.Components.RecordingSection` renders the shared one (Razor resolves component
  tags by `@using` only). Verified by packing the SDK as `1.5.0-local.1` and running gleanvolt-chargers' tests on it:
  all four plugins pass with no source change.
- **`Gleanvolt.Inverters.Hosting`** (new, MIT): `PluginHost.CreateBuilder<TInverter>` / `Build` (refuses a
  `PluginInfo` without the device's port, maps `/recording` and `/snapshot`), `PluginInverter` (an `IInverterSource`
  with the page's status, `LastReading`, `RaiseDeviceChanged`, and `StopAsync` called as the host stops),
  `GleanvoltSession`, `StatusReporter`, `DeviceStateStore` (`state-<key>` files in the data directory), and
  `PluginFrame` (features, the device Gleanvolt is told, the last reading, the snapshot when offered, the recording).
- **`Gleanvolt.Providers.Testing`**: `InverterPluginHarness` (settings, state, a Modbus device, a connection to
  `InverterTestHub`, the failsafe's clock), and `ReplayModbusClient` made public for a plugin's own fixture tests.

**From the review.**
- **The stop order.** The inverter's stop releases a hold, so nothing from Gleanvolt may follow it: the plugin host
  now stops `InverterProviderConnection` first. The connection's stop closes the session, waits for the command or
  read in hand, and refuses any queued behind it (the failsafe too).
- **`DeviceStateStore` no longer fails silently.** `Set` returns false when the value was not kept, so a driver can
  refuse to overwrite a limit it could not remember. `Get` throws when a value is kept but can't be read, for example
  a Windows value sealed for another user, rather than reading that as nothing held.
- **The page's device line** tolerates a device with missing parts and says "jednotka" in Czech.

**Found while porting Huawei.** `RecordingModbusClient` refused `ForUnit`, so an inverter behind Huawei's EMMA (the grid
on unit 0, the inverter on its own, one connection) couldn't be read through the plugin host. It now records a view
of another unit as "unit N".

**Found in the plugins' review.** The quiet failsafe ran once per silence. When its write failed (a Huawei SDongle
busy or reconnecting), a battery hold at 0 W stayed until Gleanvolt came back. A failsafe that throws is now tried
again every 30 s until it succeeds, a refresh arrives, or the plugin stops.

**Hardware quirks.** None: nothing here talks to an inverter.

**Verification.** `dotnet test Gleanvolt.slnx -c Release`: all suites pass. gleanvolt-chargers on the local pack: 76
tests pass.

**Files.** New: `src/Gleanvolt.Devices.Hosting/`, `src/Gleanvolt.Inverters.Hosting/`,
`src/Gleanvolt.Providers.Testing/{InverterPluginHarness.cs, ReplayModbusClient.cs}`, tests `DevicesHostingTests`,
`RegisterSnapshotHostingTests`, `InvertersHostingTests`, `InverterPluginHarnessTests`. Changed: Chargers.Hosting
(csproj, targets, `SharedText`, `Components/RecordingSection.razor`, README), Plugins.Hosting (internals visible),
Providers.Testing (csproj, `FakeModbusServer`, `PluginHarness`, README), `Gleanvolt.slnx`, both Dockerfiles,
`.github/workflows/release.yml` (the packed, checked and pushed package lists), `docs/PROVIDERS.md`, the spec.

---

## 2026-12-08 — Inverter SDK: a device changed before the welcome is described once welcomed

**Why.** CI on main failed after #529: `ExternalInverterTests.The_described_device_survives_a_restart_and_a_new_description_replaces_it`
timed out waiting for the changed device. The SDK counts as attached only once the welcome has arrived; a
`DeviceChanged` raised between building the hello and that moment was dropped (`IsAttached` false), while the hello had
already gone out with the old device. Gleanvolt kept the old device until the next change or reconnect.

**What changes.** `InverterProviderConnection` remembers the device it last told Gleanvolt about (set when the hello
is built). Describing sends only a device that differs from it, and `OnWelcomedAsync` describes before its first
publish, so a change made while the hello was answered reaches Gleanvolt. A failed describe is retried at the next change
or welcome.

**Hardware quirks.** None.

**Verification.** New `InverterProviderTests.A_device_changed_while_the_hello_is_answered_is_described_once_welcomed`
failed before the fix (and so did `A_changed_device_is_described_again`, the same race) and passes after it;
`dotnet test Gleanvolt.slnx -c Release`: all suites pass.

**Files.** `src/Gleanvolt.Providers.Client/Inverter/InverterProvider.cs`, `tests/Gleanvolt.Providers.Tests/FakeInverter.cs`,
`tests/Gleanvolt.Providers.Tests/InverterProviderTests.cs`.

---

## 2026-12-08 — The inverter plugin contract and Gleanvolt's side of it (inverters as plugins, steps 1–2)

**Why.** Gleanvolt 1.5 ships inverters only as plugins, like the chargers since 1.4 (decision in `docs/DECISIONS.md`,
same date). This branch adds the contract, the SDK and Gleanvolt's side; the SolaX and Huawei plugins and the Settings
page come next. Spec `docs/superpowers/specs/2026-12-07-inverter-plugins-design.md`, plan
`docs/superpowers/plans/2026-12-08-inverter-plugin-contract.md`.

**Architecture.**
- **Contract** (`Gleanvolt.Providers.Contracts/Inverter.cs`): kind `inverter` 1.0 at `/providers/inverter`. The hello
  carries `InverterHello` (features and device). Gleanvolt asks with `RefreshRequested`, `SetBatteryHold` and
  `SetExport`; the plugin answers with `Publish` (a reading quoting the request), `HoldDone`, `ExportDone`, and
  `Describe` when the owner changes the device. `InverterReadingRules` bound a reading's age and figures.
- **SDK** (`Gleanvolt.Providers.Client/Inverter/InverterProvider.cs`): an author writes `IInverterSource`;
  `AddGleanvoltInverterProvider<T>` runs the connection. Reads and commands go to the inverter one at a time. The
  failsafe counts from refreshes only: 2 minutes without one calls `GleanvoltWentQuietAsync` once per silence. The
  testing package has `InverterTestHub` for plugin repositories.
- **Gleanvolt** (`Gleanvolt.Hosting/Inverters/`): `InverterHub` admits a plugin only with the inverter part of the hello;
  `ExternalInverterLink` turns a read into a refresh and waits for the reading that quotes it (5 s), and a command into
  a call and its answer (10 s); a reading under 2 s old is reused unless a command went out since. The described device
  is kept on disk for `/site`. `ExternalInverterDriver` implements `IInverterDriver`, so the poll, the battery hold and
  grid export run unchanged on top of it; a feature the plugin lacks is never sent.
- **Without an inverter.** `InverterAvailabilityMonitor` turns failed reads into `NoPlugin`/`NeedsOwner`/`Error` after
  the grace period. `PollingService` then suspends the running mode, hands the charger back, releases the hold and
  publishes the status; `ChargeActions` refuses to start a mode. The Overview leads with the reason and links to the
  plugins page; the mode resumes by itself when reads come back, and a restart's resume waits for the inverter as it
  waits for the charger. No status is published before the first reading (zeros would reach Home Assistant and the
  history as a sample): the Overview then reads the inverter's availability itself. The plugin SDK logs a command that
  changed nothing at Debug, since Gleanvolt repeats the release every poll.
- **The switch.** `ExternalInverter:UsePlugin` (off by default) picks the plugin path at startup: the inverter's Modbus
  client becomes `NotConfiguredModbusClient`, setup no longer needs a `Pv:Inverter` section (a leftover one is ignored),
  and the hub kind is enabled.

**Hardware quirks.** None: nothing here talks to the inverter. The plugins, which carry the SolaX and Huawei Modbus
quirks over unchanged, come with the next step.

**Known gaps.** With the switch on, Settings still shows the built-in inverter address form and the device snapshot
throws (no driver `""`); both belong to the Settings step.

**Verification.** `dotnet test Gleanvolt.slnx -c Release`: all suites pass. `npm run screenshots:check`: the
screenshots show the UI (only the Overview fingerprints changed).

**Files.** Contracts: `Inverter.cs`, `InverterReadingRules.cs`, `Handshake.cs`. Client: `Inverter/InverterProvider.cs`.
Testing: `InverterTestHub.cs`, `InverterTestHubOptions.cs`, `TestInverterHub.cs`, `InverterContractException.cs`,
`RefusedInverterReading.cs`, `HelloRules.cs`. Devices.Abstractions: `InverterNotConnectedException.cs`. Core:
`InverterAvailability.cs`, `IInverterAvailability`, `IDescribedInverter`, `ChargeActionResult`, `ChargeControlStatus`,
`PvSystemRules`. Hosting: `Inverters/` (options, link, hub, validator, driver, availability monitor),
`PollingService`, `ChargeActions`, `GleanvoltHostingExtensions`, `SetupStatusEvaluator`, `PvSystemResolver`,
ServiceText resx. Api: `SiteResponse`, `SiteEndpoints`. Web: `OverviewNarrative`, `PluginHelp`, `Dashboard.razor`,
DashboardText and SharedText resx. Docs: `PROVIDERS.md`, SDK READMEs, manual Overview (en, cs), screenshot
fingerprints. Packaging: `gleanvolt.service`. Tests across Providers, Hosting, Api and Web.

---

## 2026-12-08 — Grid export setup on its tab; the tab shows while export control is off (#527)

**Why.** #526 shipped with the Grid export link shown only while export control was enabled, and the enable switch
in Settings (PV system, Inverter section). On the Pi, running the CI image of main (`sha-0ce3c4d`), export control starts disabled, so
the tab never appeared and nothing in the UI led to the switch (#527). The work after #526's squash point
(`e9fd88ea`) was still on the old branch; this branch replays those 28 commits onto main unchanged.

**What changes against main.** Spec revisions 2–4 and their DECISIONS records (2026-12-07: runtime write gate, the
owner sets the export power, the maximum is the inverter's limit, one switch). In short:
- The nav link shows when the inverter supports export control and there is a price feed, or export control is on,
  or the driver still holds export at 0 (`HoldsExportOff`), whether or not control is enabled.
- Setup lives on the tab: Enable export control (*is* price control; needs a feed) and Dry run, both runtime settings
  persisted with the charge settings; `GridExport:Enabled`/`DryRun` only seed them. The Settings switches are removed.
- Maximum export power is the inverter's export limit: Save on the tab or `maximumExportPowerKw` writes it at the next
  poll while export control is off; a limit changed in the SolaX app is adopted.
- Writes to the inverter pass a runtime gate (`WriteGateModbusClient`) instead of a client chosen at startup.
- API: `GET /grid-export` and `PUT /grid-export/settings` only, mirroring the tab; the controller and command
  endpoints are gone.

The full design, layer by layer, is the 2026-12-07 entry below, updated for this state.

**Hardware quirks.** None new. Found on the Pi: the published main image runs and connects every provider within a
second, but with export control disabled at startup the #526 tab is unreachable — the bug this PR fixes.

**Verification.** `dotnet test -c Release`: all suites pass. `npm run screenshots:check`: the screenshots show the UI as it is.

**Files.** See the 2026-12-07 entry's list; against main the change touches 64 files, mainly
`Gleanvolt.Web` (`GridExport.razor`, `GridExportNavLink.razor`, `GridExportWarning.razor`, `PvSystemEditorForm.razor`,
resx), `Gleanvolt.Hosting/GridExport/`, `Gleanvolt.Devices.Solax/SolaxExportControl.cs`,
`Gleanvolt.Infrastructure/Modbus/WriteGateModbusClient.cs`, the API grid export endpoints, the manual and the specs.

---

## 2026-12-07 — Grid export control: off below a minimum export price

**Why.** At negative or low export prices the owner would rather not export. The SolaX inverter has an export limit
register; writing 0 stops export. Design `docs/superpowers/specs/2026-12-07-grid-export-control-design.md`, decisions in
`docs/DECISIONS.md` (same date, six records; "The Maximum export power is the inverter's limit" (spec revision 3)
supersedes the stored original, the seed of the maximum and the grid export half of the write gate; the newest, "One
switch: export control is price control; the API mirrors the tab" (spec revision 4), removes who controls export, the API
commands and hand back).

**What.** One switch: **Enable export control** *is* price control. Ticked (needs an export price feed), export is off
when the current slot's export price is below a minimum, or there is no price for now (also when the feed went away),
and on at or above it. Gleanvolt switches the inverter's export limit between 0 and the **Maximum export power**, which
*is* the inverter's export limit: Save on the tab (or `maximumExportPowerKw`) writes it at the next poll like the SolaX
app, only while export control is unticked; only dry run stops it. A limit changed in the SolaX app is adopted as the
maximum. When export control is unticked with export at 0, Gleanvolt writes the maximum once. The API does what the tab
does, nothing more. Setup is on the Grid export tab, not in Settings:
Enabled (off) and DryRun (on) are runtime settings persisted with the charge settings; `GridExport:Enabled` /
`GridExport:DryRun` only seed them, and a change applies at the next poll.

**How, by layer.**
- Core: `GridExportPriceRule` (first covering slot, currency must match, no covering slot = off), `GridExport.cs`
  (reason, status with `HoldsExportOff`, command result incl. `RefusedNoPriceFeed` and `RefusedWhileEnabled`), `GridExportStatusHolder`, `IGridExportSettings`.
- Inverter seam: `IExportControl` with `InverterCapabilities.HasExportControl` and a default-null `IInverterDriver.ExportControl`.
  `ApplyAsync(ExportTarget target, bool dryRun, int? maximumWatts, now, ct)` with `ExportTarget` {`Unchanged`, `On`
  (raises a 0 to the maximum; a non-zero limit is left alone), `Off` (writes 0), `Maximum` (writes a pending save over any
  reading), `Release` (if Gleanvolt holds export off, writes the maximum and clears the marker)}. `SolaxExportControl`
  persists a **marker** (`solax:exportOff`) that it set the limit to 0, before writing the 0, and rolls it back if the write
  fails or the gate refuses it; a store that fails means no 0 write. Writes are change-only and compared in register units
  (tens of watts); repeated "off" writes are spaced (`ExportOffSpacing`). A legacy `solax:exportLimitOriginal` counts as the
  marker; both legacy keys are removed when it is cleared. Dry run keeps the marker in memory only and never writes.
  `HoldsExportOff` reports the persisted marker only, so a simulated switch-off does not raise "may still be off" and a
  simulated release does not clear it. The real register is read every call, also in dry run, where the decisions run on
  the simulated limit. `ExportControlState` reports `LimitWatts` (after the call) and `ReadWatts` (the reading before it),
  both simulated in dry run, `RegisterWatts` (the real register after the call), and `InverterAtZero` when "on" was asked
  with the inverter at 0 and no maximum given.
- Maximum export power (spec revisions 2 and 3): `IGridExportSettings.MaximumExportWatts`, `MaximumExportWattsLimit`,
  `MaximumPending`, `SetMaximum` (= Save; 100 W .. `Pv:InverterCapacityKw`×1000, else 655 350 W, `RefusedOutOfRange`
  outside; `RefusedWhileEnabled` while export control is on). Persisted as `GridExportMaximumWatts` and
  `GridExportMaximumPending` in the charge settings file. The coordinator targets `Maximum` while disabled and a
  save is pending (else `Release`), and while enabled on "on" (`On` otherwise); a save still pending from before export
  control was ticked waits for on. A pending save is cleared only once the limit is the saved value and not in dry run, and only if no newer save landed
  during the poll (`ClearPendingMaximum(written)`); a save made in dry run stays pending and is written at the first poll
  after dry run is off. With no save pending, a non-zero `ReadWatts` that differs from the maximum is adopted
  (`AdoptMaximum`; never from the real register beside a simulation). `GridExportStatus.MaximumExportWatts`,
  `InverterLimitWatts` (the real register, published every poll, also while disabled and in dry run) and
  `DryRunLimitWatts` (the simulated limit in dry run), all trailing and optional.
- Hosting: `GridExportSettings` (lock, persisted in the charge settings file as nullable fields; older files load as
  nulls, and the old `gridExportController`/`gridExportApiCommand` fields are ignored on read and dropped at the next
  write; `SetEnabled(true)` is `RefusedNoPriceFeed` without a feed), `GridExportCoordinator` (enabled = read the prices,
  only if a feed is configured, else `NoPrice`; disabled = `Disabled`, or `MayStillBeOff` while the driver holds export
  off; publishes `HoldsExportOff`) called from `PollingService` after the battery hold, failures logged and the loop continues.
  Write permission is a runtime gate: the inverter client is `WriteGateModbusClient`, a write is allowed iff
  (`BatteryHold:Enabled` && !`BatteryHold:DryRun`) || (grid export !DryRun, read live); Enabled no longer gates export
  writes, the coordinator writes only what the section allows. A refused write is logged at Warning and throws
  `ModbusWriteRefusedException`; `SolaxExportControl` reports it as an error (rolling back a marker set in that call). `ReadOnlyModbusClient` stays for discovery and the PV system editor; `WriteProof` is removed. The
  export dry run is passed per `ApplyAsync` call (`InverterDriverOptions.ExportDryRun` removed).
- API: `GET /grid-export`, `PUT /grid-export/settings` (`enabled`, `dryRun`, `minimumPricePerKwh`,
  `maximumExportPowerKw`); nothing else, the tab's settings. 503 before the first poll. Applied in the order
  `enabled: false`, `dryRun`, the minimum, the maximum, `enabled: true`, so one request can disable and set the maximum,
  or set it and enable; fields before a refused one are kept. Enabling without a feed is 400 (`RefusedNoPriceFeed`); the
  maximum while enabled is **409** (`RefusedWhileEnabled`); out of range is a 400 naming the allowed range ("between 0.1
  and 10 kW"), checked before anything is applied when it would overflow watts. `maximumExportPowerKw` (null until saved or
  read) and `inverterLimitKw` (the reading at the last poll) are in `GET /grid-export`; `reason` is `disabled`,
  `priceAtOrAboveMinimum`, `priceBelowMinimum`, `noPrice`, `inverterAtZero` or `mayStillBeOff`.
- Web: `/grid-export` page, sections in order: Export control (Enable export control and Dry run, each with an (i);
  Enable is disabled while unticked without a feed, with a visible "No export price feed is set up..." line, and can always
  be unticked), the status (headline, dry run, error), Export price (the minimum and its Save, any time), Export limit
  (`#grid-export-maximum-section`: the box `#grid-export-maximum`, kW, step 0.1, and its Save, both disabled while export
  control is on with a visible `#grid-export-maximum-locked` "Untick Enable export control to change it."; a visible line
  `#grid-export-inverter-limit` "Inverter's export limit now: 7.5 kW" (or "not read yet"; the real register, also in dry
  run); when dry run would set a different limit `#grid-export-dry-run-limit` "Dry run: Gleanvolt would set it to 0 kW.";
  while a save is pending `#grid-export-maximum-pending` saying it is written at the next poll, once dry run is off, or
  when export is switched on). The box follows `MaximumExportWatts` live (an adopted app change shows) unless the owner has
  typed in it and not saved. After Save the message says when it is written; in dry run that it is only logged. Out of
  range says the range in kW; `min`/`max` are written invariant. Ticking Enable (here or through the API) drops a typed, unsaved maximum, so the locked box shows the real one; a refused Enable redraws its box (`@key`) unticked. Disabled number boxes and secondary buttons in `.control` get the site's disabled look (`site.css`), which also greys the disabled Cancel/Discard buttons on other pages' screenshots. A refused Save (enabled meanwhile) or Enable (no feed)
  says why. While export control is off the headline reads "Export control is off." Tooltips: Enable (switches by price;
  unticking writes the maximum back if export is off; stopped/uninstalled while off leaves 0; needs a feed), Dry run
  (nothing written, Save included; a Save is written once unticked), the minimum, the maximum (the inverter's limit; Save
  only while off, like the SolaX app and the API; app changes show; the grid operator's limit). No price-control checkbox,
  "Who controls export" or hand back. `GridExportWarning` (Dashboard and tab: no price; may still be off after export
  control was switched off, chosen by dry run). The nav link shows when the inverter supports it and there is a feed, or
  export control is on, or the driver still holds export off (`HoldsExportOff`).
- Manual: `using/grid-export.mdx` en+cs (minimum then Enable; no price, no export; "Maximum export power" as the
  inverter's limit, changed only with export control unticked, app changes, a grid-operator caution; the API sets the
  same, nothing more; switching off writes the maximum back; stopping or uninstalling while export is off leaves 0), `battery-hold.mdx` no longer says the hold is the only writer, screenshot `grid-export.png`
  (export control on, 7.5 kW in the disabled box with "Untick Enable export control to change it.", "Inverter's export
  limit now: 0 kW" with export off).

**Hardware quirks.** SolaX export limit: read at holding `0x00B6`, written with fc 0x06 at `0x0042`; reading `0x0042`
returns an unrelated value, so the read and write maps differ. Units are tens of watts (750 = 7.5 kW). No unlock write on
G4; the new value reads back within 1.5 s. The meter the inverter limits against is blind on L3, so a real export stop is
unverified, and December has no export to test with. The register write test passed on the owner's inverter (0, then 750
restored).

**Unverified; Pi plan.** After merge, local build on the Pi (not a release; ask first): enable with `DryRun=true`, watch a
price crossing in the logs on a sunny day, then switch dry run off and check the grid import/export figures. Also check
whether SolarGrid still raises the car's current while export is off. Huawei is not supported (see DECISIONS).

**Files.**
- Core: `Models/GridExport.cs`, `Models/GridExportStatusHolder.cs`, `Models/PvSystemSettings.cs`, `Configuration/PvSystemRules.cs`,
  `Strategies/GridExportPriceRule.cs`, `Interfaces/IGridExportSettings.cs` (maximum, its limit, `SetMaximum`).
- Devices: `Gleanvolt.Devices.Abstractions/IExportControl.cs`, `IInverterDriver.cs`, `IInverterDriverFactory.cs`;
  `Gleanvolt.Devices.Solax/SolaxExportControl.cs`, `SolaxInverterDriver.cs`, `InverterRegisterMap.cs`.
- Hosting: `GridExport/GridExportCoordinator.cs`, `GridExportSettings.cs`, `ExportPriceFeed.cs`,
  `Configuration/GridExportOptions.cs`, `BatteryHoldOptions.cs`, `GleanvoltHostingExtensions.cs`, `PollingService.cs`,
  `Resume/ChargeSettingsFile.cs`; `.env.example`.
- Infrastructure/Modbus: `WriteGateModbusClient.cs`, `UnitScope.cs`, `ReadOnlyModbusClient.cs`;
  `Gleanvolt.Modbus/ModbusWriteRefusedException.cs`.
- Api: `Contracts/GridExportContracts.cs`, `Endpoints/GridExportEndpoints.cs`, `ApiResults.cs`, `GleanvoltApi.cs`;
  `docs/HTTP_API.md`.
- Web: `Pages/GridExport.razor`, `Components/GridExportWarning.razor`, `Layout/GridExportNavLink.razor`, `MainLayout.razor`,
  `Pages/Dashboard.razor`, `Resources/GridExportText(.cs).resx`, Dashboard/Shared
  resx, `wwwroot/css/site.css`.
- Manual: `docs/manual/` grid-export pages (en, cs), battery-hold, sidebar, screenshots and fingerprints.
- Notes: `docs/DECISIONS.md` (six 2026-12-07 grid export records), this entry.
- Tests: Core (`GridExportPriceRuleTests`), Devices.Solax (`SolaxExportControlTests`), Devices conformance, Hosting
  (`GridExportCoordinatorTests` incl. an end-to-end test over the real driver, state file and settings file across a
  restart, `GridExportSettingsTests`, registration), Infrastructure (`WriteGateModbusClientTests`), Api
  (`GridExportEndpointTests`, fakes, `OpenApiContract.json`), Web (`GridExportPageTests`, fakes), Web.Screenshots (`GridExportScreenshots`).

**Follow-up.** The OpenAPI copies in gleanvolt-mcp and gleanvolt-ha need a refresh for the grid export endpoints
(`GET /grid-export`, `PUT /grid-export/settings`).

**Checked.** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release` (whole solution, 12 test assemblies, no failures): Core 884, Devices 16, Devices.Solax 43, Devices.Huawei 60, Modbus 15, Infrastructure 165, Discovery 73, Providers 293, Hosting 1260, Api 174, Web 953, Web.Screenshots 34. `npm run screenshots:check` clean ("The screenshots show the UI as it is"). Hardware: the register write test passed on the owner's inverter; the real export stop on all three phases is unverified.

---

## 2026-12-06 — The export price in the REST API

**Why.** Since #520 the export price reaches the Energy page, but not the API: `/energy/*` carried no price or
earnings and the published slots could not be read. The MCP server, Home Assistant and the owner's scripts should see
the figures the Energy page shows, and tomorrow's prices once spotovky has them.

**What.** `EnergyIntervalResponse` gains `exportPricePerKwh`, `exportEarnings` and `exportCurrency`; `EnergyDayResponse`
gains `exportEarnings`, `exportCurrency` and `unpricedExportIntervals` (exporting windows with no price). New
`GET /api/v1/export-prices?from=&to=` lists the slots that overlap the range; the default is today and tomorrow in local
time (49 hours on the autumn clocks-change day), and a lone `from` runs two days on, since prices look forward and the
history endpoints' default `to` (now) would refuse it. All additive.

**How.** Priced on read, not stored: the helper `EnergyExportPrices` moved from Gleanvolt.Web to Gleanvolt.Core and both
the Energy page and the API call it, so the two cannot disagree. Storing price and earnings on `energy_intervals` was
rejected: a price published after the interval was recorded would never land on it, and 1.4.0 would roll back over a
schema it did not know. The new `ValueFor` adds the currency rule: an interval is priced only when the slots cover all of
it in one currency; a day with priced windows in two currencies has no total.

**Quirks.** A failing price store does not fail `/energy/*`, nor does one that gives up on its own (a timeout inside it):
the export fields come back null and a warning is logged,
as the Energy page already did. "No price" is always `null`, never 0, because a 0 would read as "exported for free".

**Files.** `src/Gleanvolt.Core/Models/EnergyExportPrices.cs` (moved, `ValueFor`, `ExportValue`);
`src/Gleanvolt.Api/Contracts/EnergyContracts.cs`, `Contracts/ExportPriceContracts.cs` (new),
`Endpoints/EnergyEndpoints.cs`, `Endpoints/ExportPriceEndpoints.cs` (new), `GleanvoltApi.cs`; tests in
`tests/Gleanvolt.Core.Tests/Models/EnergyExportPricesTests.cs` (moved), `tests/Gleanvolt.Api.Tests/ReadEndpointTests.cs`,
`ExportPriceEndpointTests.cs` (new), `Fakes.cs`, `ApiTestHost.cs` (settable clock), `OpenApiContract.json`;
`docs/HTTP_API.md`.

**Follow-up.** The OpenAPI copy in gleanvolt-mcp needs a refresh to offer the new fields and endpoint.

---

## 2026-12-06 — The time zone field suggests the host's zones

**Why.** `Controller:TimeZone` was free text: the owner had to know the exact tzdata name, and a typo showed only on
save. Follows the site currency (#524), which made the zone decide the suggested currency too.

**What.**
- `SiteTimeZones` (Hosting/Configuration, beside `SiteCurrency`): the host's zones from
  `TimeZoneInfo.GetSystemTimeZones()`, built once, as `TimeZoneChoice(Id, StandardOffset)` (new, Core/Models).
  Legacy names are left out: no `/` (`EST5EDT`, `UTC`) or under `Etc/`, `SystemV/`, `posix/`, `right/`.
- `IPvSystemEditor.TimeZones` carries the list to `PvSystemEditorForm`, whose zone input gets a `<datalist>`
  (`pv-time-zones`), each option the name with its standard offset (`UTC+01:00`, `UTC-05:00`, `UTC+05:30`). The field
  stays free text; validation and restart-to-apply are unchanged. Settings → PV system and the wizard's Site step share
  the form. The CLI prompt is unchanged.
- Help text (en + cs) and the wizard's manual page say to start typing and pick from the list.

**Quirks.**
- Windows lists its own ~140 ids, and `TryConvertWindowsIdToIanaId(id)` without a region gives one name each
  ("Central Europe Standard Time" → Budapest only), so Prague would be missing. Each Windows id is converted for every
  ICU region too. ICU still returns only the first name per territory, so a Windows host lists about 330 of Linux's 418
  (Melbourne, Detroit missing) and `Europe/Kiev` rather than `Kyiv`. Typing the name still works.
- Headless Chrome draws no native datalist popup: the link between input and list was checked with puppeteer, the
  popup's look was not.
- The screenshots are pixel-identical (the list shows only while typing); only `fingerprints.json` changed.

**Files.** `src/Gleanvolt.Core/Models/TimeZoneChoice.cs` (new), `src/Gleanvolt.Core/Interfaces/IPvSystemEditor.cs`,
`src/Gleanvolt.Hosting/Configuration/SiteTimeZones.cs` (new), `PvSystemEditor.cs`,
`src/Gleanvolt.Web/Components/PvSystemEditorForm.razor`, `SettingsText.resx`/`.cs.resx`, manual setup-wizard (en + cs),
screenshot fingerprints; tests `SiteTimeZonesTests.cs` (new), `PvSystemEditorTests`, `PvSystemEditorFormTests`,
`PvSystemPageTests`, `WizardTests`, `Fakes.cs`.

**Left as is.** `UTC` is not offered (typed, it works); Casablanca's label shows its base offset `UTC+00:00`.

**Checked.** Full Release suite passes (12 test projects); `npm run screenshots:check` clean.

## 2026-12-06 — The site's currency is the owner's choice, suggested from the time zone

**Why.** `Tariff:Currency` was configuration only: a clean install silently got CZK from `appsettings.json`, and no
page or wizard step asked. With export prices (#520, Spotovky) a euro-area owner would see every price labelled CZK.
Revisits the #265 decision; the new record is in DECISIONS.md.

**What.**
- `SiteCurrency` (Hosting/Configuration): the known codes (ICU, every specific culture's `RegionInfo`), the
  suggestion zone → country → currency, and the running value (configured, else suggested). Country from tzdata's
  `zone.tab` (keeps a row per country even for alias zones, so `Europe/Bratislava` is SK/EUR); where it is missing
  (Windows) a small built-in table of European zones; with no answer, **EUR**.
- `Tariff:Currency` joins `PvSystemSettingKeys` (Site, All): stored in `pv-system.json`, shown in Settings → PV system's
  Location group after the time zone, asked by the wizard's Site step and by `gleanvolt setup`. A restart applies it,
  as with the time zone. The key is unchanged, so an existing `Tariff__Currency` keeps working.
- The field is a list of known codes; choosing what already runs is not an edit. When the choice differs from the
  running currency a note says prices already entered (Settings → Tariff, an external tariff, plugin fees) are not
  converted.
- Validation (`Config.BadCurrency`) in the editor, the setup document and the CLI. The editor judges only a currency
  set on the page, so an odd `Tariff__Currency` in the environment does not block unrelated saves.
- `appsettings.json` no longer ships `"CZK"`; `TariffOptions.Currency` defaults to empty and resolves at startup.

**Quirks.**
- On Linux `TimeZoneInfo.FindSystemTimeZoneById("Europe/")` throws `SecurityException` (it is a tzdata directory),
  not "not found". The suggestion runs on every keystroke of the zone field, so `SuggestFor` catches it; uncaught it
  ended the Blazor circuit.
- A Windows zone id has to be converted with a region: CLDR maps "Central Europe Standard Time" to Budapest (HUF)
  without one, Prague with CZ. The host's region is used.
- `zone.tab`, not `zone1970.tab`: the latter merges countries that share a clock.

**Upgrade.** An installation on `Europe/Prague` stays CZK. One outside Czechia that relied on the implicit CZK switches
to its own zone's currency; release notes must say so. Nothing converts stored numbers.

**Files.** `src/Gleanvolt.Hosting/Configuration/SiteCurrency.cs` (new), `PvSystemEditor.cs`, `TariffOptions.cs`,
`src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs`, `Setup/SetupDocument.cs`, `Cli/GleanvoltCli.cs`,
`src/Gleanvolt.Core/Models/PvSystemSettings.cs`, `Interfaces/IPvSystemEditor.cs`,
`src/Gleanvolt.Web/Components/PvSystemEditorForm.razor`, Settings/Service/Setup text resources (en + cs),
`src/Gleanvolt.Worker/appsettings.json`, `.env.example`, `docs/CONFIGURATION.md`, `docs/DECISIONS.md`, manual pages
(settings, setup-wizard; en + cs) and two screenshots; tests `SiteCurrencyTests.cs` (new), `PvSystemEditorTests`,
`SetupDocumentTests`, `TariffRegistrationTests`, `TariffSettingsFileTests`, `CliTests`, `PvSystemEditorFormTests`,
`PvSystemPageTests`, `WizardTests`.

**Left as is.** Old alias names (`Europe/Kiev`) suggest EUR, since `zone.tab` lists only current names. Three older
time-zone checks still fail on a bare `Europe` rather than refusing it; they predate this change.

**Checked.** Full Release suite passes (12 test projects); `npm run screenshots:check` clean.

## 2026-12-06 — A car provider keeps a session that opened before its welcome arrived

**Why.** `ExternalVehicleHubTests.TheSdkKeepsTheSessionAndSaysWhenItChanges` failed on main twice in a row (after
#520 and #521) and once before. It was not flaky in the harmless sense: it hit a real ordering bug in the car SDK.

**What was wrong.** `ProviderHub.Hello` builds the welcome (with the session as it is then), then attaches the
provider, and attaching makes `ChargingSessionNotifier` send the session state at once. A session that opens in
between reaches the provider as `ChargingSessionChanged` **before** the hello's answer is handled. The SDK then applied
the welcome's older "no session" on top, and Gleanvolt never sends the newer state again (it already did). The car
plugin was left believing no session was open, reading the car on its slow schedule for the whole session.

**What.** `VehicleProviderConnection` remembers whether Gleanvolt has said the session on the current connection
(reset in `OnConfigure`, which runs for every new connection). Once it has, the welcome's session is ignored: anything
said on the connection is at least as new as the welcome. Otherwise the welcome applies as before.

**Quirks.** The message and the hello's answer are handled on different threads, in either order; the test's hub waits
150 ms after sending the session before it answers, which pins the order that failed in CI. The car plugins stay on SDK
1.4.0 until 1.5.0 is released (the owner's decision), so they get this fix with the release.

**Files.** `src/Gleanvolt.Providers.Client/Vehicle/VehicleProvider.cs`; test
`tests/Gleanvolt.Providers.Tests/VehicleSessionOrderTests.cs` (failed 3/3 without the fix, passed 5/5 with it).

**Checked.** Full Release suite: all projects pass (Providers 293, Hosting 1149).

---

## 2026-12-06 — The SDK keeps a feed's own status when its source throws (1.5.0-preview.2)

**Why.** Found in the final review of the Spotovky plugin (gleanvolt-feeds#6). A source that has nothing to send sets
its status (`NeedsOwner(words, code)`) and throws, since the solar-forecast, tariff and export-price answers cannot be
null. Every kind's connection caught the exception and reported `new ProviderStatus(false, ex.Message)`: no code, no
"needs the owner", no Czech. Gleanvolt keeps the last report, and `PluginStatusReporter` does not re-send a status it
already sent, so the bare one stayed. Spotovky set to a currency other than CZK or EUR never showed "needs the owner".

**What.**
- `IProviderStatusSource` in `Gleanvolt.Providers.Client`: a source with its own `Status`. `IPluginStatus` now extends
  it (same member, so every `PluginFeed`, `PluginCar` and charger plugin is one without a change).
- `ProviderConnection.ReportSourceFailureAsync(source, exception)`: skips the bare report when the source's own status
  is already unhealthy; otherwise reports the message as before. The weather, solar-forecast, tariff, export-price and
  vehicle connections use it instead of their own copies of the report.
- `Gleanvolt.Feeds.Hosting/README.md`: set the status first, then throw.

**Quirks.** The charger kind has no such catch. A source that throws while its status is healthy is still reported
with the exception's message (tested), so an unexpected failure is never hidden.

**Files.** `src/Gleanvolt.Providers.Client/IProviderStatusSource.cs`, `ProviderConnection.cs`, the five
`*Provider.cs` connections, `src/Gleanvolt.Plugins.Hosting/PluginStatusReporter.cs`,
`src/Gleanvolt.Feeds.Hosting/README.md`; tests `tests/Gleanvolt.Hosting.Tests/FeedsHostingTests.cs` (the export-price
hub joins the feed hubs there; `AFeedThatThrowsKeepsItsOwnStatus` for all four feed kinds,
`AFeedThatThrowsWhileHealthyReportsTheFailure`).

**Checked.** The new theory failed for all four kinds before the fix (the feed's status never reached Gleanvolt) and
passes after. Full Release suite below. Packages: 1.5.0-preview.2 after merge, pushed only with the owner's yes.

---

## 2026-12-05 — The export price kind: what the owner is paid per exported kWh, on the Energy page

**Why.** The owner sells surplus solar at a price that follows the Czech day-ahead spot market in 15-minute
slots. Gleanvolt knew how much it exported in each interval but not what that was worth. Design:
`docs/superpowers/specs/2026-12-05-export-price-feed-design.md`; the decision is in `DECISIONS.md`.

**What.**
- **Contract** (`Gleanvolt.Providers.Contracts/ExportPrice.cs`): kind `export-price`, hub
  `/providers/export-price`, 1.0. The welcome carries the time zone and `Tariff:Currency`; `Publish` takes
  slots of start, end and `pricePerKwh`, the price the owner is paid, possibly negative.
- **Rules** (`Core/Configuration/ExportPriceRules.cs`, mirrored by `Providers.Testing/ExportPriceDataRules.cs`
  and held equal by a drift test): 1 to 2000 slots, currency equals the welcome's, UTC, 5 to 60 minutes each,
  in order and not overlapping, **gaps allowed**, none ending more than 7 days ahead or starting more than 7
  days back, price within 1 000 000. Any failure stores nothing and returns every problem as a `Phrase`.
- **Hub and kind** (`Hosting/ExportPrice/`): on once a provider is accepted, no built-in source,
  `RemembersProvider` so one provider owns the history. The SDK's connection publishes after each accepted hello and a refresh worker asks
  hourly; the plugin also publishes unprompted.
- **Storage**: table `export_prices` in the energy database, schema **migration 2** in
  `SqliteEnergyIntervalStore`, pruned with the energy rows. **Frozen history:** a slot is skipped when any
  stored slot it overlaps has already ended; otherwise every stored slot it overlaps is replaced by it. A late publish fills gaps and never
  rewrites a price, so changing the owner's terms changes the future only.
- **Energy page**: an interval's price is the time-weighted average of the slots overlapping it, and an
  interval any part of which no slot covers has **no price and no earnings** (a dash, never 0). **Partial
  coverage** is counted: the day total says how many intervals had no price. The columns *Export price* and
  *Earnings* and the chart line (a step line on its own right-hand axis, broken where there is no price) are
  hidden when the day has no slot at all, and a failing price store hides only them, not the energy table.
- **Settings**: a section on Forecast & prices framing the plugin's own page, where the export terms live.
- **SDK**: `IExportPriceSource` and `ExportPriceProvider` in `Providers.Client`;
  `FeedPluginHost.CreateExportPriceBuilder` in `Feeds.Hosting`; `ExportPriceDataRules.Check` for a plugin's
  own tests. Packages gain the `export-price` tag.
- **Version**: the product line moves to **1.5** (`MajorMinorVersion` in `Directory.Build.props`, and
  the `ARG VERSION=1.5.0-dev` mirrors in `Dockerfile`, `Dockerfile.windows` and `Dockerfile.winget-smoketest`).
  The SDK packages go out as 1.5.0 previews while the line is developed and tested; nothing is released, and
  the official 1.5 release waits for the owner's decision.
- **Docs**: a section in `docs/PROVIDERS.md`; manual pages `setting-up/export-price` (en, cs), the
  Energy page, Settings and Plugins pages, the sidebar; screenshots `energy.png` (now seeded with a day of
  CZK prices) and `settings-export-price.png`.
- Not built: REST, MQTT or Home Assistant exposure; charge control reading the price; Provisional prices.

**Quirks.** The earnings are an estimate: `grid_export_kwh` is the grid meter's reading, and a meter that
misses a phase (the owner's misses L3) under-reads export by about a third. The page says so and does not
correct it. spotovky.cz re-converts today's prices at 15:00; slots that ended before then keep the earlier
rate. In the Energy screenshot the two new table columns sit past the page's right edge, as the Coverage
column already did, so the manual tells the reader to scroll sideways.

**Files.** Code: `src/Gleanvolt.Providers.Contracts/ExportPrice.cs`, `src/Gleanvolt.Core/Configuration/ExportPriceRules.cs`,
`src/Gleanvolt.Core/Interfaces/IExportPriceStore.cs`, `src/Gleanvolt.Core/Models/ExportPrice.cs`,
`src/Gleanvolt.Infrastructure/Monitoring/SqliteEnergyIntervalStore.cs`, `src/Gleanvolt.Hosting/ExportPrice/*`,
`src/Gleanvolt.Providers.Client/ExportPrice/*`, `src/Gleanvolt.Feeds.Hosting/*`,
`src/Gleanvolt.Providers.Testing/ExportPriceDataRules.cs`, the Web Energy page, `EnergyChartSeries`,
`EnergyExportPrices`, `charts.js`, `ExternalExportPricePanel.razor` and the resx files. Docs: `docs/PROVIDERS.md`,
`docs/DECISIONS.md`, the manual pages above and the READMEs and csproj tags of `Providers.Client` and
`Providers.Testing`. Tests: `tests/Gleanvolt.Web.Screenshots/HistoryScreenshots.cs`, `SettingsScreenshots.cs`.

**Checked.** `dotnet build -c Release`: 0 errors, no new warnings. `DOTNET_USE_POLLING_FILE_WATCHER=true
dotnet test -c Release`: all projects pass (Core 866, Web 894, Hosting 1142, Providers 292, Infrastructure 159,
Screenshots 33). Manual `npm run build` and `screenshots:check` pass.

---

## 2026-12-04 — `gleanvolt-setup` skill for 1.4's plugins; both skills versioned on their own

**Why.** The setup skill was written for 1.3: the charger's plugin started with a token made on the
wizard's Finish step, from **Settings → External providers**. In 1.4 a plugin asks to connect and is
accepted under **Settings → Plugins**, with no token, and the charger's IP address goes on the plugin's
page. The Docker commands used a bare `docker run` beside a container the install skill no longer makes.
Separately, the user asked that a skill not need re-doing for every Gleanvolt patch.

**What (`gleanvolt-setup`).**
- Section 0 also lists the installed plugins; no charger plugin → the install skill.
- The setup file can now carry the car (`Ev:Vehicles`: phases, usable kWh, currents), which the
  1.4.0 schema allows; this saves the restart the car page asks for. The agent prints `setup --print-schema` first and follows it rather than the example.
- Docker: `docker compose run --rm --no-deps gleanvolt-controller` for `discover`, `setup --file` and
  `set-password`, the form Gleanvolt's own usage text gives; `docker compose restart`.
- A new section 7, the plugins in the browser: accept (This machine, or the six-digit code), then the
  charger's IP address, the car's sign-in and the OpenWeatherMap key on each plugin's page; turned-away
  charger plugin; a plugin that never asks.
- Browser wizard reduced to Inverter → Site → Finish; the Overview check moved to the end, with a row
  for the charger headline, and **Settings → System → Last poll** (was Health).
- Checked against the 1.4.0 linux-x64 binary: `--print-schema`, a valid file with and without the car,
  and a `Chargers` key refused by name.

**What (both skills, conventions).** `metadata.version` is the skill's own version; `gleanvolt-min`
replaces `gleanvolt-checked-against` and is linted. README and RELEASING say what changes a skill and
what doesn't (see DECISIONS).

**Files.** `skills/gleanvolt-setup/SKILL.md`, `skills/gleanvolt-install/SKILL.md` (metadata),
`skills/README.md`, `docs/RELEASING.md`, `docs/manual/scripts/check-skills.mjs`, `docs/DECISIONS.md`,
`docs/IMPLEMENTATION_LOG.md`.

---

## 2026-12-04 — `gleanvolt-install` skill brought up to Gleanvolt 1.4

**Why.** The skill was last checked against 1.2. Since 1.4 Gleanvolt drives the charger only through a
plugin (#445), and the manual's install pages (#511, #512) now go from nothing to the first charge,
plugins included. An agent following the old skill left the user with a working web UI and nothing to
drive the charger. Its Docker path (one `docker run`) couldn't start plugins, and it said an update
always leaves charging Off, which hasn't been true since the mode carries on after a restart.

**What.**
- Step 1 also asks for the charger and car, with the manual's plugin tables, and `openweather`.
- **Linux:** each plugin is installed the way Gleanvolt already was: by hand, not by piping
  `gleanvolt-plugin-release`'s `install.sh` into `sudo sh`, because the skill's rules forbid that. The
  newest `<name>-v*` tag that isn't a prerelease comes from the GitHub releases API with
  `grep | paste` (a clean Pi has no `jq`). After that the steps are the same: `SHA256SUMS`, `sha256sum -c`,
  apt. Plugin ports and repositories are listed. `--force-confdef` added to match both installers.
- **Docker:** the release's `docker-compose.yml` + `env.example` as `.env`, `TZ` and `COMPOSE_PROFILES`,
  `plugins/<name>` folders (1654, 700), `docker compose up -d`. Update is fetch, pull, up. A pre-1.4
  `docker run` install is moved to the stack.
- **NAS:** delete each chosen plugin's `profiles:` line; a file pasted before 1.4 must be replaced.
- **Windows:** plugin zips per repository (no winget packages yet), each started by the user.
- A new hand-over step: password, wizard (Inverter → Site → Finish), accept the plugin, the charger's
  IP address on its page, then the first charge.
- Updating: the mode carries on; backups include `plugins/` and `.env`; plugins are updated too; 1.3
  users get a charger plugin.
- Troubleshooting strings now match the manual (`'/app/data/keys' is denied`, "port 8090 is already
  in use"). The "session store" message the skill cited is no longer in the manual.
- `metadata.version` 1.4.0. The download and checksum commands were run against the 1.4.0 and
  `solax-v1.4.0` releases (both `OK`). RELEASING's full run in a fresh agent session on a clean host
  is still to do before it is re-published to Agensi.

**Files.** `skills/gleanvolt-install/SKILL.md`, `skills/README.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-12-03 — Charger availability in the Home Assistant integration and over MQTT (#513)

**Why.** Since #441, `/status` says whether Gleanvolt can control the charger. While it can't, a running mode
is suspended and a start answers 409. The integration showed none of it, and MQTT had only the enum *Charger*
sensor. An owner saw a mode that "runs" and a car that doesn't charge.

**What (gleanvolt-ha, manifest 0.3.0).**
- **Charger** (enum `available`/`no_plugin`/`needs_owner`/`error`, with `chargerReason` as the `reason`
  attribute), **Charger unavailable** (problem binary sensor, on while `chargerAvailable` is false) and
  **Suspended since** (timestamp).
- Names follow MQTT's wherever the entity is the same, as the docs promise. So the enum is *Charger*, not
  the issue's *Charger state*, which would have sat next to *Charger status*. The binary sensor is named
  for the problem (*Charger unavailable*), as *Car reading stale* is: a problem sensor named "available"
  reads ON as "problem".
- Created only when the first `/status` carries `chargerState`, not by version (see DECISIONS). The issue
  said 1.3.2. The fields are in 1.3.1.
- **Fix found on the way:** *Control state*'s enum options lacked `suspended`, which #441 added to
  `ChargeControlState`. Home Assistant rejects a state outside an enum sensor's options, so the entity
  broke at exactly the moment this issue is about. It's not gated: an older Gleanvolt never sends it.
- Panel: the charging section shows *Charger*, and *Suspended since* only while *Control state* is
  `suspended`. *Charger unavailable* says the same as *Charger*, so it's left out of the panel. It's there
  for automations.
- Czech: *Nabíječka*, *Nabíječka nedostupná*, *Přerušeno od*. `suspended` is *Přerušeno*, the web UI's
  word, because *Pozastaveno* is already `paused`. Enum state names stay English, as *Charger status*'s do.
- The contract test now also checks the gated descriptions' paths and `chargerReason`.

**What (this repo).** MQTT discovery gains **Charger unavailable** (`binary_sensor/charger_unavailable`,
problem, from `charger_available` with `default(true)`) and **Suspended since** (`sensor/suspended_since`,
timestamp, `Optional`, so `unknown` while nothing is suspended). The state payload already carried both
fields, so nothing changed in `StateJson`. The existing *Charger* sensor is unchanged.

**Files.** `src/Gleanvolt.Hosting/HomeAssistant/HaDiscovery.cs`, `tests/Gleanvolt.Hosting.Tests/HaDiscoveryTests.cs`,
`docs/HOME_ASSISTANT.md` (two MQTT rows, one integration row, the "not yet" note removed),
`docs/manual/src/content/docs/{en,cs}/setting-up/home-assistant.mdx`, `docs/DECISIONS.md`.

**Checked.** `Gleanvolt.Hosting.Tests` `Ha*` in Release: 536 pass. gleanvolt-ha: ruff, format and pytest pass
(165), with the new `tests/test_charger.py` (available, unavailable and suspended, absent on 1.3.0, present on
a `1.3.0-dev` that serves the fields, reload after an upgrade). Manual: `npm run build` with the link and
skills checks. No screenshots changed.

---

## 2026-12-03 — Home Assistant integration, step 3: the runtime settings from Gleanvolt 1.3 (#394)

**Why.** The 1.2 API couldn't change *Minimum battery SOC*, *SOC resume margin* or *Min solar surplus*, so the
integration had no entities for them. MQTT discovery did. 1.3 added `GET/PUT /charging/settings` and
`settings` on `/status` (#392).

**What (gleanvolt-ha, [PR #7](https://github.com/mpospisil/gleanvolt-ha/pull/7), manifest 0.2.0).**
- Three `number` entities read `settings.*` from `/status` and write `PUT /charging/settings` with **only their
  own field**. The answer, which holds all three, goes into the status coordinator at once. The bounds come
  from `RuntimeSettingLimits` and the steps from the MQTT numbers (5 %, 1 %, 100 W).
- They are created only when `/health` gave 1.3.0 or later at setup (see DECISIONS). On 1.2 the entry
  loads as before, without them.
- **Quirk:** the status a control action answers with has `settings: null` (documented in the API).
  `apply_action` used to push that status as it came, which would have made the numbers `unknown` until the
  next poll after every start or stop. It now keeps the settings from the last poll.
- A 400 from the settings route lists every problem in `detail`. It reaches the user through the existing
  `refused` error. Home Assistant's own min/max catch most bad values first.
- The panel puts them on the same tabs as the web UI: Forecasted, Targeted and SolarGrid.
- The contract was already from 1.4 (gleanvolt-ha #6). I checked the three fields against the `v1.3.0`
  tag's `ChargingSettingsRequest`/`Response`, so the contract wasn't regenerated from 1.3.0. Doing that
  would have undone #6.
- Translations en + cs use the web UI's Czech labels (`PlanText.cs.resx`).

**Also in 1.3, reviewed.** Charger availability (`chargerAvailable`/`chargerState`/`chargerReason`/
`suspendedSince`, 1.3.2) is filed as #513, for the integration and MQTT together. `vehicleSource` and the
forecast origin are only informational, so they were left out.

**Files (this repo).** `docs/HOME_ASSISTANT.md` (the integration's section and entity table),
`docs/manual/src/content/docs/{en,cs}/setting-up/home-assistant.mdx`, `docs/DECISIONS.md`.

**Checked.** gleanvolt-ha: ruff, format and pytest pass (156), including the new `tests/test_settings.py`
(created on 1.3, absent on 1.2, reload after an upgrade adds them, partial body, 400 with the problems, an
action keeps the settings). Manual: `npm run build` with the link check. No new screenshots: the manual's
pictures are generated from Gleanvolt's own pages, and none of them changed.

---

## 2026-12-03 — Manual: a ready command for every plugin, and "IP address"

**Why.** The owner's review of the per-platform guides (#511): only the charger had a full install command on
Linux; the car and the weather had `… | sudo sh -s volkswagen`, to be completed by hand. And "the charger's
address" read as possibly a web address.

**What.**
- **Linux:** one titled code block per plugin (4 chargers, 3 cars, OpenWeather), each a complete
  `install.sh | sudo sh -s <name>` line, with "run only one of them". Separate blocks, so a copy button never
  installs all four chargers.
- **Windows:** a table per step: plugin, zip name, program to start. Each plugin is released on its own tag
  (`solax-v1.4.0`, `volkswagen-v1.0.2`), so the guide says to open the newest release *with the plugin's name*,
  not the newest release of the repo.
- **Docker:** two more `COMPOSE_PROFILES` examples (`goe,skoda`; `huawei` alone) and the matching `mkdir` line.
- **NAS:** a table of every plugin's service and the exact `profiles:` line to delete.
- **"IP address"** for the inverter, the charger and the EMMA across the guides, partials, `charger`,
  `finding-devices`, `preparing-devices`, `settings`, `setup-wizard` and `troubleshooting` (cs: "IP adresa").
  Web addresses (Gleanvolt's, a plugin page's) and the UI labels quoted in bold stay as they are: the plugin's
  page still says "The charger's address" / "Address" (`SharedText` in `Gleanvolt.Chargers.Hosting`), which
  changes only with an SDK release.

**Files.** `docs/manual/src/content/docs/{en,cs}/installation/{linux,windows,docker,nas,preparing-devices}.mdx`,
`…/setting-up/{charger,finding-devices,settings,setup-wizard}.mdx`, `…/troubleshooting.mdx`,
`docs/manual/src/partials/{en,cs}/{charger-setup,first-charge}.mdx`.

**Checked.** `npm run build` with the link check: 74 pages, all links lead somewhere; the code-block titles and
the NAS table render; `screenshots:check` passes. Zip names checked against the releases' assets.

---

## 2026-12-03 — Setup guides per platform, from nothing to the first charge

**Why.** Since 1.4 the charger, the car and the weather are external plugins, and a working setup was spread
over about six manual pages. The plugins' install steps were duplicated in tabs and had gone stale.
Design: `docs/superpowers/specs/2026-12-03-setup-guides-per-platform-design.md`.

**What changed.**
- The manual (en and cs):
  - `installation/{linux,windows,docker,nas}.mdx` are complete guides. Each runs: install, password, wizard,
    charger plugin, accept it, the charger's address, car plugin (optional), weather (optional), first charge,
    what next.
  - `src/partials/{en,cs}/` holds ten shared steps, imported by every guide.
  - `setting-up/{charger,weather,car}.mdx` link to the guides in place of their install tabs. The anchors that
    other pages and `skills/` link to are kept.
  - `setting-up/setup-wizard.mdx` and `installation/choosing.mdx` point to the guides.
  - `installation/updating.mdx`: the Docker tabs (update, backup, uninstall) use compose, and the backup
    includes `plugins/` and `.env`.
    A new "Updating the plugins" section covers every plugin: the `.deb` on Linux, `pull` on Docker and a NAS,
    and copying `data` on Windows.
- `.github/workflows/release.yml`: attaches `docker-compose.yml` and `env.example`.
- `deploy/.env.example`: a `COMPOSE_PROFILES` block. The token is no longer described as required.
- `deploy/docker-compose.yml`: the header names `COMPOSE_PROFILES` for plain compose.
- `docs/NAS.md` and `docs/DOCKER.md`: pointers to the guides, and stale facts fixed.

**Quirks found.**
- The plain-compose path, tried on an offline `docker:dind` (`--network none`, images loaded from outside, no
  LAN, no real devices):
  - With the guide's folder step, the controller and the `solax` and `volkswagen` plugins start. The plugin logs
    "Asked Gleanvolt at http://localhost:8090/ to pair … The pairing code is 822 809".
  - Without the folder step, the folders are root-owned, and the controller is `Restarting (134)` with
    "Access to the path '/app/data/keys' is denied". The guide now names this symptom.
- `--remove-orphans` leaves a plugin running after its profile is removed. The guide uses
  `docker compose rm -sf`.
- A misspelled profile starts only the controller, silently.
- `artifacts/*` doesn't match a dotfile, so the example settings ship as `env.example`.
- In the NAS file, a plugin is switched on by deleting its `profiles:` line. Synology, QNAP and TrueNAS have no
  `.env` for `COMPOSE_PROFILES`.

**Checked.** `npm run build` passes, including the link check (anchors too) and the skills check.
`npm run screenshots:check` passes. `actionlint` reports no new findings.

---

## 2026-12-03 — A clear message when Gleanvolt's web port is already in use (#509)

**Why.** With another program on 8090, Gleanvolt logged Kestrel's stack trace twice: once from the .NET host's
"Hosting failed to start", and once from `CannotStart`. Nothing said which setting moves the port. A container
repeated both on every restart, and only the NAS page explained it.

**What changed.**
- `src/Gleanvolt.Hosting/WebPortInUse.cs` (new):
  - `IsAddressInUse` looks for `AddressInUseException`, or a `SocketException` with `AddressAlreadyInUse`,
    anywhere in the inner exceptions.
  - `Describe` builds the message: the port, the setting for the install (systemd/.deb, container, or
    nothing: Windows, zip, `dotnet run`), a free port to suggest, and the command that finds the program.
- `src/Gleanvolt.Worker/Program.cs`:
  - `CannotStart` logs that one Fatal line and still returns 70.
  - A Serilog filter drops the host's own "Hosting failed to start" event, only for an address in use.
- `src/Gleanvolt.Hosting/HostShutdown.cs`: `CurrentSupervisor()` is now public.
- `tests/Gleanvolt.Hosting.Tests/WebPortInUseTests.cs`:
  - A real Kestrel start on a port held by a dual-stack socket is recognised.
  - Other failures are not.
  - A nested `SocketException` is recognised.
  - Each install type gets the right setting and command.
  - At port 65535 the suggested port is 65534.
- Docs:
  - The manual's troubleshooting page (en, cs): a new entry with a tab for each install type.
  - The NAS pages (en, cs, `docs/NAS.md`): the new log text and a link.
  - `docs/TROUBLESHOOTING.md`: a row.
  - `DECISIONS.md`.

**Checked by hand.** The Release worker was started from an empty folder, in setup mode with no `.env`, so no
Solcast call was made, with `Web__Port` on a port a Python socket held. It exits 70. The console and the log file
show only the one Fatal line, with no stack trace.

---

## 2026-12-03 — The deploy doesn't start a Docker plugin beside its .deb (#499)

**Why.** Suppose an owner installs a charger plugin from its `.deb` (gleanvolt-plugin-release) on a Pi that runs
Gleanvolt from the deploy scripts. The next `./deploy/deploy.sh` brings the Docker charger plugin back. It does so
either from `GLEANVOLT_PLUGINS`, or by itself when `EV_CHARGER_HOST` is set and no charger plugin is named. The two
then fight over the port and over the charger's single Modbus connection. `install.sh` and the manual tell the owner
to clear both settings, but nothing caught an owner who missed that.

**What it does.**
- `deploy_stack` asks the target which `gleanvolt-plugin-*` packages are installed
  (`dpkg-query -W`, with package, status and Provides). On a target without dpkg it finds none.
- A charger or car `.deb` replaces every Docker plugin of its kind, because one of each is supported. The `.deb`
  says its kind in Provides (`gleanvolt-charger-plugin`, `gleanvolt-car-plugin`), which also covers a third-party
  plugin name. A feed `.deb` replaces only the Docker plugin of its own name.
- A replaced plugin is taken off the list to start, with one line per plugin and a single explanation. The deploy
  goes on and doesn't fail: the controller update is still wanted.
- If the replaced plugin's container runs, the existing removal loop after `up` takes it away, saying why. Its data
  directory stays.
- A package that was removed but kept its configuration (`deinstall ok config-files`) doesn't count.

**Files changed.**
- `deploy/_lib.sh`: `debs_replacing`, the check in `deploy_stack`, the removal message.
- `docs/manual/src/content/docs/{en,cs}/setting-up/charger.mdx`: one sentence in the deploy-scripts note.

**Checked.** `debs_replacing` was run on sample `dpkg-query` lines: a charger `.deb` against another brand in
Docker, a car `.deb`, a feed `.deb`, a package removed with its configuration kept, a third-party charger and no
packages. The remote command's quoting was checked through a nested shell. The Pi couldn't be reached from the dev
machine for a live run.

---

## 2026-12-02 — Design: plugin pages through Gleanvolt's port (#505)

**Design only.** Implementation is postponed. No code changed.

**Why.** Every plugin has a fixed port (8095–8105), and the browser goes straight to it. That clashes with
home-server apps (8096 is Jellyfin's default port). It needs `--Urls=0.0.0.0` and a Windows firewall rule
before a phone can open the page. It also makes every plugin page a separate origin, which brings the framing,
ticket, cookie and mixed-content limits.

**What was decided.** Gleanvolt passes every plugin page through 8090 at `/plugins/<providerId>/`. A plugin
takes any free port (port 0) and reports it in its hello. Plugins already released keep the direct page until
they're rebuilt with the `page-proxy` capability.

**What changed.**
- `docs/superpowers/specs/2026-12-02-plugin-pages-through-gleanvolt-design.md`

---

## 2026-12-02 — Plugins stop logging every page request (#503)

**Why.** On the second-Pi test of the 1.4 packages, about half of each plugin's journal was ASP.NET Core logging the
requests of its own page: four lines and more per request, in bursts while the page is open. That buried the pairing
and sign-in messages the owner was reading the log for.

**Hardware quirk.** systemd 257 (Debian 13) silently drops a variable with a dot in its name from an
`EnvironmentFile`. That ruled out `Microsoft.AspNetCore` as the category an owner switches from `plugin.env`. See
`DECISIONS.md`.

**What changed.**
- `src/Gleanvolt.Plugins.Hosting/PluginWebHost.cs`: `CreateBuilder` inserts the lowest configuration source, with
  `Logging:LogLevel:Microsoft` at Warning and `Microsoft.Hosting.Lifetime` at Information. Every other source still
  overrides it.
- `tests/Gleanvolt.Providers.Tests/PluginWebHostTests.cs`: two tests. The first checks that ASP.NET Core's request
  categories are off at Information, while "Now listening on" and the plugins' own `Gleanvolt.*` lines stay on. The
  second checks that `Logging:LogLevel:Microsoft=Information` turns the requests back on.
- `docs/DECISIONS.md`.

**Shipping.** This is in the SDK. It reaches the plugins with the next preview and a version bump in
gleanvolt-chargers, gleanvolt-cars and gleanvolt-feeds.

---

## 2026-12-02 — The .deb pins the last four data paths (#501)

**Why.** The second-Pi test of the 1.4 packages, with a `1.3.3~dev` dry-run build of `main` and the released SolaX
and Volkswagen plugins, found this the moment a charge mode was picked:

```
Could not write /opt/gleanvolt/data/charge-mode.json (Read-only file system : '/opt/gleanvolt/data'); FastNoBattery runs on, but a restart may not resume it.
```

**What was found.**
- `gleanvolt.service` sets the content root to the read-only `/opt/gleanvolt` and pins each data file to
  `/var/lib/gleanvolt` with an `Environment=` line. Four files that resolve against the content root never got one:
  - `ChargeControl:ModeStatePath`, the charge mode resumed after a restart (#413);
  - `ChargeControl:SettingsStatePath`, the runtime charge settings (#421);
  - `ChargeControl:Forecast:UntilFullSessionPath`, the until-full session;
  - `BatteryHold:StatePath`, the battery hold's saved inverter state, which puts the inverter back after a restart
    mid-hold.
- Every `.deb` since 1.3.0 is affected. Docker and Windows aren't, because their content root is writable.
- `PackagingTests` was meant to catch exactly this. It only walks `appsettings.json`, though, and these four settings
  exist only as defaults in their options classes.
- A failed write is only a warning, and the mode runs on, so nothing showed until a restart.

**What changed.**
- `packaging/linux/gleanvolt.service`: the four `Environment=` lines, under `/var/lib/gleanvolt`.
- `tests/Gleanvolt.Hosting.Tests/PackagingTests.cs`: the path test also reflects over every options class with a
  `SectionName` in Gleanvolt.Hosting and Gleanvolt.Infrastructure. Every string property named `…Path` or
  `…Directory` with a relative default must have its line in the unit. With each of the four lines removed in turn,
  the test names the missing one.
- `.github/workflows/release.yml`: the `.deb` test now fails if the service's journal mentions "Read-only file system"
  or `/opt/gleanvolt/data` after the smoke test.

**Upgrading.** Nothing to migrate: none of these files could ever be written on a `.deb` install. After the upgrade,
the first mode change writes `charge-mode.json`, and the first settings change writes `charge-settings.json`, in
`/var/lib/gleanvolt`. A path the owner already set in `/etc/gleanvolt/gleanvolt.env` still wins, because that file is
read after the unit's lines.

---

## 2026-12-02 — A single-file plugin runs from its install directory (#498)

**Why.** The final review of the plugin `.deb`/winget work found that the plugin SDK, unlike Gleanvolt.Worker, ignored
WinGet's `Links\` shim, and winget was held off for every plugin until it was fixed.

**What was found.** On a GitHub Windows runner, with a throwaway workflow in gleanvolt-plugin-release (since deleted),
the SolaX plugin was built single-file for win-x64 and started through a symbolic link from another folder:
- **On the nuget SDK:** it crashed at start-up. The static-assets manifest was looked for in `C:\Links\`, and `data`
  went to the start folder.
- **On this branch's SDK:** it started, and the page and every file it references answered 200. `data` was created
  beside the exe.
- **Started directly as a control:** it worked on both SDKs.
- **On Linux:** the same test passed even before the fix, because the runtime resolves `/proc/self/exe` through the
  link. That is why the bug is Windows-only.

**What changed.**
- `src/Gleanvolt.Plugins.Hosting/InstallDirectory.cs` (new) works out the install directory of a single-file app by
  resolving `Environment.ProcessPath` through any link. Anything else gets null.
- `src/Gleanvolt.Plugins.Hosting/PluginWebHost.cs`: `CreateBuilder` makes that directory current before
  `WebApplication.CreateBuilder`, and the app maps static assets from the manifest there.
- `tests/Gleanvolt.Providers.Tests/InstallDirectoryTests.cs` covers four cases: a link, a direct start, no process path,
  and not single-file.
- `docs/DECISIONS.md`.

**Still to do.**
- An SDK preview on nuget.org.
- The plugins move to it (`GleanvoltSdkVersion`), and their READMEs say `data` sits beside the program.
- gleanvolt-plugin-release's smoke test starts the Windows build through a link from another folder.
- Only then each plugin's first winget submission.

---

## 2026-12-02 — Plugin release: a .deb and winget for every plugin (docs for 1.4)

**Why.** From 1.4 every charger is a plugin the owner runs, and a `.deb` install of Gleanvolt had no supervised way to
run one. Plugins now release with the same artifacts as Gleanvolt: an image, zips, a `.deb` with a systemd service
and a winget package. This entry covers the work across repos and the docs here.

**Architecture.**
- **One shared reusable workflow** in the new public MIT repo `mpospisil/gleanvolt-plugin-release` (PRs #1 and #2),
  called by gleanvolt-chargers (#9), gleanvolt-cars (#4) and gleanvolt-feeds (#1). Plugin repos pass the plugin's name,
  project, port and kind. Everything is built and checked (start the binary, install and purge the `.deb` on both
  architectures) before anything is published, so a failure in test or build publishes nothing; a failure in the
  release job leaves only `:<version>` pushed, which a re-run fixes. Chosen over copying the packaging into each repo
  (drift) and over MSBuild targets in the SDK (CI is needed anyway).
- **Final review fixes** (gleanvolt-plugin-release #3): winget gets the version from `<name>-v<version>`, not the
  whole tag; `gh attestation verify` needs `--signer-repo mpospisil/gleanvolt-plugin-release`; `:latest` moves only
  after the Release exists. winget stays off until #498.
- **One plugin per kind**: the `.deb`s `Provides` and `Conflicts` `gleanvolt-<kind>-plugin`, so apt swaps one charger
  plugin for another. Feeds declare neither.
- **`postinst` writes `page-url.env`**, not `plugin.env`, so the **Open** link works from a phone without dpkg
  prompting about the conffile. An upgrade does not restart a plugin the owner stopped.
- **`install.sh`** finds the newest `<name>-v*` non-prerelease through the API, not `releases/latest`.
- **Zip folder without a version, single-file win-x64** so winget's nested installer path survives a version bump.

**Quirks found.**
- nfpm does not expand variables in `contents`, so the yaml is rendered with `envsubst` first.
- dpkg's conffile policy: editing `plugin.env` from `postinst` prompts on upgrade, hence `page-url.env`.
- komac carries `NestedInstallerFiles` forward from the previous manifest, so the folder name must not change.
- The GitHub Actions `a && '' || b` pitfall: an empty string is falsy, so `b` is chosen. Use a real condition.
- A called workflow cannot exceed its caller's permissions, so each caller must grant at least the
  permissions the shared jobs ask for.

**Docs here.** The manual's Linux and Windows pages (en and cs) get "The charger plugin" (the one-liner, the four
names, pairing linked to the existing charger page, one charger plugin at a time, and on Windows the terminal caveat).
`RELEASING.md` gets "Plugins" and the 1.4 checklist line (the four charger `.deb`s before `release.yml`).
`DECISIONS.md` records the choices above and their consequences. Gleanvolt's own release is not touched. Text only: no
screenshots changed, and the manual build and `screenshots:check` pass.

**Files changed.** `docs/manual/src/content/docs/{en,cs}/installation/{linux,windows}.mdx`, `docs/RELEASING.md`,
`docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

**Not yet done.** The first `.deb` on a clean second Raspberry Pi, the first real plugin tags, the winget submissions,
and the release secrets in the three plugin repos. 1.4 waits for the charger `.deb`s.

---

## 2026-11-29 — A band for any plugin that needs its owner (#488)

**Why.** A plugin reporting `NeedsOwner` (the Volkswagen plugin waiting for the code Volkswagen just emailed, a
charger plugin with no address) was said on every page only for the car, as "Sign-in required" with a link to
`/settings/car`. Any other plugin that needed its owner was said only on its own Settings panel, which nobody opens
unprompted. Scope agreed with the owner: internal only, from the status plugins already send; no phone, email or Home
Assistant notify, and no protocol change.

**What.**
- **`PluginNeedsOwnerAlert`** in the layout replaces `VehicleFeedAlert`. One band per kind in
  `IExternalProviders.All` that is connected and `NeedsOwner`: "<plugin> needs you — <what it said>", and a button
  "Open <plugin>" to the kind's Settings section, which already frames the plugin's page (#410). It follows
  `IExternalProviders.Changed`, so an open browser learns of it. Hidden on that kind's own tab; a disconnected plugin
  gets none, since its last word is stale. With no status text it says "Only you can fix what it reports."
- **`ProviderSections`**: the kind → Settings section map moved out of `ExternalProvidersForm`, shared by both.
- The car is not a special case any more: since #477 every car is a plugin, and `ProviderSessions` sets `NeedsOwner`
  for every kind from the plugin's report (only while unhealthy), the same condition `ExternalVehicleFeed` used.
- Strings in `SharedText.resx`/`.cs.resx`; the Czech follows the existing "{0} potřebuje váš zásah".
- Manual: "When a plugin needs you" on the Plugins page (en, cs); the overview's band sentence points to it.

**Not changed.** Gleanvolt refusing a charger plugin (limits, another remembered) stays on the Settings panel: that is
Gleanvolt saying no, not a plugin asking. The dashboard card's own sign-in line, Health, the API, MQTT, Home Assistant
and the plugin SDK are as they were.

**Files.** `src/Gleanvolt.Web/Components/PluginNeedsOwnerAlert.razor` (new), `ProviderSections.cs` (new),
`ExternalProvidersForm.razor`, `Layout/MainLayout.razor`, `VehicleFeedAlert.razor` (deleted),
`Resources/SharedText.resx`, `SharedText.cs.resx`, `tests/Gleanvolt.Web.Tests/PluginNeedsOwnerAlertTests.cs` (new),
`VehicleFeedAlertTests.cs` (deleted), `docs/manual/.../setting-up/plugins.mdx` and `using/overview.mdx` (en, cs),
design and plan under `docs/superpowers/`.

---

## 2026-11-29 — OpenWeather and the samples move to gleanvolt-feeds

**Why.** The OpenWeather plugin is released from gleanvolt-feeds since `openweather-v1.4.0` (image
`ghcr.io/mpospisil/gleanvolt-plugin-openweather:1.4.0` and `:latest`, amd64 and arm64), and #494 stopped Gleanvolt
building it. What was left in this repository was a second copy, and the compose files still pinned it with `IMAGE_TAG`.

**What.**
- **Fixtures.** The weather, solar-forecast and tariff hub tests no longer reference the plugin projects:
  `tests/Gleanvolt.Hosting.Tests/Fixtures/` holds `FakeWeatherSource` and copies of `SampleForecast` and `SampleTariff`.
  `OpenWeatherPluginTests` went with the plugin (its tests live in gleanvolt-feeds).
- **Removal.** `plugins/` (OpenWeather, SolarForecastSample, TariffSample) is gone, with its solution entries, launch
  configurations, `.dockerignore` lines, `smoke-test-plugin.py` and the Dockerfile tests for the plugin image. The
  OpenWeather screenshot is now rendered inline from `FeedFrame` in `ProviderPageScreenshot.cs`, so the screenshot
  project references no plugin.
- **Deploy.** Both compose files run the plugin at `${OPENWEATHER_PLUGIN_TAG:-latest}` and pass
  `Gleanvolt__BrowserUrl: ${OPENWEATHER_BROWSER_URL:-}`; `.env.example` documents both beside the other plugin tags.
  The deploy scripts never tied the plugin to `IMAGE_TAG` themselves (compose did), so only `_lib.sh`'s comment changed.
- **Docs and manual.** `deploy/README.md`, `docs/NAS.md` and `docs/PROVIDERS.md` § Shipped plugins say the plugin is
  released from gleanvolt-feeds on its own tag. The manual (en and cs: weather, plugins, updating, docker, nas, windows,
  linux) points to gleanvolt-feeds' releases, says the page opens from Settings or at its own address after Gleanvolt's
  sign-in, documents `OPENWEATHER_PLUGIN_TAG`, and drops "use the same version as Gleanvolt". The weather screenshot
  was retaken.
- **Upgrading.** Nothing to do: same image name, port, profile, `/data` and key file. A pinned `IMAGE_TAG` no longer pins
  the plugin.
- **Hardware quirks.** None: no device or Modbus code is touched.

**Files.** `deploy/docker-compose.yml`, `deploy/docker-compose.nas.yml`, `deploy/.env.example`, `deploy/_lib.sh`,
`deploy/README.md`, `.env.example`, `docs/NAS.md`, `docs/PROVIDERS.md`, `docs/CONFIGURATION.md`, `docs/DECISIONS.md`, `docs/manual/src/content/docs/{en,cs}/`
(`setting-up/weather.mdx`, `setting-up/plugins.mdx`, `installation/{updating,docker,nas,windows,linux}.mdx`),
`docs/manual/src/assets/screenshots/` (`settings-weather-external.png`, `fingerprints.json`), `plugins/` (removed),
`Gleanvolt.slnx`, `.dockerignore`, `.vscode/launch.json`, `.github/scripts/smoke-test-plugin.py` (removed),
`src/Gleanvolt.Hosting/Weather/WeatherOptions.cs`, `docs/superpowers/specs/2026-11-29-gleanvolt-feeds-design.md`; tests
`ExternalWeatherHubTests.cs`, `ExternalSolarForecastHubTests.cs`, `ExternalTariffHubTests.cs`, `Fixtures/` (new),
`OpenWeatherPluginTests.cs` (removed), `DockerfileTests.cs`, `Gleanvolt.Hosting.Tests.csproj`,
`ProviderPageScreenshot.cs`, `Gleanvolt.Web.Screenshots.csproj`.

---

## 2026-11-29 — Gleanvolt no longer builds the OpenWeather plugin

**Why.** The OpenWeather plugin now ships from its own repository, gleanvolt-feeds, under the same image name,
`ghcr.io/mpospisil/gleanvolt-plugin-openweather`. Had Gleanvolt kept publishing it, any merge to Gleanvolt's main would
have overwritten `:latest` with the old in-tree plugin.

**What.**
- `publish-image.yml`: the `plugins` job is gone; the controller's jobs, `needs:` and summaries are unchanged.
- `release.yml`: the plugin publish, zip and smoke-test steps are gone, as are the per-RID plugin zip check and the
  "Shipped plugins" release-notes section (now a short pointer to gleanvolt-feeds). SHA256SUMS and the attestation
  glob cover whatever is in `artifacts/`, so need no change. The MIT NuGet packages stay.
- `publish-winget.yml`: the anchored installer regex stays; only its comment changed.
- `plugins/`, tests, compose files and the manual are untouched; a later PR removes the in-tree plugin and moves the tag variable.
- `.github/scripts/smoke-test-plugin.py` is now unused by any workflow.

**Files.** `.github/workflows/publish-image.yml`, `release.yml`, `publish-winget.yml`, `deploy/README.md`,
`docs/IMPLEMENTATION_LOG.md`.

---

## 2026-11-29 — Page guard: a ticket in capitals, and a path that starts with //

**What.**
- **Case.** The ticket is read case-insensitively but `WithoutTicket` dropped only an exact `gvticket`, so
  `?GVTICKET=<valid>` was redirected to the same address with the ticket still in it, for ever. The keys are now compared
  with `OrdinalIgnoreCase`.
- **Location.** The clean address is the path plus the query; a request path of `//evil.example/` or `/\evil.example/`
  made `Location: //evil.example/…`, which a browser follows to another host. Any run of leading `/` and `\` is now one `/`.
  The tests send the path as an absolute URI on the test host: relative, `//evil.example/` would be read as a host.
- **Known limit.** A browser that blocks the plugin's cookie while Gleanvolt's works ends in "too many redirects" on a
  direct visit; added to `docs/PROVIDERS.md`.

**Files.** `ProviderPageMiddleware.cs`, `docs/PROVIDERS.md`, `docs/IMPLEMENTATION_LOG.md`; test `ProviderPageTests.cs`.

---

## 2026-11-29 — Feed plugins on the shared host; a plugin page opens when visited directly

**Why.** Weather, solar forecast and tariff plugins each built their own host, and a plugin's page opened only through
Gleanvolt: a bookmark got `403`. Cars and chargers already share `Gleanvolt.Plugins.Hosting`; feeds should too, ahead of
the `gleanvolt-feeds` repository. Design: `docs/superpowers/specs/2026-11-29-gleanvolt-feeds-design.md`, plan:
`docs/superpowers/plans/2026-11-29-gleanvolt-feeds.md`.

**What.**
- **The redirect.** `ProviderPageMiddleware` answers a `GET` or `HEAD` for HTML with no `gvticket`, from a paired
  provider whose `ProviderPageOptions.Kind` is set, with `302` to `<gleanvolt>/external/<kind>/page`. A request with a
  ticket, good or bad, is never redirected (`403` for a bad one). A loopback endpoint becomes the browser's host with
  Gleanvolt's port; no `Host` gives `403`; the redirect is logged. Each `AddGleanvolt*Provider` sets `Kind`.
  `GleanvoltBrowserUrl` reads the override (scheme, host and port; a path is ignored).
- **The ticket leaves the address.** A valid ticket on a top-level `GET`/`HEAD` navigation (`Sec-Fetch-Dest: document`,
  or no `Sec-Fetch-Dest`) sets the cookie and answers `302` to the same path and query without `gvticket` (`theme`,
  `culture` and the rest kept, raw and in order). Otherwise the address bar kept a ticket that outlives the cookie, and
  a later reload or bookmark got `403` for good. A frame (any other `Sec-Fetch-Dest`) keeps the ticket: a cross-site
  frame over http can't keep the `Lax` cookie. The culture cookie still follows `?culture=`, which the clean address
  keeps, on the follow-up request. In Gleanvolt's frame, a reload after the cookie ran out is redirected to Gleanvolt
  and comes back with a new ticket.
- **`Gleanvolt:BrowserUrl`.** `PluginWebHost` reads it (absolute `http`/`https`, empty for none, anything else stops the
  plugin at start). A round-trip test (`ExternalProviderPageLoginTests`) shows Gleanvolt's login already returns to
  `/external/<kind>/page`, so Gleanvolt needed no change.
- **`Gleanvolt.Feeds.Hosting`** (MIT, namespace `Gleanvolt.Feeds`): `FeedPluginHost` with `CreateWeatherBuilder`,
  `CreateSolarForecastBuilder` and `CreateTariffBuilder<TFeed>`, `PluginFeed` (status, last published), `FeedConnection`,
  `FeedFrame` (the page's frame) and `FeedText`. Added to `release.yml` (pack, push, expected list), both Dockerfiles and
  `RELEASING.md`.
- **Known limits.** While Gleanvolt is down a page opens only on a valid 8-hour cookie. A host with two kinds keeps the
  first one's kind. Car and charger pages are openable directly too. The redirect is by kind and Gleanvolt serves one
  provider's page per kind: a paired plugin that isn't the attached one for its kind (a second car plugin, refused)
  lands on the other plugin's page, and a paired but disconnected one on Gleanvolt's bare `404`. Documented, no guard.
- **Hardware quirks.** None: no device or Modbus code is touched.

**Files.** `ProviderPageMiddleware.cs`, the five `*Provider.cs` option setups, `PluginWebHost.cs`, `src/Gleanvolt.Plugins.Hosting/README.md`,
`src/Gleanvolt.Feeds.Hosting/` (new), `Gleanvolt.slnx`, `Dockerfile`, `Dockerfile.windows`, `.github/workflows/release.yml`,
`docs/RELEASING.md`, `docs/PROVIDERS.md`, `docs/DECISIONS.md`; tests `ProviderPageTests.cs`, `PluginWebHostTests.cs`,
`ExternalProviderPageLoginTests.cs`, `FeedsHostingTests.cs`, `FeedFrameTests.cs`, `CarsHostingTests.cs`,
`ChargersHostingTests.cs` (the page opened as in a frame), `LifecycleTests.cs` (an analyzer warning) and their project
files.

---

## 2026-11-29 — Car tab after Forecast & prices

**What.** The Settings tabs now run Installation, Plugins, Forecast & prices, **Car**, Integrations, System: the car
plugin is accepted under Plugins, so the Car tab comes after it. Order only; no behaviour change.

**Files.** `SettingsTab.cs`, `SettingsTabs.razor` (order and comment), `SettingsNavigationTests.cs`, the manual's
Settings page (en + cs: tab list and section order), regenerated screenshots (`settings-system.png`, fingerprints).

---

## 2026-11-28 — The car moves to a Settings tab; a remembered car plugin is the feed

**Why.** The Car page had grown in layers (built-in feeds, external providers, plugins, the built-in feeds removed) and
read as their history: the car's specs twice, the reading and its button twice (Gleanvolt's *Ask the car* and the
plugin page's *Read now*), the plugin's status three times, and wording that leaned on Volkswagen. The page is
configuration; the Overview and the charging modes use the data. Design:
`docs/superpowers/specs/2026-11-28-car-settings-tab-design.md`.

**What.**
- **Feed without a switch.** `ConfiguredVehicleFeed` (Core) is now a class whose `Service` is evaluated live:
  `new(feed, isActive)`. Hosting registers `ExternalVehicleFeed` always and passes
  `() => remembered.Find("vehicle") is not null`, so every surface that already read `ConfiguredVehicleFeed` (the
  API, Overview, Health, `VehicleFeedAlert`, `VehicleUpdateWorker`) follows the plugin without changes of its own.
- **The car kind remembers its plugin** like the charger (#440): `VehicleHub.Kind` has `RemembersProvider = true`
  and `IsEnabled = _ => true`. The id is kept in the overrides file under `ExternalProviders:vehicle:RememberedId`.
  `RememberedProviders` now reads every `ExternalProviders:*:RememberedId` at start, not only the charger's, or the
  car plugin was forgotten on every restart. A second car plugin is blocked with `PairingBlock.AnotherProvider`.
- **Forget** on the Plugins tab (stop the plugin first, or it reconnects and is remembered again): `ForgottenCarPluginWatcher` clears `VehicleStateHolder` when the remembered id goes
  away, so % targets turn back into kWh without a restart. `VehicleHub.Publish` refuses a reading that arrives between
  the Forget and the session closing, or it would be held again.
- **`Vehicle:External:Enabled` is ignored**; it is not removed from existing files. `RetiredCarFeed` no longer writes it.
  `VehicleFeed`, `VehicleFeeds`, `IEvEditor.SaveFeed`, `EvSettings.Feed/RunningFeed/FeedIsPending` and
  `EvSettingKeys.ExternalEnabled` are gone.
- **Web.** `/settings/car` (`CarSettings.razor`), second Settings tab; Car left the top menu; `/car` (`CarRedirect`)
  and `/vehicle-portal` redirect there. The tab is *The car* (`CarEditorForm`, save note in an (i) tip) and *Battery
  level* (`CarFeedSection`: one status line, the plugin's page in its iframe, or "No car plugin connected: charge
  targets are in kWh", and the retired-feed notice). *Ask the car*, *Running* and *Feed* are gone, with 57 `CarText`
  strings. The Plugins tab's car row says the kind is always on.
- **`CarFrame`** (Gleanvolt.Cars.Hosting) draws no reading and no *Read now*: status, the Gleanvolt section, then the
  plugin's own content. Plugins compile unchanged; they show the change once they move to the next SDK version.
- **Docs.** The manual's car, settings, plugins, charger-refused and setup-wizard pages (en, cs) and their screenshots
  (`car-retired.png` removed); WEB_UI, VEHICLE, PROVIDERS, SUPPORTED_EVS, MODE_TARGETED, HOME_ASSISTANT,
  deploy/README, both `.env.example`; a DECISIONS record.

**Quirks and consequences.**
- Home Assistant discovery is read once at start: the `car_feed` entity appears at the first restart after a car
  plugin is remembered. On an upgraded Pi that means one restart after the plugin reconnects.
  The `car_feed` state itself follows the remembered plugin live (the worker reads `ConfiguredVehicleFeed` on every
  publish); only whether the entity exists waits for a restart.
- An installation that chose "nothing" but still has a car plugin paired gets that plugin as its feed after the
  upgrade; stop the plugin, then Forget on the Plugins tab undoes it.
- If two car plugins hold tokens at upgrade, the first to say hello becomes the feed. Stop the wrong one and Forget it.

**Tests.** `ConfiguredVehicleFeedTests`; vehicle registration and hub tests (nothing remembered looks like charge
only, the first plugin is remembered and becomes the feed, a second is blocked, Forget clears the reading, the flag no
longer decides); `ForgottenCarPluginWatcherTests`; `CarFeedSectionTests`; `CarSettingsPageTests`; settings navigation
(tab order, redirects, no top-menu link); `CarEditorFormTests` (no feed choice, save note in a tip); `CarsHostingTests`
(the frame draws no reading). Full Release suite: 3,592 passing (with `HaCarFeedStateTests`).

**Not in this change.** Telling the owner when a plugin needs them, such as a one-time sign-in code: #488.

---

## 2026-11-28 — Remove the car's own MQTT feed; two choices on the Car page (#486)

**Why.** The owner's request after testing #477: a car plugin is the only way to read the car, and the Car page's
*What reads this car* offers two choices.

**What.**
- **Removed:** `Hosting/Vehicles/VehicleMqttWorker`, `Infrastructure/Vehicles/VehicleTelemetryPayload` and its tests;
  `VehicleOptions.Enabled/BrokerHost/BrokerPort/Username/Password/Topic/ReconnectInterval`; `EvInfo.TelemetryTopic`,
  `EvVehicleOptions.Telemetry` and `EvTelemetryOptions`; `EvSettingKeys.TelemetryTopic/MqttEnabled`,
  `VehicleFeed.OwnTopic`, `VehicleFeeds.Fields/Required`; `VehicleMqttDisplay` and `MqttDisplayOptions.Vehicle`;
  `VehicleTelemetrySection.razor` and `MqttConnection.razor`; the moved key `Vehicle:Topic`; 12 `CarText`, 11
  `SettingsText`, 6 `SharedText` and one `ServiceText` string.
- **Car page:** two options, "A car plugin" / "Nothing — targets in kWh" (cs "Plugin auta" / "Nic — cíle v kWh"), under
  the heading "Battery level". The own-topic branches of Ask the car and Feed are gone.
- **Migration** (`RetiredCarFeed`): a topic or its switch saved in the overrides file is removed with a warning;
  `Vehicle:Enabled=true` from the environment warns at every start.
- **Deploy:** compose passes `Vehicle__Enabled` only (for the warning), not the broker, credentials or topic.
  `.env.example` and `appsettings.json` lost them.
- **Docs:** VEHICLE (the MQTT section is gone), WEB_UI, HOME_ASSISTANT, MODE_TARGETED, SUPPORTED_EVS, PROVIDERS,
  deploy/README, the manual's car and settings pages (en, cs) and two screenshots.

**Tests.** `RetiredCarFeedTests` (the topic taken out of the file, the environment switch warning every start, off
says nothing); the feed table, editor, form, page, MQTT display and Integrations tests rewritten for two choices.

---

## 2026-11-28 — Remove the built-in car feeds (#477)

**Why.** Step 6 of #478, the release after #476. The volkswagen.de, MyŠkoda and Data Act feeds are car plugins in
gleanvolt-cars; Gleanvolt reads no car itself.

**What.**
- **Removed:** `src/Gleanvolt.Infrastructure/Vehicles/{VwWebsite,Skoda,VwGroup}` and their tests and fixtures;
  `IVehicleAccountSignIn`, `VehicleSignInState`, `IVehiclePortalReader`, `VehiclePortalReading`;
  `VwGroupPortalOptionsResolver`; `VehicleAccount.razor`, `PortalDiagnostics.razor`, `NoVehicleAccountSignIn`; the
  built-in keys and secrets in `EvSettingKeys`, `EvSecret`, `VehicleBrand`, `VehicleFeedPlugin`;
  `ConfiguredVehicleFeed.SetAside`/`BuiltIn` and the worker's lines for them; 102 `CarText` and 61 `ServiceText`
  strings nothing used any more; `docs/VW_PORTAL_SETUP.md`.
- **Core:** `VehicleFeed` is `ChargeOnly`, `OwnTopic`, `External`. `IRetiredCarFeed` and `CarFeedPlugin` (id, name,
  what the owner enters) for the notice. `SecretNames.RetiredVehicleSecrets` lists what is deleted.
- **Hosting:** `Vehicles/RetiredCarFeed` (the move, the secret deletion, the warnings) and `RetiredCarFeedWatcher` (built
  at start; ends the notice when a car plugin connects). The composition root registers `ExternalVehicleFeed` when
  `Vehicle:External:Enabled` or `RetiredCarFeed.Moving(configuration)`. `EvEditor` has no secrets and no cross-feed
  rules; its snapshot counts a start that moves as External. `VehicleAccountSecret` became `SecretStoreLocation`.
  `SetupDocument` refuses the three sections' keys with `Config.SetupRetiredCarKey`.
- **Web:** `CarEditorForm` offers the three choices and shows `#car-feed-retired` from `IRetiredCarFeed`, live; the
  OwnTopic field's label and hint are resources now. `Car.razor` lost Account, the Data Act button and Diagnostics.
- **Deploy:** the controller gets only the three `*_ENABLED` flags of the built-ins. `deploy/_lib.sh` adds the plugin for
  a flag on in `.env` or in `data/pv-system.json` (read through a throwaway container: it is uid 1654's), unless a
  hand-run `gleanvolt-<plugin>` container exists. `.env.example` (both) and `appsettings.json` lost the built-ins.
- **Docs:** the manual's car page (en, cs) has *A plugin* and *Other cars*, and "After upgrading from a built-in
  feed" with a new `car-retired` screenshot; `car-volkswagen` and `car-sign-in-code` are gone. Privacy (manual and
  `docs/PRIVACY.md`), VEHICLE, SUPPORTED_EVS, WEB_UI, PROVIDERS, CONFIGURATION, HOME_ASSISTANT (the Car feed row),
  HTTP_API (breaking changes), deploy/README and the packaging READMEs.

**Quirks.**
- The Pi's `.env` has `VW_WEBSITE_ENABLED` and `VW_ENABLED` both on; the move prefers Website, Škoda, then Data Act,
  so it names the Volkswagen plugin there, as volkswagen.de was the feed that ran.
- Compose passes every flag as `false` by default, so the warning counts only flags that are `true`.
- The overrides file is nested JSON. The deploy script's `built_in_car_plugin` relies on the three sections holding
  no nested objects.

**Tests.** `RetiredCarFeedTests` (the move per flag, once only, the notice until a connection, a later choice not
undone, the warning, secrets deleted on any feed, no overrides file); `EvEditorRegistrationTests` (a flag left on
starts the plugin feed, a moved installation isn't moved again); `SetupDocumentTests` (each section refused naming
the plugin); the editor, form, page and registration tests rewritten for three choices.

**Files.** See the PR; mostly deletions under `src/Gleanvolt.Infrastructure/Vehicles`,
`tests/Gleanvolt.Infrastructure.Tests` and `src/Gleanvolt.Web`.

---

## 2026-11-28 — Ship the car plugins, and deprecate the built-in car feeds (#476)

**Why.** Step 5 of #478. The volkswagen.de, MyŠkoda and Data Act feeds moved into gleanvolt-cars as plugins (#474,
#475), and all three are released at 1.0.0. This release ships them and tells owners of the built-ins where to go,
without switching anybody; the next one removes the built-ins (#477).

**What.**
- **Compose** (`deploy/docker-compose.yml`, `deploy/docker-compose.nas.yml`): three services on ports 8095, 8101 and
  8102, with host networking, `plugins/<name>` as `/data`, and their own tag, port and memory variables.
  `gleanvolt-init` on a NAS prepares their directories. Each gets the built-in feed's non-secret `.env` values:
  - `Volkswagen__Username`/`__Vin` from `VW_WEBSITE_USERNAME`/`_VIN`;
  - `Skoda__Vin` from `SKODA_VIN`;
  - `VwGroup__Username`/`__Brand`/`__ClientId`/`__Vin` from `VW_USERNAME`, `VW_BRAND`, `VW_CLIENT_ID` and `VW_VIN`.
- **Deploy scripts** (`deploy/_lib.sh`): `CAR_PLUGINS`, part of `KNOWN_PLUGINS`. Two car plugins in
  `GLEANVOLT_PLUGINS` are refused with both named, as two charger plugins are.
- **Core:** `VehicleFeeds.Plugin(feed)` gives each built-in's `VehicleFeedPlugin(Id, Name, CarriedKeys)`, and
  `ConfiguredVehicleFeed.BuiltIn` says which built-in this installation runs. The composition root sets it from the
  `Enabled` flags; the Data Act portal counts only when it isn't set aside.
- **Car page:**
  - built-in options read "… (deprecated)";
  - a built-in choice shows a `warning` notice naming the plugin and linking the manual's car page;
  - the notice lists the carried values the form holds, never a password.
- **Log:** `VehicleUpdateWorker` warns once at startup, beside its set-aside line.
- **Manual (en, cs):**
  - the car page leads with an "A plugin" tab listing the three plugins and how to start one;
  - the built-in tabs carry a deprecation caution;
  - the plugins page lists the car;
  - the car screenshots are regenerated.
- **Docs:** `deploy/.env.example` and `deploy/README.md` document the car plugins and the carried values.
- **gleanvolt-cars #3:** the Volkswagen plugin takes `Volkswagen:Username` and `Volkswagen:Vin` until an account is
  saved on its page.

**Quirks.**
- **The Volkswagen plugin read no settings from configuration.** Its username, password and VIN live together in
  `account.json`, so carrying them needed a plugin change.
- **The overrides file never reaches a plugin's container.** Values saved on the Car page are therefore shown for
  copying, not carried.
- **nuget.org's restore feed lags its website** by 10–30 minutes after validation, and its CDN nodes disagree for a
  while. The first `volkswagen-v1.0.0` image job failed on it, and re-running the failed job was enough.

**Verified.**
- `dotnet test -c Release`: every project green (Web 964, Hosting 1121, Core 870).
- `docker compose config` of both files with test values: each plugin gets exactly its carried values, and the
  passwords stay in the controller.
- The deploy script's car check refuses `volkswagen,skoda` and passes `solax,volkswagen`.
- `npm run screenshots:check` is clean.
- On the Pi: the controller on `sha-1d55add`, and the Volkswagen plugin 1.0.0 on the old volume read the ID.4 (SOC
  45%).

**Review.** A fresh reviewer found nothing critical and fixed, test-first:
- the Car page notice asked a Škoda owner for a password, not the API key, and was unclear about which values to copy;
- the startup warning claimed a username for every feed and printed the enum name;
- a website flag without its settings named the wrong built-in beside a running portal.

Smaller wording fixes went into `.env.example` and the manual. Release order: `volkswagen-v1.0.1` before this
Gleanvolt release, or the compose service's `latest` (1.0.0) ignores the carried username and VIN.

**Files.** `deploy/docker-compose.yml`, `deploy/docker-compose.nas.yml`, `deploy/_lib.sh`, `deploy/.env.example`,
`deploy/README.md`, `src/Gleanvolt.Core/Models/EvSettings.cs`, `src/Gleanvolt.Core/Models/ConfiguredVehicleFeed.cs`,
`src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs`, `src/Gleanvolt.Hosting/Vehicles/VehicleUpdateWorker.cs`,
`src/Gleanvolt.Web/Components/CarEditorForm.razor`, `src/Gleanvolt.Web/Resources/CarText{,.cs}.resx`, the tests
beside them, `docs/manual/src/content/docs/{en,cs}/setting-up/{car,plugins}.mdx` and the regenerated screenshots, and
the step 4 and step 5 plans.

---

## 2026-11-28 — The Volkswagen plugin and the vehicle sample move to gleanvolt-cars (#474)

**Why.** Step 3 of #478. Car plugins get a public MIT repository of their own, as the chargers did (#443), so a car
fix ships without a Gleanvolt release and more cars can be added there.

**What.**
- **New repository [gleanvolt-cars](https://github.com/mpospisil/gleanvolt-cars),** laid out as gleanvolt-chargers:
  a folder per car with its own `.slnx`, `src/`, `tests/` and README, the shared `docker/Dockerfile`, CI, a release
  workflow per `<name>-v<version>` tag, `plugins.json` and the `PageText` resx convention. It builds on SDK
  `1.3.3-preview.6` (gleanvolt's main at c2e9d59, the first with `Gleanvolt.Cars.Hosting`), packed here and uploaded
  by the owner.
- **Volkswagen there, on the car layer:**
  - `VolkswagenFeed` and `VolkswagenPoller` became one `VolkswagenCar : PluginCar`, which keeps the built-in's
    lockout rule: any failure blocks for a sign-in, and so does another account or car.
  - The page is `CarFrame`, with the sign-in and the account in its `Settings`.
  - The texts moved to resx.
  - The client, the sign-in and the session store are unchanged.
  - The id, the section, port 8095 and the files `account.json` and `session.json` are kept, so an existing data
    directory stays signed in.
  - The 23 tests moved with it. The mapping is now checked through `VehicleTestHub`.
  - Two tests are new: an existing data directory reuses its session, and an account changed during a read still
    blocks.
- **The sample there,** as the template for a new car. `Gleanvolt.Plugin.Sample`, port 8103, is never released. It
  shows a read, a `not-set-up` and a `needs-sign-in` block, a saved setting and a page section of its own.
- **Here:**
  - `plugins/Gleanvolt.Plugin.Volkswagen` and `plugins/Gleanvolt.Plugin.VehicleSample` are gone.
  - `ExternalVehicleHubTests` use a stand-in car with the sample's starting reading.
  - The manual's `car-external-page` is rendered from `Gleanvolt.Cars.Hosting`'s `CarFrame`, with a sign-in section in
    the Volkswagen plugin's shape, and paired.
  - The manual's car page (en + cs), `VEHICLE.md`, `SUPPORTED_EVS.md` and `PROVIDERS.md` point at gleanvolt-cars.

**Quirks.**
- The SDK's version is `<major>.<minor>.<BuildNumber>`, so a preview needs `-p:BuildNumber=3`. 4 gave 1.3.4.
- A car blocked in its constructor (no account yet) isn't logged, because `CarPoller` subscribes afterwards. This is a
  follow-up for the SDK.
- The new repository's CI is red on restore until preview.6 is on nuget.org.
- The car layer's page puts Gleanvolt's car and a longer reading above the plugin's own sections, so in the Car page's
  fixed-height frame the sign-in fell below the fold. The picture's document scrolls itself to the reading, as an owner
  would, so the reading and the sign-in are both in it.

**Not done here.** The Pi still runs its hand-built Volkswagen container. Swapping it for the gleanvolt-cars build
waits for the owner's word. Nothing is released: shipping is #476.

**Files.** Deleted `plugins/Gleanvolt.Plugin.Volkswagen/`, `plugins/Gleanvolt.Plugin.VehicleSample/` and
`tests/Gleanvolt.Hosting.Tests/VolkswagenPluginTests.cs`. Changed `Gleanvolt.slnx`,
`tests/Gleanvolt.Hosting.Tests/{Gleanvolt.Hosting.Tests.csproj,ExternalVehicleHubTests.cs}` and
`tests/Gleanvolt.Web.Screenshots/{ProviderPageScreenshot.cs,SettingsScreenshots.cs,Gleanvolt.Web.Screenshots.csproj}`.
Regenerated `docs/manual/src/assets/screenshots/{car-external-page.png,fingerprints.json}`. Changed
`docs/manual/src/content/docs/{en,cs}/setting-up/car.mdx`, `docs/{VEHICLE,SUPPORTED_EVS,PROVIDERS,DECISIONS}.md` and
the plan.

---

## 2026-11-28 — The car layer for car plugins, and a vehicle test hub (#473)

**Why.** Step 2 of #478: every car feed is moving to `gleanvolt-cars`, and a car plugin should be as small as a
charger plugin is on `Gleanvolt.Chargers.Hosting`. The Volkswagen plugin carried its own read gate, clock and status
reporting; those move into a package every car plugin shares, on the host #472 made shared.

**What.**
- New MIT package `Gleanvolt.Cars.Hosting` (namespace `Gleanvolt.Cars`):
  - `PluginCar` (`IVehicleSource`, `IPluginStatus`): a plugin implements `FetchAsync(car, ct)`. Every read goes
    through one gate, so concurrent reasons to read (Gleanvolt's refresh, a session opening, Read now) ask the maker
    once, and never sooner than `MinimumTimeBetweenReads` after the last. `Block(words, code)` stops all requests
    until `Resume()`. A failed fetch reports `unreachable` (`OnFetchFailed` is virtual). A fetch cancelled by its
    caller reports nothing and doesn't hold back the next read. A null fetch keeps the last reading.
  - `CarPoller`: a read at start, then `NextDelay` (5 min while a session is open or the car charges, 15 otherwise,
    never while blocked), at once on a session opening, `Wake()` or `Resume()`. It publishes through the SDK when
    attached, and reads only when not.
  - `CarPollOptions`, bound from `<Section>` and refused at start when an interval is zero or negative (zero would
    publish to Gleanvolt in a loop, a negative wait would stop the plugin); `CarPluginHost.CreateBuilder<TCar>` /
    `Build` on `PluginWebHost`, with `PluginStatusReporter<VehicleWelcome>`.
  - A block outlasts a read that was on its way when it was set, and a failure that follows a block doesn't replace it
    with `unreachable`; otherwise the car would wait for the owner forever while it said it was fine.
  - `CarPoller` logs each change of the car's status once (a warning with the code and the English text, and the
    recovery), since a failing plugin on a headless machine is found in its log.
  - `CarFrame`, the page: the status, Gleanvolt's car and its session, the last reading (SOC, charge state, cable,
    range, time to full, capture and read times) with Read now, then the plugin's `ChildContent` and `Settings`.
    `CarText` holds its texts in English and Czech.
  - The global using for `Gleanvolt.Plugins` ships as `build`/`buildTransitive/Gleanvolt.Cars.Hosting.targets`.
- `Gleanvolt.Providers.Testing`:
  - `VehicleTestHub`, with `VehicleTestHubOptions`, `TestVehicleHub` and `RefusedVehicleReading`: it welcomes with the
    car and the session, refuses a wrong major or a second provider, keeps readings, statuses and refusals, and offers
    `RefreshAsync`, `SetCarAsync` and `SetSessionAsync`.
  - Readings are checked by `VehicleReadingRules`, a copy of Core's `VehicleReadingValidator` (Testing is MIT and
    can't reference Core), with a parity test over thirteen readings.
  - `CarPluginHarness`: `StartAsync` runs a plugin that isn't paired yet; `ConnectAsync`, optionally paired.
  - The loopback server, the token check and pairing's two endpoints moved out of `ChargerTestHub` into `TestHubs` and
    `PairingDesk`, which both hubs use. The charger hub's API is unchanged.
- The release workflow packs and pushes the new package (seven MIT packages); `RELEASING.md`, `PROVIDERS.md` (a
  car-plugin subsection under the vehicle kind) and the READMEs say so.

**Quirks.**
- The first gate let concurrent callers see "too soon" before the gate and return null while the first read was still
  in flight. The test for three reasons at once caught it; now only a block skips the gate.
- Blazor writes the Czech letters as character references in a prerendered page, so the Czech test compares decoded
  HTML.
- Two routable test pages at `/` in one test assembly would collide, so the car test page is at `/car`.
- No recording for testers, unlike the charger layer: a car's service is a cloud account, and a recording would hold
  the VIN and the owner's details.

**Verified.** A throwaway car plugin was built only from the seven packages packed from this branch, with
`using Gleanvolt.Cars;` alone. Published and started in Production, it served the waiting page and the shared
stylesheet (plain and fingerprinted). Full Release test pass here.

**Files.** New `src/Gleanvolt.Cars.Hosting/` (`PluginCar.cs`, `CarPoller.cs`, `CarPollOptions.cs`, `CarPluginHost.cs`,
`CarText.cs`, `Components/{CarFrame,_Imports}.razor`, `build/Gleanvolt.Cars.Hosting.targets`, csproj, LICENSE, README).
`src/Gleanvolt.Providers.Testing/`: new `VehicleTestHub.cs`, `VehicleTestHubOptions.cs`, `TestVehicleHub.cs`,
`VehicleReadingRules.cs`, `RefusedVehicleReading.cs`, `CarPluginHarness.cs`, `TestHubs.cs`; changed
`ChargerTestHub.cs`, `HelloRules.cs`, csproj, README. Tests: new `VehicleTestHubTests.cs`, `CarsHostingTests.cs`.
`src/Gleanvolt.Plugins.Hosting/README.md`, `Gleanvolt.slnx`, `Dockerfile`, `Dockerfile.windows`,
`.github/workflows/release.yml`, `docs/{PROVIDERS,RELEASING,DECISIONS}.md`.

---

## 2026-11-28 — A shared plugin host for every plugin kind (#472)

**Why.** Charger plugins start before Gleanvolt, find it, show a waiting page until the owner accepts them, and frame
their page for whichever Gleanvolt paired them, all from `Gleanvolt.Chargers.Hosting`. Every other plugin (OpenWeather,
Volkswagen, the samples) sets itself up in about 100 lines of `Program.cs` with Gleanvolt fixed at `localhost:8090`
and its frame policy fixed at startup. The car plugins are moving to a repository of their own (#478, design in
`docs/superpowers/specs/2026-11-28-car-plugins-design.md`), so the host has to serve more than chargers. This is step 1.

**What.**
- New MIT package `Gleanvolt.Plugins.Hosting` (namespace `Gleanvolt.Plugins`), released with the SDK: `PluginWebHost`
  (`CreateBuilder(args, plugin, addProvider)` and `Build(builder, endpoints, extraAssemblies)`), `PageFraming`,
  `PluginInfo`, `PluginSettings`, `SavedSetting`/`SettingSource`, `Words`, `ViewerCulture`, `HostText`, the waiting
  page, the culture middleware, the page shell (`App`, `Routes`) and its stylesheet, `IPluginStatus` and
  `PluginStatusReporter<TWelcome>`. Moved with `git mv`, bodies unchanged.
- `Gleanvolt.Chargers.Hosting` is the charger layer on it: `PluginHost.CreateBuilder<TCharger>` passes
  `AddGleanvoltChargerProvider<TCharger>` to the shared builder and adds the recorder, the session and the charger's
  aliases; `PluginHost.Build` adds `/recording`. `StatusReporter` derives from the shared reporter and still keeps the
  session's welcome. `PluginCharger` implements `IPluginStatus`.
- Charger plugins keep compiling unchanged:
  - the package carries `build`/`buildTransitive/Gleanvolt.Chargers.Hosting.targets` with `<Using Include="Gleanvolt.Plugins" />` (a `.targets`: the Razor SDK writes `<PackageId>.props` itself once a package has static web assets);
  - `PluginSettings.Address` is a C# 14 extension property in `Gleanvolt.Chargers`;
  - `PluginInfo`'s `DefaultDevicePort` is optional (0 for a plugin with no LAN device), and `PluginHost` refuses a
    charger plugin without one at start, where leaving it out used to be a compile error;
  - `SharedText`'s moved entries stay, as aliases of `HostText`'s.
- The release workflow packs and pushes the new package; `RELEASING.md`, `PROVIDERS.md` and the package READMEs say so.

**Quirks.**
- The stylesheet moved from `_content/Gleanvolt.Chargers.Hosting/app.css` to `_content/Gleanvolt.Plugins.Hosting/app.css`.
  Under `TestServer` that path isn't served (a test project has no consumer manifest; the host's assets stand in at
  `/app.css`), so the test checks the link on both pages and a published SolaX plugin was checked by hand: the waiting
  page links it, and both it and the fingerprinted `app.<hash>.css` the Blazor page links answer 200 `text/css`.
- After moving `wwwroot` out, `dotnet pack` of the charger package failed on a missing `wwwroot` until its `obj` was
  cleared: the static web assets cache remembered the folder.
- `~/.nuget/packages` held a stale `1.3.3-local.1` from an earlier session, which would have shadowed the new packages;
  the check used `1.3.3-local.472`.
- `DockerfileTests` caught the new project missing from the image's restore step, in both Dockerfiles.

**Verified.** gleanvolt-chargers' four plugins build and pass (15 + 16 + 17 + 28 tests) on packages packed from this
branch with only `-p:GleanvoltSdkVersion` changed, and the working tree there stays clean. Full Release test pass here.

**Files.** New `src/Gleanvolt.Plugins.Hosting/` (`PluginWebHost.cs`, `PluginStatusReporter.cs`, `PluginInfo.cs`,
`HostText.cs`, `NetworkAddresses.cs`, and moved `Words.cs`, `ViewerCulture.cs`, `PluginCulture.cs`, `WaitingPage.cs`,
`SavedSetting.cs`, `Components/{App,Routes,_Imports}.razor`, `wwwroot/app.css`, csproj, LICENSE, README). In
`src/Gleanvolt.Chargers.Hosting/`: `PluginHost.cs`, `PluginCharger.cs`, `SharedText.cs`, `LanScan.cs`, new
`DeviceAddress.cs`, `PluginSettingsExtensions.cs`, `build/Gleanvolt.Chargers.Hosting.targets`, csproj, README,
`Components/_Imports.razor`. `src/Gleanvolt.Providers.Testing/{PluginHarness,FakeModbusServer}.cs`. Tests: new
`PluginWebHostTests.cs`; `ChargersHostingTests.cs` and the culture, words and hub tests' usings. `Gleanvolt.slnx`,
`Dockerfile`, `Dockerfile.windows`, `.github/workflows/release.yml`, `docs/{PROVIDERS,RELEASING,DECISIONS}.md`, the car
plugins design and plan under `docs/superpowers/`.

---

## 2026-11-28 — Help when a plugin is missing, and "External providers" becomes "Plugins" (#470)

**Why.** A first run has no charger plugin, so no mode can start, and Gleanvolt said only "No charger plugin is
connected." The manual sent the owner to a README in another repository, and the UI and the docs used two words
for one thing.

**What.**
- `PluginHelp` maps a charger Gleanvolt can't control to a tip and a link, by the reason's phrase key with the state
  as fallback: `Charger.NoPlugin` → `setting-up/charger` (link shown beside the warning too), `Charger.PluginRefused`
  → `setting-up/charger-refused`, anything else → `/settings#charger-editor`. `ForKind` does the same for a kind's
  panel on Settings while its plugin is waiting or disconnected (the charger's own page, the weather page, or the new
  general `setting-up/plugins`). `PluginHelpTip` and `HelpLink` render it on the Overview, the Charging plan and each
  kind's panel. New tips on **Plugins asking to connect** and **Forget**.
- Rename in every user-visible string (en + cs), including the English sentences built in C# (pairing log and plugin
  waiting page, the refusal reason, the CLI, the setup-file error). Config keys, URLs and identifiers keep "provider".
- No token is no longer a warning on a kind's panel: accepting a plugin makes one (#464). `ExternalTokenSharedMissing`
  is gone.
- The manual: `setting-up/charger` rewritten with a plugin table and tabs by installation (Docker, NAS, Windows,
  Linux; the Pi deploy scripts as a note), new `setting-up/plugins` (what a plugin is, accepting, the tab, a
  disconnect, Forget, the token by hand) and `setting-up/charger-refused`, en + cs; the token steps in weather,
  tariff, forecast, car, settings and the wizard replaced by "start it and accept it". New picture
  `overview-no-charger`; eleven regenerated.
- `deploy/_lib.sh` no longer refuses to start a plugin without `GLEANVOLT_PROVIDER_TOKEN`; it notes that the plugin
  will ask to connect. The compose comments, `deploy/README.md`, `NAS.md`, `CHARGER_SETUP.md` and the other repo docs
  follow.
- The OpenWeather, Volkswagen and sample plugins no longer throw without `Gleanvolt:Token`: an empty token makes the
  SDK pair, as the charger plugins already did.

**Quirks.** A `<details>` inside a `<p>` is moved out of it by the HTML parser (bUnit's AngleSharp and a browser on
prerender), which left the tip empty; the help is a `<div>` beside the warning. The OpenWeather plugin's no-token path
was not run against a live Gleanvolt here: with no token it would search the LAN by mDNS and knock on the Pi's
production Gleanvolt.

**Not done here.** The gleanvolt-chargers READMEs still say "Settings → External providers"; they change when this
release ships (see DECISIONS).

**Files.** `Components/{PluginHelp.cs,PluginHelpTip.razor,HelpLink.razor,ExternalProviderPanel.razor,
ExternalProvidersForm.razor,PairingRequestsList.razor,ChargerProviderForm.razor}`, `Pages/{Dashboard,ChargingPlan}.razor`,
`site.css`; `CarText`, `DashboardText`, `ServiceText`, `SettingsText`, `SetupText`, `SharedText` resx (en + cs);
`Providers.Client/{ProviderPageMiddleware,ProviderPairing}.cs`, `Providers.Server/ProviderSessions.cs`,
`Chargers.Hosting/SharedText.cs`, `Hosting/Cli/GleanvoltCli.cs`, `Hosting/Setup/SetupDocument.cs`; five plugins'
`Program.cs` and READMEs; `deploy/{_lib.sh,docker-compose.yml,docker-compose.nas.yml,README.md}`; the manual's
`setting-up/{charger,charger-refused,plugins,weather,grid-tariff,solar-forecast,car,settings,setup-wizard}` (en + cs),
`astro.config.mjs` and pictures; `CHARGER_SETUP.md`, `NAS.md`, `DOCKER.md`, `WEB_UI.md`, `VEHICLE.md`,
`CONFIGURATION.md`, `PROVIDERS.md`, `SUPPORTED_EVS.md`, `README.md`; tests `PluginHelpTests` (new),
`ChargingPlanPageTests`, `DashboardPageTests`, `ExternalProviderPanelTests` and the wording in eight others; the
screenshot fixture.

---

## 2026-11-27 — Integrations: the API first

The owner ranks the REST API above MQTT: it is how Gleanvolt's own Home Assistant integration and other programs
connect, while MQTT is the alternative for a home that already runs a broker. **Settings → Integrations** now shows
**API access** first, then **Home Assistant (MQTT)** and **Vehicle telemetry**. Only the order changed; a test pins it.

**Files.** `Components/Pages/Integrations.razor`, `PvSystemPageTests.cs`, the manual's `setting-up/settings` (en + cs,
with the API picture now under its item), `WEB_UI.md`.

---

## 2026-11-27 — Settings in five tabs, each fact said once

**Why.** The Installation tab had grown into about ten large sections: the installation, charger, forecast,
weather, tariff, password, the MQTT form and a read-only description of MQTT, the API form and a read-only
description of the API. The API keys were listed twice, the broker was shown twice, the read-only blocks still told
the owner to set `HomeAssistant__Enabled` and `Api__Keys__…` in `.env` though the form above did it, three forms each
carried a restart banner, and the optional-settings list was on two tabs. Settings is used once, at setup, and rarely
revisited, so it is now organised by what a thing is. Design:
`docs/superpowers/specs/2026-11-27-settings-reorganization-design.md`.

**What.**
- Five tabs, in the order an installation is set up: **Installation** (`/settings`, also `/pv-system`), **External
  providers** (`/settings/providers`), **Forecast & prices** (`/settings/forecast-prices`: Solcast, weather,
  tariff; a planned energy-price provider goes here too), **Integrations** (`/settings/integrations`: Home Assistant,
  car telemetry, API) and **System** (`/settings/system`, also `/settings/health` and `/health`: the old Health tab plus
  the password). Each tab saves one way: Forecast & prices at once, Installation and Integrations after a restart.
- The read-only MQTT and API blocks merged into their forms. Home Assistant keeps, folded under **Topics in use**,
  the client id, device id, topic prefix, status interval and the topic table; the retiring notice stays in view.
  Car telemetry is a section of its own (`VehicleTelemetrySection`), pointing to the Car page where it is turned on.
  The API form shows the base URL and OpenAPI link, has the only keys table, and folds the `curl` example, which
  uses the first listed key when signed in and `<key>` otherwise. Every "set … in `.env`" sentence for something
  a form does is gone.
- `RestartPendingBanner`: one banner per restart-to-apply tab. Integrations counts both forms through
  `IntegrationSettings.MqttPendingCount` and `ApiPendingCount`, refreshed by each form's `OnSaved`.
- The installation form folds the id, commissioning date, loss factor, battery charge efficiency, unmetered grid
  phase and register snapshot under **Advanced** on Settings only (the wizard passes `Sections` and is unfolded).
  It opens by itself on a pending advanced field or a refused save; not on a merely edited one, or it would stay
  open for ever.
- The optional-settings list is on Installation only, with the solar forecast marked *recommended*. Every link
  (optional list, `NotConfiguredCard`, External providers rows, the plan's "no tariff yet", Forecast) points at the
  new tab; restart links say "Restart on System".

**Not changed.** What any setting saves, where, or how it is validated. `ApiDisplayOptions.Keys` is no longer read by
the UI but the host still composes it; removing it is a follow-up.

**Files.** `Components/Pages/{PvSystem,ForecastPrices,Integrations,Health}.razor`, `SettingsTab(s)`,
`RestartPendingBanner.razor`, `VehicleTelemetrySection.razor`, `MqttEditorForm.razor`, `ApiEditorForm.razor`,
`PvSystemEditorForm.razor`, `OptionalChecklist.razor`, `OptionalSettings.cs`, link fixes in `ExternalProvidersForm`,
`Plan/TargetedTab`, `Plan/LowTariffOption`, `Pages/Forecast`, `Pages/Wizard`; `Core/Models/IntegrationSettings.cs`;
`SettingsText`, `SharedText`, `SetupText` resx (en + cs); web tests; the screenshot fixture; the manual's
`setting-up/*`, `troubleshooting`, `how-it-works/unmetered-phase` (en + cs) and regenerated `settings-*` pictures
(`settings-health` → `settings-system`, new `settings-integrations`); `WEB_UI.md`, `CONFIGURATION.md`,
`TROUBLESHOOTING.md`, `HOME_ASSISTANT.md`. The manual also lost mentions of wizard steps (Extras, Forecast) that no
longer exist.

---

## 2026-11-27 — Stop and restart no longer sit out the 30 s shutdown timeout

**Found.** In a test on a PC with the SolaX charger plugin, every restart from the web UI took exactly 30 s, and each
one logged "Failed to write the part-finished energy interval on shutdown; it is lost". Reproduced on a throwaway
instance (its own data directory and port, no hardware) with a headless Chrome on `/health`: a web UI Restart always
took 30 s, and a plain SIGTERM took 30 s in about one run in three. A browser on the login page alone, which has no
circuit, never caused it.

**Cause 1: reconnects let in during the drain.** On ApplicationStopping, SignalR closes its connections. The Blazor
client and a provider plugin reconnect the moment that happens, and Kestrel keeps accepting connections while it
drains. Nothing ever closed the new WebSocket, so Kestrel waited for it until the host's `ShutdownTimeout` (30 s) and
then reset it ("request processing didn't complete within the time"). The plugin's "reconnected; its older connection
is closed" two seconds after each restart request in the field log is the same thing.

**Cause 2: the stop waited on its own caller.** `IHostApplicationLifetime.StopApplication()` runs every
ApplicationStopping callback on the calling thread, and SignalR's waits up to 5 s for its connections to close. A stop
or restart pressed in the web UI is called from a Blazor circuit, one of those very connections, so it always waited
the full 5 s ("Completing batch … in 5010ms"). This was only visible once cause 1 was fixed.

**Cause 3: the shutdown steps ran on the host's token.** The host hands every hosted service one shared shutdown
token. After a 30 s drain it had already run out, so the charger pause, the energy interval write and the charging
session close were each cancelled before they began. The pause was linked to that token on purpose ("the host's own
deadline still wins if it is the shorter"), which after a stall meant a charging car was never paused. In the field
test nothing was charging, so only the energy write showed up in the log.

**What.**
- `UseGleanvoltShutdownGate()`, mounted first in `UseGleanvolt`: once ApplicationStopping has fired, every new
  request is answered 503 with `Connection: close` and `Retry-After: 5`. 503 rather than 401, because a provider
  plugin that is told 401 forgets its pairing. The plugin, the Blazor client and `restart.js`'s poll of `/login` all
  read 503 as "not there; try again".
- `HostShutdown.RequestStop` and `RequestRestart` call `StopApplication()` on the thread pool, so the caller returns
  at once.
- `ChargingControlCoordinator.PauseOnShutdownAsync()` takes no token and runs on its own 10 s deadline only.
  `EnergyMonitorWorker.StopAsync` writes on its own 5 s deadline. `SessionRecordingWorker.StopAsync` closes the
  session on its own 20 s deadline, which covers the external weather provider's 15 s wait (on cancellation it returns
  no reading rather than throwing). Worst case, all three in a row stay inside the 60 s `stop_grace_period` /
  `TimeoutStopSec`.

**Verified.** Throwaway instance with a headless Chrome on `/health`: SIGTERM 1 s in 6 of 6 runs (before: 1 s, 1 s,
30 s), with the reconnects answered 503. Web UI Restart within 1 s in 3 of 3 (before: 30 s, and 5 s with only the gate).
In-process restart (unsupervised, as under `dotnet run`): stopped and started again within 1 s, and the browser came
back on `/health`. Not re-run with the charger plugin attached; the plugin's client treats a 503 as an ordinary retry.

**Tests.** `ShutdownGateTests` (new), `EnergyMonitorShutdownTests` (new; a part-finished interval is written although
the host's token has already run out), `HostShutdownTests` (a request returns while `StopApplication` is still running
its callbacks; the fake lifetime now waits for the call, which happens off the caller's thread). `FakeEvChargerControl`
now honours its token the way the real drivers do. Before, a pause test handed a spent token still passed. The session
close's own deadline has no dedicated test.

**Files.** `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs`, `HostShutdown.cs`, `ChargingControlCoordinator.cs`,
`PollingService.cs`, `Monitoring/EnergyMonitorWorker.cs`, `Sessions/SessionRecordingWorker.cs`; tests
`ShutdownGateTests.cs`, `EnergyMonitorShutdownTests.cs`, `HostShutdownTests.cs`, `ChargingControlCoordinatorTests.cs`,
`Fakes.cs`.

---

## 2026-11-26 — External providers get their own Settings tab

**What.** Settings has three tabs: Installation (`/settings`), External providers (`/settings/providers`, new page
`ExternalProvidersSettings.razor`) and Health (`/settings/health`). `ExternalProvidersForm` is no longer rendered above
the tabs on the Installation and Health pages; it is the whole of the new tab. `SettingsTab` gains `ExternalProviders`,
`SharedText` gains `SettingsExternalProviders` and `SettingsText` gains `ExternalProvidersPageTitle` (en + cs).

**Why.** With the section above both tabs (#457), the top of Settings read as the page itself and pushed the
Installation forms and the tab strip down; the owner found the page more confusing than before.

**Links.** The token pointers in `ExternalProviderPanel` and the form's fallback link went to
`/settings#external-providers`; they now go to `/settings/providers`. The kinds' links in the section were already
whole paths to the Installation tab's sections, so they keep working from the new tab.

**Files.** `src/Gleanvolt.Web/Components/Pages/ExternalProvidersSettings.razor` (new), `PvSystem.razor`, `Health.razor`,
`SettingsTab.cs`, `SettingsTabs.razor`, `ExternalProviderPanel.razor`, `ExternalProvidersForm.razor`, the
`SharedText`/`SettingsText` resources; tests (`ExternalProvidersSettingsPageTests` new, navigation, Health, PvSystem,
panel); the screenshot fixture and regenerated Settings screenshots; the manual's settings, tariff, solar forecast and
car pages (en + cs).

---

## 2026-11-25 — Charger plugins own the address, the port and the search (#459, #461)

**What.** `PluginFrame` (`Gleanvolt.Chargers.Hosting`) no longer renders the address and search sections. Its
`Check` and `UnitId` parameters are gone, and so are `AddressSection.razor`, `SearchSection.razor` and
`IChargerSearch`. `Settings` now holds all of the plugin's own sections, before the recording. `SharedText` gains
`Port` and `NotAPort`, and `NotAnAddress` no longer speaks of a port. `LanScan` stays, as a helper.

**Why.** The single address box never said which TCP port was used (#459): 502 for SolaX and Huawei, 80 for go-e and
Shelly, and none shown when the configuration's address had none. The decision went further: the address and the
port are the charger's, and finding the charger is the plugin's (#461). See DECISIONS.md.

**In gleanvolt-chargers** (its own PR, on the next SDK). Each plugin has `Pages/AddressSection.razor`: the host and
the port as two fields, showing what is in use (the port included when the configuration names none), the unit id on
Modbus, and a line saying what the port is on that charger. Saved as `host:port`. SolaX, Huawei and go-e have
`Pages/SearchSection.razor` and a `FindAsync` on their search class. Shelly has no search, as before.

**Verified.** The SDK was packed into gleanvolt-chargers' local feed (`1.3.99-local`). All four plugins build on it
and their tests pass (51). The SolaX and go-e pages were rendered against TEST-NET addresses (never the real charger,
which serves one Modbus client), in Czech and English: Address and Port fields, the port shown as 502 and 80.

**Files.** `src/Gleanvolt.Chargers.Hosting/Components/PluginFrame.razor`, `.../AddressSection.razor` and
`.../SearchSection.razor` (removed), `PluginHost.cs`, `LanScan.cs`, `SharedText.cs`, `README.md`; `docs/PROVIDERS.md`,
`docs/DECISIONS.md`.

---

## 2026-11-24 — Settings: External providers at the top, a Charger section, less text (#457)

**What.** Settings now opens with the plugins. The External providers section (the one token, Gleanvolt's
address, and each kind's hub and session) sits under the **Settings** heading, above the Installation and Health
tabs, so it appears on both. Every section that takes data from a plugin shows the same thing in the same order:
first the connected provider and its session, then the provider's own page in a frame, with the
**Open in a new tab** link under it. A new **Charger** section on the Installation tab gives the charger a home
again. Since #456 removed the charger fields from the installation form, Settings had said nothing about it.

**How.**
- `ExternalProvidersForm` moved from the middle of `PvSystem.razor` to above `SettingsTabs` in both `PvSystem.razor`
  and `Health.razor`. Its kind links are whole paths now (`/settings#tariff-editor`, ...), so they work from the
  Health tab too. The charger's link leads to the new `#charger-editor` instead of the form that no longer has
  charger fields.
- `ExternalProviderPanel` keeps only the session line (provider name, version and since when, from
  `ExternalProviderStateText`), the last data, and the warnings. The address, hub and token pointer, and the intro,
  were the same in every kind's panel and are said once at the top. The intro and the token pointer are now in an (i)
  beside the session line. The token warning stays in sight while there is no token.
- `ExternalProviderPage` puts the frame first. Its intro and the "blank page?" hint went into an (i) beside the
  new-tab link, which is unchanged.
- Hosts list the panel before the page: Weather, Car, and now Solar forecast and the External tariff, which also host
  the page (it renders only when the provider has one).
- `ChargerProviderForm` (new) is the Charger section. It has no source choice, because the charger is always a
  plugin's (#445). It shows the panel and the page. Remembering and forgetting the plugin (#440) stay in the External
  providers table.
- Weather: no OpenWeather or OpenWeatherMap in the general text (`WeatherTip1`, `WeatherNotProvided`). The External
  intro paragraph became the tip's second paragraph (`WeatherExternalIntro` renamed to `WeatherTip2`). The #425 upgrade
  notice still names the plugin, because that is what it is about.
- New strings, in en and cs: `ExternalProviderTopic`, `ExternalPageSettingsIntro`, `ChargerTopic`, `ChargerTip1`.
- CSS: the session line and the new-tab link sit on one line with their (i), with a section's gap between External
  providers and the tabs.

**Decided against.** A "Not provided" choice for the charger was drafted into the issue and dropped. Since #445 the
controller always expects a charger plugin, and there is no use case yet for running without one.

**Files.** `Components/ChargerProviderForm.razor` (new), `ExternalProviderPanel.razor`, `ExternalProviderPage.razor`,
`ExternalProvidersForm.razor`, `ExternalTariffPanel.razor`, `SolcastAccountForm.razor`, `WeatherForm.razor`,
`Pages/PvSystem.razor`, `Pages/Health.razor`, `Pages/Car.razor`, `SettingsText(.cs).resx`, `site.css`. Tests:
`PvSystemPageTests`, `HealthPageTests`, `ExternalProviderPanelTests`, `ExternalProvidersFormTests`, `WeatherFormTests`,
`CarPageTests`. Manual: `setting-up/settings.mdx` and `setting-up/charger.mdx` (en and cs), a new `settings-charger.png`,
and the Settings screenshots regenerated.

---

## 2026-11-24 — Remove the built-in charger drivers (#445)

**What.** The last step of #438. Gleanvolt has no charger code: every charger is driven through a plugin from
gleanvolt-chargers (or anyone's), and Gleanvolt never opens a connection to the charger. An installation upgraded from
a release with a built-in SolaX charger runs on the SolaX plugin: the Pi's deploy script starts it from
`EV_CHARGER_HOST`, and the controller ignores the old `Pv:Chargers` with a warning naming the plugin.

**How.**
- **Removed projects and files:** `Gleanvolt.Devices.GoE` (and its tests and NuGet package), `HuaweiSChargerDriver` and
  `SChargerRegisterMap`, the SolaX charger's `SolaxChargerDriver`, `EvChargerRegister(Map)` and `SolaxChargerUseMode`,
  `IEvChargerDriverFactory` (with `EvChargerConnection`, `EvChargerTransport`, `EvChargerDriverInfo`), `ChargerHttp`,
  `HttpDump`, `ChargerHttpClients`, `DeviceRoleCheck`, `Hosting.ChargerDrivers`, and the charger conformance kit in
  `Gleanvolt.Devices.Testing` (charger replays, the HTTP replay). `EvChargerDriverOptions` moved beside
  `IEvChargerDriver` with only `DryRun` and the threshold; `IEvChargerDriver.ProbeAsync` is gone.
- **Core:** `PvSystemRules` resolves no chargers; `PvSystemInfo` and `PvSystemOptions` lose `Chargers`;
  `PvSystemSettingKeys` loses the charger keys; `PvDeviceRole` keeps only `Inverter`; `CheckChargeLimits` takes a name
  and capabilities. `ChargerPlugins.Replacing(driver, host)` reads a pre-1.4 charger.
- **Hosting:** the container registers `ExternalChargerDriver` directly and no charger client (Modbus or HTTP, in any
  mode); `ModbusClientKeys.EvCharger` is gone. The charger hub's kind is always on, and
  `ChargerAvailabilityMonitor` no longer asks whether the charger is behind a plugin. `ExternalChargerOptions.UsePlugin`
  is gone. `RemovedChargerSettings` gives the startup warning (logged by `Program.cs`), and `PvSystemEditor` drops
  `Pv:Chargers:*` from `pv-system.json` on its next write. `DeviceSnapshot` reads only the inverter.
  `PvSystemEditor.ProbeAsync` probes only the inverter. The CLI's setup asks only for the inverter, without the
  "identified itself as" note.
- **Discovery:** no charger serials (`SolaxModels.Charger`), no SCharger phase voltages, no go-e probe
  (`DiscoveryFinding.GoeCharger`, the HTTP client factory), no charger lines in the pasted configuration. A charger
  answers as `NotSolax`, with a note pointing to its plugin's search.
- **API:** `SiteResponse` drops `chargers` and `chargerDriver`; the checked-in OpenAPI contract is regenerated.
- **Web:** Settings → Installation has no Charger section (brand drop-down, notes, charger probe, charger snapshot);
  the wizard's search offers only **Use as inverter** and no role warning. Strings removed from Settings, Setup and
  Service resources, en and cs; the search intro, "Saved anyway" and the unit id help no longer mention chargers.
- **Deploy:** `appsettings.json` and both compose files carry no `Pv:Chargers` and no `ExternalCharger__UsePlugin`.
  `_lib.sh` no longer passes `GLEANVOLT_CHARGER_PLUGIN`, and adds the plugin for `PV_CHARGER_DRIVER` when
  `EV_CHARGER_HOST` is set and `GLEANVOLT_PLUGINS` names no charger plugin. `.env.example` (both) and
  `packaging/linux/gleanvolt.env` updated.
- **Docs:** `SUPPORTED_CHARGERS.md` lists the plugins with tiers and links (synced into README and
  `SUPPORTED_PV_SYSTEMS.md`); `CHARGER_SETUP.md` is now "Your charger" with the 1.3 → 1.4 move; `CONFIGURATION.md`,
  `DISCOVERY.md`, `HTTP_API.md`, `NAS.md`, `PROVIDERS.md`, `DOCKER.md`, `TROUBLESHOOTING.md`, deploy and packaging
  READMEs, CONTRIBUTING; the manual's charger, finding-devices, settings, setup-wizard, troubleshooting and
  preparing-devices pages, en and cs, and twelve screenshots; the release notes' breaking-change paragraph.

**Hardware quirk behind it.** The SolaX charger serves one Modbus client and drops a second on its first request.
With no charger client left in the container, the built-in driver and the plugin can no longer meet at the charger,
whatever the deployment sets.

**Tests.** `InverterDriverSelectionTests` (the container has no charger client and the hub is on; a pre-1.4 charger
configuration starts on the plugin; limits aren't checked at startup), `RemovedChargerSettingsTests`,
`PvSystemEditorTests` (a 1.3 charger leaves the file with the next save), `PvSystemResolverTests`,
`SetupStatusEvaluatorTests`, `DeviceScannerTests` (a SolaX charger is not identified), `EnergyStateReaderTests` on a
fake charger driver, the web form, wizard and snapshot panel tests, and the site endpoint. The full solution passes;
the compose files pass `docker compose config` and `_lib.sh` `bash -n`.

---

## 2026-11-24 — A restart's resume waits for a poll that read the charger

**What.** Live on the Pi with the SolaX plugin, a restart resumed FastNoBattery on its first poll, before the plugin
had attached. The start failed ("Failed to start the charger" with a stack trace, then "Could not resume
FastNoBattery yet"), and the next poll's start went through. In dry run the same moment was already quiet (#454),
because no write was sent.

**How.** `PollingService.ResumeAsync` now gets the poll's state and waits, as it does for an unavailable charger,
while that poll could not read the charger (`EnergyState.EvChargerReadError`). The charger is still within its
availability grace then, so the existing check didn't stop it. The wait is bounded by the same resume window. A
start that still meets no plugin (a button press, say) logs one warning line without a stack trace
(`ChargeActions.WriteChargingAllowedAsync`).

**Files.** `src/Gleanvolt.Hosting/PollingService.cs`, `src/Gleanvolt.Hosting/ChargeActions.cs`,
`tests/Gleanvolt.Hosting.Tests/ChargeModeResumeLoopTests.cs` (a first poll that couldn't read the charger sends no
start, and the next poll resumes; fails without the fix).

---

## 2026-11-24 — No battery hold in charge-control dry run, and a quiet resume before the plugin attaches

**What.** Two things seen on the Pi on 1.3.2, with the SolaX charger through its plugin and `ChargeControl:DryRun`
on:

- **The hold in dry run.** FastNoBattery, started from the web UI at 16:42, switched the battery discharge hold on
  (`BatteryHold:DryRun` is false there). The charger was never started, so the car drew nothing, and the house ran on
  about 3.2 kW from the grid until the high tariff stood the mode down at 17:15. Now, in charge-control dry run,
  FastNoBattery doesn't arm its hold, and Targeted and Solar + grid don't arm their automatic one. The log says so once.
  The owner's switch still works: it is the owner's, not a mode's.
- **A resumed mode before the plugin attaches.** A restart resumes the running mode at once, and its first commands
  ran before the plugin connected: "Could not set the charge current..." and "Charge-control cycle failed" were
  logged as warnings with stack traces. Both now catch `ChargerNotConnectedException` (#452) and log one line at
  Information. The availability monitor (#441) still suspends the mode if the plugin stays away.

**Files.** `src/Gleanvolt.Hosting/PollingService.cs` (`SetFastHoldForCharging`, `AutoHold`, `NoteNoHoldInDryRun`),
`src/Gleanvolt.Hosting/ChargeActions.cs`, `src/Gleanvolt.Hosting/ChargingControlCoordinator.cs`; tests in
`FastNoBatteryModeTests`, `SolarGridModeTests`, `ChargingControlCoordinatorTests` (and `Fakes.FakeEvChargerControl.ReadFailure`);
`docs/BATTERY_HOLD.md`, `docs/CHARGE_CONTROL.md`.

---

## 2026-11-24 — A charger behind a plugin no longer crashes a web page

**What.** On the Pi, 1.3.2 with the SolaX plugin, opening a web page threw `UriFormatException: Invalid URI: The
hostname could not be parsed` three times in a minute. `DeviceSnapshot` injects the charger's keyed `HttpClient`,
and its registration built `http://<host>:<port>/` from the controlled charger's connection. A charger behind a
plugin has no address (`Host` is empty; the plugin reaches the charger), so building the client threw while the
page's components were being created. Present since a charger could be `external` (#435); the Pi is the first
installation that runs one with the web UI on.

**How.** With no host, the registration returns `ChargerHttpClients.NotConfigured()`, a client that refuses every
request. Nothing uses it for a plugin charger: the `external` driver has no snapshot spec, so a snapshot of it
fails with its own message before any request.

**Files.** `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs`,
`tests/Gleanvolt.Hosting.Tests/InverterDriverSelectionTests.cs` (the container test for a plugin charger now
resolves `IDeviceSnapshot` and the charger's HTTP client; it failed with the Pi's exception before the fix).

---

## 2026-11-24 — A charger plugin not connected yet is one log line, not a stack trace

**What.** At start-up the first poll runs before the charger plugin has attached, so the energy reader logged
"EV charger is unreachable" as a warning with a full stack trace on every start. Seen on the Pi after the switch to
the SolaX plugin. Behaviour was right (the charger read Unknown, and the next poll found the plugin); only the log
was alarming.

**How.** A new `ChargerNotConnectedException` in `Gleanvolt.Devices.Abstractions` (an `InvalidOperationException`, so
existing catches still hold) is thrown by `ExternalChargerLink` when no plugin session exists, for reads and commands.
`EnergyStateReader` logs it once per outage at Information, with the reason and no exception; every other charger
failure keeps its warning and stack trace. The "reachable again" line still closes the pair.

**Files.** `src/Gleanvolt.Devices.Abstractions/ChargerNotConnectedException.cs` (new),
`src/Gleanvolt.Hosting/Chargers/ExternalChargerLink.cs`, `src/Gleanvolt.Infrastructure/EnergyStateReader.cs`,
`tests/Gleanvolt.Infrastructure.Tests/EnergyStateReaderTests.cs`, `tests/Gleanvolt.Hosting.Tests/ExternalChargerTests.cs`.

**Also: a racy lifecycle test.** `LifecycleTests.APluginAttachesAgainAfterSeveralRestarts` failed on CI with 5 welcomes
for 4 instances: a 50 ms retry reached an instance that was shutting down, and it welcomed the plugin too. The test
now proves each attachment by the new instance's own registry, and counts welcomes as a lower bound
(`tests/Gleanvolt.Providers.Tests/LifecycleTests.cs`).

---

## 2026-11-23 — Deprecate the built-in charger drivers, and ship the charger plugins (#444)

**What.** The sixth step of #438. The built-in charger drivers still work, with a deprecation warning in the log and
on Settings that names the replacing plugin. The Pi and the NAS run a charger plugin by `GLEANVOLT_PLUGINS`, with the
existing `.env`, and the controller then drives the charger through it.

**How.**
- **Core:** `ChargerPlugins` (SolaX, Huawei SCharger, go-e, Shelly TopAC) and `Replacing(driverId)`.
  `IPvSystemEditor.ChargerPluginForced` (a default interface member).
- **Hosting:**
  - `ExternalChargerOptions.UsePlugin`.
  - `ChargerDrivers.WithPluginCharger(configuration)`, an overlay setting `Pv:Chargers:0:Driver` to `external`, used
    by `PvSystemResolver`, `SetupStatusEvaluator` and the partial site.
  - The charger driver's registration logs the deprecation with the plugin, its profile and its link.
  - `PvSystemEditor.ChargerPluginForced`.
- **Web:** `PvSystemEditorForm` shows a deprecation note beside a built-in charger brand, or a note that the
  deployment runs a charger plugin. Three Settings strings, in en and cs.
- **Deploy:**
  - **Compose files** (Pi and NAS): `gleanvolt-plugin-{solax,huawei,goe,shelly}`, each under its own profile, on the
    host's network, with `<Section>__Host: ${EV_CHARGER_HOST}`, its own `<NAME>_PLUGIN_TAG`, port and memory limit.
    The controller gets `ExternalCharger__UsePlugin: ${GLEANVOLT_CHARGER_PLUGIN:-false}`, and the NAS init container
    prepares every `plugins/*`.
  - **`_lib.sh`:** `CHARGER_PLUGINS`, refuses two, and passes `GLEANVOLT_CHARGER_PLUGIN` to pull, up and ps.
  - **`.env.example`** lists the charger plugins.
- **Docs:** deploy/README (moving to a charger plugin), NAS, PROVIDERS (the charger plugins ship), SUPPORTED_CHARGERS
  and CHARGER_SETUP (deprecated), the manual's charger page (moving from the built-in driver, en and cs), and the
  release notes. Nine manual screenshots are regenerated: the Settings pages show the note beside the SolaX charger.

**Tests.**
- `ChargerPluginSwitchTests`: every built-in driver has a replacement and each maps to its plugin; the switch makes
  the charger the plugin's over the environment and over a brand saved on Settings; setup sees it too.
- `PvSystemEditorFormTests`: the deprecation note with its link; the forced note instead of it.
- The compose files are checked with `docker compose config`, and `_lib.sh` with `bash -n`.
- The full solution passes.

---

## 2026-11-23 — The charger plugins repository: Shelly moved, SolaX, Huawei and go-e ported (#443)

**What.** The fifth step of #438. The charger plugins now live in
[gleanvolt-chargers](https://github.com/mpospisil/gleanvolt-chargers), and the Shelly plugin left this repository.

**New MIT package here, `Gleanvolt.Chargers.Hosting`** (`src/Gleanvolt.Chargers.Hosting`, packed and pushed to
nuget.org with the SDK; the release now has fifteen packages):
- `PluginHost`, `PluginCharger` with `StatusReporter` and `GleanvoltSession`, and
  `PluginSettings`/`SavedSetting`/`DeviceAddress`.
- `ModbusDevice`, and `LanScan` with `IChargerSearch`.
- `DeviceRecorder` with `RecordingModbusClient` and `RecordingHandler`.
- The page's `PluginFrame` and its sections, in English and Czech.
- Its README has a plugin in four files. `Gleanvolt.Providers.Testing` gains `PluginHarness` and `FakeModbusServer`.
- `ChargersHostingTests` in Providers.Tests. The Dockerfiles, the solution, `release.yml` (pack, expected list, nuget.org
  push, notes), RELEASING and README are updated.

**In gleanvolt-chargers** (MIT), a folder and a solution per charger, each on the packages alone: `solax/` (8098),
`huawei/` (8099), `goe/` (8100), `shelly/` (8097), each with `src/Gleanvolt.Plugin.<Name>`, `tests/` and a README.
- One `docker/Dockerfile` for all four, CI (build, test, images), and a release workflow on `<name>-v<version>` tags.
- `THIRD-PARTY-NOTICES.md` carries the SolaX register map's Apache-2.0 attribution.

**Here:**
- `plugins/Gleanvolt.Plugin.Shelly` is removed, with `FakeTopAc` and its references in the solution and in Hosting.Tests.
- `ExternalChargerTests` uses a fake plugin charger for the driver's side: the threshold, the clamp, dry run, a failed
  read and the plugin's status, a refused command, the wrong units, and #440's tests.
- The docs point at the new repository: PROVIDERS, SUPPORTED_CHARGERS, SUPPORTED_PV_SYSTEMS, and the manual's
  preparing-devices and charger pages (en, cs). The Shelly password is now supported.

**Quirks.**
- The page guard admits any GET whose path has an extension without the ticket, as a static file. So the recording is
  downloaded from `/recording`, with no `.json` in the path.
- The SDK registers the charger as a singleton. A typed `HttpClient` would make it transient, so the HTTP plugins take
  `IHttpClientFactory` and named clients.
- Shelly's digest is .NET's own: `SocketsHttpHandler.Credentials` gives `admin` and the saved password only when the
  charger asks for `Digest`.

**Tests.**
- gleanvolt-chargers: 67 tests. Each plugin runs against the SDK's `ChargerTestHub` over a real socket, with a fake
  charger on Modbus TCP (a register-map server) or HTTP. They cover readings, writes register for register, pauses,
  limits refusals, `NotSetUp` and `NeedsOwner` statuses, the checks and searches, the recording without the
  authorization header, settings across a restart, and the search's networks.
- Each plugin was also run as a process: its page answers 403 without the ticket and renders, in Czech too, with one.
  The SolaX image was built and run: it listens, keeps `/data` owner-only, and ships the licence.
- Here, the full solution passes in Release.

---

## 2026-11-23 — The wizard becomes Inverter → Site → Finish, and the charger leaves setup (#442)

**What.** The fourth step of #438. Gleanvolt sets up only itself. A fresh install goes through Inverter, Site and
Finish and starts without a charger, and a charger plugin started afterwards is used without returning to the
wizard.

**How.**
- **Core:**
  - `PvSystemRules`: `ExternalChargerDriver` (`external`) and `ChargerDriverId(driver, host)`.
  - `ResolveChargers` returns an implicit external charger when none is configured, and an empty driver
    without a host is external.
  - The default driver list has the external entry.
  - `SetupArea.Charger` is removed.
- **Hosting:**
  - `SetupStatusEvaluator` files charger and `ChargeControl` problems under `Configuration`.
  - `PvSystemEditor`'s probe picks the driver by the same rule.
  - `SetupDocument.AllowedKeys` leaves out `Pv:Chargers:…` and refuses them with `Config.SetupChargerKey`.
  - The interactive `setup` drops the charger prompt and says how a charger is added.
- **Web:**
  - `Wizard.razor` has three steps, maps the old step names, and Finish's **Your charger** shows the token
    or **Make the token** and a `ManualLink` to `setting-up/charger`.
  - `DeviceDiscoveryPanel.InverterOnly`.
  - `OptionalSettings.Where` links to Settings and the Car page.
  - `PvSystemEditorForm` reads an empty driver by the host-aware rule.
  - New and removed SetupText strings and the new phrase, in en and cs.
- **Manual:** *The setup wizard* and *Finding your devices* rewritten (en, cs). A new *Your charger* page (en, cs)
  in the sidebar. Screenshots regenerated: `wizard-inverter` replaces `wizard-devices`; `wizard-solcast`, `-car`
  and `-extras` are gone.
- **Docs:** README, `WEB_UI.md`, `CONFIGURATION.md`, `CHARGER_SETUP.md`, `DOCKER.md`, `HTTP_API.md`,
  `HOME_ASSISTANT.md`, and the `gleanvolt-setup` agent skill (no `Chargers` in the file, the plugin afterwards,
  the three-step wizard).

**Quirks.**
- An empty driver had to stay SolaX when a host is set. The Pi's `.env` sets only `EV_CHARGER_HOST`, so a plain
  "empty means external" would have switched the live charger to the plugin hub.
- The Settings form's driver drop-down reads the host too. Otherwise a fresh install would show SolaX with empty
  address fields, which a save would then refuse.

**Tests.**
- `WizardTests` rewritten for three steps:
  - the inverter-only search;
  - the old addresses;
  - Finish's charger section and token;
  - the optional links.
- `SetupStatusEvaluatorTests`: no charger is required, and an explicit built-in charger without a host is a
  configuration problem.
- `PvSystemResolverTests`: no charger is the plugin's, and empty means SolaX only with a host.
- `CliTests`/`SetupDocumentTests`: no charger prompt, and a file with charger keys refused with why.
- `SetupModeRegistrationTests`, `OptionalSettingsTests` and the setup screenshots are updated.
- The full solution passes in Release, and the manual builds with every link resolving.

---

## 2026-11-23 — Charger availability: plans disabled while the charger is unavailable, suspended and resumed (#441)

**What.** The third step of #438. Gleanvolt now knows whether it can control the charger. While it can't, for
longer than 2 minutes, a running mode is suspended with the battery hold released and resumes by itself once the
charger is back. No mode can be started meanwhile, and the Overview, the API and Home Assistant all say why.

**How.**
- **Core:** `ChargerAvailability` (state, reason, phrase, since) and `ChargerAvailabilityState`,
  `IChargerAvailability`, `ChargeControlState.Suspended`, `EnergyState.EvChargerReadError`,
  `ChargeControlStatus.Charger` and `SuspendedSince`, and `ChargeActionResult.ChargerUnavailable` with
  `Unavailable(...)`.
- **Infrastructure:** `EnergyStateReader` puts the read's exception message in `EvChargerReadError`.
- **Hosting:**
  - `ChargerAvailabilityMonitor` assesses each poll. For a plugin charger: not connected (with a `LastRefusal`
    it's `NeedsOwner`, otherwise `NoPlugin`), or `Healthy == false` (`NeedsOwner` or `Error` by the plugin's
    `NeedsOwner`). For any charger: a read error is `Error`. The grace period comes from
    `ChargeControlOptions.ChargerUnavailableAfter`.
  - `PollingService.SuspendOrResumeAsync` suspends a running mode (`ReleaseControl`, the cycle skipped, the hold
    reconciled as `Off`) and resumes it through `ChargeActions.StartAsync`. The restart resume waits for the
    charger, bounded by `ResumeWithin`.
  - `ChargeActions.StartAsync` refuses while the charger is unavailable.
  - HA: a **Charger** sensor with a `reason` attribute, `charger`, `charger_reason`, `charger_available` and
    `suspended_since` in the state payload, and the start buttons and **Activate target** gated by
    `availability_mode: all`.
- **API:** `chargerAvailable`, `chargerState`, `chargerReason` and `suspendedSince` on the status. A start refused
  for the charger is a `409` problem. The OpenAPI snapshot is regenerated.
- **Web:** `OverviewNarrative` says a mode is suspended (since when, for how long, why, and that the charger is
  unmanaged), or that the charger is unavailable. The charging plan shows the reason and disables the tabs'
  start buttons; Off stays enabled. Five service phrases, three Overview strings, one plan string and the
  `Suspended` state name, in en and cs.
- **Config:** `ChargeControl:ChargerUnavailableAfter` (`00:02:00`) in appsettings.json.

**Quirks.**
- A charger reading `Unknown` isn't an unreadable charger: Huawei's SCharger reports `Unknown` whenever it isn't
  drawing. Only a failed read counts, hence the separate error field.
- Home Assistant takes either `availability_topic` or an `availability` list, not both, so `Config` adds the
  shared topic only when an entity has no list of its own.

**Tests.**
- `ChargerSuspensionLoopTests` (the real poll loop): a 90-second outage changes nothing; a long one suspends at
  2 minutes, keeps the mode, releases the hold, and resumes with the hold re-armed when the charger is back; Off
  while suspended doesn't resume; a start while unavailable is refused without a write.
- `ChargerAvailabilityMonitorTests`: each state and its reason, and the grace period restarting after a good read.
- API: the `409` and the status fields. `HaDiscoveryTests`: the Charger entity, the payload, the gated buttons.
- Web: the Overview's sentences and the plan page's disabled starts.
- The full solution passes in Release.

**Files.** New: `src/Gleanvolt.Core/Models/ChargerAvailability.cs`, `src/Gleanvolt.Core/Interfaces/IChargerAvailability.cs`,
`src/Gleanvolt.Hosting/Chargers/ChargerAvailabilityMonitor.cs`, `tests/Gleanvolt.Hosting.Tests/ChargerSuspensionLoopTests.cs`,
`tests/Gleanvolt.Hosting.Tests/ChargerAvailabilityMonitorTests.cs`. Changed: Core `ChargeControlState`, `EnergyState`,
`ChargeControlStatus`, `ChargeActionResult`; Infrastructure `EnergyStateReader`; Hosting `PollingService`, `ChargeActions`,
`ChargeControlOptions`, `GleanvoltHostingExtensions`, `HomeAssistant/HaDiscovery`; Api `StatusContracts`,
`ControlEndpoints`, `ApiResults`; Web `OverviewNarrative`, `ChargingPlan.razor` and the resources; Worker
`appsettings.json`; docs `CHARGE_CONTROL.md`, `HOME_ASSISTANT.md`, `PROVIDERS.md` and the manual's overview and
charging-plan pages (en, cs); tests as above.

---

## 2026-11-23 — Charger contract 1.1: capabilities in the hello, and the first plugin remembered (#440)

**What.** The second step of #438. A charger plugin now says what its charger can do, Gleanvolt checks its
charge control against that at the hello (not at startup), and Gleanvolt lets in only the first charger plugin
it accepted until the owner forgets it.

**How.**
- **Contracts:** `ChargerCapabilities` (with `Default` and `Check()`), `ProviderHello.Charger`, the refusal code
  `RefusalCodes.Limits`, `ChargerLimitsRules` (the English limits check). `ChargerContract.Minor` is 1.
- **SDK:** `IChargerSource.Capabilities` (required). `ProviderConnection.OnHello` lets a kind add to the hello,
  and `ChargerProviderConnection` adds the capabilities, logging an error if they are unusable.
- **Provider server:** `ProviderHub` gets two hooks, `Admit(hello)` (a kind's own checks, with phrases for the
  UI) and `OnAttached(hello)`. `ProviderKind.RemembersProvider` and `IRememberedProviders` (in memory unless the
  host registers a store): `ProviderSessions.Attach` refuses any other id than the remembered one and remembers
  the first. `ForgetAsync` forgets it and closes the session with `Goodbye("forgotten")`. Every refused hello
  except `disabled` is kept as `ExternalProviderStatus.LastRefusal` and logged.
- **Hosting:** `ChargerHub.Admit` checks the capabilities (`invalid`) and `ChargeControl` against them by
  `PvSystemRules.CheckChargeLimits` (`limits`). `OnAttached` hands the capabilities to `ExternalChargerLink`.
  `ExternalChargerDriver.Capabilities` comes from the link, and the ceiling is the lowest of the hello's maximum,
  a reading's `maxCurrentAmps` and 80. `ChargerDrivers.CheckLimits` skips a plugin's charger at startup.
  `RememberedProviders` keeps `ExternalCharger:PluginId` in the overrides file under its lock.
- **Core and API:** `ExternalProviderStatus.RememberedProviderId`, `LastRefusal` (`ExternalProviderRefusal`),
  `IExternalProviders.ForgetAsync` (a default no-op). `GET /api/providers` adds `rememberedProviderId` and
  `lastRefusal`; the OpenAPI snapshot is regenerated.
- **Web:** Settings → External providers shows the remembered plugin with **Forget** (only with a login) and the
  last refusal, in the viewer's language. New phrases `Provider.Remembered`, `Provider.AnotherConnected` and
  `Charger.Capabilities`, and four Settings strings, in English and Czech.
- **Testing package:** `ChargerTestHub` checks capabilities and limits as Gleanvolt does, remembers the first
  plugin, and adds `Capabilities`, `RememberedProviderId`, `LastRefusal` and `Forget()`.
- **Shelly plugin:** sends 6 A up to `Shelly:MaxCurrentAmps` on three phases.

**Quirks.**
- The hello's `capabilities` name was taken: it has been a list of feature names since 1.0, "empty for now". The
  charger's own go in `charger`, to stay compatible on the wire.
- The Shelly-based end-to-end tests had run with `ChargeControl` at 20 A against a 16 A TopAC. That is now a
  `limits` refusal, so the test host uses 16 A.

**Tests.** `ExternalChargerTests`: a single-phase 6–32 A plugin controlled within its range, a `limits`
refusal naming both settings, unusable capabilities refused as `invalid`, a second plugin refused after the first
has gone and let in after Forget, and Forget closing the remembered plugin's session.
`ChargerLimitsRulesTests`: the contract rule and the startup rule give the same English, the capability bounds,
and startup skipping a plugin's charger. `RememberedProvidersTests`: survives a restart, and Forget removes only
its key. `ChargerTestHubTests`: capabilities in the hello, `limits`, remembering and `Forget()`.
`ExternalProvidersFormTests`: the remembered plugin and Forget, no Forget without a login, a refusal in the
page's language. The full solution passes in Release.

**Files.** New: `src/Gleanvolt.Providers.Contracts/ChargerLimitsRules.cs`,
`src/Gleanvolt.Hosting/Chargers/RememberedProviders.cs`, `tests/Gleanvolt.Hosting.Tests/ChargerLimitsRulesTests.cs`,
`tests/Gleanvolt.Hosting.Tests/RememberedProvidersTests.cs`. Changed: Contracts `Charger.cs` and `Handshake.cs`;
Client `ProviderConnection.cs` and `Charger/ChargerProvider.cs`; Server `ProviderHub.cs`, `ProviderSessions.cs`,
`ProviderKind.cs` and `ExternalProviderRegistry.cs`; Hosting `ChargerHub.cs`, `ExternalChargerDriver.cs`,
`ExternalChargerLink.cs`, `ChargerDrivers.cs` and `GleanvoltHostingExtensions.cs`; Core `IExternalProviders.cs`;
Api `ProviderContracts.cs`; Web `ExternalProvidersForm.razor`, `ServiceText`/`SettingsText` (en, cs); Testing
`ChargerTestHub.cs`, `HelloRules.cs` and README; Shelly `ShellyCharger.cs` and README; `docs/PROVIDERS.md`; the
manual's `finding-devices` and `settings` pages (en, cs); tests as above.

---

## 2026-11-23 — The plugin SDK on nuget.org, with a test hub and the Modbus client (#439)

**What.** The first step of #438 (every charger as a plugin, in a repository of its own): what such a
repository needs from this one. The MIT SDK is pushed to nuget.org, the Modbus client becomes an MIT package of
its own, and a new package lets a charger plugin be tested without Gleanvolt.

**How.**
- **`src/Gleanvolt.Modbus`** (new, MIT): `IModbusClient` and `ModbusDeviceException` (from
  Devices.Abstractions) and `ModbusTcpClient` (from Infrastructure), moved with their history, namespace
  `Gleanvolt.Modbus`. New `ModbusEndpoint` record replaces `DeviceConfig` in the client's constructor;
  `DeviceConfig.ToEndpoint()` converts, and `DeviceConfig.MaxReconnectBackoff` now reads the endpoint's.
  Devices.Abstractions references it; Infrastructure drops its direct NModbus reference. Every file using the
  three types got `using Gleanvolt.Modbus;`.
- **`tests/Gleanvolt.Modbus.Tests`** (new): `ModbusTcpClientTests` and `FakeModbusTcpServer` moved from
  Infrastructure.Tests, on `ModbusEndpoint`. Infrastructure.Tests links the fake server for
  `ReadOnlyModbusClientTests`.
- **`src/Gleanvolt.Providers.Testing`** (new, MIT): `ChargerTestHub` starts Kestrel on `127.0.0.1:0` with a
  `TestChargerHub` at `/providers/charger`, a bearer/`access_token` check, and the same JSON protocol
  (camelCase string enums) and 1 MiB limit as Gleanvolt. `Configure(ProviderOptions)` points a plugin at it.
  `ReadAsync` sends `RefreshRequested` and waits for the quoting `Publish`; `SetCurrentAsync` and
  `SetChargingAllowedAsync` wait for `CommandDone`. A refused reading fails the read with
  `ChargerContractException`. `HelloRules` repeats Gleanvolt's hello checks (id pattern, name, page URL,
  contract major), and a second provider id is refused as `another-provider`.
- **`ChargerReadingRules`** (Contracts): the limits and an English check. `ChargerReadingValidator` takes its
  limits from it.
- **`release.yml`:** packs Modbus and Providers.Testing (expected: fourteen packages), builds with
  `ContinuousIntegrationBuild=true`, and after the release `NuGet/login@v1` (Trusted Publishing, user from
  the `NUGET_USER` variable) gets a one-hour key and a step pushes the four MIT packages to nuget.org with
  `--skip-duplicate`, or says in the summary that `NUGET_USER` is missing. The header and the
  release notes no longer say there is no feed.
- **Dockerfiles:** COPY lines for both new projects (`DockerfileTests` requires every `src/` project).

**Quirks.**
- The hub accepts the hello a moment before the SDK has processed its welcome, and the SDK drops a
  `ReportStatusAsync` made in that gap (`IsAttached` is still false). A test waits for the SDK's side too.
- `IServerAddressesFeature` is read after `StartAsync` to learn the port Kestrel chose.

**Tests.** `ChargerTestHubTests` (6, a fake charger behind the real SDK: hello and limits, reads, ordered
commands, a refused command, a refused reading, a status, a wrong token) and `ChargerReadingRulesTests` (12
readings; Gleanvolt's validator and the contract's rules give the same English). The full solution passes.

**Files.** New: `src/Gleanvolt.Modbus/*`, `src/Gleanvolt.Providers.Testing/*`,
`src/Gleanvolt.Providers.Contracts/ChargerReadingRules.cs`, `tests/Gleanvolt.Modbus.Tests/*`,
`tests/Gleanvolt.Providers.Tests/ChargerTestHubTests.cs`, `tests/Gleanvolt.Hosting.Tests/ChargerReadingRulesTests.cs`.
Changed: `Gleanvolt.slnx`, `Dockerfile`, `Dockerfile.windows`, `.github/workflows/release.yml`,
`src/Gleanvolt.Core/Models/DeviceConfig.cs`, `Gleanvolt.Devices.Abstractions.csproj`,
`Gleanvolt.Infrastructure.csproj`, `src/Gleanvolt.Hosting/Chargers/ChargerReadingValidator.cs`, the client's
constructors in `GleanvoltHostingExtensions.cs`, `PvSystemEditor.cs` and `DeviceScanner.cs`, `using` lines
across the drivers and tests, `README.md`, `docs/PROVIDERS.md`, `docs/RELEASING.md`, `docs/DECISIONS.md`,
`src/Gleanvolt.Providers.Client/README.md`.

---

## 2026-11-22 — Chargers as external plugins, and the Shelly TopAC as the first (#435, #429)

**What.** A charger can now be driven by a plugin: a program outside Gleanvolt that reads and commands the
charger over a new `charger` provider kind. The Shelly TopAC Portable EV Charger (#429) is the first
plugin, in place of the in-tree driver the issue planned.

**How.**
- **Contract** (`Gleanvolt.Providers.Contracts/Charger.cs`, 1.0): `IChargerHub` (`Publish`, `CommandDone`),
  `IChargerClient` (`RefreshRequested`, `SetCurrent`, `SetChargingAllowed`), `ChargerWelcome` (the charge
  control's limits, dry-run, time zone), `ChargerReading`, `ChargerState` (OCPP names), the two commands and
  `ChargerCommandResult`.
- **Gleanvolt** (`Gleanvolt.Hosting/Chargers/`): `ChargerHub` validates readings
  (`ChargerReadingValidator`: 1 min max age, W 0–100 000, A 0–80) and hands them and command results to
  `ExternalChargerLink`, which sends requests through `IHubContext` and waits on the host's side.
  `ExternalChargerDriver` is an ordinary `IEvChargerDriver`: threshold, clamp, dry-run simulation,
  unknown-on-failure. `ExternalChargerDriverFactory` is driver id `external`, transport `External`.
  `ExternalChargerOptions` (section `ExternalCharger`): read 5 s, command 10 s, reading reuse 2 s.
- **Abstractions:** `EvChargerTransport.External` and `EvChargerConnection.External`.
- **Wiring:** `ChargerDrivers.Factories` now take `IServiceProvider?`; the hub is registered beside the
  others and is on while the controlled charger's driver is `external`. `PvSystemRules` resolves the driver
  first and requires no `Host` for it; `PvDeviceInfo.Describe` says "through a plugin".
- **Settings:** the brand drop-down lists "External plugin" (translated); choosing it hides host, port and
  unit id and the register snapshot, shows a note, and "Test connection" asks the connected plugin for a
  reading (`PvSystemEditor.ProbePluginAsync`). External providers lists the kind as "Charger".
- **SDK** (`Gleanvolt.Providers.Client/Charger/`): `AddGleanvoltChargerProvider<T>`, `IChargerSource`,
  `ChargerProviderConnection`, which serialises calls to the device so a stop can't overtake a setpoint.
- **Plugin** (`plugins/Gleanvolt.Plugin.Shelly`): `ShellyRpcClient` (the four components under
  `service:0`, `Service.GetConfig`), `ShellyCharger` (state mapping, remembered pause, write-on-change of
  `current_limit`, the kW/W check, Auto balance warning), `ChargerAddressStore` and a page for the address.

**Quirks.**
- The TopAC takes nothing below 6 A: a pause is `start_charging=false`, held by the plugin, as go-e's force
  state is. Out of a pause the limit is written before the switch.
- `total_power`'s unit is undocumented (Shelly shows zeros; evcc says kW). The plugin decides it once Σ V·I
  exceeds 500 W, by which of W or kW is nearer, and uses Σ V·I until then.
- `work_state` `wait`/`complete`/`end` are the car's doing only while `start_charging` is on; with it off
  they are `SuspendedEvse`, so Gleanvolt never reads its own pause as a full car.
- A read that fails in the plugin isn't published; Gleanvolt's read times out and the poll says unknown.
  The status (401, no address, unreachable) goes to Settings separately.

**Verified.** New: `ExternalChargerTests` (end to end on a TestServer: the real hub and link, the driver,
the Shelly plugin via the SDK, and `FakeTopAc`, a synthetic RPC API with idle, waiting and charging),
container and rules tests in `InverterDriverSelectionTests`, a form test in `PvSystemEditorFormTests`.
Full suite passes in Release. Not yet: any real TopAC.

**Files.** `src/Gleanvolt.Providers.Contracts/{Charger,Handshake}.cs`,
`src/Gleanvolt.Providers.Client/Charger/ChargerProvider.cs`,
`src/Gleanvolt.Devices.Abstractions/IEvChargerDriverFactory.cs`,
`src/Gleanvolt.Hosting/Chargers/{ChargerHub,ChargerReadingValidator,ExternalChargerDriver,ExternalChargerLink,ExternalChargerOptions}.cs`,
`src/Gleanvolt.Hosting/{ChargerDrivers,GleanvoltHostingExtensions}.cs`,
`src/Gleanvolt.Hosting/Configuration/PvSystemEditor.cs`, `src/Gleanvolt.Core/Configuration/PvSystemRules.cs`,
`src/Gleanvolt.Core/Models/PvSystemInfo.cs`,
`src/Gleanvolt.Web/Components/{PvSystemEditorForm,ExternalProvidersForm}.razor`,
`src/Gleanvolt.Web/Resources/{ServiceText,SettingsText}{,.cs}.resx`, `plugins/Gleanvolt.Plugin.Shelly/**`,
`Gleanvolt.slnx`, `tests/Gleanvolt.Hosting.Tests/{ExternalChargerTests,FakeTopAc,InverterDriverSelectionTests}.cs`,
`tests/Gleanvolt.Hosting.Tests/Gleanvolt.Hosting.Tests.csproj`, `tests/Gleanvolt.Web.Tests/PvSystemEditorFormTests.cs`,
`docs/{PROVIDERS,SUPPORTED_CHARGERS,SUPPORTED_PV_SYSTEMS,CONFIGURATION,DECISIONS,IMPLEMENTATION_LOG}.md`, `README.md` (the synced chargers table),
`docs/manual/src/content/docs/{en,cs}/{index,installation/preparing-devices,setting-up/finding-devices}.mdx`.

---

## 2026-11-22 — Late and foreign Modbus replies are read past (#433)

**What.** A Modbus reply older than the request it is read for is skipped instead of failing the read.
On a tester's Huawei SDongle this was most of a night's failed polls.

**How.**
- `ModbusTcpClient` sets NModbus's `Transport.RetryOnOldResponseThreshold` to `OldResponseThreshold` (16)
  on every new master. NModbus then reads past a reply whose transaction id is behind the request.
- The class comment explains how this relates to the #24 teardown, which stays.
- `FakeModbusTcpServer` gained `DelayNextResponse` (a reply after the client gave up) and
  `SendForeignReplyFirst` (another master's reply ahead of ours). The old "corrupt" mode replaces the id
  and does not reproduce either case.

**Quirks.** From the tester's log (SUN2000-10KTL-M1, SDongle, one night, 1.2.0 on Windows):
- 1,859 replies 2–4 ids behind. The SDongle at night answers some reads after 5 s.
- 61 replies with another master's ids, rising ~900 an hour. The SDongle sends one client's replies down
  another client's connection.
- 1,620 of the 1,971 failures were the first read of a poll, after the idle gap in which late replies pile
  up.
- The first two runs failed every read with exception 4, until a settings change, most likely the unit
  id. That was configuration, not code.
- Not addressed here: 1,275 polls whose three inverter reads succeeded were thrown away by a charger
  timeout. The go-e driver's HTTP timeout is an `OperationCanceledException` and gets past the charger's
  best-effort catch.

**Verified.** The two new tests fail without the threshold (the late one with "Expected 5, received 4",
the shape in the log) and pass with it, on one connection. The persistent-corruption tests now fail by
timeout, so they use a 200 ms I/O timeout; the class runs in 13 s instead of 2.4 min. All tests pass in
Release. Not yet: a night on the tester's SDongle.

**Files.** `src/Gleanvolt.Infrastructure/Modbus/ModbusTcpClient.cs`,
`tests/Gleanvolt.Infrastructure.Tests/{FakeModbusTcpServer,ModbusTcpClientTests}.cs`,
`docs/{HUAWEI_SETUP,DECISIONS,IMPLEMENTATION_LOG}.md`.

---

## 2026-11-18 — The built-in OpenWeather removed; the OpenWeather plugin replaces it (#425)

**What.** Gleanvolt no longer calls OpenWeatherMap. The weather comes from nowhere or from an external
provider; the OpenWeather plugin, shipped since #426, is the ready-made one. An installation that used
the built-in is moved to External at its first start, its stored key is deleted, and Settings says what
to do until a weather provider connects.

**How.**
- *Removal.* `src/Gleanvolt.Infrastructure/OpenWeather/` is gone (the service and the key store),
  `WeatherOptions` moved to `src/Gleanvolt.Hosting/Weather/` without the OpenWeatherMap fields,
  `IWeatherKeyEditor`, `WeatherKey.cs` and `Hosting/Forecasting/WeatherKeyEditor.cs` deleted, the HTTP
  client registration dropped. `SelectedWeatherService` asks the external service or nothing.
- *Enum.* `WeatherSource` lost `OpenWeather`. `IWeatherSourceSelection` lost `IsChosen` and gained
  `BuiltInRetired`; `IWeatherService.Source`'s default says `External` when configured.
- *Migration.* `WeatherSourceSelection`'s constructor reads `Weather:Source`, the secret store's
  `weather-api-key` and `Weather:ApiKey` (the shipped placeholder is no key). Used the built-in → writes
  `Weather:Source=External` and `Weather:BuiltInRetired=true` to the overrides file under its lock, logs a
  warning with what to run. Any stored key is deleted; a configured key gets one warning. A later reload
  with `OpenWeather` in it is read as External. `ProviderConnected()` clears the flag in memory and in the
  file; the watcher calls it on the registry's `Changed` when the weather kind is connected.
- *UI.* `WeatherKeyForm` became `WeatherForm`: the notice (`#weather-built-in-retired`), two choices,
  and for External the intro naming the OpenWeather plugin, its page and its session panel. Thirteen
  resources went (en and cs), `WeatherBuiltInRetired` came, three were reworded.
- *Setup.* `SetupDocument` no longer allows `Weather:ApiKey`; `SetupTarget` lost `Weather`; the CLI asks
  NotProvided or External only; `OptionalSettings.Weather` is "External chosen".
- *Deploy.* The controller keeps `Weather__ApiKey: ${WEATHER_API_KEY}` in the compose file, only so the
  migration recognises an installation whose key lived in `.env` (removing it, as first merged, left such
  an installation on NotProvided: found on the Pi, fixed the same day). The plugin's
  `OPENWEATHER_API_KEY` falls back to `WEATHER_API_KEY`. `.env.example`s say so.

**Quirks.** None from hardware. The overrides file is the only durable place for the notice: a marker
next to the choice, rather than a field of its own, because the notice has to outlive a restart and the
choice is already written there.

**Verified.** All tests in Release. New: the migration cases (chosen built-in, Settings key, environment
key, placeholder, NotProvided kept with the key still deleted, the notice across a restart and cleared
once), a provider connecting clears the notice through the real hub, the form's notice and two choices,
setup documents refusing the built-in. OpenAPI contract regenerated (`WeatherSource` loses
`openWeather`). Screenshots regenerated; `settings-weather` now shows the post-upgrade notice. Manual
build and link check pass. Not yet: the Pi upgrade with the notice, and weather recorded again once the
plugin runs with its key.

**Files.** Removed: `src/Gleanvolt.Infrastructure/OpenWeather/{OpenWeatherMapService,WeatherKeyStore}.cs`,
`src/Gleanvolt.Core/{Models/WeatherKey,Interfaces/IWeatherKeyEditor}.cs`,
`src/Gleanvolt.Hosting/Forecasting/WeatherKeyEditor.cs`, `tests/Gleanvolt.Infrastructure.Tests/OpenWeatherMapServiceTests.cs`.
Changed: `src/Gleanvolt.Core/{Models/WeatherSource,Interfaces/IWeatherSourceSelection,Interfaces/IWeatherService,Interfaces/ISecretStore}.cs`,
`src/Gleanvolt.Hosting/Weather/*`, `src/Gleanvolt.Hosting/{GleanvoltHostingExtensions,Cli/GleanvoltCli,Setup/SetupDocument,Setup/SetupState,Setup/SetupStatusEvaluator}.cs`,
`src/Gleanvolt.Web/Components/WeatherForm.razor` (was `WeatherKeyForm`), the Settings and Service resources,
tests in Hosting, Web and Screenshots, `tests/Gleanvolt.Api.Tests/OpenApiContract.json`, `deploy/`,
`.env.example`, `docs/{CONFIGURATION,PRIVACY,WEB_UI,PROVIDERS,DATA,HTTP_API,DECISIONS,IMPLEMENTATION_LOG}.md`,
the plugin's README, the setup skill, and the manual's weather, settings and privacy pages (en, cs) with
their screenshots.

---

## 2026-11-17 — Shipping plugins with Gleanvolt, starting with OpenWeather (#426)

**What.** The OpenWeather plugin from #424 is released with Gleanvolt: an image per release
(`ghcr.io/mpospisil/gleanvolt-plugin-openweather`, amd64 and arm64, Gleanvolt's tags), a compose service
under the `openweather` profile on the Pi and the NAS, a deploy that runs it when `.env` says
`GLEANVOLT_PLUGINS=openweather`, and a self-contained zip per platform for Windows and Linux without
Docker. A plugin on Gleanvolt's own machine now needs only the token: Gleanvolt sends the browser to its
`localhost` page under the name the browser opened Gleanvolt at.

**How.**
- *Same-machine pages.* `ProviderHub` notes at the hello whether the provider connected from a loopback
  address (IPv4, IPv6 and IPv4-mapped) and gave a loopback `pageUrl`. `ProviderSessions.PageAddress`
  then swaps in the viewer's host, which `/external/<kind>/page` passes from `Request.Host`; the
  page's port, path and query stay. The status keeps the `pageUrl` as sent. The SDK's
  `ProviderPageFraming.Sources` gives `frame-ancestors` for it (`http://*:<port> https://*:<port>` for a
  loopback endpoint), used by the OpenWeather and Volkswagen plugins.
- *Image.* The plugin's Dockerfile takes `VERSION`/`SOURCE_REVISION` like the controller's, carries the
  licence files and label. `.dockerignore` now keeps `plugins/*/data/` out, since that image copies its
  whole project folder and a developer's `data/` holds the OpenWeatherMap key. `publish-image.yml` has a
  `plugins` job (matrix of shipped plugins, one buildx push for both platforms, no manifest juggling
  since there is no Windows image).
- *Compose.* Host network, `Gleanvolt__Endpoint=http://localhost:${WEB_PORT}`, the token from
  `GLEANVOLT_PROVIDER_TOKEN`, data in `plugins/openweather` (bind mount), `OPENWEATHER_API_KEY` falling
  back to `WEATHER_API_KEY`. The NAS file has the same service, and `gleanvolt-init` chowns and
  `chmod 700`s its directory.
- *Deploy.* `_lib.sh` reads `.env` values with `env_value`, validates `GLEANVOLT_PLUGINS` against
  `KNOWN_PLUGINS`, refuses without the token, prepares `plugins/<name>` through the existing throwaway
  container (now `ensure_owned_dir`, which the logs/data loop became), adds the profiles, and after `up`
  removes the container of a known plugin not on the list (`up` leaves an inactive profile's container
  running, and `--remove-orphans` doesn't touch it).
- *Release.* Each publish leg also publishes the plugin self-contained (single-file on Windows), zips it
  under its own top-level folder and smoke-tests it from the zip with
  `.github/scripts/smoke-test-plugin.py`: alive against an absent Gleanvolt, `403` without a ticket,
  `200` and Blazor's script with one (the script signs a ticket the way `ProviderPage` does). The
  release job requires the plugin zips and the notes mention them. `publish-winget.yml`'s asset regex
  was anchored on `^gleanvolt-<version>-win-x64.zip`, which the plugin's zip would otherwise also match.

**Quirks.**
- `docker compose up` doesn't stop a service whose profile is no longer active, and `--remove-orphans`
  doesn't count it as an orphan; hence the explicit removal.
- Chrome accepts `http://*:8090` in `frame-ancestors` for an IP address, `localhost` and a name alike
  (checked headless, with a wrong-port control that was refused).
- A new GHCR package starts private; it needs making public once after the first push.

**Verified.** All tests in Release (Providers 72, Hosting 1058, the rest unchanged). The plugin image built
locally, ran as uid 1654 with `/data` at 700, and kept retrying an unreachable Gleanvolt. The smoke test
passed against both a plain and a single-file self-contained linux-x64 publish. Manual build and link
check pass. Not yet: the workflows on a real tag, and the Pi deploy with the profile and a recorded
session.

**Files.** `src/Gleanvolt.Providers.Server/{ProviderHub,ProviderSessions,ExternalProviderRegistry,ExternalProviderExtensions}.cs`,
`src/Gleanvolt.Providers.Client/{ProviderPageMiddleware.cs,README.md}`, `plugins/Gleanvolt.Plugin.OpenWeather/{Dockerfile,Program.cs,README.md}`,
`plugins/Gleanvolt.Plugin.Volkswagen/Program.cs`, `.dockerignore`, `.github/workflows/{publish-image,release,publish-winget}.yml`,
`.github/scripts/smoke-test-plugin.py`, `deploy/{docker-compose.yml,docker-compose.nas.yml,_lib.sh,.env.example,README.md}`,
`docs/{PROVIDERS,NAS,DECISIONS,IMPLEMENTATION_LOG}.md`, the manual's weather and installation pages (en, cs),
`tests/Gleanvolt.Providers.Tests/{ProviderPageTests,TestHost}.cs`, `tests/Gleanvolt.Hosting.Tests/DockerfileTests.cs`.

---

## 2026-11-17 — The weather as an external provider, and the OpenWeather plugin (#424)

**What.** The weather a charging session is recorded with can come from nowhere, from the built-in
OpenWeatherMap integration, or from an external provider on a new `weather` hub. The choice is
`Weather:Source`, on Settings → Weather, in the wizard and in `gleanvolt setup`, applied without a
restart. `plugins/Gleanvolt.Plugin.OpenWeather` is a copy of the built-in as such a provider, with its
own page for the key, shown in a frame under Settings → Weather. Phase 1 of 2: #425 removes the
built-in once #426 ships plugins.

**How.**
- **Contract** (`Providers.Contracts/Weather.cs`, kind `weather` 1.0, `/providers/weather`):
  `IWeatherHub.Publish(WeatherData)`, `IWeatherClient.RefreshRequested` and `SiteChanged`, and a
  `WeatherWelcome` carrying `WeatherSite` (latitude, longitude, IANA zone). `WeatherData` mirrors
  `WeatherReading` flat, SI units, everything but `ObservedAt` optional.
- **SDK** (`Providers.Client/Weather`): `AddGleanvoltWeatherProvider<T>`, `IWeatherSource`,
  `WeatherProviderConnection`. Publishes after every hello, answers every refresh, `PublishNowAsync`.
- **Core**: `WeatherSource` enum, `IWeatherSourceSelection`, `IWeatherService.Source` (a default member,
  so the API needs no new dependency), `WeatherReadingValidator`. `WeatherObservation`'s temperature,
  pressure, humidity and cloud cover are nullable.
- **Hosting** (`Hosting/Weather`): `WeatherSourceSelection` (the choice, saved to the overrides file;
  unset follows the key), `SelectedWeatherService` (the one `IWeatherService`), `ExternalWeatherService`
  (holds the last accepted reading; asks with `BeginRequest` and waits on a `TaskCompletionSource` keyed
  by the request id, as `ExternalVehicleFeed` does), `WeatherHub`, `ExternalWeatherSelectionWatcher`.
  `Weather:ExternalRequestTimeout` (15 s) and `Weather:ExternalReadingMaxAge` (10 min) are new options.
- **Setup and CLI**: `Weather:Source` is an allowed, non-secret setup key, validated by name; the CLI
  asks for the source and only for OpenWeather the key. The schema lists the three values.
- **Web**: `WeatherKeyForm` gets the source picker (as `SolcastAccountForm` has); the key form shows
  under OpenWeather, the provider's page and panel under External (only a note in the wizard). Saving a
  key also chooses OpenWeather. `ExternalProviderPage` takes an `Intro`. The session line leaves out
  missing figures (`WeatherClouds` replaces the two `WeatherLine` resources). Settings → External
  providers lists the kind.
- **Plugin**: `OpenWeatherClient` (the data/2.5 call and mapping, copied, throwing a typed failure),
  `OpenWeatherFeed` (the SDK's source: one call per 10 minutes, failures as statuses with codes and
  en/cs messages), `StatusReporter`, `ApiKeyStore` (SDK secret store, page key wins over
  `OpenWeather:ApiKey`), a Blazor page laid out like the Volkswagen plugin's, a Dockerfile, a README with
  the list of what changed.
- **Not run against the real installation yet.** Everything above is tested on a TestServer with
  OpenWeatherMap's answers faked; the Pi test (a real session recorded with the plugin's weather) is
  the issue's remaining box.

**Docs.** `PROVIDERS.md` (the kind, the SDK, the plugin), `CONFIGURATION.md` (`Weather:Source` and the
two new options), `DATA.md` (nullable figures), `PRIVACY.md`, `HTTP_API.md` (`weatherSource`),
`WEB_UI.md`; the manual's Weather page rewritten (en, cs), and its Settings, wizard and privacy pages.
Screenshots: `settings-weather` (now with the source), `settings-weather-external` (new, the plugin's
page in the frame), `wizard-extras`; others re-fingerprinted. The checked-in OpenAPI contract.

**Files.** New: `Providers.Contracts/Weather.cs`, `Providers.Client/Weather/WeatherProvider.cs`,
`Core/Models/WeatherSource.cs`, `Core/Interfaces/IWeatherSourceSelection.cs`,
`Core/Configuration/WeatherReadingValidator.cs`, `Hosting/Weather/*.cs`, `plugins/Gleanvolt.Plugin.OpenWeather/`.
Changed: `Core/Models/WeatherObservation.cs`, `Core/Interfaces/IWeatherService.cs`,
`Infrastructure/OpenWeather/WeatherOptions.cs`, `Infrastructure/Sessions/SqliteChargingSessionStore.cs`,
`Api/Contracts/{ForecastContracts,ControlContracts}.cs`, `Api/Endpoints/StatusEndpoints.cs`,
`Hosting/GleanvoltHostingExtensions.cs`, `Hosting/Setup/SetupDocument.cs`, `Hosting/Cli/GleanvoltCli.cs`,
`Web/Components/{WeatherKeyForm,ExternalProviderPage,ExternalProvidersForm}.razor`,
`Web/Components/SessionFormatting.cs`, `Web/Components/Pages/Wizard.razor`,
`Web/Resources/{SettingsText,ServiceText,SharedText}{,.cs}.resx`, `Gleanvolt.slnx`, `.gitignore`.
Tests: `Core.Tests/Configuration/WeatherReadingValidatorTests.cs`,
`Hosting.Tests/{ExternalWeatherHubTests,OpenWeatherPluginTests,WeatherSourceSelectionTests}.cs`,
additions to `CliTests`, `SetupDocumentTests`, `ProviderHubRegistrationTests`,
`Web.Tests/{WeatherKeyFormTests,SessionWeatherLineTests}.cs`, and the screenshot fixtures.

---

## 2026-11-17 — The runtime charge settings outlive a restart (#421)

**What.** Minimum battery SOC, SOC resume margin, min solar surplus and low tariff only (FastNoBattery
and SolarGrid) are kept in `data/charge-settings.json` once changed, and read back at startup. Before,
a mode resumed after a restart (#413) ran with the configured numbers instead of the ones it ran with.

**How.**
- `Hosting/Resume/ChargeSettingsFile`: loads `SavedChargeSettings` (five nullable fields) once, and
  `Update(change)` applies a change under a lock and writes atomically (temp file and rename, as
  `ChargeModeFile`). An unreadable file (bad JSON, `null`, a wrong type) logs a warning and counts as
  empty; a failed write logs and the in-memory value stands.
- `ForecastRuntimeSettings`, `SolarGridSettings` and `LowTariffSettings` take an optional
  `ChargeSettingsFile`. A saved value replaces the configured one at construction, with an
  *"as last set (configured …)"* log line; a set that changes the value updates its field in the file
  inside the setting's own lock, so the file can't end up behind the memory. The parameter is optional
  so the mode tests that build these by hand keep working without a file.
- Null means "never changed", so a value nobody touched keeps following `appsettings.json`.
- One file for all five, separate from `charge-mode.json`: the settings don't depend on the mode and
  `ChargeModeFile` rewrites every 5 minutes while a mode runs.
- No hardware involved; the battery hold stays off at every start.

**Docs.** The "doesn't survive a restart" wording is gone from the class and interface comments, the
API contracts and endpoint descriptions, `HTTP_API.md`, `HOME_ASSISTANT.md` (whose intro still said
the service always starts Off with nothing persisted, stale since #413), `MODE_SOLAR_GRID.md`,
`MODE_FAST_NO_BATTERY.md` and `WEB_UI.md`. `CHARGE_CONTROL.md`'s restart section lists the settings and
the new key. The Plan tab tooltips said *Not kept after a restart*; they now say it is kept (en and cs),
which changed five screenshot fingerprints but no pixels. The restart dialog still said the mode isn't
kept (stale since #413); fixed in both languages. Manual: the updating page (en, cs).

**Files.** `Hosting/Resume/ChargeSettingsFile.cs` (new), `Hosting/Forecasting/ForecastRuntimeSettings.cs`,
`Hosting/SolarGrid/SolarGridSettings.cs`, `Hosting/Tariff/LowTariffSettings.cs`,
`Hosting/Configuration/ChargeControlOptions.cs`, `Hosting/GleanvoltHostingExtensions.cs`,
`Core/Interfaces/{IForecastRuntimeSettings,ISolarGridSettings,ILowTariffSettings}.cs`,
`Api/Contracts/ControlContracts.cs`, `Api/Endpoints/ControlEndpoints.cs`,
`Web/Resources/{PlanText,SharedText}{,.cs}.resx`, docs as above. Tests:
`Hosting.Tests/ChargeSettingsPersistenceTests.cs` — every value back after rebuilding the host over the
same file, a flag turned off over a configured on, untouched values following a changed config, no
write without a change, three kinds of unreadable file, and the startup log line.

---

## 2026-11-17 — The runtime charge settings over the API (#392)

**What.** `GET` and `PUT /api/v1/charging/settings` read and change **Minimum battery SOC**, **SOC
resume margin** and **Min solar surplus**, the three numbers the web UI and the MQTT numbers could
already change. `/status` carries the same object as `settings`. For the Home Assistant integration
(#394), scripts and the MCP server.

**How.**
- The endpoints read and write the singletons the web UI and MQTT already use,
  `IForecastRuntimeSettings` and `ISolarGridSettings`, so there is still one value with three doors.
  No new state, and the restart rule stays the same: back to configuration (#421 is about changing
  that).
- `PUT` takes any subset (nullable fields). Every given field is checked before any is written, so a
  400 with `problems: [{field, message}]` leaves all three as they were. The setters log the change with
  `API (<key name>)` as the source, like the other actions.
- `Core/Models/RuntimeSettingLimits`: the ranges in one place (0–100 %, 0–50 %, 0–20000 W), used by the
  API's check, the MQTT number discovery and the web inputs' `min`/`max`. The web surplus input had no
  `max` before. It has one now, matching MQTT.
- `/status` reads `settings` when it is served, not from the poll snapshot, so a `PUT` shows at once.
  Like `forecast` and `vehicleSource`, it is null in the status a control action answers with.
- MQTT needed no change: the worker republishes the numbers from the same singletons with every status
  publish, so an API change reaches Home Assistant within one poll. `CurrentNumberValues` is now
  internal so a test can check that.

**Why not start-call parameters.** These describe the house, not one charge, and they are retuned while
a mode runs. As parameters of `POST /charging/start` they would need a stop and start to change, and
they would overwrite what the web UI set. Same shape as `/charging/low-tariff-only` and
`/charging/until-full`.

**Files.** `Api/Endpoints/ControlEndpoints.cs`, `Api/Endpoints/StatusEndpoints.cs`,
`Api/Contracts/ControlContracts.cs`, `Api/Contracts/StatusContracts.cs`,
`Core/Models/RuntimeSettingLimits.cs`, `Hosting/HomeAssistant/HaDiscovery.cs`,
`Hosting/HomeAssistant/HomeAssistantMqttWorker.cs`, `Web/Components/Plan/ForecastedTab.razor`,
`Web/Components/Plan/SolarGridTab.razor`, `docs/HTTP_API.md`. Tests:
`Api.Tests/ChargingSettingsEndpointTests.cs`, `Api.Tests/OpenApiContract.json`, `Api.Tests/Fakes.cs`,
`Api.Tests/ApiTestHost.cs`, `Hosting.Tests/HaButtonCommandTests.cs`.

**After release.** Refresh `gleanvolt-mcp`'s `contract/openapi.json`.

---

## 2026-11-17 — Resume the charge mode after a restart (#413)

**What.** A restart takes up the mode that was running, with its target, fast limit or until full, as
if it had been selected again, and the log and the Overview say so. A mode whose end passed while
Gleanvolt was down, or (for the modes without an end of their own) an absence over
`ChargeControl:ResumeWithin`, stays Off with a log line saying why.

**How.**
- `Hosting/Resume/SavedChargeMode`: the mode, `SavedAt`, `UntilFull`, `FastLimit` + `FastDeliveredWh`,
  `TargetedRequest` + `TargetedDeliveredWh`. `DiffersFrom` compares the parameters, not the energy or
  the time; a request's forbidden windows are compared by value, since one read from disk never shares
  the list with the one in memory.
- `Hosting/Resume/ChargeModeFile`: `data/charge-mode.json` (`ChargeControl:ModeStatePath`), JSON with
  string enums, written atomically (`.tmp`, then a move). `Track` every poll writes on a change or every
  `RefreshInterval` (5 min) while a mode runs; `Flush` on `StopAsync` writes the last poll stamped now,
  and does nothing when nothing was tracked, so a resume still pending at shutdown leaves the file as
  it was. An unreadable file is nothing saved.
- `Hosting/Resume/ChargeModeResume.Decide`: pure, one rule per mode (see DECISIONS.md).
- `PollingService`: `PrepareResume` at the top of `ExecuteAsync` decides, and restores through
  `TargetedChargeProvider.Restore` / `FastChargeProvider.Restore` (the selector set with the original
  `ActivatedAt`, so the provider doesn't reset its meter, then `EnergyIntegrator.Restore(deliveredWh)`),
  or sets until full. `ResumeAsync` (was `ResumeUntilFullAsync`) calls `IChargeActions.StartAsync(mode,
  "restart")` each poll until it lands, the owner picks a mode, or 10 minutes pass. The file is tracked
  only once no resume is pending, after the end-of-session block.
- `ChargeControlStatus.ResumedAt`, carried while the resumed mode runs; `OverviewNarrative` adds
  *"Resumed after Gleanvolt restarted at 22:49, as if selected again."* (`DashboardText.ResumedAfterRestart`, en + cs).
  Not in the API or Home Assistant.
- `UntilFullSessionFile` keeps the session start for the day count. With no `charge-mode.json` (an
  upgrade) its session is still resumed, as `Forecasted` + until full.
- `ChargeControl:ResumeWithin` (`12:00:00`) in `ChargeControlOptions` and appsettings.json.
- Text that said a mode, target or limit doesn't survive a restart: the selectors and their
  interfaces, `ChargeControlMode.Targeted`, the horizon refusals (`Request.TooFarAhead`,
  `Request.TooFarAheadForecast`, en + cs), `PlanText.ChargeModeTip` and `PreviewTip` (en + cs).

**Hardware.** Nothing new is written: the resume goes through the same use-mode write a button makes.
The shutdown pause stays, so the car sees one pause as long as the restart. The charger's flaky link
(about 45 dropouts a day) is why a refused start is retried for 10 minutes rather than given up.

**Tests.** `ChargeModeResumeTests` (each mode's rule), `ChargeModeFileTests` (round trips with a
constrained request and a deferred limit, change and refresh writes, flush, an unreadable file),
`ChargeModeResumeLoopTests` (through the poll loop over two process lifetimes: a fast charge resumes
and keeps counting, a target survives, a passed departure stays Off and writes Off, Off stays Off, the
owner's pick beats a pending resume), `OverviewNarrativeTests` (the sentence). The until-full restart
test passes unchanged through the fallback.

**Not checked on the Pi yet.**

**Files.** `src/Gleanvolt.Hosting/Resume/` (new: `SavedChargeMode.cs`, `ChargeModeFile.cs`,
`ChargeModeResume.cs`), `PollingService.cs`, `GleanvoltHostingExtensions.cs`,
`Configuration/ChargeControlOptions.cs`, `Fast/FastChargeProvider.cs`, `Fast/FastChargeSelector.cs`,
`Targeting/TargetedChargeProvider.cs`, `Targeting/TargetedChargeSelector.cs`,
`Forecasting/UntilFullSessionFile.cs`, `Forecasting/ForecastRuntimeSettings.cs`,
`ChargeControlModeSelector.cs`, `BatteryHoldSelector.cs`; `src/Gleanvolt.Core/Strategies/EnergyIntegrator.cs`,
`Models/ChargeControlStatus.cs`, `Models/TargetedChargeRequest.cs`, `Models/TargetedChargeRequestLimits.cs`,
`Enums/ChargeControlMode.cs`, `Strategies/FastChargeLimitFactory.cs`, `Strategies/TargetedChargeRequestFactory.cs`,
`Interfaces/I{ChargeControlMode,FastCharge,TargetedCharge}Selector.cs`, `Interfaces/IForecastRuntimeSettings.cs`;
`src/Gleanvolt.Api/Endpoints/ControlEndpoints.cs`; `src/Gleanvolt.Web/Components/OverviewNarrative.cs`,
`Resources/{Dashboard,Plan,Service}Text{,.cs}.resx`; `src/Gleanvolt.Worker/appsettings.json`;
`tests/Gleanvolt.Hosting.Tests/ChargeModeResume{,Loop}Tests.cs` (new),
`tests/Gleanvolt.Web.Tests/OverviewNarrativeTests.cs`; `docs/CHARGE_CONTROL.md` (**After a restart**),
`MODE_TARGETED.md`, `MODE_FAST_NO_BATTERY.md`, `MODE_FORECASTED.md`, `WEB_UI.md`, `HTTP_API.md`,
`DECISIONS.md`, `IMPLEMENTATION_LOG.md`; manual en + cs: `using/modes/{fast,targeted,forecasted}.mdx`,
`installation/updating.mdx`, `troubleshooting.mdx`.

---

## 2026-11-17 — A secret store in the provider SDK (#416)

**What.** `IProviderSecretStore` in `Gleanvolt.Providers.Client`: a provider's own secrets, with the
protection Gleanvolt's store gives its built-in feeds. The Volkswagen plugin keeps its account and
session in it, and its `DataFiles` is gone.

**How.**
- SDK: `ProviderSecretStore`. `Read`, `Write` and `Delete` by name; `Directory` and `IsEncrypted`.
  - Linux and macOS: `UnixCreateMode` `0600` files in a `0700` directory.
  - Windows: `ProtectedData.Protect` with `CurrentUser` and the entropy
    `"Gleanvolt provider secret store v1"`.
  - Writes go to `<name>.tmp` and then `File.Move(overwrite)`; a leftover temporary file is replaced
    by the next write.
  - Read errors (`IOException`, `UnauthorizedAccessException`, `CryptographicException`) read as null.
    A missing directory deletes as success.
  - Names must match `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` and not end in `.tmp`.
  - `AddGleanvoltProviderSecrets(directory)` is a `TryAddSingleton`.
  - New package reference: `System.Security.Cryptography.ProtectedData` 10.0.0.
- Plugin: `AccountStore` and `VwWebsiteSessionStore` take `IProviderSecretStore`.
  `VwWebsiteSessionStore.Protection` says DPAPI or `0600` from `IsEncrypted`. `Program.cs` registers
  the store on `Volkswagen:DataDirectory`. `DataFiles.cs` is deleted.
- Tests: `ProviderSecretStoreTests` (15).
  - Round trip and replace; missing; delete.
  - On Linux: `0600` and `0700`, and a file written before the store reads.
  - On Windows: no plain text in the file.
  - A leftover `.tmp` is harmless; unsafe names are refused; an unwritable directory gives `false`;
    registration.
  - The plugin and screenshot tests use the store in place of `DataFiles`.
- Docs: PROVIDERS.md (**Secrets**), the client README, and the plugin README (the data directory, the
  change rows, the not-done list).

**Also fixed: a race from #414.** CI failed `TheSdkKeepsTheSessionAndSaysWhenItChanges` once. The
SDK's `SetSession` compared and set the session without a lock. The welcome and Gleanvolt's repeat
on attach arrive on different threads, so both could see "no session yet" and raise `SessionChanged`
twice for the same closed state. The compare-and-set is now under a lock. The test then passed 15
runs in a row.

**On the device (2026-11-17).** The plugin image from this branch ran on the Pi against the data
volume from #410. It read `account.json` and `session.json` as they were, read VW without asking for
a code, and published (SOC 80 %). The files stayed `0600 app:app` in a `0700` directory.

**Files.** `src/Gleanvolt.Providers.Client/ProviderSecretStore.cs` (new), `Gleanvolt.Providers.Client.csproj`,
`README.md`; `plugins/Gleanvolt.Plugin.Volkswagen/Program.cs`, `Volkswagen/VolkswagenAccount.cs`,
`VwWebsiteSessionStore.cs`, `DataFiles.cs` (deleted), `README.md`;
`src/Gleanvolt.Providers.Client/Vehicle/VehicleProvider.cs` (the race);
`tests/Gleanvolt.Providers.Tests/ProviderSecretStoreTests.cs` (new),
`tests/Gleanvolt.Hosting.Tests/VolkswagenPluginTests.cs`, `tests/Gleanvolt.Web.Screenshots/ProviderPageScreenshot.cs`;
`docs/PROVIDERS.md`, `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-11-17 — A provider's status in the viewer's language, and the Volkswagen page in Czech (#415)

**What.** A provider reports a status code, which Gleanvolt words in the viewer's language, plus its
own detail per language. The Volkswagen plugin uses it, and its page follows the language Gleanvolt
opens it with.

**How.**
- Contracts: `ProviderStatus(…, Code, Messages)`; `ProviderStatusCodes` (7 codes and `All`); minors
  tariff 1.3, solar-forecast 1.3, vehicle 1.3.
- Core: `PhraseArg.Translations` (value equality, JSON tag `translations`, `For(culture)`);
  `ProviderStatusText.Of(code, messages, message)`; `ExternalProviderStatus.StatusCode`,
  `StatusMessages` and `StatusSaid`.
- Server: `ProviderSessions.Reported` keeps the code (≤ 64 characters) and the messages (language
  tags only, ≤ 16, ≤ 1 000 characters each). A new session clears both.
- Web: `Localized` renders `Translations`. `ServiceText` en and cs have `ProviderStatus_*` (the 7 codes,
  `WithDetail`, `Detail`). `ExternalProviderPanel` shows `StatusSaid`.
- Hosting: `ExternalVehicleFeed`'s health and owner action quote `StatusSaid` through `PhraseArg.Said`.
- API: `ExternalProviderResponse.StatusCode` and `StatusText`; OpenAPI snapshot regenerated.
- Plugin:
  - `Words`, `PageText`: every page, sign-in and status text in en and cs.
  - `VolkswagenFeed` reports `not-set-up` and `needs-sign-in` with the detail in both languages, and
    `StatusWords` for its page.
  - `UseRequestLocalization` (query, then cookie) plus a middleware that sets the culture cookie on a
    ticketed request with `?culture=`.
  - `<html lang>` follows the culture; `DataFiles.Describe` is bilingual too.
- Tests:
  - `ProviderStatusTextTests` (Core, 12): wording, precedence, fallback, equality and JSON.
  - `ProviderFrameworkTests`: kept, bounded, cleared on a new session.
  - `ExternalProviderPanelTests`: English and Czech rendering.
  - `VolkswagenPluginTests`: the codes, the Czech texts, the page's status clearing.

**Checked by hand.** The plugin ran locally and was opened with a ticket and `culture=cs`, then with
`culture=en`. The prerender was Czech, with `<html lang="cs">` and the culture cookie set. In
puppeteer, Blazor's WebSocket connected, and *Save the account* answered "Uloženo. Je potřeba VW ID,
heslo i VIN." in Czech and the English sentence in English. The circuit runs in the cookie's culture.

**Quirks.** Run from `bin/` in Production, the plugin serves no `_framework/blazor.web.js`: static web
assets come from the publish output or, in Development, from the build's manifest. A local check
needs `ASPNETCORE_ENVIRONMENT=Development` or a published folder. Razor encodes non-ASCII as entities,
so a raw `curl | grep` for Czech text finds nothing.

**Files.** `src/Gleanvolt.Providers.Contracts/Handshake.cs`, `Tariff.cs`, `SolarForecast.cs`, `Vehicle.cs`;
`src/Gleanvolt.Core/Models/Phrase.cs`, `ProviderStatusText.cs` (new), `Interfaces/IExternalProviders.cs`;
`src/Gleanvolt.Providers.Server/ProviderSessions.cs`; `src/Gleanvolt.Hosting/Vehicles/External/ExternalVehicleFeed.cs`;
`src/Gleanvolt.Api/Contracts/ProviderContracts.cs`; `src/Gleanvolt.Web/Components/Localized.cs`,
`ExternalProviderPanel.razor`, `Resources/ServiceText.resx`, `ServiceText.cs.resx`;
`src/Gleanvolt.Providers.Client/README.md`; `plugins/Gleanvolt.Plugin.Volkswagen/Program.cs`,
`Components/App.razor`, `Components/Pages/Home.razor`, `Volkswagen/Words.cs` (new), `PageText.cs` (new),
`VolkswagenFeed.cs`, `VwWebsiteSignIn.cs`, `VwWebsiteClient.cs`, `VwWebsiteSessionStore.cs`, `DataFiles.cs`,
`README.md`; tests as above and `tests/Gleanvolt.Api.Tests/OpenApiContract.json`; `docs/PROVIDERS.md`,
`docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-11-17 — The car provider is told when a charging session is open (vehicle 1.2, #414)

**What.** Gleanvolt tells a car provider whether its charge control has a charging session open, so
a provider that reads the car on a clock can read more often while one is, as the built-in feeds do.
The Volkswagen plugin uses it.

**How.**
- Contracts: `VehicleContract.Minor` 2. New `ChargingSessionInfo(Open, Since, Mode)` with `Closed`.
  `VehicleWelcome.Session` (null from an older host). `IVehicleClient.ChargingSessionChanged`,
  `ProviderMethods.ChargingSessionChanged`. Named `…Info` beside `VehicleInfo`, since Core already
  has a `ChargingSession`.
- Core: `ChargeControlStatus.ChargingSessionOpen`, the rule `VwWebsiteUpdateService` and
  `SkodaApiUpdateService` had inline. Both now use it.
- Server: `ProviderSessions.ContractMinor`, from the hello. New
  `Hosting/Vehicles/External/ChargingSessionNotifier` (singleton + hosted service, registered
  whatever the feed). It watches `ChargeControlStatusHolder.Updated` and `ExternalProviderRegistry.Changed`,
  keeps `Current` (with `Since` from the first open status), and sends the latest state to the vehicle
  provider at 1.2 or later through `IHubContext`. Sends are serialized and deduplicated per connection.
  `VehicleHub.CreateWelcome` adds `Session`.
- SDK: `VehicleProviderConnection.Session` and `SessionChanged`, from the welcome and the message; a
  repeat of the held state is ignored.
- Plugin: `VolkswagenFeed.ChargingSessionOpen`; `NextDelay` is the 5-minute interval while it is set
  or the car says charging. `VolkswagenPoller` sets it from `SessionChanged` and wakes on an opening.
- Tests (`ExternalVehicleHubTests`): a session open at hello is in the welcome; opening and closing
  are said once each across repeated statuses; a 1.1 provider gets nothing; the SDK keeps the session
  and raises one change per real change. `VolkswagenPluginTests`: a session open reads on the
  charging clock before the car says so; a stopped feed stays stopped.
- Docs: PROVIDERS.md (version table, the welcome's `session`, the message, the method list), the
  client README, and the plugin's README and options.

**Quirks.** The first version sent the attach-time state and a change as two independent sends. In
the SDK test, the older "closed" sometimes landed after "open" and won. Serializing the sends, and
sending the state as it is when each send runs, fixed it. Six consecutive runs passed.

**Files.** `src/Gleanvolt.Providers.Contracts/Vehicle.cs`, `Handshake.cs`;
`src/Gleanvolt.Core/Models/ChargeControlStatus.cs`;
`src/Gleanvolt.Infrastructure/Vehicles/VwWebsite/VwWebsiteUpdateService.cs`,
`Vehicles/Skoda/SkodaApiUpdateService.cs`; `src/Gleanvolt.Providers.Server/ProviderSessions.cs`;
`src/Gleanvolt.Hosting/Vehicles/External/ChargingSessionNotifier.cs` (new), `VehicleHub.cs`,
`GleanvoltHostingExtensions.cs`; `src/Gleanvolt.Providers.Client/Vehicle/VehicleProvider.cs`,
`README.md`; `plugins/Gleanvolt.Plugin.Volkswagen/Volkswagen/VolkswagenFeed.cs`,
`VolkswagenOptions.cs`, `README.md`; `tests/Gleanvolt.Hosting.Tests/ExternalVehicleHubTests.cs`,
`VolkswagenPluginTests.cs`; `docs/PROVIDERS.md`, `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-11-16 — The Volkswagen plugin on the Pi: Blazor's script in the image, and a page Gleanvolt may frame (#410)

**What.** Fixes from the first run of `plugins/Gleanvolt.Plugin.Volkswagen` on the Pi against the
real ID.4. The page rendered but did nothing, and Gleanvolt's frame was refused.

**How.**
- `Gleanvolt.Plugin.Volkswagen.csproj`: `<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>`. The
  Web SDK sets it only when `Content` has a `.razor` file (`Microsoft.NET.Sdk.Web.ProjectSystem.targets`),
  and the Dockerfile's restore runs from the csproj alone, so `Microsoft.AspNetCore.App.Internal.Assets`
  was never restored and `publish` left out `_framework/blazor.web.js`.
- `Program.cs`: `AddAntiforgery(SuppressXFrameOptionsHeader = true)`, and
  `AddInteractiveServerRenderMode(ContentSecurityFrameAncestorsPolicy = "'self' <origin>")`. The origin
  is `Gleanvolt:Endpoint`'s, or the new `Gleanvolt:FrameAncestors` setting.
- README: the setting, and on the Pi `PageUrl` and `FrameAncestors` on the host name the browser uses
  (`gleanvolt.local`). PROVIDERS.md: ASP.NET Core's two anti-framing defaults, and that another port
  is another origin.

**Hardware quirks.**
- The browser reaches Gleanvolt as `gleanvolt.local:8090`, while the container connects to
  `192.168.2.7:8090`, because a `.local` name usually doesn't resolve inside a container. Framing is
  decided by the first, so the plugin can't derive it from its endpoint.
- The page on `192.168.2.7` inside a Gleanvolt on `gleanvolt.local` is a third party. Its `Lax` cookie
  isn't sent there over http, so the page uses the same host name.

**Tested on the device.**
- Ticketless 403.
- Gleanvolt's redirect behind its login.
- A cold sign-in with one emailed code, after which the browser was remembered.
- Readings published.
- During a charge, the car's state followed its next report (the first reading showed *Idle*,
  captured before the charge started).
- The frame working from `gleanvolt.local`.

**Files.** `plugins/Gleanvolt.Plugin.Volkswagen/Gleanvolt.Plugin.Volkswagen.csproj`, `Program.cs`,
`README.md`; `docs/PROVIDERS.md`, `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-11-16 — A provider's own page in a frame, and the Volkswagen feed as a plugin (#410)

**What.** Part 1: a provider can bring its own web page, and Gleanvolt shows it. The hello carries
`PageUrl`; the Car page frames it under *External provider* with *Open in a new tab*, and Settings →
External providers links to it. Gleanvolt opens it through `/external/<kind>/page`, behind the web
login, which redirects with a short-lived ticket signed with the provider token plus `theme` and
`culture`; the SDK's `UseGleanvoltProviderPage()` checks the ticket, sets the plugin's own cookie and
answers 403 otherwise. The vehicle sample got a page. Part 2: `plugins/Gleanvolt.Plugin.Volkswagen`,
a copy of the built-in volkswagen.de feed as an external provider with an interactive Blazor page for
the account, the sign-in and the emailed code, the last reading and *Forget the session*.

**How.**
- Contracts: `ProviderHello.PageUrl` (optional, last parameter); minors tariff 1.2, solar-forecast 1.2,
  vehicle 1.1. `ProviderPage`: parameter names, `CreateTicket`/`VerifyTicket` and the generic
  `Sign`/`Verify` (HMAC-SHA256 over purpose, provider id and expiry; base64url; 2-minute tickets;
  expiries over a day ahead not believed). BCL only, so the contracts stay dependency-free.
- SDK: `ProviderOptions.PageUrl` (validated: absolute http/https), sent in the hello.
  `ProviderPageMiddleware` + `UseGleanvoltProviderPage()`: ticket → pass and set
  `gleanvolt-page-<providerId>` (HttpOnly, 8 h, `Lax`, or `None; Secure` over https), cookie → pass,
  else 403; public: GETs of paths with an extension, `/_framework`, `/_content`, `/_blazor`. The client
  package now has a `FrameworkReference` to `Microsoft.AspNetCore.App`, and drops the redundant
  `Microsoft.Extensions.Hosting.Abstractions` package.
- Server: the hub refuses a non-http(s) `PageUrl` as `invalid`; `ProviderSessions` keeps it in
  `ExternalProviderStatus.PageUrl` (Core; with `HasPage` and `PagePath`); `ExternalProviderRegistry.PageLink`
  builds the address with a fresh ticket; `MapExternalProviderPages()` maps the redirect (404 without a
  connected provider with a page). Hosting maps it with `RequireAuthorization()` when the web UI is on.
  `VehicleHub.ToState` factored out of `Publish` for the plugin's tests.
- Web: `ExternalProviderPage.razor` (frame + link, both to Gleanvolt's redirect; `src` never changes, so
  a status change doesn't reload the plugin's page), on `/car` above the provider panel; a *Page* column
  in Settings → External providers; `AccountExternal` mentions the page; strings in `CarText` and
  `SettingsText`, en and cs; the frame's CSS.
- Vehicle sample: now an ASP.NET Core app (`Microsoft.NET.Sdk.Web`) on `http://localhost:8096`, with a
  plain HTML page (SOC, *Fake an expired login*, *Sign in again*) behind the guard; `SampleLogin` holds
  the pretend login and `StepPublisher` publishes nothing while it is expired.
- Volkswagen plugin: `VwWebsiteClient`, `VwWebsiteLoginPage`, `VwWebsiteChargingStatus`,
  `VwWebsiteSessionStore` and `VwWebsiteSignIn` copied, `VolkswagenOptions` from `VwWebsiteOptions`,
  `VolkswagenFeed` (the SDK's `IVehicleSource`, with the update service's lockout rule) and
  `VolkswagenPoller` from the update service and worker, `AccountStore` and `DataFiles` (atomic `0600`
  files in `0700`, the page's Data Protection keys beside them). Its own Dockerfile, cross-built like the
  main one, non-root, `/data` volume. The README lists every change from the built-in and why.
- Manual (en, cs): the Car page's *Through another program* gets a step for the provider's page and a
  new screenshot, `car-external-page.png`, of the plugin's page rendered by bUnit into the Car page's
  frame (`Capture` takes `frames`: iframe `src` → `srcdoc`). Two pictures re-rendered after the CSS
  change.

**Quirks.** No Modbus here. Browser ones, recorded as limits: a frame on another host than Gleanvolt's is
a third party, and over `http` its cookie isn't sent, so a plain-HTML plugin page there lives on the
ticket alone (the sample's forms keep it in their action) while a Blazor page keeps its circuit; an
`http` page inside an `https` Gleanvolt is mixed content; `X-Frame-Options: DENY` can't be framed.
Gleanvolt has no theme switch, so `theme` is always `auto` for now. The built-in's `TargetSocPercent`
had no caller and was not copied.

**Not done.** The test against the real ID.4 through a charge, and a Czech plugin page.

**Tests.** `ProviderPageTests` (ticket accepted until expiry; forged, moved expiry, other provider and
far-future refused; `PageUrl` reaches the status; non-http refused; the redirect adds a valid fresh
ticket, theme and culture, and keeps the page's own query; 404 without a page; the guard: 403 without,
200 and a cookie with a ticket, the cookie admits, an expired or forged ticket and a ticket used as a
cookie refused, static files and `/_blazor` public, a POST not). `CarPageTests` (frame and link go to
the redirect, the provider's address is not in the markup; no frame when disconnected or without a
page), `ExternalProvidersFormTests` (the link). `VolkswagenPluginMappingTests` on the built-in's real
capture (the reading, the car's capture time, Gleanvolt's validator passes it, charge and plug states,
over 48 h left out, unusable bodies) and `VolkswagenPluginFeedTests` on a loopback volkswagen.de (idle
and charging cadence, stop on no reading or unreachable, nothing sent while stopped, sign-in resumes,
*Forget the session*, the 30-second gap, no account, a new VIN stops it and a new password doesn't,
`0600`). The sample's page and the plugin's container were also checked by hand: 403 without a ticket,
200 with one, 200 on the cookie.

**Files.** `src/Gleanvolt.Providers.Contracts/{Handshake,ProviderPage,Tariff,SolarForecast,Vehicle}.cs`,
`src/Gleanvolt.Providers.Client/{ProviderOptions,ProviderConnection,ProviderPageMiddleware}.cs`, its
csproj and README, `src/Gleanvolt.Providers.Server/{ProviderHub,ProviderSessions,ExternalProviderRegistry,ExternalProviderExtensions}.cs`,
`src/Gleanvolt.Core/Interfaces/IExternalProviders.cs`, `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs`,
`src/Gleanvolt.Hosting/Vehicles/External/VehicleHub.cs`, `src/Gleanvolt.Web/Components/{ExternalProviderPage,ExternalProvidersForm}.razor`,
`src/Gleanvolt.Web/Components/Pages/Car.razor`, `src/Gleanvolt.Web/Resources/{CarText,SettingsText}{,.cs}.resx`,
`src/Gleanvolt.Web/wwwroot/css/site.css`, `plugins/Gleanvolt.Plugin.VehicleSample/*`,
`plugins/Gleanvolt.Plugin.Volkswagen/*` (new), `Gleanvolt.slnx`, `tests/Gleanvolt.Providers.Tests/{ProviderPageTests,TestHost}.cs`,
`tests/Gleanvolt.Web.Tests/{CarPageTests,ExternalProvidersFormTests}.cs`,
`tests/Gleanvolt.Hosting.Tests/VolkswagenPluginTests.cs` and its csproj,
`tests/Gleanvolt.Web.Screenshots/{ScreenshotTest,SettingsScreenshots,ProviderPageScreenshot}.cs` and its
csproj, `docs/{PROVIDERS,VEHICLE,DECISIONS,IMPLEMENTATION_LOG}.md`,
`docs/manual/src/content/docs/{en,cs}/setting-up/car.mdx`, `docs/manual/src/assets/screenshots/*`.

---

## 2026-11-15 — The car as an external provider, with a sample (#408)

**What.** A program outside Gleanvolt can now read the car and publish what it says: SOC, range, time
to full, charge state and plug state. It is chosen on `/car` as *An external provider*
(`VehicleFeed.External`, `Vehicle:External:Enabled`), connects to `/providers/vehicle` with the shared
provider token, learns the car from the welcome, and publishes whenever the car changes. Everything that
reads a car feed today (the Overview card, the band, Health, *Ask the car*, the HA **Car feed**,
`VehicleSocBasis`) works with it unchanged.

**How.**
- Contracts (`Gleanvolt.Providers.Contracts.Vehicle`, kind `vehicle` 1.0): `IVehicleHub.Publish`,
  `IVehicleClient.RefreshRequested`/`VehicleChanged`, `VehicleWelcome.Car` (`VehicleInfo`),
  `VehicleReading` with its own `CarChargeState`/`CarPlugState`, mapped to Core's by name.
- `ProviderStatus.NeedsOwner` (optional, every kind; tariff and solar-forecast go to 1.1), carried
  through `ProviderSessions` to `ExternalProviderStatus.NeedsOwner`, the API's `needsOwner`, and the
  panel, which shows it in red. It only counts with `Healthy = false`.
- SDK: `AddGleanvoltVehicleProvider<T>`, `IVehicleSource.GetReadingAsync(VehicleInfo, …)`,
  `VehicleProviderConnection.PublishNowAsync`.
- Core: `VehicleReadingValidator` (capture time ≤ 5 min ahead, ≤ 30 days old, not older than the held
  reading but equal allowed; SOC 0–100, range 0–2 000 km, time to full 0–48 h, known enums, at least
  one of SOC/range/charge/plug); `IVehicleUpdateService.IsPushed` (default false); `VehicleFeed.External`
  and `EvSettingKeys.ExternalEnabled`, resolved after the live feeds and before the Data Act portal.
- Hosting: `VehicleHub` (validates, writes the holder with the provider's name as `SourceId`, tells
  the feed) and `ExternalVehicleFeed` (`FetchAsync` sends `RefreshRequested` through `IHubContext`
  and waits up to 60 s host-side for a publish quoting it; health from the session: Ok, Degraded for
  waiting/disconnected/unhealthy/refused/no answer, NeedsOwner as reported). The composition root
  refuses External beside Website/Skoda, sets the Data Act portal aside with a log line, registers the
  kind always (off unless External is the feed). `VehicleUpdateWorker` skips pushed feeds and logs it
  once. `EvEditor` refuses the combination at the form too.
- API: `/status` gains `vehicleSource` (`source`, `name`, `health`); `/providers` gains `needsOwner`.
- Web: `/car` offers the feed, its account section says no account is kept, *Ask the car* goes through
  the feed, and the provider's `ExternalProviderPanel` is shown. Settings → External providers lists the
  Car kind and links to `/car`; its *Off* sentence says the switch is on the Car page and takes a
  restart. The panel's token link now goes to `/settings#external-providers`, so it works from `/car`.
- `plugins/Gleanvolt.Plugin.VehicleSample`: one car charging 40 → 80 % at 1 %/3 min, range from the
  welcome's pack; publishes on each step; `--simulate-login-expiry` reports `NeedsOwner` every fifth
  step for one step. Not in the image or the release.

**Hardware/runtime quirks.** None: nothing here touches Modbus, and the reading stays advisory. Two
behaviours worth knowing: with the MQTT topic beside the provider, a provider reading older than the
topic's is refused (and shown as a problem), as the issue specifies; and the feed choice takes a
restart, unlike the tariff and forecast selections. Tested on TestServer over long polling, not yet
against a live installation.

**Tests.** `ExternalVehicleHubTests` (sample end to end, Ask → `RefreshRequested` → reply → Fresh,
no answer → Degraded and the reading kept, NeedsOwner → `IsBlocked` and HA `car_feed`, refused reading,
newest wins beside MQTT, disconnect, wire format with names and TimeSpan strings, disabled hello,
worker leaves it alone), `VehicleReadingValidatorTests` (one per rule, equal and older capture times),
`VehicleFeedRegistrationTests` (External + Website/Skoda refused, Data Act set aside, kind on/off),
`ReadEndpointTests` (`vehicleSource`), `CarPageTests` and `ExternalProvidersFormTests`; OpenAPI
contract regenerated.

**Files.** `src/Gleanvolt.Providers.Contracts/{Vehicle,Handshake,Tariff,SolarForecast}.cs`,
`src/Gleanvolt.Providers.Client/Vehicle/VehicleProvider.cs`, `src/Gleanvolt.Providers.Server/ProviderSessions.cs`,
`src/Gleanvolt.Core/{Configuration/VehicleReadingValidator,Interfaces/IVehicleUpdateService,Interfaces/IExternalProviders,Models/EvSettings}.cs`,
`src/Gleanvolt.Hosting/Vehicles/External/{VehicleHub,ExternalVehicleFeed}.cs`,
`src/Gleanvolt.Hosting/{GleanvoltHostingExtensions,Vehicles/VehicleUpdateWorker,Configuration/EvEditor}.cs`,
`src/Gleanvolt.Api/{Contracts/StatusContracts,Contracts/ProviderContracts,Endpoints/StatusEndpoints}.cs`,
`src/Gleanvolt.Web/Components/{Pages/Car.razor,CarEditorForm.razor,VehicleAccount.razor,ExternalProviderPanel.razor,ExternalProvidersForm.razor,ExternalProviderStateText.cs}`,
`CarText`/`SettingsText`/`ServiceText` (.cs).resx, `plugins/Gleanvolt.Plugin.VehicleSample/*`,
`Gleanvolt.slnx`, `.vscode/launch.json`, docs (`PROVIDERS`, `VEHICLE`, `SUPPORTED_EVS`, `HTTP_API`,
`HOME_ASSISTANT`, `DECISIONS`), the manual's car and settings pages (en, cs) and screenshots.

---

## 2026-11-15 — One token for every external provider (#406)

**What.** Every external provider (plugin) now connects with one token instead of one per kind. It
is made and shown in a new **External providers** section on Settings, which also lists each kind
with its hub and session. The tariff's and the solar forecast's panels point there for the token.

**How.**
- `ProviderTokens` (Providers.Server) keeps one secret, `SecretNames.ProviderToken`. Its constructor
  takes the registered kinds and migrates: no shared token yet → the first `provider-token-<kind>`
  found is adopted (`AdoptedFrom`, logged by the registry), then all of them are deleted. If the store
  will not keep the adopted token, nothing is deleted and the next start tries again.
- `ExternalProviderRegistry.CreateTokenAsync()` makes the token, marks every session as having one and
  closes each with `token-replaced`. `ProviderTokenAuthentication` matches the one token; the kind
  claim still comes from the request path, so the hub's own kind check is unchanged.
- `IExternalProviders`: `HasToken`, `ReadToken()`, `CreateTokenAsync()` without a kind.
- Web: `ExternalProvidersForm` (new, after `TariffEditorForm` on the Installation tab, hidden in a
  host with no kinds); `ExternalProviderPanel` drops the token block for a pointer; the state sentence
  moved to `ExternalProviderStateText` so both say it the same way.
- The `wrong-kind` refusal can no longer be produced by a client; the code stays in contract 1.x.

**Hardware/runtime quirks.** None new. On an installation that ran #402's tariff plugin, the first
start keeps that plugin connecting with its old token; a solar forecast plugin set up with its own
token from #405 (if anyone did) must be given the shared one.

**Tests.** `ProviderTokensTests` (migration cases), `ProviderHubRegistrationTests` (one token opens
both hubs, a new one closes both, a pre-#406 tariff token is adopted end to end),
`ExternalProvidersFormTests` (token reveal/make/read-only, the kinds table, live updates, resources),
reworked `ExternalProviderPanelTests`; the rest adapted to the new signatures.

**Files.** `src/Gleanvolt.Core/Interfaces/{IExternalProviders,ISecretStore}.cs`,
`src/Gleanvolt.Providers.Server/{ProviderTokens,ProviderTokenAuthentication,ExternalProviderRegistry,ProviderHub}.cs`,
`src/Gleanvolt.Web/Components/{ExternalProvidersForm.razor,ExternalProviderPanel.razor,ExternalProviderStateText.cs,Pages/PvSystem.razor}`,
`src/Gleanvolt.Web/NoExternalProviders.cs`, `SettingsText(.cs).resx`, `ProviderContracts.cs` (doc only),
the two plugin samples' `Program.cs` and READMEs, `Gleanvolt.Providers.Client/README.md`, docs
(`PROVIDERS.md`, `CONFIGURATION.md`, `HTTP_API.md`, `DECISIONS.md`), the manual's en/cs Settings,
Grid tariff and Solar forecast pages, a new `settings-external-providers.png` and regenerated Settings
screenshots, and the tests above.

---

## 2026-11-15 — The solar forecast as an external provider, with a sample (#388)

**What.** A program outside Gleanvolt can supply the solar forecast instead of Solcast. It connects
to `/providers/solar-forecast` with a token made on Settings, learns the site from the welcome, and
publishes periods, which become the forecast every planner reads once they pass every check.
Settings → Solar forecast chooses Solcast or External, at once and for the next start. The Overview
says where the forecast came from, and `GET /status` carries it as `forecast`. A sample provider sends
a sunny bell curve scaled to the installation. The decision is in DECISIONS.md.

**How.**
- Contracts: `SolarForecastContract` (kind `solar-forecast`, 1.0), `ISolarForecastHub.Publish`,
  `ISolarForecastClient` (`RefreshRequested`, `SiteChanged`), `SolarForecastWelcome` with `PvSite`,
  `ForecastPeriod` and `SolarForecastData`. `ProviderMethods.SiteChanged`.
- Client SDK: `SolarForecastProviderConnection` and `AddGleanvoltSolarForecastProvider<T>`, the
  tariff's pattern. It keeps the site from the welcome or `SiteChanged`, and republishes on a change.
- Server: provider hubs accept 1 MiB messages, set per hub (`AddHubOptions<THub>`).
- Core: `SolarForecastValidator`; `SolarForecastSourceIds.External`; `ISolarForecastSourceSelection`;
  `ISolarForecastService.Current`, a default member the store already satisfies.
- Hosting: `SolarForecastHub`, `ExternalSolarForecastSource`, `ExternalSolarForecastSelectionWatcher`
  and `SolarForecastSourceEditor` (writes `SolarForecast:Source` to `pv-system.json`, then applies
  it). `SolarForecastSources.Select` wins over the configuration until the next start.
  `SolcastAccountEditor` does not fetch while another source is active. `TariffHub.IanaId` is shared.
- API: `StatusResponse.Forecast` (`ForecastOriginResponse`: source, name, issuedAt, receivedAt).
- Web: the source picker in `SolcastAccountForm` (not in the wizard, where no hub is mapped); with
  External chosen it shows `ExternalProviderPanel` instead of the Solcast account.
  `ForecastOriginNarrative` is the line under the Overview's forecast table; a warning while the
  provider that sent it is disconnected. Strings in en and cs.
- `plugins/Gleanvolt.Plugin.SolarForecastSample`: a sin² bell from sunrise to sunset (from the
  site's latitude, longitude and the day of the year), peaking at 70 % of the kWp, 30-minute periods
  for seven days from local midnight; answers requests and publishes every hour. Not in the image or
  the release.

**Hardware and protocol quirks.**
- SignalR's 32 KB receive limit closes the connection rather than failing the call, so an oversize
  publish shows on the provider as a lost connection, and the SDK retries the same publish forever.
  The sample's week of half-hour periods with bands is about 45 KB. Found by the end-to-end test.
- A period ending at local midnight belongs to the next day (`SolarForecast.ForDate` goes by the
  end), so a day from the sample has 47 periods for today, as Solcast's has.

**Tests.** `SolarForecastValidatorTests` (each rule, the boundaries, the listing limit).
`ExternalSolarForecastHubTests` on a TestServer with the sample as the provider: welcome and site,
the forecast through `ISolarForecastService`, worker → `RefreshRequested` → reply quoting it, a missing
reply marked unanswered, a late reply clearing it, refused data with its phrase, `length` from a raw
client, the last forecast kept after a disconnect, choosing Solcast closing the session and asking
Solcast, an unknown source refused. `SolarForecastRefreshWorkerTests`: Settings' choice outlives a
reload. `SolcastAccountEditorTests`: no fetch while External is chosen. `ProviderFrameworkTests`: a
200 KB message is accepted (fails without the limit change). Web: `ForecastOriginNarrativeTests`, the
picker in `SolcastAccountFormTests` (pseudo-locale included), the Overview's line in
`DashboardPageTests`. API: `forecast` on `/status`; `OpenApiContract.json` regenerated. Full solution
in Release: all passing.

**Files.** `src/Gleanvolt.Providers.Contracts/{SolarForecast.cs,Handshake.cs}`,
`src/Gleanvolt.Providers.Client/SolarForecast/SolarForecastProvider.cs`,
`src/Gleanvolt.Providers.Server/ExternalProviderExtensions.cs`,
`src/Gleanvolt.Core/{Configuration/SolarForecastValidator.cs,Interfaces/ISolarForecastSourceSelection.cs,Interfaces/ISolarForecastService.cs,Models/SolarForecastSnapshot.cs}`,
`src/Gleanvolt.Hosting/{Forecasting/External/*,Forecasting/SolarForecastSourceEditor.cs,Forecasting/SolarForecastSources.cs,Forecasting/SolcastAccountEditor.cs,Tariff/External/TariffHub.cs,GleanvoltHostingExtensions.cs}`,
`src/Gleanvolt.Api/{Contracts/StatusContracts.cs,Endpoints/StatusEndpoints.cs}`,
`src/Gleanvolt.Web/{Components/SolcastAccountForm.razor,Components/ForecastOriginNarrative.cs,Components/Pages/Dashboard.razor,Components/Pages/Wizard.razor,Resources/*}`,
`plugins/Gleanvolt.Plugin.SolarForecastSample/`, tests as above,
`docs/{PROVIDERS.md,CONFIGURATION.md,HTTP_API.md,DECISIONS.md}`, the manual's solar forecast page in
en and cs with `settings-solar-forecast-external.png` (and the Settings pictures the picker changed).

---

## 2026-11-15 — Solar forecast: the store split from its sources (#387)

**What.** A refactor with no visible change. The solar forecast now has a host-side store that every
reader is served from and a runtime-switched source seam, so an external forecast (#388) can publish
to the same place Solcast does. Behaviour, logs, entities and the API are unchanged. The decision is
in DECISIONS.md.

**How.**
- Core: `SolarForecastStore` implements `ISolarForecastService` and `ISolarForecastRefresh` from one
  immutable state (snapshot, retained history, day summaries), replaced whole by `Publish` and
  `Forget`, with a `Changed` event. `SolarForecastSnapshot`, `SolarForecastOrigin` and
  `SolarForecastSourceIds` are new models. `ISolarForecastSource` is new; `ISolarForecastRefresh` no
  longer has `RefreshAsync`. `SolarForecastHistory.Retained()` gives the history as an immutable
  forecast so the store can hold it without a lock on the read side.
- Infrastructure: `SolcastForecastService` becomes `SolcastSource`. It keeps the account, the fetch,
  the refused-account memory and the status, and publishes to the store with origin `solcast`.
- Hosting: `SolarForecastOptions` (`SolarForecast:Source`) and `SolarForecastSources`, which picks
  the active source through `IOptionsMonitor` and raises `Switched` when it changes.
  `SolarForecastRefreshWorker` keeps its schedule (night sleep included), asks only the active source,
  and wakes on a switch. `SolcastAccountEditor` takes `SolcastSource`.

**Tests.** The Solcast tests moved to `SolcastSourceTests` and read back through the store, with two
new ones (the published origin; forgetting leaves another source's forecast). New
`SolarForecastStoreTests`: snapshot replacement, queries from forecast and history, `Forget`,
`Changed`, and readers during publishes. The worker tests gain source selection: the selected source
only, unset or any case is Solcast, an unknown id asks nothing, a reload with the same source is no
switch, and a switch asks the new source at once.

**Files.** `src/Gleanvolt.Core/{Interfaces/ISolarForecastRefresh.cs,Interfaces/ISolarForecastSource.cs,Models/SolarForecastSnapshot.cs,Strategies/SolarForecastStore.cs,Strategies/SolarForecastHistory.cs}`,
`src/Gleanvolt.Infrastructure/Solcast/{SolcastSource.cs,SolcastAccountStore.cs}`,
`src/Gleanvolt.Hosting/{SolarForecastRefreshWorker.cs,GleanvoltHostingExtensions.cs,Forecasting/SolarForecastSources.cs,Forecasting/SolcastAccountEditor.cs}`,
`tests/Gleanvolt.Core.Tests/Strategies/SolarForecastStoreTests.cs`,
`tests/Gleanvolt.Infrastructure.Tests/SolcastSourceTests.cs`,
`tests/Gleanvolt.Hosting.Tests/{SolarForecastRefreshWorkerTests.cs,SolcastAccountEditorTests.cs}`,
`tests/Gleanvolt.Api.Tests/Fakes.cs`, `docs/{CONFIGURATION.md,DECISIONS.md,IMPLEMENTATION_LOG.md}`.

---

## 2026-11-15 — Tariff sample: debugging with the token in user secrets (#401)

**What.** The tariff sample can be started from the debugger with its token kept as a user secret,
rather than typed on the command line.

**How.** `Program.cs` adds user secrets in every environment, then environment variables and the
command line again, so those still take precedence. `Host.CreateApplicationBuilder` reads user
secrets only in Development, and not every launcher sets it. `Properties/launchSettings.json` gives
`dotnet run` and Visual Studio a Development profile with the polling file watcher, and
`.vscode/launch.json` gains a launch entry for the sample. The README shows the `dotnet user-secrets`
command.

**Files.** `plugins/Gleanvolt.Plugin.TariffSample/{Program.cs,README.md,Properties/launchSettings.json}`,
`.vscode/launch.json`.

---

## 2026-11-15 — External data providers: the framework and the low tariff (#389, #386, #401)

**What.** A program outside Gleanvolt can now supply the low tariff. It connects to the web port at
`/providers/tariff` with a token made on Settings, says hello, and publishes windows. Gleanvolt checks
them and makes them the tariff, the same tariff the Overview, Home Assistant, the API and the
low-tariff-only options read. The framework under it is kind-agnostic, so the solar forecast (#388),
weather and the car can follow as more kinds. The decisions and the deviations from the issues are in
DECISIONS.md.

**How.**
- `Gleanvolt.Providers.Contracts` (MIT, no dependencies): `ProviderHello`, `Welcome`, `RefusalCodes`,
  `RequestId`, `RefreshRequest`, `ProviderStatus`, `PublishResult`, `IProviderHub<TWelcome>`,
  `IProviderClient`. The tariff kind: `ITariffHub`, `ITariffClient`, `TariffWelcome` (time zone and
  currency), `TariffData`, `TariffWindow`, `TariffRate`, `TariffContract` (kind, 1.0, hub path).
- `Gleanvolt.Providers.Server`: `ProviderKind` (with the kind's own is-enabled check),
  `ProviderHub<TClient, TWelcome>` (hello, status, disconnect), `ProviderSessions` (attach, replace,
  refuse, detach, the pending request and its timeout on `TimeProvider`), `ExternalProviderRegistry`
  (implements Core's new `IExternalProviders`), `ProviderTokens` (the token in the secret store, read back for Settings),
  `ProviderTokenAuthentication` (its own scheme and policy), `AddExternalProvider<THub>` and
  `MapExternalProviders`. Enums go over the wire as camelCase strings.
- `Gleanvolt.Providers.Client` (MIT): `ProviderConnection<TWelcome>` as a `BackgroundService`: a
  first connection with backoff, a hello after every reconnect, a longer wait after a refusal or a
  goodbye, and handlers that never block the receive loop. `TariffProviderConnection`, `ITariffSource`
  and `AddGleanvoltTariffProvider<T>`.
- Core: `TariffProviderIds.External`; `ExternalTariffProvider`, an `IRefreshingTariffProvider` whose
  `Expand` answers from one immutable snapshot, from the start of today until the last window ends, and
  whose `RefreshAsync` sends a request through `IExternalTariffRequests` without waiting for the
  answer; `ExternalTariffRules`, the checks and the joining of same-rate, same-price neighbours;
  `TariffTimeline.Origin`.
- Hosting: `TariffHub` (maps the contract to Core, checks, stores, invalidates the schedule),
  `HubTariffRequests`, `ExternalTariffSelectionWatcher` (a save away from External closes the session).
  `UseGleanvolt` maps the hubs wherever the port is open and not in setup mode, adding the
  authentication middleware itself when the UI is off. The password gate lets `/providers` through,
  as it does `/api`.
- API: `GET /api/v1/providers`; `GET /tariff` gains `origin` and `receivedAt`. The OpenAPI contract
  snapshot is regenerated.
- Web: `ExternalProviderPanel` (address, hub, token masked with Reveal and Copy, live status, the last refusal in the
  viewer's language), `ExternalTariffPanel` registered for External, and the Overview's tariff line
  naming the provider and, after a disconnect, until when its windows run. Strings in
  `SettingsText`, `ServiceText` and `SharedText`, en and cs.
- `plugins/Gleanvolt.Plugin.TariffSample`: a fixed pattern (low 22:00–06:00 and 13:00–15:00) in the
  welcome's zone, answering requests and publishing after local midnight. It is in the solution so it
  builds, but not in the image or the release.
- Packaging: three new packages in `release.yml`'s pack loop and its by-name check; both Dockerfiles
  copy the new project files; `Directory.Build.targets` leaves the repository's LICENSE and README out of
  the MIT packages; `LICENSE` and README say which directories are MIT.
- Docs: `docs/PROVIDERS.md` (for provider authors, including the wire protocol for other languages),
  CONFIGURATION, HTTP_API, HOME_ASSISTANT's *Tariff change* row, RELEASING's package count, and the
  manual's grid tariff page (en, cs) with a new screenshot. The existing `settings-tariff` picture now
  shows the External choice.

**Start order and restarts.** A provider started before Gleanvolt, and Gleanvolt restarting under a
connected provider, are both tested on Kestrel over a WebSocket on one fixed port, so "not running"
is a refused TCP connection (`LifecycleTests`: start first, one restart with a second's downtime,
three restarts in a row). The SDK no longer uses SignalR's automatic reconnect: every connection,
first or after a loss, goes through the same loop with the provider's own backoff. The last accepted
windows are saved in `Hosting/Tariff/External/ExternalTariffFile.cs` (`external-tariff.json` beside
`tariff.json`), restored when the strategy is made and checked again against the time and currency
(`ExternalTariffFileTests`, and a composition-root test in `TariffRegistrationTests`). The Overview
treats a provider that hasn't come back since the start like a disconnected one.

**Found along the way.**
- SignalR's automatic reconnect retries at 0, 2, 10 and 30 seconds and then gives up; a restart of
  15 seconds left the provider waiting for the 30-second try. Removed in favour of the SDK's loop.
- Keeping the external tariff in memory only meant a restarted controller had no tariff until the
  provider published again, which lifts every *low tariff only* restriction in that gap.
- The SDK's closed signal was a semaphore shared across sessions: a refused session left a release
  behind, and the next session ended right after its hello. Each session now has its own completion
  source. The test that turns the kind on while the SDK waits caught it.
- `Microsoft.AspNetCore.SignalR.Client` 10.0.11 is flagged for CVE-2026-70159. The client is on
  10.0.13.
- Sending `RefreshRequested` from inside the hello would reach the client before the hello's answer.
  The SDK publishes after every accepted hello instead.

**Verified.**
- `tests/Gleanvolt.Providers.Tests` (22) with a test-only `test-echo` kind and the real SignalR client:
  disabled, wrong token (401), no token, a regenerated token retiring the old one, wrong major,
  invalid id, nothing before the hello, replace, stale disconnect, a second provider refused, turning
  the kind off, a request timing out and an answer clearing it, refused data, status, and the SDK's
  hello after a dropped connection, its retry until the kind is on, and its answer to a request. One
  test runs on Kestrel over a WebSocket with the token in the query string.
- Hosting: the tariff hub, schedule and refresh worker with the tariff sample as the client (zone and
  currency in the welcome, the sample's windows as the timeline, a request answered and one unanswered
  without holding the worker, refused data, enums by name, windows counting after a disconnect until
  they end, and choosing Table closing the session). The real composition root: the hub behind its own
  token with only the API on, past the password gate with the UI on, and the token kept in the secret store and read back.
- Core: each tariff rule, and the External strategy against the shared `TariffProviderContract`.
- Web: the panel (address, token revealed after a reload, neither shown nor made without a login, live updates, problems) and
  the Overview's line.
- The whole solution's tests pass, in Debug and the Release build. The three packages pack: Contracts
  and Client as MIT with their own README, Server under the repository's licence.

**Files.** New: `src/Gleanvolt.Providers.{Contracts,Client,Server}/`,
`src/Gleanvolt.Core/{Interfaces/IExternalProviders.cs,Interfaces/IExternalTariffRequests.cs,Configuration/ExternalTariffRules.cs,Strategies/ExternalTariffProvider.cs}`,
`src/Gleanvolt.Hosting/Tariff/External/`, `src/Gleanvolt.Api/{Contracts/ProviderContracts.cs,Endpoints/ProviderEndpoints.cs}`,
`src/Gleanvolt.Web/{Components/ExternalProviderPanel.razor,Components/ExternalTariffPanel.razor,NoExternalProviders.cs}`,
`plugins/Gleanvolt.Plugin.TariffSample/`, `tests/Gleanvolt.Providers.Tests/`, `docs/PROVIDERS.md`, and
tests in Core, Hosting, Api and Web. Changed: `GleanvoltHostingExtensions.cs`, `SetupGate.cs`,
`WebUiHost.cs`, `Dashboard.razor`, `TariffNarrative.cs`, `TariffTimeline.cs`, `TariffTable.cs`,
`ISecretStore.cs`, `TariffContracts.cs`, `GleanvoltApi.cs`, the resx files, `site.css`, `Gleanvolt.slnx`,
`Directory.Build.targets`, both Dockerfiles, `release.yml`, `LICENSE`, README, CONTRIBUTING and the docs
above.

---

## 2026-11-14 — Agent skills: install and set up Gleanvolt (#390)

**What.** Two Agent Skills, for agents that read `SKILL.md` (Claude Code, Codex CLI, Cursor, Gemini
CLI), to be listed free on Agensi. `gleanvolt-install` picks the path for the host, checks the
prerequisites, installs or updates, and checks that the web UI answers. `gleanvolt-setup` walks the
user through device preparation, the password page and the six wizard steps, and ends with a health
check on the Overview. The format, and Agensi's scan and packaging rules, are in DECISIONS.md.

**How.**
- `skills/gleanvolt-install/SKILL.md`: four paths, from the manual's *Which computer* table. The Linux
  path does `install.sh`'s steps one by one (checksum before apt) instead of `curl | sh`. Docker uses
  uid 1654, `--network host`, `--restart on-failure`, `--init` and `TZ`, and says why for each. On a NAS
  the user is guided through the container app. On Windows the user starts `gleanvolt` themselves,
  because a foreground process started by the agent ends with its session. The check is the root's
  redirect: `302 /setup` on a fresh install, `/wizard` or `/login` when data already exists.
- `skills/gleanvolt-setup/SKILL.md`: Modbus TCP per brand, one controller per device, DHCP
  reservations. Then the setup file: the site's details, `discover --json` and a pick by `role`,
  `site.json` checked with `setup --validate`, and one sudo block for the user (`setup --file` as the
  service user, `set-password`, restart). Linux, Docker and Windows each have their own commands. The
  browser wizard stays, condensed, for a NAS. Solcast and OpenWeatherMap keys go in only with the user's
  agreement. The car, MQTT and API access are left to the browser. Pitfalls, taken from the troubleshooting page and the
  site's history: the inverter and the charger swapped (frozen SOC, zero solar), the charger's single
  Modbus client, the search on a `172.x` bridge network, and a Solcast 429 being the daily quota. The
  health check reads the Overview's figures and Settings → Health → Last poll.
- `docs/manual/scripts/check-skills.mjs`, run at the end of `npm run build`. `docs.yml` builds on a pull
  request that touches `skills/**`.
- The manual's Docker page (en, cs) now has `--init`, which #396 added to `docs/DOCKER.md`. Its
  "Why these options" says why.
- Links: README's install section, `skills/README.md`, and a "With an AI agent" section on the manual's
  *Which computer* page (en, cs). RELEASING.md has the re-publish step.

**Verified.**
- The Linux steps on this machine against the v1.2.0 release, without the install: one `.deb` name
  for `amd64`, `sha256sum -c` prints `OK`.
- The Docker command, in a throwaway container on port 8099 with scratch folders: it starts in setup
  mode, and the check returns `302 http://localhost:8099/setup`.
- `gleanvolt-install` end to end in Claude Code, on a clean Debian 12 machine with systemd
  (`dev/skill-test/`, host network). It found `Etc/UTC` and asked for the zone. It verified the
  checksum, handed over the sudo commands it couldn't run, and the service came up on `302 /setup`. Two
  fixes came from it. The agent had offered Claude Code's `!` passthrough for sudo, where sudo has no
  terminal for the password, so the skill now says to hand the commands to the user's own terminal.
  The prerequisite block ended on `dpkg-query`, so a fresh machine exited 1, and that now prints "not
  installed". The skill also says why the download folder must be `0755`.
- The setup file route, with device addresses nothing answers on (192.0.2.x). In the test machine:
  `discover --json` and `setup --validate` run as the normal user, and `setup --file` as that user is
  refused for the service user. The sudo block saves, puts the weather key in the secret store, sets the
  password, and after one restart the root gives `302 /login` with the controller polling. The same
  route in a throwaway Docker install on port 8099 has the same result.
- Gemini CLI as a second agent: not possible with a Google account. Google ended personal-account
  sign-in to Gemini CLI on 2026-06-18, paid plans included ("This client is no longer supported"). It
  needs a Gemini API key.
- `npm run build`: 68 pages, and both skills are valid. A broken copy (an uppercase name, a top-level
  `version`, an unquoted version, a dead manual link) fails with each problem named.

**Not done here.** These need a person or the hardware. `gleanvolt-install` on a Pi, and with a second
agent. `gleanvolt-setup` against the site. The Agensi submission and review.
Replacing the GitHub links with the listing links.

**Files.** `dev/skill-test/` (the test machine), `skills/README.md`, `skills/gleanvolt-install/SKILL.md`, `skills/gleanvolt-setup/SKILL.md`,
`docs/manual/scripts/check-skills.mjs`, `docs/manual/package.json`, `docs/manual/package-lock.json`,
`.github/workflows/docs.yml`, `docs/manual/src/content/docs/{en,cs}/installation/{choosing,docker}.mdx`,
`README.md`, `docs/RELEASING.md`, `docs/DECISIONS.md`.

## 2026-11-14 — Empty Home Assistant settings, and a failed start that hung (#396)

**What.** Switching off Home Assistant (MQTT) on Settings, with the broker in `.env`, wrote all of its
fields into `data/pv-system.json` as `""`. The next start failed on the empty `BrokerPort`. In Docker
the process then hung instead of exiting, so the restart policy never acted, and the web UI that could
have fixed it was down.

**How.**
- `IntegrationsEditor.Save`: an empty value removes the override, and any save removes empty values an
  earlier version left. `Check` holds a set port to 1–65535 when Home Assistant is off too, empty
  included.
- `PvSystemOverridesProvider.Load` leaves out empty values for `IntegrationSettingKeys.Plain` and lists
  them in `IgnoredEmptyKeys`. `PvSystemOverrides.DescribeIgnored` is the startup warning. Other keys are
  unchanged: an empty installation value still blanks what is below it.
- `Program.cs`: `host.Run()` is wrapped. An exception while the host starts (options are bound when
  the hosted services are created, after `Build()`) is logged through a logger of its own, the host's
  being disposed, and returned as `78` for configuration or `70` otherwise. The build-time refusal goes
  through the same `CannotStart`.
- `deploy/docker-compose.yml` and `docker-compose.nas.yml`: `init: true`. `docs/DOCKER.md`'s
  `docker run` gains `--init`. The exit-code table and the troubleshooting page cover `78` and the hang.

**Verified.**
- The Pi's broken file, in an isolated content root (devices at `127.0.0.1`, no secrets, no mDNS):
  1.3 starts with the warning, and the link reads as disabled.
- An option that still can't be bound (`HomeAssistant:StatusInterval: "abc"`), run as PID 1 in a PID
  namespace: the new build exits `78` in a second. The old build, there, segfaults (`139`) with no
  fatal line.
- On the Pi, the 1.2.0 image with the broken file in a throwaway container (`--network none`): it
  stays up until killed without an init, and exits at once with `--init`.
- Tests: the editor keeping empties out and cleaning old ones, the next start binding, the provider
  leaving out only those keys, and the port check. 3,338 tests pass.

**Not found.** Why the form sent the fields empty. It sends only fields that differ from what it
loaded, and those showed the `.env` values. Wherever the empties come from, they no longer reach the
file.

**Files.** `Hosting/Configuration/{IntegrationsEditor,PvSystemOverrides}.cs`, `Worker/Program.cs`,
`deploy/docker-compose{,.nas}.yml`, `deploy/README.md`, `docs/{DOCKER,TROUBLESHOOTING,DECISIONS}.md`;
tests in `Hosting.Tests/IntegrationsEditorTests.cs`.

## 2026-11-13 — Home Assistant integration, step 1, on the 1.2 API (#393)

**What.** A native Home Assistant integration in a new repo,
[gleanvolt-ha](https://github.com/mpospisil/gleanvolt-ha), installed through Home Assistant's
Marketplace (HACS before 2026.11). It needs no MQTT
broker and makes no change to Gleanvolt: it talks only to the HTTP API that 1.2.0 ships. This repo gets
the docs, and one new generated screenshot.

**How (in gleanvolt-ha).**
- `api.py`: a small typed `aiohttp` client. 401, 404 (API off), 503 (no poll yet), 400/409 (the
  problem's `detail`) and connection loss each map to their own exception. An action reads
  `succeeded`, not the status code. Numbers are accepted as JSON numbers or strings, as the schema allows.
- `config_flow.py`: zeroconf on `_gleanvolt._tcp` (only the key is asked) or manual setup. Validation is
  `GET /health` with the key, which refuses a version below 1.2.0 and names it. The unique id is
  `systemId`. Reauth, reconfigure (aborts if a different `systemId` answers), and options for the poll
  interval.
- `coordinator.py`: `/status` on the configured interval; vehicle, tariff, low-tariff-only and
  until-full every minute; `/health` every five. 401 becomes `ConfigEntryAuthFailed`, and anything else
  makes the entities unavailable.
- Entities are declared as descriptions that name an API path (`dayPlan.evBudgetWh`), so the contract
  test can walk every path through `contract/openapi.json`. Mode-specific figures are `unknown` outside
  their mode because their parent object is null.
- `payload.py`: one builder for the start and preview bodies, used by both the select and the service
  actions. Missing amounts or departures are left out, so the controller's own refusal reaches the user.
- `Drafts`: the held parameters. Restore entities (select, number, datetime, switch) write into it and
  restore it.
- Every action's returned `status` is pushed into the status coordinator, so the select shows the new
  mode without waiting a poll.
- Translations en + cs: mode names stay English, as in the web UI; the Czech wording follows the web
  UI's resources.
- CI: hassfest, HACS (brands ignored; the icon and logo ship in `brand/`), ruff, pytest, and a
  `node --check` of the panel. A tag `v<manifest version>` publishes a release.
- **After the first run on the Pi:** plan figures are gated on their mode, since `/status` carries
  them in every mode. **Mode to start** and **Start** mirror the web UI's tabs. `frontend/gleanvolt.js`,
  served by `panel.py`, adds a **Gleanvolt** sidebar panel and a card. It loads the dashboards' card
  helpers itself, because a panel opened straight after a refresh has none.
- **Found on the Pi meanwhile:** switching MQTT off on Settings wrote empty overrides, and an empty
  `BrokerPort` kept the controller from starting, while the process stayed up (#396).

**Verified.** 140 tests (132 at first) with `pytest-homeassistant-custom-component` against HA 2026.2: config flow
(manual, zeroconf, 401, unreachable, API off, old version, reauth, reconfigure, options), coordinator
unavailable on 503 and on connection loss, reauth on a runtime 401, select → start and stop bodies,
`succeeded: false` and 400 → `HomeAssistantError`, battery hold 409, held parameters restored after a
restart, service actions and the preview response, diagnostics redaction, and the contract.
`hassfest` passes locally and in CI. **Run on the Pi** from copied files: discovery, setup, live data,
the panel, and remove and re-add, then installed through the Marketplace (**Add from link**) on Home
Assistant 2026.11.1, where the HACS installer refuses to run. Still to do: a Targeted start's
session source, and the preview action.

**Files (this repo).** `docs/HOME_ASSISTANT.md` (new top section, the integration's entity table),
`docs/HTTP_API.md` (`home-assistant` as an example key), `docs/DECISIONS.md`, the manual's
`setting-up/home-assistant.mdx` (en + cs), the sidebar, the links from `settings.mdx`, and
`tests/Gleanvolt.Web.Screenshots/SettingsScreenshots.cs` → `settings-api.png`.

## 2026-11-11 — Targeted: Low tariff only (#382)

**What.** A *Low tariff only* option for a targeted charge, offered only while *Sun only* is off.
Through high tariff the charger waits, sun or not, exactly as Fast (no battery) does with the same
option (#274). The plan counts only on low-tariff hours, and what doesn't fit shows up as shortfall
in the preview before the charger starts.

**How.**
- `TargetedChargeConstraints.LowTariffOnly`, plus `LowTariff`, `Of(sunOnly, lowTariffOnly)`,
  `Normalized()` (sun only wins) and `WithHighTariffForbidden(timeline)`. `IsEmpty` counts the flag, so
  a request with only this set keeps its constraints.
- `TargetedChargeProvider.BuildPlan` expands the flag into forbidden windows from `ITariffSchedule` on
  every build, for the running plan and the preview alike. The planner needed no change: it already cuts
  forbidden windows out of the slices and reports the rest as shortfall.
- `TargetedChargingController` calls `TariffWait.For(input, "Targeted")` after the departure, target and
  ownership checks and before the Maximum case, so a plan short of time also waits in high tariff.
- `PollingService.LowTariff` takes Targeted's flag from the active request
  (`TargetedChargeProvider.LowTariffOnly`), so the status's `lowTariff` block works on the Overview
  with no other change.
- Web: a `#low-tariff-targeted` checkbox under Sun only. It is greyed out with a hint while Sun only is
  ticked (ticking Sun only clears it) and while no tariff is set up. It shows the waiting/ignored note
  while a low-tariff Targeted run is driving. New strings `TargetedLowTariffHint` and
  `SunOnlyNoLowTariff` (en + cs).
- HA: a `target_low_tariff_only` switch, held until *Activate target* like `target_sun_only`.
- API: `editable.lowTariffOnly`. Sent with `maxGridEnergyWh: 0`, it comes back false. OpenAPI snapshot
  regenerated; the gleanvolt-mcp copy needs the same.

**Not verified on hardware.** No Targeted run with a tariff has been made yet. The wait is the same
`ChargerWait` stand-down Fast already uses on the Pi.

**Files.** `Core/Models/TargetedChargeConstraints.cs`, `Core/Models/ChargingControlDecision.cs` (doc),
`Core/Strategies/{TargetedChargingController,TargetedChargeRequestFactory,TariffWait}.cs`,
`Hosting/Targeting/TargetedChargeProvider.cs`, `Hosting/PollingService.cs`,
`Hosting/HomeAssistant/{HaDiscovery,HomeAssistantMqttWorker}.cs`, `Api/Contracts/TargetedContracts.cs`,
`Web/Components/Plan/TargetedTab.razor`, `Web/Resources/PlanText{,.cs}.resx`; tests in Core
(`TargetedLowTariffOnlyTests`, factory), Hosting (preview, HA buttons, discovery), Web (Targeted tab,
plan page), the API contract; docs `MODE_TARGETED`, `HTTP_API`, `HOME_ASSISTANT`, `WEB_UI`, manual en +
cs (targeted, choosing) and the `plan-targeted` screenshot.

## 2026-11-11 — A full car that shows Stop one poll early still ends as complete

**Seen on the Pi.** The first Fast charge after the driver and charger contracts were deployed
(`d260985`) charged correctly: 16 A for 3 h 51 min, 41.2 kWh from the grid, the house battery held at
9% with 0 Wh taken. It ended as `ChargerTakenOver`, not `SessionComplete`, and two minutes late.
Readings at the end (local time):

| Time | Status | Use-mode | Car power |
|---|---|---|---|
| 01:33:52 | Charging | Fast | 10.8 kW |
| 01:33:59 | Charging | **Stop** | **6.8 kW** |
| 01:34:07 | Finishing | Stop | 0 W |
| 01:36:01 | — | — | "in Stop for 2 min … no longer ours" → `ChargerTakenOver` |

**Hardware quirk.** On a full car the SolaX X3-HAC switches its own use-mode to Stop. This time the
switch was seen one poll before the status went to Finishing, while the car was still slowing down.
The logs kept since 29 October have no other `Charging` reading with use-mode Stop and real power.

**Cause.** `ChargerOwnership.NotOurs` answers an early Stop with a None during its 2-minute grace, and
`ChargingControlCoordinator` called `SetCharging(false)` on every None. On the next poll
`input.Charging` was false, so `ChargerOwnership.Check` did not judge the Finishing reading.

**Change.**
- `ChargingControlDecision.Unconfirmed`: set only by the guard's grace-period None.
- `ChargingControlCoordinator`: an unconfirmed None changes nothing, so `_charging` and
  `_stateChangedAt` are kept. A side effect: junk use-mode blips no longer restart the
  charging-state clock.
- Tests: `AFullCarIsStillFullWhenTheWallboxShowsStopOnePollEarly` replays the three readings through
  the coordinator with the real `FastChargingController`. `AJunkUseModeBlipDoesNotRestartTheChargingClock`
  covers the clock. Two ownership tests check the flag. Both coordinator tests fail without the change.

Files: `src/Gleanvolt.Core/Models/ChargingControlDecision.cs`,
`src/Gleanvolt.Core/Strategies/ChargerOwnership.cs`, `src/Gleanvolt.Hosting/ChargingControlCoordinator.cs`,
`tests/Gleanvolt.Core.Tests/Strategies/ChargerOwnershipTests.cs`,
`tests/Gleanvolt.Hosting.Tests/ChargingControlCoordinatorTests.cs`, `docs/DECISIONS.md`.

---

## 2026-11-10 — The manual in Czech (issue #329, step 7)

All 33 pages of the manual in `docs/manual/src/content/docs/cs/`, the same set as `en/`: no Czech page
falls back to English any more. The welcome page was rewritten to match the English one, and the
unmetered-phase page (from step 6) stays.

- **UI words from the resources.** Every bold label the English pages quote was looked up in the English
  `.resx` files and replaced by its value in the matching `.cs.resx` (130 of them), so a Czech page says
  **Nabíjet z přebytku**, **Jen nízký tarif** or **Zastavit službu** exactly as the Czech UI does. The
  headline sentence and the session end reasons are quoted from their resources too.
- **Kept in English**: the mode names and *import* / *export*, as in the Czech UI; the menu paths of
  other companies' apps (FusionSolar, Synology, QNAP, Unraid, TrueNAS, go-e), whose Czech translations
  aren't certain.
- **Screenshots** stay shared and in English, as the issue specifies; the welcome page says so.
- `docs/manual/README.md` states the convention for keeping the two languages in step.

Checked: the page sets match, the build finds no broken link or anchor in 66 pages (the Czech anchors
included), and no built Czech page carries Starlight's "not translated" notice.

---

## 2026-11-10 — Pointing users at the manual (issue #329, step 6)

- **Web UI** — `ManualLinks` (the address for a page, version and language) and `ManualLink` (the
  component). The menu's eighth link, **Manual** (`SharedText.NavManual`, *Příručka* in Czech). The
  unmetered-phase help on Settings opens `how-it-works/unmetered-phase` in the manual; its
  `HelpUnmeteredPhaseUrl` strings are gone. `site.css` folds the menu below 74rem instead of 64rem.
  Tests: `ManualLinksTests`, and the two tests that named the old URL and the seven links.
- **Czech page** — `cs/how-it-works/unmetered-phase`, from `UNMETERED_GRID_PHASE.cs.md`, so the Czech
  help link still opens Czech.
- **README** — the manual is named under the intro, Get started links its chapters, and the
  documentation table is introduced as the reference.
- **docs/** — a pointer line at the top of the 19 user pages the manual covers (and the Czech
  unmetered-phase page). Developer, Home Assistant, API, data and deployment pages are unchanged.
- **docs.yml** — a push to `main` also publishes `/latest/` while no release has.
- **Wiki** — Home, Get started, the sidebar, the footer and the moved-page stubs point at the manual,
  with the repository as the reference. Pushed after this merges, once `/latest/` exists.

---

## 2026-11-10 — The manual's How it works, Troubleshooting, Privacy and Glossary (issue #329, step 5)

Five pages, which complete the English manual:

- **How Gleanvolt decides** (`how-it-works/basics`) — what Gleanvolt sets and what the inverter still
  decides, the surplus and its three-minute average, the 6 A minimum and why charging pauses, pausing
  versus standing down, the home battery mode by mode, and how the forecast is used and distrusted.
- **When the grid meter misses a phase** (`how-it-works/unmetered-phase`) — `UNMETERED_GRID_PHASE.md`
  for a user: the symptoms, how to check per phase, what to enter, and to empty it once the clamp is fixed.
- **Troubleshooting and FAQ** — opening it, the password reset (the recovery key, or the one-time code per
  platform), devices and readings, charging that didn't happen, is it running, where the log is.
  `TROUBLESHOOTING.md`'s rows for the API, the CLI and Home Assistant stay out.
- **Privacy** — `PRIVACY.md` for a user: what is kept and for how long, what stays on the home network,
  and the three outside services and what each receives.
- **Glossary** — 26 terms, each a heading, so a term has an anchor in-app help could link to.

The welcome page gains a four-step **Where to start**. No new screenshots.

---

## 2026-11-10 — A flaky mDNS responder test waits for its announcements

`MdnsResponderTests.Answers_nothing_for_names_that_are_not_its_own` failed on a CI run of #376 with
*expected 1, actual 2*. It counted the responder's packets 100 ms after its first claim, assuming the
second announcement (15 ms later with the test's timings) had gone out by then. On a busy runner it
hadn't, so it landed after the baseline and looked like an answer to the laptop's query. The test now
waits until both announcements have been seen before it takes the count. No change to the responder.

Files: `tests/Gleanvolt.Infrastructure.Tests/Mdns/MdnsResponderTests.cs`.

---

## 2026-11-10 — The manual's history pages: Sessions, Energy, Forecast (issue #329, step 4, part 2)

Three pages under `docs/manual/src/content/docs/en/using/`, after the battery hold:

- **Sessions and history** — the list and its columns, one charge's page (the end reasons as the UI
  words them, the weather, the energy source split and the loan), the session chart's lines and markers.
- **Energy** — choosing the day, the chart (watts per quarter hour, signs, gaps left as gaps, partly
  recorded quarter hours), and the table's columns.
- **Forecast** — the expected line and the p10–p90 band, the table, and why the page never fetches and
  why this morning can be missing after a restart.

The Car page and Health are covered in Setting up, so the chapter doesn't repeat them.

**Screenshots** — `HistoryScreenshots` adds four, at 18:00 on the same June Sunday: the sessions list
(today's Forecasted charge and one of each other mode over the week before), today's session with its
five-minute samples and chart, the day on Energy, and Forecast for today and tomorrow. Session ids are
fixed GUIDs, since the list links to them and a random id would change the fingerprint on every run. A
new `height` on `Capture` cuts Energy and Forecast off below the chart and the start of the table.

---

## 2026-11-10 — The manual's "Using Gleanvolt" chapter: the Overview and the charging modes (issue #329, step 4, part 1)

Nine pages under `docs/manual/src/content/docs/en/using/`:

- **The Overview** — the sentence at the top, the five figures, Vehicle, the forecast table, This session.
- **The Charging plan page** — the box at the top, the tabs, and what holds for every mode (starts Off,
  stops by itself when the car is full or unplugged, doesn't survive a restart except Forecasted until
  full, the wallbox has the last word).
- **Charging modes** — *Which mode should I choose?* (a table by situation and one side by side), then
  Solar, Forecasted, Solar + grid, Fast (no battery) and Targeted. Each says what it does, when to choose
  it, how to start it, what you'll see, when it stops by itself, and what the home battery does.
- **Battery discharge hold** — what it does and why, where the switch is (and why it may be missing),
  which modes switch it on, and how to check that it held.

**Screenshots** — `ChargingScreenshots` adds eight from one fixture: 11:30 on a sunny Sunday in June,
the home battery at 64 %, the ID.4 plugged in at 58 %, a morning of energy intervals. The Overview while
charging in Solar + grid (the issue's picture), and each tab of Charging plan: Solar before anything
runs, Forecasted with a whole afternoon's day plan and its chart, Solar + grid, Fast with 80 % by 07:00,
Targeted with 22 kWh by 07:00 and its preview dialog. The Targeted plan is built for the fixture's own
time; the tests' `TestTargetedPlans` is built for 20:00 and read as nonsense at 11:30.

**Capture changes** (see `DECISIONS.md`): chart interop calls replayed with `charts.js`, which joins the
fingerprint; a `<dialog>` opened before it is captured; Chrome started with `LANG=en_GB.UTF-8` so date
inputs read 15/06/2026, 07:00. A test that resolved the status holder in its constructor froze bUnit's
container; the fixture registers its own holder instead.

---

## 2026-11-10 — The manual's Setting up chapter (issue #329, step 3)

Six pages under `docs/manual/src/content/docs/en/setting-up/`, after the setup wizard:

- **Finding your devices** — the wizard's search and its columns, what "not identified" and *port open,
  no Modbus reply* mean, a container's 172.x network, typing the addresses by hand per brand, what a save
  checks, and DHCP reservations so a device keeps its address.
- **Solar forecast (Solcast)** — the free account, the rooftop site and its numbers, where the resource
  id and the API key are, **Save and fetch**, and the ~10 calls a day that restarts also spend.
- **Weather** — the OpenWeatherMap key; a new key can take hours to start working.
- **Grid tariff** — HDO and where to find the hours, the Table provider, a night tariff as two rows, and
  that the tariff only matters to *Low tariff only* on Fast and Solar + grid.
- **Your car and its battery level** — the car's own fields (with the phases warning), then one tab per
  feed: Volkswagen (save, restart, sign in, emailed code), Škoda (MySkoda API key), the Data Act portal
  for Audi, SEAT, Cupra and Bentley (consent, the continuous data request), and charge only.
- **The Settings page** — what applies at once and what needs a restart, *Saved, not applied*, each
  section of Installation, and the Health tab's Restart and Stop service.

**Screenshots** — `SettingsScreenshots` adds seven: the Installation form, the Solcast, weather and
tariff sections, the Health tab, the Car page with Volkswagen chosen, and the Account section asking
for the emailed code (reached by clicking **Sign in** on the rendered page). The fixture is an install
that has been running: a fetched forecast, a weather key, a Czech night tariff, a polled controller in
mode Off, and a Linux secret store. The clock is a `FixedTimeProvider`, so "fetched at 12:30" and
"4 s ago" give the same HTML on every run.

---

## 2026-11-10 — The manual's Installation chapter (issue #329, step 2)

Seven pages under `docs/manual/src/content/docs/en/installation/`, in the sidebar between Welcome and
Setting up:

- **Which computer should I use?** — a table from "what you have" to the page to follow; a Raspberry Pi
  recommended; why Windows suits a PC that is always on and little else.
- **Preparing your inverter and charger** — what to switch on per brand: Modbus TCP on SolaX (where, by
  model, is not documented anywhere in the repo: the page says to ask the installer), the Huawei SDongle
  and EMMA paths and the meter, the SCharger, go-e's local API v2; and one controller at a time (Home
  Assistant integrations, evcc, the charger app's own solar mode).
- **Linux and Raspberry Pi**, **Windows**, **Docker** — install, open the UI, on to the setup wizard;
  starting and stopping.
- **NAS** — Synology, QNAP, Unraid and TrueNAS SCALE in tabs; OpenMediaVault sent to Linux. The compose
  file is imported from `deploy/docker-compose.nas.yml` at build time (`?raw`) and shown without its
  comments, so it cannot drift from the file the release uses.
- **Updating, backup and uninstalling** — one tab per platform, synchronised across the page; the car
  sign-in in `data` as a reason to keep backups private; on Windows, the DPAPI-sealed sign-in that a
  restore on another account cannot read.

Also: the setup-wizard page no longer says Modbus TCP is on by default on SolaX devices (nothing backs
it) and links to the preparing page instead.

**Links.** `starlight-links-validator` turned out to skip every relative link, so it checked nothing;
`scripts/check-links.mjs` replaces it (see `DECISIONS.md`). Tested with a missing page and a missing
anchor, under both `/` and `/gleanvolt/next/`.

**No new screenshots.** Installation happens in terminals and in the NAS vendors' apps. Each install
page ends on the existing password-page picture; the commands and the installer's output are code
blocks.

---

## 2026-11-10 — The user manual's skeleton, screenshots and first page (issue #329, step 1)

The first step of the manual's plan: the site, its publishing, the screenshot pipeline, and one finished
page to agree on tone and picture quality. The reasoning is in `DECISIONS.md`.

- **`docs/manual`** — Starlight 0.42 on Astro 7, pinned in `package-lock.json`. `en/` and `cs/` under
  `src/content/docs`; English is the default and the fallback, with Starlight's "not translated" notice.
  `MANUAL_BASE` sets where a build is served. `starlight-links-validator` checks every link at build time.
- **Pages** — the welcome page (what it does and doesn't, what you need, at your own risk, one line
  pointing advanced readers at the repository), its Czech translation, and **The setup wizard**: opening
  the UI, the password and the recovery key, then each wizard step, with a picture for each.
- **`tests/Gleanvolt.Web.Screenshots`** — in the solution, so `ci.yml` renders every picture's page.
  `ScreenshotTest` wraps a page in `MainLayout` with bUnit's authorization (signed in or out), navigates
  bUnit to the page's address so the menu marks the right link, and writes `{name}.html` plus
  `{name}.json` (window width, optional element to crop to). The web tests' `Fakes.cs` and `PageTest.cs`
  are compiled in; `Gleanvolt.Web` gives the project its internals. The device forms use
  `InverterDrivers.Known` and `ChargerDrivers.Known`, so the brands are the real ones.
- **`docs/manual/scripts/screenshots.mjs`** — runs those tests, opens each file in the installed Chrome
  with `puppeteer-core`, light scheme, 1x, and saves the PNG (cropped to `main.content` or the sign-in
  card, at about the manual's column width), and `fingerprints.json`: a hash of each page's HTML, framing
  and `site.css`. `--check` renders the HTML again and compares the hashes; it needs no Chrome.
- **`.github/workflows/docs.yml`** — build on pull requests (and the screenshot check), `/next/` from
  `main`, `/vX.Y/` and `/latest/` from tags, a tag rebuilt by hand; committed to `gh-pages` with
  `.nojekyll`, since Jekyll drops Astro's `_astro/`.
- **Not done here** — Pages has to be switched on once (source: the `gh-pages` branch) after the first
  publish. The README and the web UI don't link to the manual yet (plan step 6), and nothing marks
  `/next/` as unreleased.
- **Quirk** — the first CI run compared pixels and failed every picture by 1–2 %: the runner's Chrome
  anti-aliases text differently. Hence the fingerprints, and stripping bUnit's `blazor:*` attributes,
  whose element reference ids are new on every run.
- **Quirk** — the setup page shows the recovery key only after its form's POST, which bUnit doesn't make,
  so that picture rebuilds that branch around the real `RecoveryKeyPanel`.

---

## 2026-11-10 — The web UI answers to gleanvolt.local (issue #363)

Gleanvolt announces itself on the LAN over mDNS, so a phone or laptop opens `http://gleanvolt.local:8090`
and any Bonjour browser lists it, without knowing the machine's address. The reasoning is in
`DECISIONS.md`.

- **`Gleanvolt.Infrastructure/Mdns`** — `DnsMessage` (the wire format: A, AAAA, PTR, SRV, TXT, with
  compressed names read), `IMdnsTransport` and `UdpMdnsTransport` (IPv4 UDP 5353, shared with avahi and
  Bonjour through `SO_REUSEADDR`; the arrival interface from the packet information), and `MdnsResponder`
  (probing, falling back to `gleanvolt-2`, announcing, answering, defending, goodbye).
- **`Gleanvolt.Hosting/Advertising/WebAdvertiser`** — a background service: `_http._tcp` and
  `_gleanvolt._tcp`, TXT `path=/`, `version`, `setup=pending|done`. Registered by
  `AddGleanvolt(WebApplicationBuilder)` when the UI is on and `Web:Advertise` is true; runs in setup mode;
  a port it can't open is a warning, never a failure.
- **`WebOptions`** — `Advertise` (default true) and `AdvertiseName` (default `gleanvolt`, one DNS label;
  anything else falls back with a warning). Compose: `WEB_ADVERTISE`, `WEB_ADVERTISE_NAME`.
- **Banners** — the .deb's postinst and the deploy script print `http://gleanvolt.local:8090` first, the
  address second; the postinst follows `Web__Advertise` and `Web__AdvertiseName`.
- **Docs** — `WEB_UI.md` "Finding it on your network" (and where `.local` doesn't resolve), README's
  get-started, `DOCKER.md` (host network needed), `NAS.md`, `TROUBLESHOOTING.md`, the Linux README.
- **Tests** — the codec (round trip, compression, malformed input); the responder on an in-memory LAN
  (claim, browse with SRV/TXT/A, host lookup, a second instance becomes `-2` on another host and on the
  same one, a later conflict, legacy unicast, known-answer suppression, goodbye, foreign names); over
  real UDP on loopback; the advertiser's TXT, name rules, registration and a port it can't open.
- **Verified on the LAN**, with a throwaway name: `avahi-browse` lists it with its TXT; the Pi resolves
  both names of two instances on this desktop to its LAN address; after they stop, neither resolves.

---

## 2026-11-10 — The device search hint names no brand (issue #369)

The hint above the device search (`FindDevicesIntro`, shown by `DeviceDiscoveryPanel` in the setup
wizard and on Settings) said it finds "SolaX devices that answer Modbus TCP". Since the Huawei and go-e
drivers it also finds Huawei SUN2000 inverters and SCharger chargers, and go-e chargers — which answer
over their HTTP API on port 80, not Modbus TCP. It now reads "Searches this network for inverters and
chargers Gleanvolt supports", in `SetupText.resx` and `SetupText.cs.resx` together.

---

## 2026-11-10 — A short README for users, the manual in docs/ (issue #365)

The README had grown to 4,318 lines, 85% of it a "Configuration" section that was really the whole
manual, written for four audiences at once. It is now 200 lines for a new user; the manual is a page
per topic under `docs/`, trimmed as it moved. Merged as #367, with this follow-up.

- **Links are tested.** `DocLinkTests` checks every relative link and every absolute `blob/main`
  link in the Markdown files and the web UI's resources: the file must exist and the `#anchor` must be
  a heading in it. It also fails on a heading written twice on one page (GitHub numbers the second
  `#x-1`, so which section a link means depends on the order of the page); `IMPLEMENTATION_LOG.md` is
  exempt. It found three broken links and duplicate headings on five pages.
- **Section includes.** `scripts/sync-doc-includes.sh` takes `<!-- include: FILE#anchor -->` to copy
  one section of a fragment; `DocIncludeTests` checks those copies too. The README shows the device
  lists' new *at a glance* tables; `SUPPORTED_PV_SYSTEMS.md` still includes the full lists.
- **The split.** A script moved each README section to its page and rewrote every link into it,
  across the repository, the web UI's resources (the MQTT-topics hint, English and Czech) and code
  comments. New pages: `CONFIGURATION`, `CHARGE_CONTROL`, `BATTERY_HOLD`, four `MODE_*`, `VEHICLE`,
  `WEB_UI`, `HTTP_API`, `DATA`, `DISCOVERY`, `HOME_ASSISTANT`, `NAS`, `DOCKER`, `TROUBLESHOOTING`.
- **Audiences.** Contributor material went to `CONTRIBUTING.md` (building, structure, layering, the
  API contract, the Linux package, the dev Home Assistant stack); the agent instructions to a new
  `CLAUDE.md`. Home Assistant and its broker moved to `HOME_ASSISTANT.md`, with one rule in place of
  the RAM measurements: no Home Assistant container on a device with less than 2 GB.
- **Priorities.** The setup wizard and the web UI are the recommended way to configure; `.env`,
  environment variables and the CLI follow as "optionally". A clean install on the device (the
  `.deb` one-liner, a NAS, winget) comes first; `deploy/README.md` is retitled "Deploying to a
  Raspberry Pi from your computer" and marked advanced.
- **Cut.** History ("until #89", "used to"), issue archaeology, measurement narratives, design
  defences, register-level internals, the boot-medium and swap advice, and the upgrade notes for
  changes made before v1.0.0.
- **Removed:** `deploy/docker-compose.web.yml`, empty since #268. The deploy script now stops with a
  one-line fix when the Pi's `.env` still names it in `COMPOSE_FILE`, and deletes the Pi's copy.
- **Corrected on the way:** the web UI's real navigation (five plan tabs; PV system and Health are
  the two Settings tabs); `solarGrid` on `POST /charging/start`; the Windows zip's `Gleanvolt.Worker.exe`;
  the image name in the pinning example; a control character that had turned `C:\app\data` into
  `C:<BEL>pp\data`; the battery-hold page, which described SolaX only.
- **Not done here:** the wizard's search hint still says "SolaX devices" although it finds Huawei and
  go-e too (`SetupText.resx`).

---

## 2026-11-02 — The Pi's containers on the host's network, and one broker address (issue #268)

The controller, Mosquitto and Home Assistant now run with `network_mode: host`, so the controller sees
the Pi's real interface and a broker on another device is reached by address. The reasoning is in
`DECISIONS.md`.

- `deploy/docker-compose.yml`: `network_mode: host` on all three, no `ports:`. `MQTT_BROKER_HOST`
  (default `localhost`) and `MQTT_BROKER_PORT` feed both MQTT links. `VEHICLE_BROKER_HOST`/`_PORT`
  still win for the car's link. Home Assistant gets `extra_hosts: mosquitto:127.0.0.1`, because every
  existing install has `mosquitto` saved as its broker.
- `docker-compose.web.yml` is empty: its port mapping would clash with host networking when merged.
- `NetworkSelection`: no "this looks like a container" warning when the host's Docker bridges are
  visible, which only happens on the host's network. One new test.
- Docs: the deploy README (a controller-only deploy beside an existing broker, the upgrade, port
  clashes), `.env.example` and the root README's note on the discover tool.

---

## 2026-11-02 — Sun only on a targeted charge, from the web UI and Home Assistant (issue #251)

`maxGridEnergyWh: 0` was API-only after #249. It is now a **Sun only** checkbox on the *Targeted* tab
and a `target_sun_only` switch in Home Assistant. The reasoning is in `DECISIONS.md`.

- `TargetedChargeRequestFactory.Create` takes `constraints`. The API passes `editable` through it
  rather than patching the request afterwards. `TargetedChargeConstraints.SunOnly` and `IsSunOnly`
  are new.
- **Web:** the checkbox drops the preview like any edit. Ticking it moves the pacing to Cheapest and
  disables Just in time, with a hint saying why. A running sun-only request seeds the box ticked.
- **Home Assistant:** the switch is held until **Activate target**, like the other target entities,
  and echoes a running request's setting. **Activate target** now composes through the factory, which
  adds the `MaxHorizon` refusal it lacked. A sun-only `JustInTime` press charges as `Cheapest`.
- Tests: the factory carries the constraint; a sun-only plan never `ImportsFromGrid` on sub-floor sun;
  the form and HA paths, including the horizon refusal.

---

## 2026-10-13 — The session energy target comes out of `Forecasted` too (issue #249)

#217 kept the session energy target, on the grounds that a ceiling is not a request. #249 drops it
anyway. A stop on the car is the car's own charge limit, which it enforces itself by no longer
drawing. And `Targeted`, given a departure up to `MaxHorizon` ahead, charges from the sun alone and
buys nothing when the forecast covers the amount. `Forecasted` now takes no amount for the car. Its
two runtime numbers both protect the home battery. The reasoning is in `DECISIONS.md`.

The one case the ceiling seemed to cover alone, *"this much from the sun, and I'll accept falling
short"*, is `Targeted` with `maxGridEnergyWh: 0`. That limit is API-only today, so the MCP server's
instructions now say so when they guide a model to a mode.

### What came out

- **The hard stop** in `ForecastedChargingController.Decide` (*"Session target reached: …"*). The
  hard stops left are the final guard and the evening guarantee, and none of them is about the car.
- `ForecastedChargingOptions.SessionEnergyTargetWh`, `IForecastRuntimeSettings.SessionEnergyTargetWh`
  and its setter, `ForecastChargeOptions.SessionEnergyTargetKWh` and the `appsettings.json` key. Bound
  options ignore unknown keys, so a leftover entry is harmless, with no migration needed.
- **The `session_energy_target` HA number**, retired rather than just dropped: its config topic joins
  #217's three in `RetiredDiscoveryTopics()`. Its retained state topic is left alone, as #217 left
  `daily_ev_target`'s.
- **The Forecasted tab's input** and its progress hint. The section now explains where a charge stops
  (the car's limit, or `Targeted` for an amount) and keeps one line of the session's delivered
  energy.

### What stays

The **Session energy** sensor, `ChargeControlStatus.SessionEnergyWh` and the dashboard tile. They
measure, they do not limit, and the session tracker and other modes use them. The API never exposed
the ceiling, so the OpenAPI contract and the MCP repo's copy are unchanged.

**Behaviour change:** a `Forecasted` session no longer pauses on an amount. Tests: the
session-target pause became `HowMuchTheSessionHasDeliveredNeverStopsTheCar`. Added
`RetiredDiscoveryTopics_IncludeTheSessionEnergyTarget` and tab tests for the missing input and the
delivered-energy line.

---

## 2026-09-23 — The daily EV target comes out of `Forecasted`; a request is what `Targeted` is for (issue #217)

`Forecasted` carried a **daily EV target** and `Targeted` takes an amount by a departure time. Both
asked the same question in the same units, and only one did anything with the answer. The daily
target never stopped the charger, never paced anything and never bought a watt — it printed a
sentence. A yardstick wearing a request's clothes, and the clothes taught owners that `Forecasted`
takes requests. This issue only subtracts: nothing new is added, and the loan, the floor, the guard
band, the deadline and the dwell timers are untouched.

### What came out

- **The daily EV target, everywhere.** `IForecastRuntimeSettings.DailyEvTargetWh` and its setter,
  `ChargeControl:Forecast:DailyEvTargetKWh`, `ForecastChargeOptions.DailyEvTargetKWh`,
  `SolarDayPlannerOptions.DailyEvTargetWh`, the `daily_ev_target` HA number and the web input.
- **`evDeliveredTodayWh` as a planner parameter.** It fed the shortfall maths and nothing else.
  `DayPlanProvider` keeps its day integrator for the daily summary line — "the car took 9.4 kWh
  today" is worth having in the journal — and its unread `EvDeliveredTodayWh` property goes.
- **`DayOutlook` entirely**, rather than shrinking it to fit. `Surplus`, `Tight` and `Shortfall` are
  verdicts on sufficiency, and two of them became unreachable the moment the target was gone. What
  would have been left — is there a window, how much is in it — is already `NextFeasibleWindow` and
  `FeasibleEvEnergyWh`, so keeping the enum would be the same overlap one layer down.
  `TightOutlookFraction`, `OutlookHysteresisFraction`, the `previousOutlook` parameter and
  `DayPlanProvider._lastOutlook` went with it, hysteresis and all: it was earned (three changes in
  three minutes on the boundary) but it was hysteresis on the verdict being deleted.
- **`EvExpectedTodayWh` and `EvTargetWh`** from `SolarDayPlan`, `SolarDayPlanResponse` and the tab.
  The first collapses to `delivered + FeasibleEvEnergyWh` once nothing caps it, and the budget tile
  already says that.

### The two gates became one, and it is soft

`ForecastedChargingController` gated the car twice on the same fact: `Outlook == NoChargeToday` hard,
above the dwell timers, and `FeasibleEvEnergyWh <= 0` soft, subject to them — with the hard gate
already swallowing the soft one, since the energy it tested was `min(want, feasible)`. One gate now,
on `NextFeasibleWindow is null || FeasibleEvEnergyWh <= 0`, and it is the **soft** one. The hard
stops are promises — the battery's evening guarantee, the final guard, the session ceiling — and "no
window right now" is weather.

**Behaviour change to expect:** a day with no chargeable window used to end the session outright and
now pauses through `MinRunTime` like a passing cloud. The floor gate, the final guard and the session
ceiling are untouched and still cut a session short on their own terms.

### What the surviving figures mean

- **`ShortfallWh`** lost its EV term: `expectedHouse + batteryToFull − remainingPv`, i.e. how far
  today falls short of the house plus a full battery. Above zero the evening 100% is at risk. This is
  what the API's own doc comment already claimed — the code had drifted from the description, and
  this closes the gap rather than widening it.
- **The tab's headline changed kind.** A verdict — *"Today covers 9 of the 15 kWh you drive"* —
  became a forecast: *"Today gives the car about 9 kWh, in a window from 10:20 to 15:40."*

### What stays, and why it is not the same thing

The **session energy target**. A strict reading of "amounts live in `Targeted`" would take it too,
so the reason is now written in three places (the interface, the README table and `DECISIONS.md`) to
stop it being removed later by that argument: it is a **ceiling on one session**, not a request. It
resets per plug-in, it stands in for "charge to 80%" on a charger that cannot see the car's SOC, and
`Targeted` cannot express it at all — `Targeted` needs a departure time, and *"stop at 10 kWh,
whenever that happens"* has none. `Forecasted` is left with three runtime numbers, no two of which
answer the same question: one ceiling and two battery-protection numbers.

### Leaving cleanly

- **Three HA entities are retired, not merely dropped.** `daily_ev_target`, `day_outlook` and
  `ev_expected_today` are added to `RetiredDiscoveryTopics()`, the way the charge-mode select was in
  #89. Their configs are retained on the broker, so without that every existing installation keeps
  three ghosts nothing ever writes to again. `ev_expected_today` is not named in the issue but had to
  go with them: its figure left the plan, so nothing could publish it.
- **A breaking API change.** `evTargetWh`, `evExpectedTodayWh` and `outlook` leave
  `SolarDayPlanResponse`, and the `DayOutlook` schema leaves the document.
  `tests/Gleanvolt.Api.Tests/OpenApiContract.json` regenerated — the diff is exactly those four
  removals. The MCP repo's `contract/openapi.json` was refreshed with it and picked up two earlier
  drifts nobody had refreshed: `secretStore` on the health response (#215) and the four appended
  session-end reasons (#198).
- **`DailyEvTargetKWh` dropped from `appsettings.json` with no migration.** Bound options ignore
  unknown keys, so a leftover entry in an existing config file is silently ignored.

### The honest limit, written down

"No grid" is only as tight as the meter. The mode never *decides* to import — it modulates against
measured surplus and has no grid bridge. But on the reference installation the grid meter reads 0 W
on phase T, so roughly a third of the EV's load is invisible and the surplus the mode acts on is
optimistic while the car is drawing. Some import at the margin is a property of the measurement, not
of the plan.

### Tests

The suite is green at `-m:1` (1,850 across five projects: 95 / 538 / 456 / 388 / 373). Changed: the planner's two hysteresis
tests deleted with the thing they tested; its shortfall test split into the new meaning and its
complement; the controller's `NoChargeToday_Pauses` replaced by a pair that prove the pause and the
dwell-timer hold; the tab's verdict tests replaced by ones for the forecast sentence, the no-window
sentence and the pointer to `Targeted`; and a new theory in `HaDiscoveryTests` that each of the three
retired topics is in `RetiredDiscoveryTopics()` and in no discovery message.

---

## 2026-09-22 — One secret store: owner-only on Linux, DPAPI on Windows, and nothing called "encrypted" (issue #215)

Three files under the data directory were bearer-equivalent and plaintext, each doing its own file
I/O with its own idea of what protected it. This puts all of them behind one seam, names what
protects them in one sentence that appears in three places, and says that sentence honestly.

### The shape, and why it is not a cipher

The controller must come back from a restart with nobody present, so the key that decrypts a stored
secret has to be readable by this process, at boot, unattended. Every option that sounds stronger
breaks that: a key file beside the data is file A encrypted with a key in file B in the same backup;
ASP.NET Data Protection is the same thing wearing a framework (on Linux its keyring is plaintext XML
in the same directory); a passphrase at start is dead on arrival for a Pi in a cupboard;
`systemd-creds` needs the credential named in the unit and `ProtectSystem=strict` forbids the web UI
writing it. Full-disk encryption is the one that works against a stolen SD card and is not ours to
implement — it is now in the install docs instead. See `docs/DECISIONS.md` for the full record.

### What was built

- **`ISecretStore`** (`Gleanvolt.Core/Interfaces`) — `Read`/`Write`/`Delete`/`Describe`, by name, with
  `SecretNames` holding the three names. Nothing throws out of it: an unreadable secret is null
  (which every caller already turns into *sign in again*) and a failed write is false.
- **`FileSecretStore`** — one file per secret, `<directory>/<name>.json`, `0600` set on creation
  rather than after, temp-file-plus-rename so a power cut leaves one version or the other, and the
  temp file removed when a write fails so a secret is never left lying beside the target.
- **`DpapiSecretStore`** — composed over the file store rather than duplicating its I/O. Payloads
  carry a `GV-DPAPI-1:` marker, which is what lets a plaintext file be recognised and re-sealed
  instead of being handed to `Unprotect` and coming back as a crypto exception. `CurrentUser` scope,
  fixed entropy (not a key — a per-install value would be a key file by another name).
- **`SecretStoreSelection`** — a pure `(configured, isWindows, inContainer) -> choice + reason +
  warning`. Windows is two deployments: the zip/winget install gets DPAPI, the Windows container does
  not, because Nano Server's built-in account does not survive the container being recreated and a
  secret sealed to it is unrecoverable rather than stale. Explicit `Dpapi` in a container is honoured
  *with a warning* rather than overruled; explicit `Dpapi` off Windows is refused at startup.
- **`SkodaApiKeyStore` and `VwWebsiteSessionStore`** keep their types and semantics and stop touching
  the file system. Their two "could not be saved" messages no longer quote a path; they quote
  `Describe()`.

### The migration is that there is no migration

Both stores already wrote `<data>/vw-website-session.json` and `<data>/skoda-api-key.json`, and the
new store looks for exactly those names in exactly that directory. On Linux, Docker and the .deb an
upgrade finds its session where it left it and nobody signs in again. On a Windows install the first
read sees plaintext, returns it, and re-seals it — one line in the log, no interruption.
`SecretMigrationTests` writes the pre-#215 file formats by hand and asserts both come back.

### What changed outside the new files

- `Secrets:Directory` (default `data`, resolved against the content root like the SQLite stores) and
  `Secrets:Store` (`Auto`/`File`/`Dpapi`) replace `Vehicle:Website:SessionPath` and
  `Vehicle:Skoda:KeyPath`. Both old keys are now in `RetiredConfigurationKeys`, so a unit or `.env`
  that still sets one refuses to start naming the replacement — silently reading secrets from
  elsewhere would cost a fresh sign-in with nothing in the log.
- The systemd unit sets `Secrets__Directory=/var/lib/gleanvolt` in place of the two path lines.
  `PackagingTests` now covers `…Directory` settings as well as `…Path`, and accepts a writable root
  named as itself rather than only as a prefix.
- `Dockerfile.windows` sets `DOTNET_RUNNING_IN_CONTAINER=true` itself rather than trusting the base
  image, because that variable is what keeps DPAPI out of the container.
- `/health` gained `secretStore`; the web health page gained a **Secrets** row; the startup log gained
  a line naming the store and the reason. All three quote `Describe()`, and a test in each of the
  three suites asserts the word "encrypt" does not appear.
- `System.Security.Cryptography.ProtectedData` is a new package reference — DPAPI is not in the
  shared framework even on Windows.

### Verified

`dotnet test Gleanvolt.slnx -m:1` green (1853 tests). The worker started from
`src/Gleanvolt.Worker` and logged:

```
Secrets: owner-only files (0600) in the data directory, because this is not Windows. The data
directory holds bearer-equivalent secrets; back it up accordingly.
```

and the volkswagen.de feed wrote `data/vw-website-session.json` at mode `0600` — the same path and the
same mode as before the change, through the new seam. The DPAPI store's own round trip can only be
asserted on Windows and is skipped elsewhere; the decision that keeps it out of the container is a
pure function and is tested on every platform.

### Files changed

New: `src/Gleanvolt.Core/Interfaces/ISecretStore.cs`, `src/Gleanvolt.Infrastructure/Secrets/`
(`FileSecretStore`, `DpapiSecretStore`, `SecretStoreSelection`, `SecretsOptions`),
`tests/Gleanvolt.Infrastructure.Tests/SecretStoreTests.cs`,
`tests/Gleanvolt.Hosting.Tests/SecretStoreRegistrationTests.cs`.

Changed: the two vehicle stores and their options, `SkodaApiSignIn`, `VwWebsiteClient`,
`GleanvoltHostingExtensions`, `RetiredConfigurationKeys`, `StatusEndpoints`, `ControlContracts`,
`Health.razor`, `Program.cs`, `appsettings.json`, `packaging/linux/gleanvolt.service`,
`Dockerfile.windows`, `PackagingTests`, the affected test fixtures, and the docs
(`README.md`, `deploy/README.md`, `packaging/linux/README.md`, `packaging/winget/README.md`,
`docs/SUPPORTED_EVS.md`, `docs/DECISIONS.md`).

---

## 2026-09-03 — The release pipeline runs, on all three platforms (issues #145–#148, ahead of #149)

The first green run of `release.yml` in its current form. Every phase of #144 up to the tag is now
evidence rather than intent: run
[33730442784](https://github.com/mpospisil/gleanvolt/actions/runs/33730442784), dispatched with
`release=false`, four jobs, nothing permanent created.

### What the run proved

- **`version`** printed *"Product line 1.0, next free build 0"*. The next release is `v1.0.0`, decided
  from the repository and the tag list without anybody typing a number.
- **`build`** built, tested and packed the solution, and uploaded five `.nupkg` and five `.snupkg`.
- **`publish`** ran three legs, each on the platform its runtime identifier names, and each one
  **started the binary it had just built** — the first time anything in this pipeline has executed a
  produced artifact.

| Leg | Runner | Result |
|---|---|---|
| `linux-x64` | `ubuntu-latest` | four assertions green, zip 48 MB |
| `win-x64` | `windows-latest` | four assertions green, zip 51 MB |
| `linux-arm64` | `ubuntu-24.04-arm` | four assertions green, zip 46 MB |

Every leg reported the same four lines: the process survived an unreachable inverter and charger,
`/api/v1/health` answered 200, `/_framework/blazor.web.js` answered 200 with 200,645 bytes, and the
running build reported `1.0.0-dev` in the log and on `/health`. The Windows binary logged
`Gleanvolt 1.0.0-dev (e006d89) starting.`

### Things worth knowing

- **The unknowns from #147 are settled.** All three runner labels resolve; `Compress-Archive` produces
  a zip on the Windows leg that unpacks and runs; `actions/setup-python` works on `ubuntu-24.04-arm`;
  and a named IANA timezone (`Europe/Prague`) resolves inside a self-contained build on Windows and on
  arm64 alike, which is the ICU question that phase existed to ask.
- **A cross-compiled arm64 binary is no longer taken on faith.** It is built by an arm64 toolchain and
  started on an arm64 machine before it ships.
- **This retroactively closes #145's "done when".** That phase asked for a green dispatch with its
  artifacts listed, against a file that had been rewritten since its only run. Three phases of edits
  later, the run finally happened, and the artifact set is the three zips and the ten packages.
- **`release` was skipped**, which is the point of `release=false`: no tag, no release, nothing that
  cannot be taken back.

### Still to do, and it is not a workflow's to do

`gh release list` is empty and no `v*` tag exists. Cutting one is #149, and the half of it that
matters most — downloading from the releases page in a browser on a machine that has never had .NET
installed, and running it — is a human act by design. `docs/RELEASING.md` is the procedure.

---

## 2026-09-08 — The week is in, the handover is made, and the first reading of it was wrong (issue #141)

Both feeds ran 2026-09-02 22:28 → 2026-09-08 21:24. **Handover accepted**: `Vehicle__Enabled=false`,
the Home Assistant automation stopped, the portal feed left on. No code deleted.

### What the week measured

- 564 read attempts, 547 produced a reading (97%). 13 `SessionExpired`, 3 `UnusableData`, 1 transient.
- 76 distinct capture times, 59 of them forward. Median gap 59 min, longest 14 h 16 m, 30 of 58 gaps
  over 45 minutes.
- **132 steps backwards**, worst −2 d 20 h.
- **193 sign-ins**, median session 1 h 00 m.
- `settings.target_soc` 80% on every read; charge-time-remaining on every read; **plug state on none**
  (568 of 568 `Unknown`).
- Ten feed starts, so the run was **not** the unattended week the issue asked for.

### The correction, which is the point of this entry

The first pass **declined** the handover, on the portal's reading being a median of 5 h 10 m old when
it arrived and only 3% of reads under half an hour. That is disqualifying against a live feed, and the
feed it was compared with was assumed to be live rather than read.

It was not. The retained MQTT message at that moment was 4 h 26 m old while the portal held one an hour
old. Six of seven MQTT capture times then turned out to match a portal capture within ninety seconds —
**the two feeds carry the same car reports**, by different roads, and the five-hour median is the car's
own reporting cadence rather than either feed's lag.

Two things worth carrying forward:

- **A comparison measures both sides or it measures nothing.** `VehicleFeedComparison` counted the
  portal exactly as designed; what no instrument could do was stop one column being read as a verdict.
- **The MQTT feed's per-reading line is `Debug` and the portal's is `Information`**, so a week of one
  is invisible in a production log while the other is fully recorded. That asymmetry is what made the
  wrong reading easy, and it should be levelled before another feed is judged this way.

### What this leaves behind

- `/vehicle-feeds` and the dashboard's per-feed sections are now **dead surfaces**: both are gated on
  two feeds having been seen, and there is one. They come out, and the parts still worth having with a
  single feed — cadence, coverage, and the regression counter — move to the portal page.
- Nothing arbitrates a backward step any more except the holder's own max-wins rule, which still
  refuses an older capture with one feed. That is what makes the handover safe, and it is the reason
  the regression counter has to survive the cleanup.
- The plan can still compute an SOC target from a stale reading; with one feed there is no second
  opinion to correct it. A freshness guard is the follow-up that matters most.

---

## 2026-09-02 — A feed going backwards is not a feed repeating itself (issue #141, follow-up)

The reference install's first evening: the portal answered all ten reads and produced **one** new
capture time. `14:51Z` on the first two reads, then `10:29Z` on the seven after — four hours further
back than a snapshot it had already shown us, and then `10:32Z`.

The tally called all nine of those **repeats**, because it counted "not newer than this feed's last"
as one thing. Repeats read as harmless, and the column's own note said "the same bundle again, or a
retained message replayed" — which was not what had happened.

### What changed

- `VehicleFeedTally` splits `Repeats` from `Regressions`, and carries `WorstRegression`, the largest
  step backwards seen. `Repeats` stops being `Offered - Captures` and becomes a counted field;
  `NotNews` is the sum, and `Offered = Captures + NotNews` is asserted.
- `/vehicle-feeds` gains a **Went back** column — the count, the worst step beside it in parentheses,
  and the cell marked when it is non-zero.

### Things worth knowing

- **The two failures want opposite reactions.** A repeat is a feed with nothing new to say, which for
  a batch portal and a parked car is the expected state. A regression is a feed reaching back past
  something it has already delivered, which is what a continuous data request that has stopped filling
  looks like — and from every other angle (health, session, read count, HTTP status) it is
  indistinguishable from a quiet car.
- **The worst step is kept, not the last.** A timestamp jittering by a minute and a feed stuck on this
  morning are the same event count and different problems.
- **The high-water mark is still what ages.** A regression does not move the feed's last reading, so
  `LastCapturedAt` and the dashboard's per-feed age stay on the newest thing that feed ever produced —
  which is the honest answer to "how good is this feed's best account of the car".

### Verification performed

- **1487 tests pass** (7 new): the reference install's exact sequence classified one delivery, one
  repeat and two regressions; the worst step kept across a small one and a large one; no worst step at
  all for a feed that has never gone backwards; and the invariant that every reading is a delivery, a
  repeat or a step backwards and nothing else.
- The page is asserted to show the column, the worst step, and to leave it blank for a feed that only
  repeats itself.
- One existing test built a `VehicleFeedTally` field by field and broke on the new parameters. It now
  derives one from a real tally with `with`, since this record is a long positional list that keeps
  growing.

---

## 2026-09-02 — Each feed's own account, on the card (issue #141, follow-up)

The first two hours of running both feeds on the reference install produced the case this is for: the
portal signed in, answered every time, reported one session and no errors — and handed back the same
16:51 delivery nine times running. On Health it read as a healthy feed. On the dashboard it was
invisible, because `VehicleStateHolder` keeps one reading and the MQTT feed was ahead of it all
afternoon.

### What changed

- `VehicleFeedTally.LastReading`: each feed's own most recent reading, which the tally already tracked
  privately in order to measure cadence and was throwing away on the way out.
- The dashboard gains **What each feed says** — one section per feed, headed by the name that feed
  puts on its readings, with battery, age, range, time left, charge state and plug state. The section
  for the feed the card above is quoting says so; the other says how many readings it has had held
  back as older.
- Shown once two feeds have been seen, and **kept** shown afterwards even if one goes quiet.

### Things worth knowing

- **Healthy and delivering are different questions.** A feed can sign in, answer, and report nothing
  new for hours. The four-state card (#140) answers the first; only a per-feed reading answers the
  second, and until now nothing on any surface did.
- **A feed that stops keeps its section.** Its last reading sits there with a visibly growing age
  beside the other feed's fresh one, which is the whole point of looking. A section that vanished
  would take the evidence with it.
- **Single-feed installations gain nothing and see nothing.** With one feed the card above already is
  that feed, so a section would be the dashboard saying the same thing twice.
- **The reading everything else uses is unchanged.** These sections are display; no plan, no charge
  decision and no Home Assistant entity reads them, and the holder still keeps exactly one state.

### Verification performed

- **1478 tests pass** (7 new): the sections absent with one feed and present with two, both accounts
  on the page including the one the holder discarded, the quoted feed named, a nine-hour-old feed
  keeping its section with its age growing, and a field one feed carries and the other does not.
- The tally is asserted to keep the losing reading, and to not let a re-delivered older bundle replace
  a newer one.

---

## 2026-09-02 — Two feeds, counted, and a handover made by configuration (issue #141)

Phase 3 of #137, and the only phase whose deliverable is a measurement rather than a feature. What
ships here is the instrument and the handover path; the numbers are the reference install's to produce
over a week, and `docs/DECISIONS.md` carries the table they go into.

### What changed

- `VehicleFeedComparison` (Core): counts every reading offered to `VehicleStateHolder`, grouped by the
  name the feed put on it. Per feed — deliveries, repeats, superseded, the shortest/mean/longest
  interval between deliveries and those intervals bucketed, plus per-field coverage. Across feeds — the
  signed difference between their states of charge where two captures land within half an hour.
- `VehicleFeedReport`, `VehicleFeedTally`, `VehicleFeedPair`, `VehicleSocAgreement`: the snapshot it
  hands out, immutable and safe to render.
- `VehicleStateHolder` **owns** the comparison and records into it on every `Set`, taken or not.
- `/vehicle-feeds` (Web): the page those figures are read off, and the one to copy into `DECISIONS.md`.
  Nav gains it; **Health** links to it.
- `VehicleMqttWorker.DefaultSourceId` = `"mqtt"`: a payload that did not name itself is labelled, so a
  reading off the topic can be told from the manufacturer feed's. The payload contract is untouched.
- `VehicleFeedDiagnostics` gains `TargetSocReadings` and `TargetSocPercent`, and
  `VwGroupUpdateService` records them: the car's own charge limit is not part of a `VehicleState` and
  #141 still has to say whether it arrives.
- README, `docs/VW_PORTAL_SETUP.md` (a new *Step 8*) and `docs/DECISIONS.md`: the week, the four
  questions, and the handover as two settings and a stopped automation.

### Things worth knowing

- **The comparison lives inside the holder, not beside it.** The holder discards a reading older than
  the one it has and returns false — so a feed that is consistently *second* leaves no trace anywhere
  else, and that is exactly the finding that would decide the handover. Owning it there also means it
  cannot miss the first readings by being resolved out of the container too late.
- **A reading is not a delivery.** The portal is asked every fifteen minutes and will hand back the
  bundle it handed back last time; a retained MQTT message is replayed on every reconnect. Cadence is
  measured between *distinct* capture times, and a re-delivery is counted as a repeat — otherwise the
  page would be reporting our polling loop rather than the car.
- **Everything is since the process started, deliberately.** Persisting it would make the measurement
  worse, not better: a gap that spans a restart is the restart, and folding the two together turns a
  deploy into evidence against the portal. The claim under test is an unattended week.
- **Agreement is reported twice and the parked half is the one that answers.** A parked car's SOC does
  not drift, so a difference there is one of the two feeds being read wrong; the same difference across
  twenty minutes of charging is the car charging. Without the split the second reads as the first. The
  mean keeps its sign, because a systematic offset is the finding and an unsigned average hides it.
- **The pairing window is wide (30 min) on purpose**, and the mean separation is printed beside every
  figure so a difference measured across twenty minutes is never mistaken for one measured at an
  instant.
- **The handover is `Vehicle__Enabled=false` and a stopped Home Assistant automation.** No code is
  deleted, no option retired, no test removed. There is no irreversible step anywhere in #137.

### Deliberately not done

- **The week itself.** Seven consecutive days of both feeds on the reference install is the
  measurement, and it cannot be produced by a commit. The `DECISIONS.md` table is left empty rather
  than filled with plausible numbers.
- **No persistence for the tally.** See above: per-process is the honest window, not a limitation to be
  engineered away.
- **No new Home Assistant entity.** This is a question asked while deciding, not a thing to alert on.
- **No `settings.target_soc` gate.** #101 keeps its own trigger; this only records whether the field
  arrives.
- **No change to what consumes a reading.** Still advisory, still guarded by `MaxAge`, still on no
  hardware path.

### Verification performed

- **1473 tests pass** (31 new). The comparison is tested on the things that would quietly ruin the
  measurement: a re-delivered bundle counted as a repeat rather than a delivery, an older reading not
  dragging the cadence backwards, the superseded count attributed to the feed that lost, a systematic
  offset keeping its sign whichever feed arrived second, and a charging car kept out of the parked
  subset.
- The page is rendered through the real holder: two feeds delivering, an offset shown with its
  direction, sign-ins called out past one, a never-reported target SOC said outright, and the
  "nothing has been offered yet" state naming both switches.
- `VwGroupUpdateService` is asserted to keep the target SOC from a live-capture fixture (80%) that the
  reading itself cannot carry.
- The composition root is asserted to hand out **the holder's own** comparison rather than a second one
  that would see nothing.
- **Not yet run for a week on the reference install.** That is the deliverable this enables, not one it
  contains.

---

## 2026-09-02 — The car arrives on its own clock, and the card names which of four states the feed is in (issue #140)

### What changed

- `IVehicleUpdateService` (Core): one manufacturer feed for one configured car — `VehicleId`,
  `Manufacturer`, `Health`, `NextDelay`, `FetchAsync`. Nothing more. No credential abstraction, no
  capability taxonomy, no auth-model enum: one implementation exists and cannot tell you what a second
  one wants.
- `VehicleSourceHealth` + `VehicleSourceState` (`Ok | Degraded | NeedsOwner`) with a sentence: the
  state for an automation to compare, the sentence for a person to read.
- `VwGroupUpdateService` (Infrastructure): Phase 1's client behind the contract. Holds one
  `HttpClient`, one cookie jar and one session for the life of the process; signs in again only when
  the portal bounces it; asks every fifteen minutes.
- `VehicleUpdateWorker` (Hosting): one loop per service on the delay that service asks for, writing to
  `VehicleStateHolder`. Owns cancellation, the log line, a one-minute floor under any delay, and the
  rule that a blocked service is stopped rather than slowed.
- `Vehicle:DataAct:Enabled` (`VW_ENABLED` beside it), off by default. With it on, `VehicleMqttWorker`
  is **not registered**: two sources writing one holder is a race whoever wins it.
- The dashboard's vehicle card shows the car because it is *defined*, then which of four states the
  feed is in. `/vehicle-portal` and `VehicleMqttWorker` are untouched.
- Home Assistant gains **Car feed**: state `Ok`/`Degraded`/`NeedsOwner`, the sentence as a `reason`
  attribute, published only where a feed exists.
- A blocked feed is surfaced four ways: a band in the web UI's layout on every page, the dashboard
  card, a `Car feed` row on **Health**, and a **warning** repeated every six hours in the log.
- A one-time-code page is recognised **structurally** as well as by its prose: `OneTimeCodeField` on
  the login form, checked before the prose needles.
- **A read merges deliveries** (`VwGroupPortalClient.ReadAsync`): newest first, older ones only while
  the reading still has no SOC, capped by `Vehicle:DataAct:MaxDatasetsPerRead` (4). The button and the
  feed share the one path.
- A reading is dated by the newest snapshot that **contributed** to it, not by the newest downloaded.
- Both surfaces report what was recognised *and* its raw value, the reports dropped as undated with
  their field names, and the delivery's own facts on a failure as well as on a success.
- **Health carries the feed's own running**: reads of attempts, session age and sign-in count, next
  read due. Through `IVehicleFeedDiagnostics`, a *second* interface — `IVehicleUpdateService` stays at
  five members, because a push-based feed has neither a session to age nor a next-due time.

### Things worth knowing

- **The interval is the service's, and that is the whole shape of the contract.** Fifteen minutes is
  the portal's own delivery frequency; a Tesla that has to be woken to answer would want something
  else entirely, and no figure in the host could be right for both. `NextDelay` is re-read after every
  fetch, so a backoff is the service raising its own number rather than the host inventing one.
- **The session is held, and it is the first thing that can be measured.** #138 could not answer how
  long a portal session lives because nothing had ever kept one — the on-demand reader discards its
  cookie jar on every press. Every sign-in is timed against the previous one and logged. The figure is
  a lower bound by construction: we learn a session died only when we next use it.
- **Blocked is a full stop, not a longer interval.** `SignInRejected`, `OwnerActionRequired` and
  `NoDataRequest` set `NextDelay` to `Timeout.InfiniteTimeSpan` and the worker ends that loop. A
  password replayed at a real identity provider on a clock is how accounts get locked, and a consent
  screen polled forever is answered by nobody. The `/vehicle-portal` button is the retry.
- **`NoDataAvailable` deliberately does not back off.** A newly created data request takes hours to
  fill, and that is not a fault; backing off would then take hours more to notice that it had. The
  faults worth waiting out are the ones asking again makes worse.
- **Precedence lives in the composition root, not in either worker.** "The manufacturer service wins"
  cannot be expressed against a last-write-wins holder except by not subscribing the other source, so
  the decision is taken once where both are registered. `VehicleUpdateWorker` logs it at startup, since
  an MQTT feed that is configured and no longer used is otherwise silent.
- **The card's fourth row is the point.** *Stale* and *sign-in required* need opposite things from the
  owner, and a charger sitting idle is already the most convincing impersonation of a fault this
  controller can produce.
- **`VwGroupPortalClient` gained one event and no clock.** `SignedIn` says *that* it signed in;
  whoever cares what time it is timestamps it. That kept the measurement out of the transport.
- **The OTP guard had a hole worth closing.** `CanSignIn` exists because this client is named "GIS
  Consent Portal", so its ordinary email form says "consent" six times — but *every* rendered input
  counts towards it, hidden ones included. An OTP page re-rendering the address in a hidden `email`
  would therefore have read as an ordinary sign-in page: the identifier posted into a form wanting six
  digits, failing five pages later as a refused password. Stopped correctly, for the wrong stated
  reason, which sends the owner to their password instead of their mailbox. `OneTimeCodeField` closes
  it structurally. `code` is deliberately **not** in the list — it is OAuth's own parameter name, and a
  false positive would abort a working sign-in, which is worse than the false negative it prevents.
- **Warning once is not warning.** A container log is read days later with `--tail`. The blocked feed
  repeats its reason every six hours; it is a log line and never a request, so "it stopped asking"
  stays literally true.

### Deliberately not done

- **No credential store, no second manufacturer, no interval setting.** The contract stays internal and
  unfrozen until there is a second service to argue with it.
- **Nothing on a hardware path reads the feed.** It reaches the holder, the dashboard and what an owner
  *asks* for; no charge decision sees it, and an installation with the feed off behaves exactly as it
  did before this existed — with a test that says so.
- **A blocked feed does not resume without a restart.** Deliberate: the thing that would make it resume
  is a human clearing a screen, and the button is how that is checked.

### What the first live read settled

- The reference ID.4's newest delivery: **47 fields, 2 recognised** — `mileage.value` 53,065 and
  `settings.target_soc` 80, both real values, neither a sentinel. No SOC, no range, no plug state, no
  charging state anywhere in it. The vocabulary was not the problem; the *delivery* was.
- The four fields in neither list are `car_captured_time` per report section, which the unrecognised
  list excludes by design. Everything is accounted for.
- `energy_contents.current_energy_content` and its maximal sibling were surfaced to answer whether a
  percentage could be divided out of them. **It cannot**: `328.5` of `738.0` is 44.5% against the `50`
  the same read's `battery_state_report.soc` gave. Not kilowatt-hours, and not the same quantity. Had
  the division shipped on the plausibility of the names, it would have been wrong by five and a half
  points, silently, in the number every kWh target comes from.
- **The merged read works on the reference car**: 4 of 30 deliveries merged, SOC 50%, charge state
  `CHARGE_STATE_NOT_READY_FOR_CHARGING` → `Idle`, `"9900s"` → 165 minutes, odometer 53,065, target SOC
  80. The newest delivery still carried none of it.
- The four deliveries spanned most of a day, not the hour the budget was justified with — the portal
  delivers when the car reports. Hence the dating by the SOC's own snapshot, and a span on the page
  that shows dates when its ends disagree about the day.

### Verification performed

- **1384 tests pass** (32 new). The service is driven against a fake portal that models a *session* —
  the identity provider's two forms, the vehicle list, the data request, the delivery list and a real
  ZIP built from the committed fixtures — so three fetches produce one sign-in, an expired session
  produces a second one with `lasted at least 03:00:00` in the log, a consent screen stops it asking
  and reaches no network on the next call, and a 502 backs off 15 → 30 → 60 minutes and no further.
- The worker's pacing is asserted on the delays it *asked* for, through a `TimeProvider` whose timers
  fire at once: no test waits fifteen minutes for anything.
- All four card states render, and the two that must not look alike do not. The layout band appears on
  a page that was already open (health changing between two polls), and stays absent for every state
  that clears itself.
- **1403 tests pass** after the follow-up: the code-field detection across seven spellings, an OTP page
  with a hidden `email`, OAuth's own `code` parameter left alone, and a blocked feed logging its reason
  three times while fetching exactly once.
- **Not yet run against the live portal on a clock.** The session-lifetime line is what the reference
  install will answer, and it is the reason the instrumentation shipped with the feature rather than
  after it.

---

## 2026-09-01 — The VW Group portal client (issue #139, Phase 1 of #137)

### What changed

- `src/Gleanvolt.Infrastructure/Vehicles/VwGroup/`: sign in, find the car, find the data, fetch the
  ZIP, and turn it into a `VehicleState`. Nothing that knows it is running inside a controller — no
  hosted service, no configuration binding, no dashboard. Those are Phase 2 (#140).
- Two classes touch the network (`VwGroupSignIn`, `VwGroupPortalClient`); everything else is pure and
  runs against committed fixtures. **No network in the test suite.**
- `VwGroupFailure`: `OwnerActionRequired`, `SessionExpired`, `SignInRejected`, `NoDataAvailable`,
  `UnusableData`, `Transient`, `VehicleNotFound`, `NotConfigured` — so a caller responds without
  parsing a message.
- `dotnet run --project src/Gleanvolt.Worker -- vw-probe`: the console harness. Prints a
  `VehicleState`, prints **every field the mapper did not recognise**, and with `--save-fixture`
  writes a sanitised bundle.
  > **Superseded.** The harness was removed once the web UI's `/vehicle-portal` page took over
  > proving a sign-in — a button beat four environment variables and a launch profile. The page
  > carries the unrecognised-field list; the `--save-fixture` sanitiser did not survive and is in
  > git history if it is wanted back.

### Things worth knowing

- **The tie-breaks are the work.** A download holds several snapshots, so "take the last row" is
  wrong. Sentinel filtering first — without it the newest snapshot wins by being newest even when it
  says nothing, throwing away a real value from an hour earlier. Largest-wins for the odometer, since
  a smaller later value is a partial snapshot rather than news. Last occurrence for everything else.
- **One vocabulary reads both layouts**, because a candidate name is matched on the last dotted
  segment as well as the whole name: `battery.stateOfChargeInPercent` and `stateOfChargeInPercent`
  need no separate tables, and two tables would be two things to keep in step.
- **The field names in `VwGroupFieldNames` are inference, and the code is built around admitting it.**
  They were written from what #137 and #139 record plus the one value already written down in this
  codebase (`CHARGE_STATE_CHARGING_HV_BATTERY`). The mapper therefore *reports what it did not
  recognise* and the harness prints it, so the first real download says what is missing in one glance
  instead of a week of wondering why the SOC is null.
- **Origin, not host.** `IsPortal` compares host *and* port. Against the real pair either would do —
  the portal and the identity provider are different hosts — but a stub that puts both on localhost is
  how this flow gets exercised without a car, and host-only matching declared victory on the authorize
  page. Found by running the harness end to end, not by review.
- **The sanitiser judges a reading by its `dataFieldName`, not by the property its value sits under.**
  The first version redacted `dataFieldName` itself, because the word "name" is in it — producing a
  fixture that proved nothing. The vocabulary is the thing the capture exists to record.
- **Sign-in is on demand, exactly once per call.** Not on a schedule: what a session's real lifetime
  is, is what the Phase 0 spike (#138) exists to measure, and "sign in when bounced" is the only
  policy that is right whatever the answer turns out to be. Once per call, so a refused password
  cannot become a loop.

### Deliberately not done

- **"Backoff matches what Phase 0 observed"** cannot be ticked: #138 has not been run, so there is
  nothing to match. Phase 1 classifies failures into kinds a backoff can be written against, and
  choosing the intervals stays where #137 puts it — the update service, in Phase 2.
- **The fixtures are synthetic**, and `Fixtures/VwGroup/README.md` says so rather than implying a
  capture. The structure they exercise is real; the spellings are what the first genuine download
  settles. `vw-probe --save-fixture` was how they were to be replaced; with the harness gone, that
  route needs restoring before a real capture can be committed.

### Verification performed

- **1286 tests pass** (47 new): both layouts, every tie-break, a missing SOC, an unrecognised charge
  state, a present-but-unusable value, an undated snapshot, one unreadable member of a bundle, a
  download that is not a ZIP; and on the transport side the consent screen, a CAPTCHA, an expired
  session signing in again exactly once, HTML where JSON was expected, a 5xx, and an account with two
  cars refusing to pick one.
- The harness was driven end to end against a stub portal and identity provider: two form pages, a
  401 recovered by re-signing in, five snapshots across two files, and the mapped state printed.

---

## 2026-09-01 — The API is readable in the browser too (issue #142)

### What changed

- An **API** section on `/pv-system`, after MQTT: whether the API is on, the base URL, links to the
  index and the OpenAPI document, the keys by name, and a pasteable `curl` with this installation's
  own address and key already in it.
- `ApiDisplayOptions` in `Gleanvolt.Web`, composed by the host from `ApiOptions` + `WebOptions` and
  registered **whenever the UI is enabled** — not inside the existing `if (api.Enabled)` block, since
  "the API is off" is what the section most often has to say.
- `GleanvoltApi.BasePath`, so the group, the index endpoint and the page all name `/api/v1` once.
- `Secret.razor` gained `Before`/`After`: the example call masks the key *inside* the command, and
  Copy still hands over the whole line.

### Things worth knowing

- **The gate was already built.** #143 put the "a secret reaches the UI only when a login is enforced"
  decision in the host; this reuses it verbatim — `web.AuthenticationRequired ? key.Value : null` —
  along with `Secret.razor`. Two surfaces, one rule, one component.
- **The address comes from the browser, not from `Web:Port`.** A hostname or a reverse proxy in front
  means the configured port is not necessarily the one that works, while the address that just
  delivered the page demonstrably is. `Web:Port` is still stated beside it when that address carries no
  port of its own, because the direct LAN address is `host:8090` whatever the proxy is doing.
- **`Uri.TryCreate(path, UriKind.Absolute, …)` succeeds on Unix**, as a *file* URI — so an unparsable
  base URI would have put `file:///api/v1` on the page. The scheme is checked explicitly. Caught by the
  fallback test, not by review.
- **The key table lists only real keys**, in name order: a configured-but-empty `Api__Keys__x` is not a
  key (`HasKeys` ignores it), and the order must not reshuffle between restarts.

### Verification performed

- **1239 tests pass** (21 new): the address derivation in five shapes including the file-URI trap; the
  composition's key gate in both directions, the paths coming from `GleanvoltApi`'s constants, several
  clients in a stable order, and nothing registered when the UI is off; and on the page — off, one key,
  several keys, the masked key revealing on click, and no key in the markup of an unauthenticated
  render.

---

## 2026-09-01 — The MQTT links are readable in the browser (issue #143)

### What changed

- An **MQTT** section on `/pv-system`, below Devices and The car: two links, kept apart, because
  `HomeAssistant` and `Vehicle` are separately optional and may be two different brokers.
- Home Assistant: broker, username, password, client id, discovery prefix, the device id **in force**,
  the topic prefix, the well-known topics with an in/out column, the status interval, and the
  retirement lists when an installation carries one. Battery hold's topics appear only when the
  feature does.
- Vehicle: the same connection block, plus the topic the worker *actually subscribed to*
  (`EvInfo.TelemetryTopic`), the staleness guard and the retry interval — and a plain statement when
  the feed is on with no topic, which is otherwise indistinguishable from a car that never reports.
- `MqttDisplayOptions` in `Gleanvolt.Web`, composed by the host from `HomeAssistantOptions`,
  `VehicleOptions`, `HaDiscovery`, `EvInfo` and `WebOptions`, and registered whenever the UI is
  enabled — "MQTT is off" being the thing the section most often has to say.
- `HaDiscovery` is now a **singleton the worker resolves** rather than one it constructs, and gained
  `ClientId`, `DeviceId` and `WellKnownTopics()`. `VehicleMqttWorker.ClientId` likewise.
- `Secret.razor` — masked, with Reveal and Copy — and `wwwroot/js/clipboard.js` behind it.

### Things worth knowing

- **The password gate is the host's, not the markup's.** `MQTT_PASSWORD` is the account that publishes
  to the `.../set` topics, and the UI is an open LAN dashboard until a `Web:PasswordHash` exists. So
  the record is built with a null password unless a login is enforced: the page cannot disclose what
  it was never given. See the decision record of the same date.
- **The topic strings have one owner.** Composing `{prefix}/battery_hold/set` in the host would have
  passed every test written against literals and rotted at the next rename, so the page is fed
  `HaDiscovery`'s own output and a test asserts they are the same strings rather than equal-looking
  ones.
- **The vehicle topic is the car's, not the feed's.** `VehicleOptions.Topic` still exists as a
  property but its configuration key is retired and refused at startup; reading it would have put a
  value on the page that nothing acts on.
- **The device id shown is the one in force.** Empty means "take `Pv:Id`", and that rule stayed in
  `HaDiscovery` rather than being re-derived by the composition.
- **Liveness is deliberately absent.** Every value here was read at startup, and nothing on the page
  knows whether the broker answered. The section says so rather than letting a correct configuration
  read as a working link; surfacing `IMqttClient.IsConnected` on `/health` is its own issue.

### Verification performed

- **1218 tests pass** (29 new): the composition's password gate in both directions, an anonymous broker
  not reading as a withheld one, the topics being `HaDiscovery`'s, the device id fallback, the vehicle
  topic's provenance, a feed with no topic, one broker versus two — and on the page: both links off,
  battery hold on and off, the masked secret revealing on click, and no secret in the markup of an
  unauthenticated render.

---

## 2026-08-26 — A quoted plan can be edited and charged to (issue #128)

### What changed

- `TargetedChargeConstraints` (`NotBefore`, `NotAfter`, `ForbiddenWindows`, `MaxGridEnergyWh`) on the
  `TargetedChargeRequest`, honoured by `TargetedChargePlanner` on every poll.
- Time limits are applied by **narrowing the slice list** the whole planner flows from, reusing the
  `Within` proration the just-in-time hold already uses. The grid cap is a budget the pacing draws
  down.
- `editable` on the preview response, and the same field accepted on the request body — so the preview
  and the start take the identical body, and `/charging/start` gains it for free.
- `POST /charging/start/targeted`, which quotes the plan before committing so impossible limits are a
  400 with the reason rather than a charge that quietly delivers nothing.
- `planId`: a self-describing token carrying the quoted forecast's timestamp. No server-side basket, so
  nothing to expire and nothing a restart loses.

### Things worth knowing

- **Reserve before you narrow**, or the home battery's whole claim lands in the hours the owner allowed
  the car.
- **Pace to the window that exists.** `hoursLeft` measured to the deadline, so a `notAfter` ending the
  window early paced over hours the charger could not run in. Caught by a test asserting a real
  shortfall, not by review.
- **A grid cap must not cut solar.** The first version capped by asking for less energy overall, which
  reduced both. Caught by the "cap of zero is sun-only" test.
- **The additive shape was the second attempt.** The first wrapped the preview body in a new object and
  would have broken every existing caller of `/plans/targeted/preview`.

### Verification performed

- **1158 tests pass** (22 new): every constraint in both directions, a slice straddling a boundary
  trimmed rather than dropped, a window in the middle leaving a stretch either side, the pack's figures
  untouched by the car's limits, and the round-trip no-op — quote, send it back unedited, get the same
  plan.
- The `OpenApiContract.json` diff is **purely additive**: one new path, and optional fields on three
  existing schemas. Nothing existing changed shape.
- **Not yet verified on hardware.** Nothing changes for a caller that never sends `editable`, which is
  the first thing to confirm after a deploy.

---

## 2026-08-26 — The source's comments reach the OpenAPI document, enums included (issue #126)

The README claimed the XML comments were the document's descriptions. True for properties; false for
every enum, and false for everything in `Gleanvolt.Core`.

### What changed

- `GenerateDocumentationFile` moved from `Directory.Build.targets` (where it silently did nothing —
  see the decision record) to `Directory.Build.props`, unconditionally. Every `Gleanvolt.*` assembly
  now has its `.xml` beside its `.dll`, in `bin/` **and** in `publish/`.
- `XmlDocumentation` reads those files at runtime; `XmlDocumentationTransformer` is a **document**
  transformer that gives each enum its type summary plus a legend naming every value as it appears on
  the wire. It only ever fills blanks.
- `EvChargerStatus` was documented with `//` comments, so nothing could read it at all. Now XML,
  including the distinction that matters: `SuspendedEv` is the car stopping and counts as finished,
  `SuspendedEvse` and `ChargePaused` are the charger's doing — usually ours — and must not.
- Fixed the seven broken doc references the newly-enabled warnings surfaced, one of them mine from
  #122 (a `<param>` naming a parameter that does not exist).
- CS1591 and CS1573 are suppressed — both fire on a deliberate habit. **CS1572 and CS1574 are not**:
  those are documentation that is *broken* rather than absent, and they put dangling references into
  the document.

### Things worth knowing

- **An `IOpenApiSchemaTransformer` is never invoked for a hoisted enum component.** It registers, it
  runs, it changes nothing. That is why this is a document transformer.
- **The wire shape did not move.** `OpenApiContract.json` is byte-identical: this adds descriptions and
  nothing else.
- **The `<b>` tags in a generator-produced summary survive into the description.** Harmless — OpenAPI
  descriptions are CommonMark, which permits inline HTML — but it is why a type summary and the legend
  below it are not formatted identically.

### Verification performed

- **1136 tests pass** (5 new, of which 3 read the served document): every enum described, every schema
  property described bar `ProblemDetails`, and a spot check that a Core enum's summary survives the
  trip through a referenced assembly's XML.
- A clean solution rebuild emits **zero warnings**.
- `dotnet publish` was checked explicitly, because the alternative is a feature that works on a
  developer's machine and not in the container.
- **Not yet verified on hardware**, and there is little to verify: the document is generated the same
  way in the container, and `/api/v1/openapi.json` is the check.

---

## 2026-08-26 — The car is described once (issue #124)

The car's facts were scattered across two sections that are about other things, and three of them were
not the car's at all — they were the charger's, borrowed.

### What changed

- `EvOptions` / `EvInfo` in Core, `EvResolver` in Hosting: the `PvSystemInfo` pattern applied to the
  vehicle. One section, validated at startup, every problem collected and reported together.
- `ChargingLimits.Intersect` — the higher floor, the lower ceiling, the fewer phases — in **one**
  place, and the six call sites that used to read `ChargeControl` directly now read it: the power
  converter, the live-solar, forecast, targeted and fast controllers, and the fast charge's scheduler.
- `Vehicle:BatteryCapacityKWh`, `Vehicle:ChargeEfficiency` and `Vehicle:Topic` moved into `Ev`, and are
  **refused at startup** through `RetiredConfigurationKeys` naming the replacement.
- Surfaces: `/pv-system` gained a car section with a three-column table (the car / the installation /
  in effect), `/api/v1/vehicle` gained `vehicle` beside the reading, and the startup log now says which
  car it thinks it has, the way it already says which installation.

### Things worth knowing

- **`.env` variable names are unchanged.** `deploy/docker-compose.yml` maps `VEHICLE_BATTERY_CAPACITY_KWH`
  and friends to the new keys, so an existing `.env` needs no edit — only the compose file the deploy
  script copies. New `EV_PHASES`, `EV_MIN_CHARGING_CURRENT_AMPS` and `EV_MAX_CHARGING_CURRENT_AMPS` are
  available and default to unset.
- **Empty strings bind to `null` for `int?`**, which the compose defaults rely on. Verified with a test
  rather than assumed — if it threw, every default deployment would fail to start, and only on the Pi.
- **`EvInfo.Unknown` is a value, not a null.** `IsConfigured` is judged on the values, because the
  shipped `appsettings.json` produces an all-empty entry and that must read as "no car described".

### Verification performed

- **1133 tests pass** (33 new): the intersection in every direction, the resolver's refusals, that an
  absent section leaves the composed band untouched, that a retired key is refused, and that the
  registered `ChargePowerConverter` is built on the car's phases rather than the wallbox's.
- The checked-in OpenAPI contract was regenerated; the diff is `EvResponse` and `vehicle`.
- **Not yet verified on hardware.** The reference install's car matches its wallbox, so nothing there
  will change — which is itself the thing to check: the deploy should be a no-op behaviourally, with
  the new startup line naming the car and `/pv-system` showing the band.

---

## 2026-08-26 — A fast charge can be told when you leave (issue #122)

`FastNoBattery` charged the moment it was pressed, so a car asked for 90% at 22:00 sat at 90% for nine
hours before anybody drove it. It now takes an optional departure and waits.

### What changed

- `FastChargePlanner` in Core — `remaining ÷ power`, subtracted from the departure, giving
  `FastChargePlan`. No forecast, no surplus, no blocks, no pacing. It is deliberately the smallest
  file in `Strategies`.
- `FastChargeLimit` gained `DepartBy`; `FastChargeLimitFactory` validates it (past, beyond the
  horizon, or with nothing to time) and refuses `Full` + a departure, since there is no duration to
  work back from.
- `FastChargingController` gained two branches: **waiting** (pause, checked *before* the idle dwell —
  a car that drew earlier and is now held back draws nothing, so the completion dwell would otherwise
  end the very charge the plan exists to schedule) and **departure passed** (end, reporting what was
  delivered, matching `Targeted`).
- `FastChargeProvider` builds the plan each poll and remembers the car's observed draw across the
  pauses, which is what makes a deferred charge work at all — see the decision record.
- The hold now arms on the first charging cycle rather than on mode entry, and is idempotent so it
  cannot re-arm one the owner switched off.
- Surfaces: a `datetime-local` box on the Fast tab (hidden under `Full`), `departBy` on the API's
  `fast` body with the schedule under `fastCharge.schedule`, and a **Fast departure** text plus a
  **Fast start** sensor in Home Assistant.

### Things worth knowing

- **The departure box in HA accepts an empty value from the first commit.** That is #117 on the
  targeted entity; having been told once, shipping the same bug again would have been careless.
- **`SafetyMargin` and `MaxHorizon` are the targeted mode's**, shared rather than duplicated: "ready
  at 07:00 must not mean still charging at 07:00" is a fact about the owner's morning, not about which
  strategy is running.
- **A zero or NaN charge power yields no plan rather than a nominal one.** Dividing by something near
  zero defers the charge to the end of time — no error, no charge, flat car. Uncertainty resolves to
  charging.

### Verification performed

- **1100 tests pass** (53 new): the arithmetic and its edges, both controller branches in the right
  order, the observed-power stickiness, the three surfaces refusing the same things, and — the one
  that matters most — a poll-loop test asserting the hold is **not** armed while a deferred charge
  waits.
- The checked-in OpenAPI contract was regenerated; the diff is `departBy`, `schedule` and
  `FastChargeScheduleResponse`.
- **Not yet verified on hardware**, and two things need it: that a charge deferred overnight actually
  starts on time after hours of the mode sitting armed, and that the observed-power rule reads the
  ID.4's real draw rather than a taper. Also still open from #119's verification: with no car
  connected the charger did not hold `Fast`.

---

## 2026-08-26 — The fast mode's current is written when it is started, not a poll later (issue #119)

Observed on the reference install while verifying #119: starting `FastNoBattery` wrote the use-mode
and then commanded nothing, because the charger's read-back said `Stop` rather than `Fast` (no car was
plugged in). That precondition is correct and stays. But it exposed a second thing worth fixing on its
own: **the setpoint was only ever written by the control loop.**

### What changed

- `ChargeActions.StartAsync` now writes the fast mode's current straight after the use-mode write, for
  `FastNoBattery` only. Every other mode computes its setpoint from surplus or from a plan, and
  writing the maximum ahead of them would charge flat out for a poll interval.
- The figure comes from `FastChargingController.ChargeCurrentAmps` — the already-clamped constant the
  controller commands on every cycle — rather than being re-derived from configuration, so the value
  written at the press and the value commanded afterwards cannot be two different numbers.
- The device's own current is **read** before the write, so `EvChargerControl`'s existing hysteresis
  can skip a write that would not move the setpoint. "If it is not set" is decided there, where it
  already was.
- A failed setpoint write logs a warning and the start still succeeds: the use-mode is written, the
  mode is selected, and the control loop commands the same current seconds later. A failed *use-mode*
  write still stops everything, and the setpoint is then never touched.

The gap this closes is easiest to see after a completed charge. The mode ends by writing
`PauseCurrentAmps` — 0 A on this install — so the next fast charge began at the pause current and
stayed there until a poll completed: the charger in `Fast`, the car told to take nothing.

### Verification performed

- **1047 tests pass** (8 new): the write happens for `FastNoBattery` and for no other mode, the
  use-mode goes first, a refused `Fast` leaves the setpoint untouched, and a refused setpoint still
  starts the mode.
- One test was reworked rather than written as intended: asserting "leaves a charger already at the
  maximum alone" through `FakeEvChargerControl` would have meant teaching that fake the real control's
  hysteresis, and the fake documents that it deliberately records every write. It now asserts what
  this layer actually owes the one below — the device's measured current handed over as `active` —
  with the skip itself left to `EvChargerControlTests`, which already covers it.
- **Not yet verified on hardware.** The observation that prompted this is still open: with no car
  connected the charger did not hold `Fast`. This change does not address that and does not claim to.

---

## 2026-08-25 — A fast charge takes an amount, and its hold obeys the switch (issue #119)

`FastNoBattery` charged until the car said stop, and armed a discharge hold nobody could turn off.
Both are now askable: an amount to stop at, and a switch that means something for the length of the
charge.

### What changed

**The amount** — `FastChargeBasis` is `Full` (the default, and the mode's previous behaviour),
`Energy`, or `Soc`.

- `FastChargeLimit` and `FastChargeProgress` in Core, composed by `FastChargeLimitFactory` — the one
  door the web tab, the HTTP API and the Home Assistant button all go through, so the three cannot
  disagree about what is valid. A separate record from `TargetedChargeRequest` rather than a reuse:
  `DepartBy`, `Priority`, `TailEnergyWh` and `RestSocPercent` would be null here forever.
- The SOC → kWh conversion reuses `VehicleTargetEnergy` and happens **once, at activation**. The pack
  figures moved into `VehiclePackLimits`, which `TargetedChargeRequestLimits` now projects, so the two
  factories cannot drift on what a capacity means.
- `IFastChargeSelector` holds the limit at runtime (not persisted, like the mode and the targeted
  request); `FastChargeProvider` meters delivery from activation with an `EnergyIntegrator`.
- `FastChargingController` gained one branch, checked **before** the idle dwell so a car that stops at
  the moment it reaches the number is reported as "target reached" rather than as its own limit.
  Nothing about the ending path changed — `SessionComplete` → `Stop` → `Off` is as it was.
- Surfaces: a basis selector and box on the Fast tab (the SOC option withheld without a capacity *and*
  a reading), an optional `fast` on `POST /charging/start`, and three HA entities beside the
  **Charge fast** button, which keeps its object id.

**The hold** — armed on mode entry **through** `IBatteryHoldSelector`, released whenever the mode
stops driving.

- The old arrangement returned `true` from `AutoHold`, which the loop OR-ed over the owner's switch.
  That made the mode's hold a floor: turning the switch off mid-charge moved it in Home Assistant and
  changed nothing. Worse, the HA switch publishes `BatteryHoldActive` rather than the request, so the
  switch read `ON` while the selector read `false` — and the owner's OFF was a `Set(false)` no-op that
  raised no event and was silently discarded.
- The release is keyed on **the mode no longer being FastNoBattery**, not on a list of endings — the
  arrangement `Targeted`'s hold already uses. That covers Off from all three surfaces, the car's own
  limit, the amount, and an unplug, without a branch per case.
- `AutoHold` is now evaluated **before** the switch is read rather than inlined into the `||`:
  short-circuiting on an armed switch would skip the release that runs inside it.
- A hold the owner had on *before* the charge is released with it. Deliberate, documented, and the
  one existing test that asserted the opposite was rewritten with the reasoning in it.

### Verification performed

- **1039 tests pass** (63 new): the factory's refusals, the controller's branch ordering, the meter's
  count-from-activation rule, and one poll-loop test per way a fast charge can end — each asserting the
  hold is released.
- The three surfaces are covered separately, because the point of the shared factory is that they
  refuse the same things: the tab renders and refuses, the API returns 400 with the reason, the HA
  button logs and starts nothing.
- The checked-in OpenAPI contract was regenerated; the diff is `fast`, `fastCharge`,
  `FastChargeBasis`, `FastChargeLimitBody` and `FastChargeResponse` and nothing else.
- **Not yet deployed.** Two things only the hardware can settle: whether the released hold really lets
  the pack serve the house again within a poll, and whether the delivered figure at the charger lands
  where the car agrees it should. The hold's *effectiveness* on this inverter remains the separate
  open question `ResidualDischargeWatts` and the breach warning exist for — this issue was about the
  control being honest, not about the pack finally obeying.

---

## 2026-08-25 — The departure box can say "nothing" (issue #117)

Home Assistant logged an `ERROR` every time the controller reported that it had no departure to work
to — on every connect, and every time a targeted session finished. Fourteen of them in the reference
install's log, and it had been there since the entity was added.

### What changed

- **The pattern on the departure text now admits an empty value**:
  `^$|^(\d{4}-\d{2}-\d{2}[ T])?\d{1,2}:\d{2}$`. Not slack in the validation — the empty string is
  the state the box spends most of its life in, because the controller publishes it whenever no target
  is in hand. A pattern that could only express *present* values turned an ordinary state into an error
  in somebody's log.
- **An empty command clears the pending departure** rather than being logged as unparseable. Now that
  the entity can express "nothing", someone can send it, and it has to mean something coherent:
  activating afterwards finds nothing to activate.
- Nothing was needed for the retained empty payloads already on brokers. They are republished on every
  connect and simply stop being rejected.

Dropping the pattern altogether would also have silenced it and lost the typo check in the browser for
no gain; publishing a placeholder like `--:--` would have made the field's contents a lie about what
was requested. `TryParseDeparture` remains what actually decides, as the comment beside it always said.

### Verification performed

- **976 tests pass** (10 new): every state the box can be in matches the published pattern — the empty
  one above all — every obvious typo still does not, and clearing the box clears the departure.
- The pattern checked under **Python's** `re.fullmatch`, which is what Home Assistant validates with
  rather than .NET's engine: empty, `07:00`, `7:00`, `2026-08-11 07:00` and `2026-08-11T07:00` all
  match; `tomorrow`, `07`, a bare space and `07:00 please` do not.
- Not yet deployed. The error is only observable against a real Home Assistant, so the check that
  settles it is the reference install's log after the next deploy.

---

## 2026-08-25 — The site is reportable (issue #111, phase 4)

The installation had a description and two surfaces that knew it: the startup log, and one web page.
A program asking "what am I connected to?" still had nowhere to ask, and two browser tabs onto two
roofs were indistinguishable.

### What changed

- **`GET /api/v1/site`** — id, name, address, coordinates, bearing, tilt, capacity, inverter capacity,
  loss factor, install date, and the devices with their models, addresses, ports and unit ids. Behind
  the key like everything except the index: this is the configuration of somebody's house, down to the
  addresses of the two devices that can be written to. It needs no probe and has no failure mode —
  configuration is resolved once at startup, so if the host answers at all, the site it answers about
  is the one it booted with.
- **`/api/v1/health` reports `systemId` and `systemName`.** A monitor polling several controllers gets
  otherwise identical payloads, and "is it working?" is only useful once you know whose.
- **The web UI carries the system's name** in the header beside the product's, and in the browser tab —
  `Dashboard — Home Roof`. A `SiteTitle` component rather than a line per page: eight pages spelling
  out their own suffix is eight chances for one to drift. The sign-in page keeps the product name; it
  is reached before anyone has signed in.
- `OpenApiContract.json` regenerated — the diff is exactly `getSite`, `SiteResponse`,
  `SiteDeviceResponse` and the two health fields, which is the review that snapshot exists for.

### Deliberately not done

The issue also asked health to report **reachability per device**. There is no per-device signal in
`Gleanvolt.Core` to report: the poll loop reads both devices in one cycle and a failure is logged for
the cycle, not for the device. Producing one means the loop tracking last-success per device and
publishing it — a different change, about device health rather than about the site being reportable.
Left for its own issue rather than half-built here.

### Verification performed

- **965 tests pass** (6 new): every field of `/site` including the devices, the endpoint refusing an
  unauthenticated caller, health naming the system, and the served dashboard carrying
  `<title>Dashboard — Home Roof</title>`.
- A shared `PageTest` base registers the installation for the page fixtures — without it a page test
  compiles, renders nothing and reports a missing service, which is a poor way to find out.

---

## 2026-08-25 — The system's name reaches MQTT (issue #111, phase 3)

Two installations could not share a broker: every topic was `solax/solax_controller/…` with both
segments hard-defaulted, so the second controller to connect overwrote the first.

### What changed

- **Topics are namespaced by the PV system**: `{BaseTopic}/{Pv:Id}/…`, with `BaseTopic` now defaulting
  to `gleanvolt`. `Pv:Id` is **required once `HomeAssistant:Enabled` is true** — it is the topic
  segment — and still optional for a controller-only deployment, which publishes nothing.
- **The Home Assistant device is named after `Pv:Name`**; `HomeAssistant:DeviceName` is retired.
- **`unique_id` deliberately does not follow `Pv:Id`.** It stays `{HomeAssistant:DeviceId}_{objectId}`,
  and the discovery topic keeps the same node id, so an existing installation's entities are *updated
  in place* — new state topics, same identity, same history. `DeviceId` empty now means "take `Pv:Id`",
  which is what a fresh system wants; `deploy/docker-compose.yml` pins `solax_controller`, which is what
  every deployment that already exists created its entities under.
- **`HomeAssistant:RetireDeviceIds`** blanks the retained discovery configs a former id left on the
  broker — built by swapping the node-id segment of the configs this build publishes, so it cannot go
  stale when an entity is added. **`HomeAssistant:RetireTopicPrefixes`** clears retained state under a
  prefix no longer published on.
- The MQTT client id is now per system rather than per unique-id root: two installations on one broker
  must not fight over a session.
- `deploy/` gains `HA_DEVICE_ID`, `HA_RETIRE_DEVICE_ID` and `HA_RETIRE_TOPIC_PREFIX`, and
  `deploy/README.md` a *Renaming what Home Assistant sees* section — one table of which names are free
  to change and which one costs the history, plus the manual procedure that keeps it.

### Verification performed

- **960 tests pass** (13 new): every topic namespaced by the system id, two systems sharing no topic at
  all, the `unique_id` and the discovery topic *not* following the system id, an unset `DeviceId`
  taking it, the device page named after the system, a retired id having every config it left behind
  blanked (and nothing live blanked by mistake), retired prefixes clearing state topics but never
  command topics, and the startup refusal when the integration is on with no id.
- Not deployed. The Pi's `.env` needs `PV_ID` (it has one) and, for one deploy,
  `HA_RETIRE_TOPIC_PREFIX=solax/solax_controller` to clear the old retained state. `HA_DEVICE_ID` is
  pinned by the compose file, so its entities and their history are untouched — that is the claim to
  check first after deploying.

---

## 2026-08-25 — One section describes the installation; the old keys are refused (issue #111, phase 2)

Phase 1 added the `Pv` section and let the older keys keep winning, so that an upgrade could not
change how a running site behaved. This is the other half: the older keys are gone, and one that is
still set stops the worker.

### What changed

- **`Weather:Latitude` and `Weather:Longitude` removed** from `WeatherOptions`, `appsettings.json`, the
  compose file and both `.env.example`s. The weather section is about the *provider* now — its address,
  key, units and timeout. Which site the sky is over is a fact about the site.
- **The `Solax` section is gone.** `Solax:Inverter` and `Solax:EvCharger` were already replaced;
  `Solax:PollIntervalSeconds` became **`Controller:PollIntervalSeconds`**, because the inverter has no
  opinion about how often it is asked. `SolaxOptions` is deleted.
- **`RetiredConfigurationKeys.Refuse`** runs first in `AddGleanvolt`, before anything is bound: a
  retired key that is still set is a startup failure naming its replacement **in both spellings**,
  because the one an operator has to edit is almost always the `__` form. Ignoring it would be the
  expensive kind of quiet — a controller that starts, polls and charges against a default address while
  the operator's file names another one.
- **`PvSystemResolution` and `PvSystemNotices` are gone**, along with the page's *Configuration to
  move* section. They existed to carry a deployment across the transition; with nothing left to
  deprecate they would be machinery for a state that can no longer occur.
- **The deploy stack keeps its variable names where it matters.** `INVERTER_HOST` and
  `EV_CHARGER_HOST` are unchanged — compose maps them onto `Pv__Inverter__Host` and
  `Pv__Chargers__0__Host` — and the file grows `PV_ID`, `PV_NAME`, `PV_ADDRESS`, `PV_LATITUDE`,
  `PV_LONGITUDE`, `PV_AZIMUTH`, `PV_TILT`, `PV_CAPACITY_KWP`, `PV_INVERTER_CAPACITY_KW`,
  `PV_LOSS_FACTOR`, `PV_INSTALL_DATE`, `PV_INVERTER_MODEL`, `PV_CHARGER_MODEL` and `PV_CHARGER_ID`.
  `WEATHER_LATITUDE`/`WEATHER_LONGITUDE` become `PV_LATITUDE`/`PV_LONGITUDE`; `deploy/README.md` has
  the upgrade note.
- A decision record: *the installation is described once, and the providers read it*.

### Verification performed

- **948 tests pass** (new: every retired key refused and named, all of them reported at once, the keys
  that did *not* move left alone, and an empty configuration value read as unset rather than as zero —
  which is exactly what compose produces for a `PV_*` variable nobody filled in).
- **Ran the worker on the reference site's real values**, supplied through the untracked `.env`:
  `PV system: Jinacovice (jinacovice) at 49.2681,16.5335; inverter SolaX X3-HYB-G4 PRO at …`, and
  `/pv-system` showing the address, `180° (south)` for a configured `-180`, 12.8° tilt, 8.5 kWp, loss
  factor 0.90 and a 2026-04-01 commissioning date.
- **Ran it with two retired keys set** and got the refusal it is there for, naming
  `Solax__Inverter -> Pv__Inverter` and `Weather__Latitude -> Pv__Latitude`.
- Not deployed. The Pi's `.env` needs `WEATHER_LATITUDE`/`WEATHER_LONGITUDE` renamed before it deploys
  this, or it loses its coordinates and stops recording weather — the compose file no longer reads
  them, so the failure would be silent rather than loud.

---

## 2026-08-25 — The installation, on a page (issue #111)

The startup log says which system this is and what it is talking to, once, and then buries it under a
poll line every five seconds. `/pv-system` is that same answer, in the nav beside the other pages.

### What changed

- **`/pv-system`, a read-only page**: name, id and address; coordinates, bearing and tilt; capacity,
  inverter capacity, loss factor and commissioning date; and a table of the devices — the inverter and
  each charger with model, address and unit id.
- **The bearing carries its compass point** — `172° (south)`. Degrees alone are only checkable by
  someone who already thinks in degrees, and this is the field that goes silently wrong: an array
  described 180° from where it points still forecasts plausibly.
- **Unset reads as unset.** Every missing value is an em dash, never a zero, for the same reason the
  coordinates are nullable: a defaulted site is a site in the Atlantic facing north.
- **Read-only is stated, not implied.** No button, no input, no select on the page, and a line saying
  that changing any of it means editing the configuration and restarting. Everything shown was
  resolved once at startup and the Modbus clients were built from it; a control here would edit a copy
  of a settled decision. There is a test asserting the page offers nothing to click.
- **The deprecation notices moved somewhere they can be seen.** `PvSystemNotices` — the same
  arrangement `WebBuildInfo` has, because `Gleanvolt.Web` may not reference `Gleanvolt.Hosting` — hands
  the resolver's messages to the UI, which lists them under *Configuration to move*.
- Nav is now Dashboard · Charging plan · Sessions · Energy · PV system · Health.

### Verification performed

- **945 tests pass** (14 new): the values and their units, every compass point, the unset-reads-as-unset
  rule, the two "here is what this costs you" hints, the deprecation list appearing only when there is
  something to move, and that the page renders no interactive control at all.
- **Rendered against a running worker** with a full `Pv` configuration on a spare port: identity,
  `172° (south)`, `9.2 kWp`, both devices with their models and addresses, and — because the
  repository `.env` still sets `Weather__Latitude` — those coordinates shown together with the
  deprecation notice that explains where they came from.

---

## 2026-08-25 — The installation is described once: the `Pv` section, phase 1 (issue #111)

Where the array is lived in `Weather:Latitude`. What it is made of lived in `Solax:Inverter` and
`Solax:EvCharger` — an address each, under a vendor's name, with no model number and a shape that can
express exactly one charger because a single object cannot express two. Nothing anywhere said *this is
a 9.2 kWp array at 50.0755, 14.4378, feeding a SolaX X3-HYB-G4 PRO with one wallbox, and it is called
Home Roof.*

This is the additive phase: the new section exists, and **nothing about a running deployment
changes**.

### What changed

- **`PvSystemOptions` (the `Pv` section), in `Gleanvolt.Core`** — id, name, address, coordinates,
  azimuth, tilt, capacity, inverter capacity, loss factor, install date, the inverter, and a *list* of
  chargers. Core because the weather client, the composition root, the API and the UI all need it, and
  Core is the one assembly all of them may reference.
- **`PvSystemInfo`, one resolved snapshot**, built once at startup and registered as a singleton. No
  consumer ever asks "which key won?" — that question has one right answer per process and no place in
  a weather client.
- **`PvSystemResolver`**, which reconciles the two sources on one rule: **the older key wins wherever
  it is set**. An existing `.env` therefore describes exactly the devices it described yesterday.
  Each such win is a warning at startup, so the log is the migration checklist. The *identity* — model
  and name — always comes from the `Pv` section, because the older keys cannot express it at all.
- **Validation at startup, all problems at once**, each naming its key: an id that is not a slug, half a
  pair of coordinates, a tilt outside 0–90, a loss factor outside (0, 1], an unparsable install date, a
  missing inverter or charger, two chargers, two chargers sharing an id. One restart per mistake is a
  miserable way to configure anything.
- **The charger list reaches the composition root.** Modbus clients are registered in a loop, one per
  charger, keyed by the charger's id; `ModbusClientKeys.EvCharger` is now an alias resolving the same
  instance, because `[FromKeyedServices]` takes a compile-time constant. A second entry is refused by
  the resolver — configuration can express two so that it need not change shape later, but one mode,
  one set of HA controls and one surplus to divide cannot drive two.
- **The device defaults moved** from `Solax:Inverter`/`Solax:EvCharger` in `appsettings.json` to
  `Pv:Inverter`/`Pv:Chargers[0]`, with the models named. The deprecated keys ship unset, so a
  deployment only sees the warning if it is actually still using them — which the Pi is, through
  `INVERTER_HOST` and `EV_CHARGER_HOST` in compose. `Solax` is left holding `PollIntervalSeconds`.
- **The weather client asks the site for its coordinates**, not `WeatherOptions`. Where the site is is a
  fact about the site.
- `Weather:Latitude`, `Weather:Longitude`, `Solax:Inverter` and `Solax:EvCharger` are documented as
  deprecated in the README, in `.env.example` and on the properties themselves. `Solcast:ResourceId`
  and `Weather:ApiKey` are **not** deprecated: a provider's handle for your roof belongs beside that
  provider's other settings.

### Verification performed

- **931 tests pass** (29 new): the resolver's two rules and every validation message, the
  identity-from-`Pv`-address-from-`Solax` split, azimuth normalisation (`-90` and `270` are one
  bearing), and the composition root's keyed registrations — including that the fixed key and the
  charger id resolve the *same* client, since two would be two sockets to one wallbox.
- **Run against a Pv-only configuration** (`Pv__Inverter__Host`, `Pv__Chargers__0__Host`, no `Solax`
  keys): the worker starts, polls, and announces itself —
  `PV system: Home Roof (home-roof) at 49.2678,16.5295; inverter SolaX X3-HYB-G4 PRO at …`. With the
  repository `.env`'s `Weather__Latitude` still set, the deprecation warning fires and those
  coordinates win, which is the documented behaviour.
- Not deployed to the Pi yet. Nothing about this phase changes what the Pi talks to; the visible
  difference there will be two deprecation warnings at startup naming `Solax:Inverter` and
  `Solax:EvCharger`.

---

## 2026-08-23 — The API's base URL answers, and the document can be read (issue #103 follow-up)

Deployed to the Pi, opened `http://<pi>:8090/api/v1/` in a browser, and got an empty 404 — the base
path was not a route, and every route that was one answered 401 because a browser cannot send an
`Authorization` header. The API was working; there was no way to see that.

### What changed

- **`GET /api/v1/` — an unauthenticated index.** Product, version, running build, document URL, how to
  authenticate, and the operations this build serves. The operation list is read from
  `EndpointDataSource` at request time, so it cannot drift from what is actually mapped. Mapped outside
  the key-filtered group; it carries no site data.
- **`/api/v1/openapi.json` no longer needs the key.** See the decision record: the document is what a
  client is generated from, and the disclosure it was protecting is slighter than the cost, on a host
  whose web UI is already open on the LAN.
- Both are 404 when `Api:Enabled` is false, like everything else — a disabled API announces nothing.

### Verification performed

- **905 tests pass** (4 new): the index without a key, with and without a trailing slash, listing the
  real routes with their summaries, carrying only the six fields it should, and 404 when the API is
  off. `OpenApiContract.json` regenerated — the diff is exactly `getIndex`, `ApiIndexResponse` and
  `ApiOperationResponse`, which is the review this snapshot exists for.
- The route template is `/api/v1`; ASP.NET matches `/api/v1/` to it, which is the form a person types,
  and there is a test for that rather than an assumption.

---

## 2026-08-23 — An HTTP API described by OpenAPI, for programs rather than people (issue #103)

Everything the controller knows was reachable by a human and by nothing else. This adds a third
surface — `Gleanvolt.Api` — beside Home Assistant and the web UI: the same telemetry, history,
forecast and actions, over HTTP, described by an OpenAPI document a client can be generated from. The
use case that shaped it is an **MCP server**, so an LLM can answer questions about the installation and
act on it; that server is a separate process in a separate repository, and nothing in the API is
specific to it.

### What was built

- **`src/Gleanvolt.Api/`** — a packable class library referencing `Gleanvolt.Core` and nothing else,
  composed by `Gleanvolt.Hosting`. Minimal APIs under `/api/v1/`, the document at
  `/api/v1/openapi.json`, both behind the key.
  - `ApiOptions` (`Enabled`, `Keys`, `MaxQueryRange`, `MaxSessions`), `ApiKeyFilter`, `ApiHostInfo`.
  - `Contracts/` — the wire DTOs, owned here rather than shared with Core, with the XML comments that
    become the schema descriptions.
  - `Endpoints/` — `status`, `health`, `energy/intervals`, `energy/days/{date}`, `sessions`,
    `sessions/{id}`, `forecast`, `vehicle`, `plans/targeted/preview`, `charging/start`,
    `charging/stop`, `battery-hold`.
- **`TargetedChargeRequestFactory` in `Gleanvolt.Core`** — the web form's own `TryCompose`, moved: the
  SOC → kWh conversion, the just-in-time tail split, the horizon check and the four refusals. The
  Targeted tab now translates its form into the factory's terms and nothing more. Two doors onto the
  same promise must reject the same things for the same reasons.
- **`AddWebSurface` became `AddHttpSurfaces`.** The listening socket now belongs to whichever surface
  wants one rather than to the UI, so the API can run with `Web:Enabled=false`; `NoListenServer` is
  reached only when neither is enabled.

### The build fix the document needed

Schema descriptions come from XML comments, and there were none: `GenerateDocumentationFile` is set in
`Directory.Build.targets`, which MSBuild imports **after** the SDK targets that derive
`DocumentationFile` from it — so the flag was set after the only thing that reads it had already
looked, and no project in this repository was emitting XML documentation at all. `Gleanvolt.Api` sets
the property in its own body, where the SDK still sees it. Fixing it repo-wide surfaces ~40
pre-existing unresolvable `cref` warnings and is left as a separate change.

### Decisions worth stating

- **The API defaults off and demands a key; the UI defaults on and does not.** Two endpoints write to
  hardware, and any program on the LAN can reach a port. `Api:Enabled` with no key is a startup
  failure, like `Web:RequireAuthentication` with no hash.
- **Keys are stored as secrets, not hashes** — generated, single-purpose, out-of-band, like the broker
  password. The key's *name* is the action's source in the log and in the recorded session.
- **An endpoint filter, not an authentication scheme**, so the API does not depend on the UI's
  authentication services existing and does not inherit the cookie's `DefaultPolicy`.
- **A failed hardware write is 200 with `succeeded: false`**, not an HTTP error. The call was
  understood; the controller is in exactly the state it was in before.
- **`/battery-hold` is 409 when the feature is disabled**, rather than recording an intent that
  silently does nothing.
- **Weather on `/forecast` is opt-in** (`?weather=true`): the forecast is cached and free to ask for,
  the weather is a live third-party call against a quota.
- **Stop-the-service, raw register writes, TLS, users, scopes and rate limiting are out**, and recorded
  as such on the issue.

### Verification performed

- **890 tests pass** (71 new). The API suite runs the real routes over `TestServer` with the hardware
  seams faked: the key check on every route and on the document, the 503 before the first poll, the
  bounded range, the local-day sum in the site's zone rather than the machine's, vehicle staleness,
  the preview writing nothing, the four refusals, the request set before the mode and dropped when the
  charger refuses, and the disabled-hold conflict. Plus the factory's own tests in Core and the
  composition-root tests in Hosting.
- **The OpenAPI contract is pinned by a projection**, not by the document's bytes:
  `tests/Gleanvolt.Api.Tests/OpenApiContract.json` holds every operation id, parameter, response code
  and schema property with its type and nullability. Regenerate with
  `GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1 dotnet test tests/Gleanvolt.Api.Tests`. Byte-for-byte would have
  broken on an SDK patch bump, since CI floats `10.0.x`.
- **The test host uses `CreateSlimBuilder`.** The default builder watches `appsettings.json`, and a
  suite that stands a host up per test exhausts the machine's inotify instances long before it runs out
  of tests.
- **Not yet exercised against live hardware.** Every write path goes through `IChargeActions` and the
  selectors the UI already drives, so nothing new reaches Modbus, but the API has not been run against
  the Pi.

---

## 2026-08-23 — Just-in-time charging: the last stretch lands at departure (issue #101)

A targeted charge could say *how much* and *by when*, but not *when it should arrive*. Delivered as
cheaply as possible it usually arrives early, and a car asked for 100% then sits at 100% overnight.

### What changed

`TargetedChargeRequest` gains `Priority` (`Cheapest` | `JustInTime`), `TailEnergyWh` and
`RestSocPercent`. Every existing construction is unchanged — the defaults are the old behaviour, which
is why nothing that was working before this had to be touched.

`TargetedChargePlanner` gains `PlanHold`, `Within` and `Merge`. Under a hold the existing
`PaceOverWindow` runs twice, over `[now, release]` and `[release, deadline]`, and the results are
merged; `release = deadline − tail ÷ P_max − ReleaseSlack`. The plan carries `TailEnergyWh`,
`HoldUntil` and `IsHoldingAt(instant)`.

`TargetedChargingController` gains one branch, checked before the pace: while `IsHoldingAt` is true it
soft-pauses with a sentence saying the idle charger is deliberate. That branch is where the sun is
refused — with pace at zero it would otherwise walk straight through `DecideFromPace` and deliver the
tail early on a bright afternoon.

`VehicleTargetEnergy` gains `TailAboveRestWh` (the split) and `ResultingSocPercent` (the inverse of
`RequiredWh`, so an owner who asked in kilowatt-hours still gets a rest point).

### What was deliberately left out

`TailPowerFactor`, a charge-limit gate on `settings.target_soc`, and a `VehicleChargeCurve` derived
from the session store's `active`/`actual`/`VehicleSocPercent` samples. See the decision record — the
short version is that the car stopping short is already reported by `CompletionDwell`, the feed that
would drive a gate expires and needs a human, and the per-poll rebuild already self-corrects a slow
tail. Both are recorded as deferred on the issue rather than deleted.

### Surfaces

- **Web**: a **Charging priority** select and a **Rest at (%)** field on the Targeted tab, both shown
  only when a pack size and a reading make the rest point knowable. The plan view gains **Held back**
  and **Released at**, and the narrative gains a hold paragraph with two forms — one for a hold planned
  and one for a hold in force. *Preview* now builds a second plan at `Cheapest` and prints the
  difference in grid import.
- **Home Assistant**: `select` **Charge priority**, `number` **Target rest SOC**, `sensor` **Target
  hold until**. The MQTT worker now takes `IVehicleTelemetry` and `VehicleOptions` so it can make the
  same split the web tab makes; without a SOC or a capacity it warns and holds nothing.
- **Config**: `ChargeControl:Targeted:JustInTime` — `RestSocPercent` (80), `ReleaseSlack` (30 min).

### One existing test was narrowed, not weakened

`HaDiscoveryTests.DiscoveryMessages_PublishNoSelectAtAll` asserted that discovery publishes no `select`
of any kind. Its intent (from #89) was that nothing offers a *charge mode* to pick, in competition with
the buttons. A charge **priority** select is a different thing — it only qualifies a target the activate
button still has to apply, and nothing about it can put the charger into a mode. Renamed to
`DiscoveryMessages_PublishNoModeSelect`, asserting that, and now also asserting the priority select is
present.

### Verification performed

- **819 tests pass** (36 new). Planner: the release point and its slack, the tail scheduled after it
  and the free part before it, the tail never exceeding what is still owed, the hold abandoned when the
  release has passed and when the free part would not fit, and `Cheapest` unchanged. Controller: a
  generous surplus refused while holding, the idle sentence, a *planned* hold not stopping the free
  part charging, and the default path untouched. Plus the rest-point arithmetic, the narrative's two
  forms, the tab's split, and the three HA entities.
- **Not yet observed on hardware.** The interesting case — a real ID.4 taking the 80 → 100 stretch more
  slowly than `P_max` and the pace correcting for it — needs an overnight run. `ReleaseSlack` at 30
  minutes is a first guess and is the number to revisit against a recorded session.

---

## 2026-08-22 — The targeted plan reads the car, and is quoted before it is promised (issue #99)

`Targeted` still promises kilowatt-hours by a time. What changed is what it will accept as the
question, and when it shows its answer.

### What was built

- **`VehicleState.RangeKm` and `range_km` on the MQTT contract** — one more optional field on the same
  rule as the rest: absent is a supported configuration, present-but-junk drops the whole payload so
  the holder keeps its last good reading and its age visibly grows. `0` is a real reading; a figure
  past 2000 km is a template publishing metres.
- **`Vehicle:BatteryCapacityKWh` and `Vehicle:ChargeEfficiency`** — the car's *usable* pack and the
  charger-meter-to-cells losses. The capacity has no default: unset means the SOC basis is not offered,
  and nothing else on the install changes.
- **`Core/Strategies/VehicleTargetEnergy`** — the whole SOC-based target, and deliberately no more than
  arithmetic. Null when it cannot honestly convert (no SOC, no capacity), zero when the car is already
  there — two different answers, and the caller refuses on the second.
- **`TargetedChargeRequest.TargetSocPercent` / `VehicleSocPercentAtRequest`** — optional, so every
  existing call site is untouched, and descriptive only: `RequiredEnergyWh` is still what every consumer
  reads. Kept so the request can be read back as "42% → 80%" rather than as a bare 32.5 kWh.
- **`ITargetedChargePreview`, implemented by `TargetedChargeProvider`** — the same planner, the same
  telemetry, the same forecast, delivery at zero, nothing logged and nothing written. `Update` now
  records the reading *before* its `request is null` early return, which is what makes a preview
  possible when no target is running — the case it exists for.
- **`Components/Plan/TargetedPlanView.razor`** — the narrative and the twelve figures, extracted so the
  preview and the running plan cannot drift apart in wording.
- **`Components/Plan/TargetedTab.razor`** — the car above the form (battery, range, plug state from both
  sources, charge state, reading age, a stale flag); a basis selector that appears only with a capacity
  *and* a reported SOC; a live conversion hint under the percentage input; **Preview plan** → the plan →
  **Start charging** / **Back to the form**, with any edit dropping the preview.
- **The dashboard's Vehicle card** gains **Car range**.

### Tested

`VehicleTargetEnergyTests` (8) pins the conversion in both directions, the two kinds of "no": no SOC
and no configured pack, and the clamps on a mistyped efficiency. `VehicleTelemetryPayloadTests` gains
the range field, an absent one, a zero one, and the three rejections. `TargetedChargePreviewTests` (6)
is the new hosting suite, and it is mostly negative on purpose: pricing is not requesting, a preview
does not disturb the metering behind a running target, and the provider keeps answering while no target
is running — the early-return bug, caught by the test that names it. `TargetedTabTests` grew from 19 to
34: the car card and its absence, the basis offered and withheld, the conversion at activation, the
refusal when the car is already past the target, and the preview's whole life — priced without being
promised, no Start button before a plan, dropped on an edit, discarded on request, startable before the
first poll, and gone once the charge is running.

783 tests pass, up from 749.

---

## 2026-08-22 — The web UI regrouped: a dashboard that reports, a plan page that decides (issue #98)

Three surfaces for one question became two with a clear division of labour. Nothing in `Gleanvolt.Core`
or `Gleanvolt.Hosting` changed: this is entirely the shape of `Gleanvolt.Web`.

### What was built

- **`Components/Pages/ChargingPlan.razor`** — `/charging-plan` and `/charging-plan/{Tab}`. A header
  common to every mode (the read-only mode line, **Off**, the action note and any charger refusal,
  and the **battery discharge hold** switch), then a tab strip, then the active tab. It owns the two
  seams every tab needs and hands them down as `Start`/`Stop` delegates, so an action's outcome is
  reported in one place rather than four.
- **`Components/Plan/{Solar,Forecasted,Fast,Targeted}Tab.razor`** — one per mode, carrying that mode's
  button, the runtime numbers it reads, and the plan it publishes while it drives. `ForecastedTab`
  absorbs the old `/forecast` page *and* the four runtime numbers that used to sit on the dashboard;
  `TargetedTab` absorbs `/targeted` whole. **Minimum battery SOC** appears on both, through the same
  runtime seam, because both planners work to it.
- **`Components/Pages/Dashboard.razor`** — regrouped as **Energy**, **Vehicle** and **Charging
  session**, and stripped of every control. The session section renders only while there is a session
  to report — a mode is driving, or the car is drawing under none — and otherwise says so in a line
  with a link to the plan page, rather than showing a grid of dashes.
- **`Components/Pages/Forecast.razor` and `Targeted.razor` deleted**; the nav is Dashboard · Charging
  plan · Sessions · Energy · Health.
- **The tab lives in the URL**, so a bookmark and a refresh return to the same mode and the back
  button walks them. `/charging-plan` with no tab resolves to whatever is actually driving the
  charger — computed on the way in only, so a mode that ends itself cannot pull the tab out from
  under the reader.
- **`site.css`** gains the tab strip and panel, and a global `h2` that reads as a divider between
  grids. The panel is the same card the control sections are, so the active tab runs into it; the
  stat cards and the chart inside it drop to the page background, or a card on a card of the same
  colour would leave every figure edgeless.

### Tested

`ForecastPageTests` and `TargetedPageTests` became `ForecastedTabTests` and `TargetedTabTests`, each
rendering the page and asking for its tab — which exercises the wiring between them rather than the
tab in isolation. `ChargingPlanPageTests` is new: the tab strip (one per mode, none for `Off`, the
running mode marked and opened on by default, a nonsense slug falling back to a real tab), the header
(the mode line, the note, a refused `Fast`, a mode that ends itself taking the note with it, the hold
switch above the tabs and not inside one), and the two tabs that are only a button and some figures.
`DashboardPageTests` keeps its telemetry and vehicle cases and gains the grouping ones — the three
headings in order, the empty session state and the uncontrolled session that must not be hidden by
it, and that the page now carries no `button`, `input` or `select` at all. 150 web tests, 749 in all.

---

## 2026-08-22 — The weather each session ran in (issue #96)

The companion to the day-forecast curve: that says what the sun was expected to do, this says what the sky did. Both ends of every session now carry a weather reading, and the day carries its sunrise and sunset.

### What was built

- **`WeatherObservation` / `WeatherReading` / `IWeatherService`** (Core). The observation is a moment — temperature, pressure, humidity, cloud, visibility, condition and its description, and the provider's own `ObservedAt`. The reading is one fetch: an observation plus the day's daylight bounds, which are not part of the observation because they belong to the day.
- **`OpenWeatherMapService`** (Infrastructure) against `data/2.5/weather`. One Call 3.0 returns `401` without its own paid subscription, and the free endpoint carries every field recorded here. It never throws for a provider-side problem, bounds its own request (5 s), warns once rather than per call, and is inert without a key or coordinates.
- **`WeatherOptions`** bound from `Weather`, with **nullable** coordinates — 0,0 is a real place in the Atlantic.
- **`ChargingSession.WeatherAtStart` / `WeatherAtEnd` / `Sunrise` / `Sunset`**, attached by `SessionRecordingWorker` on its way to the store. The tracker is untouched: it is a pure strategy, and this is I/O.
- **Database schema v4** — eighteen columns, not a JSON document, because these are the axes the analysis groups by. The insert writes the opening reading and the daylight bounds; the completing update writes only the closing one, so a failed close can never blank what the open recorded. `ChargingSessionDocument.CurrentSchemaVersion` moves to 4.
- **The session detail page** shows both readings (`clear sky, 19.6 °C, 5% cloud → light rain, 14.1 °C, 88% cloud`) and the daylight window with its length.
- **Deployment** passes `WEATHER_API_KEY`, `WEATHER_LATITUDE`, `WEATHER_LONGITUDE`; all three empty means no weather call is ever made.

No Home Assistant entity, and nothing in charge control reads any of it.

### Tested

The client against a stubbed transport, including the cases that matter more than the happy path: no key and no coordinates make no network call at all, a 401 and a DNS failure are null readings rather than exceptions, and a provider that accepts the connection and then says nothing is abandoned in milliseconds. The store round-trips both readings and the bounds, keeps the opening reading through a close that carries none, and migrates a v1 file to v4 in place.

---

## 2026-08-22 — Every session carries the whole day's forecast curve

A recorded session could be compared against the forecast *while it ran*, never against the day it ran
on. So "4 kWh delivered, 28 % solar" had no scale behind it: a poor session on a good day and a fair
one on a hopeless day were the same row. The header now carries `DayForecast` — the whole local day,
every 30-minute period with its p10/p90 bands, from before the car arrived to after it left.

### What was built

- **`SolarForecastHistory`** (Core, `Strategies/`). Solcast returns only the periods still to come, so
  the live cache erases this morning by this afternoon. This retains every period any refresh has
  carried, keyed by period end, for 7 days; a refresh upserts, so future periods get the newer estimate
  and elapsed ones stay at the last thing said about them. Thread-safe, unlike its neighbours — the
  refresh worker writes it and the poll loop reads it.
- **`ISolarForecastService.GetDayForecast(DateOnly)`**, served from that history by
  `SolcastForecastService`. Deliberately *not* a change to `GetForecastForToday`, which means
  "remaining" to the day planner, the accuracy tracker and the day summary alike. `null`, never an
  empty curve, when nothing is held for the day.
- **`ChargingSession.DayForecast`**, filled by `ChargingSessionTracker` at open and refreshed onto the
  session at close — the day fills in behind us as it passes, so the close-time version covers hours
  the open-time one could not. Passed in by `SessionRecordingWorker` like the forecast power and the
  vehicle state, so the strategy stays free of the forecast service; the worker memoises the curve per
  local day and per fetch rather than rebuilding a few hundred periods every five seconds.
- **Database schema v3** — `sessions.day_forecast_json`, one JSON document rather than a periods table:
  written once, read whole, and it has to travel with the session when the document is published.
  `ChargingSessionDocument.CurrentSchemaVersion` moves to 3, additive; older rows stay `NULL`.
- **The session detail page** shows the day's total with its p10–p90 band beside the other header
  facts, and omits the row entirely for sessions recorded before this existed.

Nothing in charge control reads any of it, and no Home Assistant entity was added: this is history, not
telemetry.

### The limit worth knowing

The history is in memory, so a restart at 14:00 loses that morning for good — nothing re-fetches the
past, and doing so would mean a second Solcast endpoint and a second call against the daily quota. The
15-minute energy history still holds forecast-versus-actual for those days.

---

## 2026-08-21 — Charging starts from a button, and the controller writes the charger's use-mode

Issue #89. Controlled charging had been a *setting* since the first version: pick a strategy from a
select, then hope the world agrees — car plugged in, charger left in Fast by hand. A mode selected
over a charger sitting in Green did nothing at all and reported it only as `Control state: Idle`. Every
kind of controlled charging is now started by an action and by nothing else.

### What was built

- **`IChargeActions` / `ChargeActions`** (Core interface, Hosting implementation — the
  `IChargeControlModeSelector` shape, because `Gleanvolt.Web` sees only Core). `StartAsync(mode,
  source)` writes `ChargerUseMode = Fast` and *then* selects the mode; `StopAsync(source)` writes
  `Stop` and returns the mode to `Off`. `ChargeActionResult` carries success plus a sentence, because
  for the first time a control surface can fail.
- **`IEvChargerControl.SetModeAsync`** + its implementation against `EvChargerRegisterMap.ChargerUseMode`
  (`0x60D`), written raw — the enum's values *are* the register's — with dry-run logging the encoded
  value like `SetCurrentAsync` does, and a simulated use-mode so dry-run reads agree with dry-run
  writes.
- **Home Assistant**: five buttons (`start_solar`, `start_forecasted`, `start_fast_no_battery`,
  `activate_target` — kept, so existing dashboards don't break — and `charge_off`), a read-only
  `charge_mode` sensor off the same `value_json.mode` the select used to hold, and the select's config
  topic added to `RetiredDiscoveryTopics` so HA deletes the entity on its own.
- **Web UI**: the dashboard's select became a button row plus a state line; `/targeted`'s `Activate`
  and `Cancel` go through the same seam, and a refused use-mode write lands in the existing `_error`
  slot.
- The reversal itself is written down in [DECISIONS.md](DECISIONS.md), because four class summaries and
  three README claims asserted the old promise in as many words.

### The decisions worth writing down

**`Fast` is written once and never re-asserted.** The alternative — writing it every cycle the mode is
selected — would make a charger changed at the wallbox unusable while any mode was running, and would
turn one write into one per poll on a register nobody in this project had ever written before. The
`if (use-mode != Fast) → Idle` precondition in all four controllers is what makes that safe, and it is
unchanged.

**The self-off paths go through `StopAsync`, not `_mode.Set(Off)`.** This is the part that would have
been missed. `FastNoBattery` and `Targeted` end themselves after writing the pause current; without
the `Stop`, a mode that switched itself off would leave the charger sitting in Fast at 0 A — which a
car is free to start drawing from again the moment anything touches the setpoint, and which is a
different end state from the one the button produces. One code path, two callers, and a test that
pins the ordering: charger stopped, *then* hold released, in the one cycle.

**A failed stop still releases control; a failed start does not take it.** The asymmetry is
deliberate and argued in DECISIONS.md. The short version: "nothing happened" is an acceptable outcome
for a start, and an unacceptable one for a stop.

**The MQTT worker's command routing became internal rather than public.** `HandleCommandAsync(topic,
payload)` with `InternalsVisibleTo` — the alternative was a public message handler on a
`BackgroundService`, and the behaviour (which topic does what, and that only an exact `PRESS` counts)
is worth a test. The worker's tests run with no broker at all: `_client` is null, so every publish
inside a handler is a no-op and only the seam calls are visible.

**The dashboard's "(started from the Web UI at 13:42)" is the page's own note, not new state.**
`IChargeControlModeSelector` is untouched — it is still what the controllers, the status holder, the
session tracker and the MQTT payload read — so the note lives in the component and is cleared by
`Mode.Changed`. A mode that has moved on since is not the action that set it.

### Verification

- 289 Core, 178 Hosting, 131 Web and 97 Infrastructure tests pass. New: the use-mode encoding and its
  dry-run behaviour, the action's ordering and both failure paths, the buttons and the retired select
  in discovery, every command topic through the worker, the self-off path stopping the charger before
  releasing the hold, and the dashboard and targeted pages against the new seam.
- **Not verified on hardware.** `0x60D` has only ever been read by this project. The values
  (`0=Stop, 1=Fast`) come from the wills106 register map, not from anything confirmed here by
  writing. Per CONTRIBUTING, this wants a `ChargeControl:DryRun` run against the real charger with the
  logged register values checked against the map before it goes near the Pi for real.

### What to watch on the first live run

1. **Does the charger actually enter Fast from Green?** The log line is `charger use-mode: Fast
   (register 1)`, immediately followed within one poll by a `Control state` that is no longer `Idle`.
2. **Does `Stop` actually stop the car**, rather than merely changing a register the charger ignores
   while a session is live? If not, the Off button needs the pause write back after all.
3. **Does a wallbox change mid-session behave?** Set the charger to Green by hand while a mode runs:
   the controllers should go `Idle` and nothing should write `Fast` back.
4. **The upgrade.** The old `select.charge_mode` should disappear from Home Assistant on its own the
   first time the controller connects. If it doesn't, the retained config topic didn't clear.

---

## 2026-08-20 — Targeted charging: an amount of energy, a departure, and as little grid as possible

Issue #80, in the four phases it was cut into (#81–#84). The mode answers the one question none of the
other four could: **"I need 22 kWh in the car by 07:00 — do that, and use as little grid as you can."**

### What was built

- `TargetedChargePlanner` (Core/Strategies) — pure, stateless, rebuilt every poll. Slices the forecast
  over `(now, departure − margin]`, books the home battery's need backwards out of it, gives the car
  what is left, and finds the grid block by a backward pass from the deadline.
- `TargetedChargePlan` / `TargetedChargeBlock` / `TargetedChargeRequest` / `TargetedChargePlannerOptions`
  (Core/Models), `TargetedChargeStrategy` / `TargetedChargeSource` (Core/Enums).
- `ForecastSlicer` (Core/Strategies) — the one refactor: `SolarDayPlanner`'s private slicing and
  reservation, extracted so both planners share them rather than growing a second copy that drifts.
  `SolarDayPlannerTests` is the guard that its behaviour did not change.
- `TargetedChargingController` (Core/Strategies) + `ITargetedChargeSelector` (Core/Interfaces).
- `TargetedChargeSelector` and `TargetedChargeProvider` (Hosting/Targeting) — the `DayPlanProvider`
  pattern: meter the delivery, fetch the forecast over the request's window, rebuild the plan, log it
  rate-limited.
- `/targeted` and `TargetedPlanNarrative` (Web) — the plan in words, not a chart.
- Home Assistant: a **Target energy** number, a **Departure time** text, an **Activate target** button
  and six plan sensors; `HaDiscovery` gained `Text()` and `Button()` helpers and a target state block.

### The decisions worth writing down

The two central ones — late grid placement, and the home battery keeping priority — are in
[DECISIONS.md](DECISIONS.md). Four smaller ones belong here.

**The ceiling has to cover hours the forecast says nothing about.** Slicing alone stops at the last
forecast period, so an overnight target's window would end there and `P_max × time` would understate
what the charger can do by most of the night. `ForecastSlicer.SliceContiguous` fills every gap with a
zero-PV slice, which makes the ceiling exactly `P_max × (deadline − now)` however far the forecast
reaches — and makes the "not enough time" case fall out of the same arithmetic as the others rather
than being a branch of its own.

**Delivery is metered on measured charger power, from activation.** Not on the commanded current, and
not from when the car was plugged in. A car that limits itself to less than we asked for simply pulls
the grid block earlier on the next poll, with no special case anywhere; and energy the car took under
some earlier mode is not part of this promise.

**"The car has stopped" only counts while we are asking it to charge.** The fast mode can read a
silent car as a finished one because it is always commanding a current. This mode pauses between
blocks, and reading that silence the same way would end the mode every time it waited for the sun. The
completion check is gated on `input.Charging` for that reason.

**No usable forecast is not a failure here.** `Forecasted` degrades towards conservatism — an absent
forecast must never read as headroom. This mode degrades towards *keeping the promise*: every solar
term goes to zero, the plan becomes grid-only, and the target is still met. `IsUsable: false` is a
caveat the UI reports, not a fallback anything takes.

### What to watch on the first real overnight run

1. **Does the grid block actually shrink?** Plug in at 21:00 with a morning departure and watch
   `Targeted plan: … Grid=…kWh GridStart=…` across the night. The block should hold roughly steady
   while nothing is charging, then shrink as sun or delivery arrives. A block that *grows* without the
   departure moving means delivery is being metered wrong.
2. **Does the hold arm exactly at `GridStart`, and release at completion?** The log line is "Battery
   discharge hold armed automatically: the Targeted plan's grid top-up has started". Armed early means
   the block placement is wrong; never armed means the plan never entered its own block.
3. **Does the car reach the target before the departure?** The safety margin is 15 minutes; a car that
   negotiates slowly, or derates, eats into it. If the target is met at the deadline rather than
   before it, raise `ChargeControl:Targeted:SafetyMargin`.
4. **Does the mode return itself to `Off`?** Three ways in: target met, departure passed, car stopped
   at its own limit. The first is the expected one; the third should name the shortfall.
5. **The 05:00 failure mode.** The request does not survive a restart. If the container restarts
   overnight — a deploy, an OOM, a power cut — the car stops charging and nothing says so. Worth
   watching the first few nights before trusting it with an actual trip.

### Verification performed

- 275 Core, 143 Hosting, 121 Web and 91 Infrastructure tests pass. New: the planner (both regimes, the
  latest-possible block, the prorated overlap, no forecast, the battery's reservation, target met,
  departure in the past, a departure onto tomorrow's periods), the controller's decision table, the
  mode end to end through the poll loop, the page and its narrative, and the Home Assistant entities
  plus the departure-text parse path.
- Nothing verified against hardware yet: this writes only the current setpoint, through the same
  charge-control path every other mode uses, but no overnight run has happened.

---

## 2026-08-19 — An energy history of the site, at 15-minute resolution

The session store records charges. Nothing recorded the **site**: how much the roof made last March,
how well the forecast tracked it across a season, how much was exported at noon and bought back in the
evening. None of that is derivable from session data, because most of the year has no session in it —
and the questions analytics will want to ask years from now are not ones anybody has asked yet, which
is precisely why the recording has to start before they are.

### What was built

A **second observer of the same status snapshots**, with its own tables in its own database file, that
does nothing but record.

- `EnergyIntervalTracker` (Core/Strategies) — pure, framework-free, and where every rule about what a
  row *means* lives. Takes poll snapshots, hands finished buckets back.
- `EnergyInterval` (Core/Models) — one bucket. In **kWh**, the one place in this codebase that isn't
  in watt-hours: it is the analytics surface, read by spreadsheets rather than by control code.
- `SqliteEnergyIntervalStore` (Infrastructure/Monitoring) — `data/energy.db`, one table, schema v1.
- `EnergyMonitorWorker` (Hosting/Monitoring) — a `BackgroundService` subscribing to
  `ChargeControlStatusHolder.Updated`, exactly as `SessionRecordingWorker` does: channel in, work on
  its own loop, so the poll loop can never be stalled by a disk.
- `EnergyMonitor` configuration section, **on by default** for the same reason the session store is.

### The decisions worth writing down

**A bucket, not a sample.** A session sample is an instant whose totals run from the start of that
session; an interval covers a fixed window and its figures belong to that window alone. Summing a
day's buckets gives the day, exactly — which no arithmetic on session samples can do.

**Split at the boundary, don't round to it.** A snapshot at 10:14:58 followed by one at 10:15:03
straddles the quarter hour. `EnergyIntegrator` could not express this — it accumulates until reset, so
resetting on arrival of the second snapshot would post all five seconds to whichever bucket won the
race. The tracker splits instead: two seconds settle the closing bucket, three open the next. That is
why this is a new class rather than a second use of the old one, and it is what makes a poll cadence
sharing no common factor with the interval unable to skew the series.

**`covered_seconds` is a column, not an assumption.** Energy is integrated by holding each reading
until the next, which is how the poll loop sees the hardware. Beyond `MaxGap` (5 min) that stops being
true — the service was restarting, or the inverter was unreachable — and holding across it would
invent energy nobody measured. So the bucket is closed short and the row says so. Without this a
restart at 09:07 would read as "the sun went out for seven minutes".

**Appends merge; they do not replace.** `period_start` is the primary key and a second write for the
same window *adds* to the stored row (`ON CONFLICT DO UPDATE`, with the SOC statistics merged as
statistics and `soc_mean_percent` re-weighted by the two coverages). The worker flushes its
part-finished bucket on shutdown, so a planned restart loses nothing: the stopping process contributes
the minutes it saw, the starting one contributes the rest. Without the merge every deploy would
silently delete the minutes before it.

**Nothing is netted.** Import and export are separate columns, and so are battery charge and
discharge. A quarter hour that exported 0.4 kWh and imported 0.4 kWh is not the same event as one that
did neither, and a net of zero cannot tell them apart afterwards. It also makes the row *balance*, so
house load needs no column of its own — it is `solar + import - export - charge + discharge`, and
storing it would only create a second version that could disagree with the columns it came from.

**`forecast_solar_kwh` is nullable.** "We had no forecast" is not "we expected nothing", and a chart
must be able to break the line rather than draw a dip. This is also why the worker reads the forecast
service directly instead of taking `ChargeControlStatus.ForecastSolarPowerWatts`, which reports 0 for
"no forecast" and so cannot be told apart from a genuine night-time zero. The merge preserves the
distinction in both directions: a null half never zeroes a half that had one.

**SOC averages over time, not over samples.** A reading that stood for ten minutes counts ten times
one that stood for one. Sample-count averaging would let a burst of polls during a Modbus retry storm
drag the figure toward whatever the pack happened to be doing that second. Consecutive buckets also
join up — the SOC standing at a boundary ends one bucket and starts the next — so a chart drawn from
the rows has no gap between them.

**Its own file, beside `sessions.db` rather than inside it.** `SqliteChargingSessionStore` serialises
writes on an in-process lock; a second writer holding a *different* lock over the same file would turn
that back into the `SQLITE_BUSY` retry loop the lock exists to avoid. The two stores also have
separate retention and separate reasons to fail. Nothing is lost: an analysis that wants both opens
one and `ATTACH`es the other.

**Buckets align to the UTC epoch, not to local midnight.** 15 minutes divides every real UTC offset in
use — including the 30- and 45-minute ones — so the two agree anyway, and aligning on UTC keeps a
daylight-saving change from producing a 45- or 75-minute bucket. `local_date` is stored alongside so
"group by day" stays a column rather than timezone maths in every query.

**`RetentionDays` defaults to 0 — keep everything**, the opposite of the session store's 365. At 96
rows a day a decade is still a file you could email, and a table built to be looked at years later
should not be quietly deleting the years.

### The viewer

`/energy` in the web UI: one recorded day at a time, a row per interval, with a date picker and
prev/next buttons that stop at today. It reads `IEnergyIntervalStore.GetIntervalsAsync` and reaches
past nothing into SQLite, and it degrades to "isn't available right now" when the store can't be
opened — the same shape `/sessions` already had.

**A table rather than a chart, deliberately.** The value of this store is that the figures are exact
and that a partial row is *visibly* partial. So a row below full coverage is marked, its percentage
spelled out — and only then, because a column reading "100%" ninety-six times would bury the handful
that matter — and counted in a note under the table; a window no forecast covered shows an em dash,
not `0.00`. A chart would smooth over both. Charts can come later, over the same query.

The `House` column is the residual — `solar + import - export - charge + discharge` — computed by
`EnergyInterval.HouseLoadKwh` rather than stored, and the note under the table says so: a column that
looks like a measurement and isn't is worse than no column.

### Not built

**No Home Assistant entities.** This feature is history, not telemetry, and nothing in it changes on a
cadence worth an entity's retained state.

### Tests

41 new tests — 15 over the tracker (boundary splitting, the gap rule, the two-column sign handling,
time-weighted SOC, interval validation, out-of-order snapshots, the closing balance), 11 over the
store against a real SQLite file (round-trip of every column, the merging upsert, the forecast-null
rules in both orders, pruning), 12 over the viewer (the local-day window, day stepping, the totals
row, the partial-row marking, the forecast dash, the residual), and 3 over the composition root,
which had no wiring test of its own before. Full suite: 555 passing.

---

## 2026-08-18 — Hysteresis on the forecast mode's SOC floor

The `Forecasted` mode's SOC floor was the one threshold in it with no hysteresis. Everything else is
deliberately asymmetric — `ResumeHysteresisWatts` on the surplus, `OutlookHysteresisFraction` on the
day outlook, `LoanSocMarginPercent` on the loan — but the floor gate was a bare `soc < floor`, and a
hard stop that skipped the `MinRunTime` dwell timer on the way down.

### The failure mode

A morning that starts just above the floor. SOC arrives as **whole percent**, so the gate turns on a
single count: a cloud or a house-load step the 3-minute surplus average hasn't caught yet takes the
pack from 51 % to 49 %, the session is cut, and 15 minutes later (the `MinPauseTime` dwell) it comes
back at 50 % to do it again. A contactor cycle and a vehicle wake per iteration.

Worse than the churn was an **inverted ordering** against the auto-armed battery hold. The hold arms
at `soc <= floor` and releases at `floor + HoldReleaseMarginPercent` (2 %), while the car resumed at
`floor + 0`. The car therefore came back *while the pack was still held*, and the steady state was not
oscillation at all: SOC pinned to the floor, the car eating the whole surplus, and the grid covering
every dip.

### What was built

- **A resume margin.** `FloorResumeMarginPercent` (default 5 %): charging continues down to the floor,
  a paused session restarts only at `floor + margin`. Runtime-settable from Home Assistant and the web
  UI like the floor itself, and floored at `HoldReleaseMarginPercent` in `ForecastRuntimeSettings` —
  one place, so neither configuration nor an HA number can recreate the inversion. On a 9 kWh pack 5 %
  is ~450 Wh, about nine minutes of a 3 kW surplus going into the battery.
- **The clamp and the trajectory split apart.** `SolarDayPlanner` now reports
  `TrajectorySocFloorPercent` (unclamped) alongside `RequiredSocFloorPercent` (clamped to
  `MinBatterySocFloorPercent`). Falling through the trajectory risks the evening 100 % and still stops
  the session at once; falling through the clamp while the trajectory sits far below — the normal case
  on a sunny morning, when the sun could recover a much deeper discharge — is a preference rather than
  a physics problem, so it goes through `MinRunTime` like any other soft reason and the session is held
  at 6 A instead of being cut short.
- Both floors are published: `soc_floor` and the new `soc_floor_traj`, so the reason a session paused
  is readable from the dashboard rather than from the logs.

- **A guard band, so the pack recovers rather than hovers.** The two changes above stop the flapping
  but not the second failure mode: a car taking every watt the sun makes holds SOC exactly on the floor
  for the whole morning, no cycling at all but no recovery either. While SOC is inside the resume
  margin, `FloorGuardReserveWatts` (default 750) is withheld from the car and the loan is suppressed —
  a loan and a reserve at the same SOC would cancel out, paying a round trip for no net movement. The
  band reuses the resume margin's width rather than adding a second knob to keep in sync with it, and
  by construction only a running session can be inside it: a paused one is held below by the margin.
  On a marginal surplus the reserve stops the session, which is the point — the pack takes the whole
  surplus and the margin keeps the car off until it is clear, converting a dozen short cycles into one
  long one.

### Session samples also record the site and the car (same PR)

The floor work above needed a way to see what actually happened on a real morning, and the session
store only recorded the car's side of it. Five fields were added to every sample:

- `SolarWh`, `GridImportWh` — what the *roof produced* and what the *site imported* since the session
  opened. Neither is derivable from the existing `FromSolarWh` / `FromGridWh`, which are the car's
  attributed share: the difference is what the house and the home battery took. Export is not netted
  off the import total, or a sunny hour would cancel out an expensive evening.
- `ForecastSolarWh` — the same integral over the forecast, so a session carries its own
  forecast-versus-reality line. Null rather than 0 while no forecast has been available for any part of
  the session; 0 would read as "the forecast predicted nothing".
- `VehicleChargeTimeRemainingMinutes`, `VehicleChargeTimeRemainingReported` — the car's **own**
  estimate of the time it still needs, which is a number only the car can produce: it knows its charge
  curve, its taper and its target. Stored as a plain number with a companion flag rather than as a
  nullable, on request: a chart wants a series it can draw. The flag is not optional decoration —
  `0` is also what a car that has finished reports, so without it a feed that publishes nothing is
  indistinguishable from a car saying "done". `VehicleState` itself keeps the codebase's usual
  `null`-means-absent contract; the flattening to `0` + flag happens only at the storage boundary.
- `VehicleSocPercent`, `VehicleSocCapturedAt` — the car's own SOC from the vehicle feed, with the time
  the *car* captured it. The capture time is not optional decoration: the reference feed lags by hours
  (2h and 3.5h both observed), so a SOC stored without it cannot be told from a live reading. A feed
  that goes quiet mid-session leaves the last reading standing rather than blanking the column, since
  samples are forced far more often than the car reports.

The MQTT contract gained one optional key, `charge_time_remaining_minutes`, parsed on the same terms
as everything else there — absent is fine, present-but-unusable is not. A value outside 0–10080 minutes
is rejected with the rest of the payload: negative is nonsense and a fortnight is a unit mix-up
(seconds published as minutes), and either would poison a chart. The documented Home Assistant
templates omit the key rather than defaulting it, since a defaulted `0` would arrive flagged as
reported and read as a finished car.

`ChargingSessionTracker` gained the three integrators and takes the vehicle state the same way it
already takes the forecast — passed in by `SessionRecordingWorker`, not looked up, so the strategy stays
free of both services and the control path acquires no new dependency. Database schema v2 adds the
columns by `ALTER TABLE`; a v1 file upgrades in place on startup and keeps `0` for the totals nothing
integrated at the time. `ChargingSessionDocument.CurrentSchemaVersion` moves to 2 — purely additive, so
a v1 reader is unaffected.

One figure *is* surfaced now, because it answers a question you have while the day is running rather
than afterwards: **Forecast solar power**, the forecast's expectation at this instant, published beside
the measured `Solar power` in Home Assistant (`forecast_solar_w`) and on the web dashboard. Zero rather
than absent when nothing covers the moment, and published in **every** mode — a forecast-versus-reality
comparison that only existed while the `Forecasted` mode was driving would be useless for deciding
whether to select it. The session store keeps its own nullable copy of the same lookup, because after
the event "no forecast" and "the forecast said zero" are worth telling apart.

The rest of the rendering is **deliberately deferred to a later change**, not overlooked: this one lands the capture
path so real sessions start accumulating the data now, and the charts can be built against sessions
that already have it rather than against an empty table. The session detail page still charts
home-battery SOC alone, and no Home Assistant entity was added (this feature is history, not
telemetry).

### Verification performed

- 514 unit tests pass. New coverage: the resume margin (start vs continue at the same SOC, restart once
  met, never demanding more than 100 %), the clamp-vs-trajectory split in both directions and past the
  dwell timer, the guard band (trimmed setpoint inside it, whole surplus above it, a marginal surplus
  handed to the battery, no loan inside it), the planner reporting the two floors, the hold-release
  lower bound in the runtime settings, and the new HA entities. For the session fields: the three
  integrators across a session, export not netted off import, the null-not-zero forecast total, the
  car's SOC with its capture time, a quiet feed leaving the last reading standing, a reading with no
  SOC carrying no capture time either, everything resetting between sessions, the SQLite round trip,
  and a v1 file migrating in place with its existing rows still readable. For the car's estimate:
  parsing it, an absent one, a reported zero kept apart from an absent one, impossible values rejected
  at both ends, and the zero-plus-flag pair surviving the round trip. For the forecast power: the
  discovery config, the payload carrying it beside the measured figure with no plan block present, and
  the dashboard tile in both the populated and the no-forecast case.
- **Not yet verified on real hardware, and this needs a plugged-in car to verify.** Nothing here can
  be confirmed from unit tests or a dry run: the whole point is how the loop behaves against a real
  pack, a real charger and real cloud cover. What to watch on the first marginal morning:
  - the count of `Charging` → `Paused` transitions in one morning — the number this change exists to
    reduce. Anything above two or three means the margin is too small for this site's noise.
  - `soc_floor` against `soc_floor_traj` while the car is charging: on a sunny morning they should be
    far apart, and a pause with them apart should log the "Holding at 6A for the minimum run time"
    reason rather than an outright pause.
  - that the hold releases *before* the car returns — SOC should visibly climb off the floor between
    the pause and the restart, and grid import while the car is charging should not sit at the floor
    for long stretches.
  - the effect on delivered EV energy: the margin and the reserve both cost charging time on marginal
    days by design, and 5 % / 750 W may prove too conservative on this pack. The reserve is the first
    knob to lower if marginal mornings stop reaching the 6 A floor at all.
  - **that the session store's new columns fill in.** The car's SOC in particular: it comes from a
    feed that can be absent, stale or dead, and a session recorded with `vehicle_soc_percent` null
    throughout means the feed, not the store, is what needs looking at.
  - **whether the ID.4 reports a remaining time at all.** The entity name in the documented template is
    unverified against this install, and `volkswagen_connect` does not expose one on every model. A
    session with `vehicle_charge_time_remaining_reported` false throughout means the automation needs
    the right entity, or that this car simply has nothing to say — both fine, neither an error.
  - **that the reserve actually lands in the battery.** It only does if the withheld surplus has
    nowhere else to go; watch `Battery power` climb while the car charges at the trimmed setpoint, and
    watch for export instead, which would mean the reserve is being spilled rather than stored.
  - **grid import during a clamp dip.** Routing the clamp breach through `SoftPause` inherits that
    method's existing trade — up to `MinRunTime` at 6 A — and a clamp dip that coincides with the sun
    disappearing entirely will now hold ~4.2 kW for up to ten minutes, covered by the grid because the
    hold is armed. That is at most ~700 Wh and it is the same bargain the surplus dip already makes,
    but it is the one place this change can cost money rather than save wear. Watch grid import around
    a pause; if it is material, gate the soft path on the live surplus still clearing the 6 A floor.

---

## 2026-08-17 — Vehicle telemetry phase 1: the car's battery SOC over MQTT (issue #73)

The controller can now read the **car's own** battery state — as distinct from the home battery the
inverter reports, and from the charger's view of what is plugged into it. Read-only: nothing in
`ChargeControl` or `BatteryHold` consumes it, and it is not republished to Home Assistant, which is
where it comes from.

### Why MQTT rather than a car API

There is no Volkswagen, Škoda or Tesla integration in this tree, deliberately. The controller
subscribes to **one topic with one JSON schema**, and each car is adapted onto that schema by a
template in Home Assistant.

The reason is that every source spells the same facts differently — the VW EU Data Act portal emits
`CHARGE_STATE_CHARGING_HV_BATTERY`, `volkswagen_connect` emits `notReadyForCharging`, an OBD dongle
emits raw CAN values — and all of them are reverse-engineered against backends that change. In May–June
2026 Volkswagen retired the WeConnect OAuth client and put the CARIAD token exchange behind app
attestation, breaking `volkswagencarnet`, `evcc` and `openWB` outright. Owning a client here would mean
chasing that forever, in a codebase whose stated point is not depending on clouds. Owning a *schema*
instead means a second vehicle costs no code: an Elroq, a Tesla or a Kia is a copied automation.

### What was built

- `Gleanvolt.Core`: `VehicleState`, `VehicleChargeState`, `VehiclePlugState`, `IVehicleTelemetry`,
  `VehicleStateHolder`.
- `Gleanvolt.Infrastructure`: `Vehicles/VehicleTelemetryPayload` — the wire contract and its parser,
  pure so it is testable without a broker.
- `Gleanvolt.Hosting`: `Configuration/VehicleOptions`, `Vehicles/VehicleMqttWorker`.
- `Gleanvolt.Web`: a dashboard section showing SOC *and the reading's age*, plus `VehicleDisplayOptions`
  — the same arrangement as `WebBuildInfo`, since the UI cannot see the host's options classes.

MQTTnet was already referenced by `Gleanvolt.Hosting`, so no project gained a package.
`IVehicleTelemetry` copies `ISolarForecastService`'s contract — fed asynchronously, answers
synchronously — so the poll loop never does I/O for this.

### Architecture decisions

- **Everything except `CapturedAt` is optional.** No two sources report the same set, and absent is
  `null` or `Unknown`, never zero — a zero SOC would read as a flat battery. `CapturedAt` is mandatory
  because it is the *car's* capture time rather than the arrival time, and staleness cannot be judged
  without it.
- **The parser's rule is: absent is fine, present-but-unusable is not.** `"soc_percent": "unavailable"`
  is exactly what a Home Assistant template emits when its source entity drops out. Rejecting the whole
  payload leaves the last good reading in place with a visibly growing age — a diagnosable state —
  instead of half-trusting junk. Unrecognised *enum* values are the one exception and map to `Unknown`,
  because those vocabularies are open-ended and an unfamiliar charge state should not cost us the SOC.
- **A single concrete topic, not a `+` wildcard.** A wildcard across several cars would silently let the
  newest message win regardless of which car it described. Multi-vehicle needs an explicit
  active-vehicle selector, which is a later phase.
- **The publisher must retain.** A controller restart is then handed the last reading on subscribe
  rather than waiting up to a quarter of an hour for the source's next update.
- **`Vehicle__BrokerHost` is overridable**, unlike the pinned `HomeAssistant__BrokerHost`. The car's
  data is *published* by Home Assistant, and under `deploy-controller-only.sh` there is no `mosquitto`
  on the compose network at all, so "the broker beside us" is the common case rather than the only one.

### Why it is advisory only, and always will be

Measured on the reference install rather than assumed:

- A parked car's report was **2 hours** old on one reading, **3.5 hours** on another, and **10 hours**
  on the first one the controller actually received. Hours stale is the normal case — and not a problem,
  since a parked car's SOC does not drift.
- The upstream `volkswagen_connect` session **expired after roughly 15 hours**, taking every entity to
  `unavailable`. Recovery needed a human re-entering a password plus an email OTP; it cannot self-heal.
- **Target SOC is not reliably available at all.** The portal's field is
  `batteryStatus.navigationTargetSOC_pct` and is null unless the car has an active charge plan; the EU
  Data Act equivalent (`settings.target_soc`) needs a separate continuous data request that VW can take
  days to start filling.

So `MaxAge` (12 h by default) exists to catch a **dead feed**, not to reject merely old numbers, and a
charge target stays configuration rather than something read from the car. Phase 2 inherits that
constraint: anything that writes to hardware must behave identically when this feed is absent, stale or
gone.

### Verification performed

- 474 unit tests pass, 0 build warnings. The parser's cover offset preservation, absent versus
  present-but-unusable SOC, epoch-number rejection, case-insensitive enum names, unknown-enum
  tolerance, forward compatibility with unrecognised properties, and non-object payloads. The dashboard
  tests cover the section being hidden entirely when nothing has reported, the stale marker past
  `MaxAge`, and a 3.5-hour reading *not* being called stale.
- **End to end against the live ID.4 on the Pi**, with the Home Assistant automation publishing
  retained:

  ```
  [22:44:05 INF] Vehicle telemetry enabled; broker mosquitto:1883,
                 topic gleanvolt/vehicle/id4/state, max age 12:00:00.
  [22:44:05 INF] Subscribed to vehicle telemetry on gleanvolt/vehicle/id4/state.
  [22:56:17 INF] First vehicle reading from gleanvolt/vehicle/id4/state:
                 SOC=28% charge=Idle plug=Disconnected captured 2026-08-17T10:44:23+00:00
  ```

  Parsed on the first attempt with zero rejected payloads. `charge=Idle` confirms the template mapped
  VW's `notReadyForCharging` onto the normalised vocabulary, and the `+00:00` offset survived intact —
  taken from `last_vehicle_report`, not the arrival time. The reading was over ten hours old when
  received, which is correct for a car parked all day and is precisely the case the design exists for.

### Not done / open

- Nothing consumes it. `ChargeControl` and `BatteryHold` are untouched.
- No per-vehicle capacity and no kWh conversion, so no "kWh to deliver by departure" — that is phase 2,
  and it is the point at which the unavailable target SOC starts to matter.
- No active-vehicle selector, so a second car would need one before it could share the charger.
- No Home Assistant entity for any of this, on purpose: Home Assistant is the source.

### Files

- `src/Gleanvolt.Core/Models/VehicleState.cs`, `VehicleStateHolder.cs`
- `src/Gleanvolt.Core/Enums/VehicleChargeState.cs`, `VehiclePlugState.cs`
- `src/Gleanvolt.Core/Interfaces/IVehicleTelemetry.cs`
- `src/Gleanvolt.Infrastructure/Vehicles/VehicleTelemetryPayload.cs`
- `src/Gleanvolt.Hosting/Configuration/VehicleOptions.cs`, `Vehicles/VehicleMqttWorker.cs`
- `src/Gleanvolt.Web/VehicleDisplayOptions.cs`, `Components/Pages/Dashboard.razor`
- `deploy/docker-compose.yml`, `deploy/.env.example` (PR #75 — the `Vehicle__*` pass-throughs, without
  which the setting was unreachable on the Pi)

---

## 2026-08-16 — Third-party notices gain the register-map source; releases stop assuming a feed

Two follow-ups, neither of which changes any behaviour.

### The register maps are attributed

`THIRD-PARTY-NOTICES.md` covered every NuGet dependency but not the one piece of *derived* material in
the tree: register addresses, the Power Control block's field layout and several enumerated control
values were read from [wills106/homeassistant-solax-modbus](https://github.com/wills106/homeassistant-solax-modbus)
(Apache-2.0, Copyright 2025 William Swann), because no SolaX document describing them is public. The
individual files have always said so; the notices file now does too, under its own heading, since it
is not a dependency and does not belong in the components table.

Individual addresses are facts about hardware and the implementation here is independent. The
attribution is given anyway: honouring the upstream licence costs nothing, and the EU database right
protects the investment in assembling and verifying a map like that independently of copyright.

### Releases produce artifacts, not feed pushes

`publish-packages.yml` became `release.yml`, and the `dotnet nuget push` step is gone along with its
`NUGET_API_KEY` requirement. A `v*` tag now produces a GitHub Release carrying:

- **Self-contained builds** for `win-x64`, `linux-x64` and `linux-arm64`. Self-contained means the
  runtime ships inside, so a Windows user who has never heard of .NET can unzip and run it — the gap
  the container images cannot fill. Each zip also carries `LICENSE`, `LICENSE-MIT`,
  `THIRD-PARTY-NOTICES.md` and the README, because a downloaded zip is the artifact least likely to be
  traced back to the repository.
- **The four `.nupkg` files**, attached rather than pushed. Packing stays because it is a cheap check
  that the package metadata is coherent, and because it produces the artifact if a feed is ever
  wanted. A consumer takes this repository as a submodule instead: no feed, no credentials, and the
  submodule commit pins the version exactly.

Trimming is off deliberately — the configuration binder and options types resolve reflectively, and a
trimmed build fails at startup rather than at compile time.

### Verification

All three runtime identifiers publish cleanly with the correct native SQLite (`e_sqlite3.dll` on
Windows, `libe_sqlite3.so` on arm64) and the Blazor static assets present. The `linux-x64` build was
then run directly from its publish directory: it logs `Gleanvolt 0.0.0-dev (ea806e3) starting.`, binds
its port and serves `blazor.web.js` at 200,645 bytes and the stylesheet at full size — static web
assets in a self-contained publish being exactly the thing that fails silently.

## 2026-08-16 — Renamed to Gleanvolt

A rename, not a refactor: no behaviour, configuration or feature change. See DECISIONS.md for why the
vendor name stays where it does.

### What moved

Five projects and four test projects, `Solax.*` → `Gleanvolt.*`, with namespaces to match.
`SolaxLocalController.slnx` → `Gleanvolt.slnx`. `SolaxControllerHostingExtensions` →
`GleanvoltHostingExtensions`, and its two public entry points to `AddGleanvolt()` / `UseGleanvolt()`.
`SolaxPollingService` → `PollingService`, since it is the application's main loop rather than a vendor
adapter. The Razor class library's static assets move with the assembly, so the UI now serves
`_content/Gleanvolt.Web/...`.

Infrastructure: image `ghcr.io/mpospisil/gleanvolt`, containers `gleanvolt-*`, deploy directory
`/opt/gleanvolt`, log files `gleanvolt-.log`. The repository was renamed in place; the image name
follows it automatically because the workflow reads `${{ github.repository }}`.

### What deliberately did not move

`SolaxOptions`, the `Solax:` configuration section, the `SOLAX_*` environment variables, the register
maps and the vendor register enums. Those describe SolaX hardware, not this product, and a second
vendor will sit beside them rather than replace them.

Home Assistant's `DeviceId` and `BaseTopic` are unchanged, so no entity is renamed and no history is
orphaned; only the display name becomes "Gleanvolt". `HaDiscoveryTests` needed no edit at all, which
is the clearest confirmation the seam held.

### Verification

434 tests pass. `dotnet pack` produces `Gleanvolt.*` packages carrying the licence files. The Linux
image builds, starts, logs `Gleanvolt 0.0.0-dev starting.`, and serves `blazor.web.js` plus every
`_content/Gleanvolt.Web/` asset at full size — the RCL asset path was the most likely thing to break
silently, because a wrong path there returns an empty 200 rather than a 404.

Files: everything except `docs/DECISIONS.md` and `docs/IMPLEMENTATION_LOG.md`, which are append-only
records of how the tree was at the time.

## 2026-08-16 — Solax.Hosting: the composition root leaves the executable (#66)

A pure refactor — no behaviour, configuration or feature change. `Program.cs` was 399 lines of DI and
the stack could only be consumed by running `Solax.Worker`, even though only two files in that project
were host-specific.

### What moved

`src/Solax.Hosting/` is a new class library between `Solax.Infrastructure` and `Solax.Worker`. It
took 22 files unchanged apart from their namespace: `SolaxPollingService`, `ChargingControlCoordinator`,
`ChargeControlCycleResult`, `ChargeControlModeSelector`, `BatteryHoldSelector`,
`SolarForecastRefreshWorker`, `HostShutdown`, `NoListenServer`, `BuildInfo`, and the `Configuration/`,
`Forecasting/`, `HomeAssistant/` and `Sessions/` folders whole. `tests/Solax.Worker.Tests` became
`tests/Solax.Hosting.Tests` with it — every type it covers moved, and the tests themselves needed only
the namespace.

`SolaxControllerHostingExtensions` is the one new file: `AddSolaxController()` carries every
registration from `Program.cs`, comments and all, since the comments explaining *why* a registration
is shaped the way it is are the most valuable part of what moved.

### What stayed

`Solax.Worker` is now `Program.cs`, `DotEnv.cs` and `appsettings.json`: the `.env` load, Serilog's
configuration and `SelfLog`, the `hash-password` tool, the startup log lines, the Windows timezone
warning and the exit code. ~95 lines. It references `Solax.Hosting` and nothing else, so nothing in
the host can reach past the composition root.

### Three things that needed more than a move

- **The implicit usings.** The moved code was written against the Web SDK's; a plain class library
  supplies only the `System` ones. Re-declared as `<Using />` items in the `.csproj` rather than as 22
  files of `using` directives.
- **The Kestrel port.** `builder.WebHost.ConfigureKestrel(...)` became
  `services.Configure<KestrelServerOptions>(...)` — the same registration, but callable without a
  builder, which is what lets a non-web host use `AddSolaxController` too.
- **`UseStaticWebAssets()`.** The only thing that cannot be a registration, so it is the entire body
  of the `WebApplicationBuilder` overload.

### Packaging

`Directory.Build.props` gained the shared package metadata with `IsPackable` defaulting to `false`;
the four libraries opt in, `Solax.Worker` stays out. `Directory.Build.targets` is new, and holds the
parts conditioned on `IsPackable` (the README and the licence text in the package, XML docs with
CS1591 silenced) because `.props` is imported before a project sets that property. The licence goes in
as `PackageLicenseFile` rather than an SPDX expression, so the terms travel inside the artifact and
the package says whatever `LICENSE` says without a second place to keep in step. `.github/workflows/publish-packages.yml`
packs and pushes on a `v*` tag using the same version derivation as the image workflow; it needs a
`NUGET_API_KEY` secret and fails loudly rather than silently if one is missing.

### Verification

434 tests pass unchanged. `dotnet pack` produces the four packages and their symbol packages. Run
against the live install: the UI comes up on 8090 and serves `blazor.web.js` (200,645 bytes) and every
`_content/Solax.Web/` asset, and with `Web__Enabled=false` nothing listens on 8090 and no "Web UI
enabled" line appears — the two properties the split was most likely to break.

Files added: `src/Solax.Hosting/*`, `Directory.Build.targets`,
`.github/workflows/publish-packages.yml`.
Files changed: `src/Solax.Worker/{Program.cs,Solax.Worker.csproj}`, `Directory.Build.props`,
`SolaxLocalController.slnx`, `Dockerfile`, `Dockerfile.windows`, `README.md`, `docs/DECISIONS.md`.

## 2026-08-16 — The service can be stopped from the UI and from Home Assistant, and stays stopped

Killing the controller was the only way to take it down, and the cost of that is one specific thing:
`SolaxPollingService.StopAsync` pauses the charger on the way out, so a killed process leaves the car
drawing at the last current we wrote. Everything else the graceful path does — closing the open
session as `ServiceStopped`, flushing the store, disconnecting MQTT — was already implemented and
already correct. **No shutdown logic was added; only a way to ask for it that isn't an ssh session.**

### One seam, two surfaces

`Solax.Core/Interfaces/IServiceShutdown.cs` — `RequestStop(string source)` — sits alongside
`IChargeControlModeSelector`: framework-free, driven by both control surfaces, owned by neither.
`Solax.Worker/HostShutdown.cs` implements it over `IHostApplicationLifetime.StopApplication()` and
records that the stop was asked for.

- **Web UI.** `Health.razor` gets a *Service* section with a two-click **Stop service** control. Two
  clicks because it is one-way from the browser: the page goes down with the service. The final
  render carries the command that starts it again, since it is the last thing the user will see.
- **Home Assistant.** A `button` entity, `homeassistant/button/solax_controller/stop_service/config`,
  published unconditionally with `entity_category: "config"` so it lands in the device's
  configuration panel rather than on the auto-generated dashboard card. Only an exact `PRESS` payload
  acts (`HaDiscovery.IsPress`) — the topic is the one command that cannot be undone from HA, so a
  stray retained message must not be able to take the controller off the air. The handler publishes
  nothing afterwards: the shutdown it starts disposes the MQTT client, and racing a publish against
  that only produces a logged failure in the last second of the run. The acknowledgement the
  dashboard actually sees is the existing availability topic going `offline`, which
  `MarkOfflineAndDisconnectAsync` already publishes.

### The exit code is the mechanism, not a detail

`restart: unless-stopped` restarts on *any* exit, so under it a Stop button is a Restart button. The
controller therefore moves to `restart: on-failure` and chooses its exit code: `0` for a requested
stop (stays down), `HostShutdown.TerminatedExitCode` = 143 for a SIGTERM (reboot, daemon restart —
comes back), non-zero for a crash or a power cut (comes back). See DECISIONS.md for why the reboot
case is worth the extra machinery on this particular box.

`stop_grace_period: 60s` goes with it, and the shutdown pause is separately bounded to 10s
(`ChargingControlCoordinator.DefaultShutdownPauseTimeout`). Both numbers come from measuring a real
stop rather than guessing — see "What a real stop measured" below.

### The log now marks the end of a run

Caught by using the feature on a real run: the stop worked, but the log just *ended* after the last
poll line — nothing said the process had stopped rather than died. `HostShutdown.LogWhenStopped()`
hooks `ApplicationStopped` (not after `Run()`, where Serilog has already gone down with the service
provider) and writes one of two lines, naming the requester and the exit code:

```
SolaX Local Controller stopped cleanly at the request of Web UI. Exiting with code 0: ...
SolaX Local Controller stopped cleanly after a termination signal. Exiting with code 143: ...
```

A log ending without either is a run that died. On the Pi that is the only evidence there is — the
journal is RAM-only, and the box hard-stops on its own.

### What a real stop measured

Stopping the service from the web UI on a live system took **19.3 seconds**, and two more poll cycles
ran after the request. The log explains it without instrumentation: a poll that started at 09:53:37.8
did not finish until 09:53:58.5 — 20.7 seconds — and returned `EvMode=n/a EvCurrent=n/a`, the
absent-charger path. Each unanswered read costs the 5-second Modbus connect/IO timeout, and a read
already in flight cannot observe the shutdown's cancellation until it returns.

Nothing was wrong with the stop itself, but two numbers were wrong:

- **`stop_grace_period` 30s → 60s.** 19s of it went on a shutdown with *nothing charging*.
- **The pause now has its own 10s deadline.** This is the case that actually bites: with a session
  active, `PauseOnShutdownAsync` does a read *and* a write against that same silent charger, so the
  budget can run out mid-write — SIGKILL, car still drawing. It now gives up on a stated deadline and
  logs "Gave up pausing the charger on shutdown after 00:00:10 — it is not answering", which is at
  least actionable. Covered by a test that would hang rather than fail if the bound regressed, so it
  uses `WaitAsync`.

### Two things the tests would not have caught

**Resolving from `host.Services` after `host.Run()` aborts the process.** `Run()` disposes the service
provider on its way out, so the first version — `return host.Services.GetRequiredService<HostShutdown>().ExitCode;`
— threw `ObjectDisposedException` and produced exit **134, core dumped**, on every SIGTERM. Found by
running the built binary and sending it a signal, not by any unit test; the fix is to resolve before
`Run()` and hold the reference.

**Docker's restart semantics were verified rather than assumed** (Docker 29.7.1): exit 0 under
`on-failure` stays exited (`restartCount=0`), exit 143 is restarted, `unless-stopped` restart-loops on
exit 0, and a `docker compose stop` stays stopped whatever the code. The whole feature rests on the
first two.

The end-to-end path was then exercised against a real broker: discovery config published, `ON` on the
stop topic rejected with the service still running, `PRESS` accepted → graceful shutdown → **exit 0**.

### Files

| File | Change |
|---|---|
| `src/Solax.Core/Interfaces/IServiceShutdown.cs` | new — the seam |
| `src/Solax.Worker/HostShutdown.cs` | new — implementation, exit-code decision |
| `src/Solax.Worker/Program.cs` | registration; resolve before `Run()`; return the exit code |
| `src/Solax.Worker/HomeAssistant/HaDiscovery.cs` | stop-service topic, button config, `PRESS` parsing |
| `src/Solax.Worker/HomeAssistant/HomeAssistantMqttWorker.cs` | subscribe and handle the press |
| `src/Solax.Web/Components/Pages/Health.razor` | the Service section |
| `src/Solax.Web/wwwroot/css/site.css` | `.danger` / `.secondary` buttons, `.stopping` |
| `deploy/docker-compose.yml` | `restart: on-failure`, `stop_grace_period: 60s` |
| `README.md`, `deploy/README.md`, `docs/DECISIONS.md` | the entity row, the stop/start runbook, the record |
| `tests/…` | `HostShutdownTests`, button + payload cases in `HaDiscoveryTests`, the confirm flow in `HealthPageTests` |

---

## 2026-08-14 — The repo builds and tests clean on a non-English Windows machine

No control logic changed, and nothing here alters production behaviour on the Pi. Three unrelated
things made the repo hostile to a Windows development machine, and two of them could not reproduce on
Linux or in CI by construction — which is the reason they are worth a log entry rather than just a
commit message.

### Number formatting inherited the OS locale

`Solax.Web` renders kWh, watts and percentages, and nothing pinned a culture, so formatting followed
whatever the host OS ran under. On a cs-CZ machine the decimal separator is a comma: the dashboard
showed `6,00 kWh`, and every bUnit assertion written against `6.00` failed. The figures are units,
not localized prose — there is no translation story for this dashboard — so the target is invariant
culture rather than a configured one.

The fix is a `[ModuleInitializer]` in `Solax.Web/CultureConfiguration.cs` setting
`CultureInfo.DefaultThreadCurrentCulture` and `DefaultThreadCurrentUICulture` to invariant.
Deliberately **not** in the entry point: `Solax.Web` is loaded by two hosts — `Solax.Worker` in
production and `Solax.Web.Tests` under bUnit — and an initializer in `Program.cs` would never run for
the test host, leaving exactly the assertions that caught this still broken. That placement is what
CA2255 warns about, so the suppression carries that reasoning inline.

### SQLite held the database file open past `Dispose`

`Microsoft.Data.Sqlite` pools connections, and the pool keeps the native file handle open after every
`SqliteConnection` using it has been disposed. Unix lets you delete a file out from under an open
handle; Windows refuses. So a test that disposed the store and then deleted its database — which is
what the suite does between cases — failed with "file in use" on Windows and passed everywhere else.

`SqliteChargingSessionStore.Dispose` now calls `SqliteConnection.ClearPool`, releasing the handle
deterministically instead of at finalization. Production impact is nil: the store lives for the
lifetime of the process and the pool dies with it. This is a test-cleanup fix that happens to belong
in the production type, because the pool is the production type's to release.

### The web UI could not be reached in local development

`Web:Enabled` is `false` and `Web:RequireAuthentication` is `true` in the shipped `appsettings.json`,
which is the right production posture and the wrong one for a developer who just wants to look at the
page: it means no listening socket at all, and then a password hash requirement on top.

Rather than weaken the shipped defaults, the overrides go in `appsettings.Development.json`
(`Web:Enabled` true, `Web:RequireAuthentication` false) so they apply only under the Development
environment. That file was previously not loaded when debugging at all — `.vscode/launch.json` set
`DOTNET_ROOT` but never `DOTNET_ENVIRONMENT`, so F5 ran as Production. Setting it there is what makes
the override reachable, and brings the debugger in line with `dotnet run`, which already gets
Development from `Properties/launchSettings.json`.

## 2026-08-13 — The controller can serve its own UI, and is still a headless worker when it doesn't

Phase 0 of [#44](https://github.com/mpospisil/solax-controller/issues/44) ([#45](https://github.com/mpospisil/solax-controller/issues/45)):
scaffolding only. Nothing a user would call a feature ships here — one diagnostic page does — but the
seam the remaining six phases hang off is now proven end to end.

### What moved, and why only this

`ChargeControlStatusHolder` moved from `Solax.Worker` to `Solax.Core.Models`. Its own doc comment
always said it existed "so the reporting layer can publish it without being coupled to the polling
loop", with Home Assistant named as an example rather than the only consumer; the second consumer has
now arrived, in an assembly that must not depend on the host. It is a plain object with an event, so
Core's no-framework-dependencies rule needed no exception.

`ChargeControlCycleResult` shared that file and did **not** move: it is how the poll loop talks to
itself, has no consumer outside `Solax.Worker`, and belongs where it is. It now has its own file.

No control logic moved. Nothing in `Solax.Core` changed semantically.

### The host is a web host that is usually not a web server

`Solax.Worker` switched to `Microsoft.NET.Sdk.Web` and `WebApplication.CreateBuilder`. Every existing
`AddHostedService` registration is untouched, and the poll loop, MQTT worker and session recorder are
unaware any of this happened.

The interesting half is the off switch. **An ASP.NET host with no endpoints mapped still listens** —
Kestrel falls back to its default address when nothing configures an endpoint, which on a LAN
appliance means a port the operator never asked for and cannot find in any config file. So with
`Web:Enabled` false the host registers `NoListenServer` in Kestrel's place: it starts nothing, binds
nothing and accepts nothing. Registration order does the work — Kestrel registers itself with
`TryAdd` during `CreateBuilder`, and the last `IServer` registration is the one resolved.

When the UI *is* enabled, the port comes from `Web:Port` via `ConfigureKestrel(...ListenAnyIP(port))`
rather than `ASPNETCORE_URLS`. A code-backed endpoint outranks the hosting addresses, so an inherited
environment variable cannot quietly move the UI somewhere else.

### The quirk that cost the most time

`_framework/blazor.web.js` 404s, and everything else looks fine.

Pages prerender correctly, the markup is right, the CSS loads, and the browser shows a static page
that never updates — with the only evidence being a failed request in the developer console. The
cause is in the SDK: `Microsoft.NET.Sdk.Web.ProjectSystem.targets` infers Blazor support from the
host project *containing `.razor` content items*, and this host deliberately contains none — every
component lives in `Solax.Web`. Without that inference the `Microsoft.AspNetCore.App.Internal.Assets`
package is never referenced and the script is never published.

The fix is one property in `Solax.Worker.csproj`, `RequiresAspNetWebAssets=true`, which is exactly the
knob the SDK exposes for this case. Recorded in `docs/DECISIONS.md` because it is invisible in code
review and would otherwise be rediscovered on the Pi.

### The second quirk, found by actually opening the page

The first one has a sibling, and it is worse because the first fix hid it. With
`RequiresAspNetWebAssets` in place the script is published and `GET /_framework/blazor.web.js`
answers **200 — with an empty body**. Not a 404, not a log line, not a console error: the page
renders perfectly, and then never updates, because the script that would have opened the circuit
arrived zero bytes long.

The cause is that assets living in build output rather than in a `wwwroot` folder — the library's
stylesheet and Blazor's own script — are only wired into the file provider automatically in the
**Development** environment. `dotnet run` outside it (no `DOTNET_ENVIRONMENT`, i.e. Production from
source) has no `wwwroot` to fall back on and serves nothing, successfully. `builder.WebHost
.UseStaticWebAssets()` asks for them explicitly; in a published app the manifest it reads does not
exist and the call does nothing, so it is free.

Worth recording how it was missed: the first verification pass checked HTTP **status codes**, and
all three assets returned 200. A status code is not content. The checks below now compare
`%{size_download}` against the file on disk.

`Solax.Web` also takes a `FrameworkReference` on `Microsoft.AspNetCore.App` instead of the
`Microsoft.AspNetCore.Components.Web` package the RCL template offers: these components only ever run
server-side, so WebAssembly compatibility buys nothing and a duplicate assembly costs.

### The image had to change with the code

Both Dockerfiles now build on `dotnet/aspnet` rather than `dotnet/runtime`, and both copy the new
project file in the restore layer. This is not deferrable to the phase that adds compose profiles:
the framework reference is a property of the build, so a `dotnet/runtime` image would fail to start
the moment this merges, `Web:Enabled` or not. It costs roughly 25 MB of image on every platform.

### What the one page does

`/health` reports the running build, the configured time zone and the last completed poll. Every
value on it comes from the host's container — `WebBuildInfo` handed over by the composition root, the
zoned `TimeProvider`, and the status holder itself — which is the point: it proves DI reaches a
component in another assembly and that the component sees the same live objects the MQTT worker does.

It subscribes to `ChargeControlStatusHolder.Updated` rather than sampling it, so the timestamp
advances on its own as each poll lands. That makes it a real liveness check: a page that sits still
means the poll loop has stopped while the web host is fine.

### Verification performed

- **335 tests pass**, 12 of them new. The existing projects were not touched beyond the holder's
  namespace.
- **The seam test can fail.** `Follows_the_holder_instead_of_sampling_it_once` was re-run with the
  subscription commented out and does fail — a live-update test that passes either way is worthless.
- **Enabled, from source:** `blazor.web.js` and the library's stylesheet serve their full 200,645
  and 1,539 bytes (byte counts, not status codes — see above), and `POST /_blazor/negotiate` answers
  200 offering WebSockets. `ss -ltnp` shows one socket, on the configured port, and nothing else.
- **Driven in a real browser**, headless Chrome over CDP: the page renders styled, `Blazor` is
  defined, no console errors, and the "last poll" line advances — `00:27:27` to `00:27:40` on one
  page that was never reloaded. That is the seam working end to end: Modbus poll, holder, event,
  circuit, DOM. Checked in all three run modes (published output, Development, Production from
  source), because only the first two worked before `UseStaticWebAssets`.
- **Disabled:** `ss -ltnp` shows **no** listening socket in the process, while the poll loop keeps
  logging telemetry normally.
- **Published output, not just `dotnet run`:** static web assets resolve differently once published,
  so the same three URLs were re-checked against `dotnet publish` output. All 200.
- The `Timestamp` shown is formatted in the app's zone, not the machine's — the test asserts a Prague
  wall-clock time against a UTC status, which is the mistake it exists to catch.

**Not verified:** anything on the Pi. No container was built or run, so the aspnet base image, the
arm64 build and the real memory cost of a live circuit are all still on paper. Phase 6 owns the
compose profiles and the deploy documentation; nothing in the deploy stack changes yet, because the
UI is off by default.

**Files changed:** `src/Solax.Core/Models/ChargeControlStatusHolder.cs` (moved),
`src/Solax.Worker/ChargeControlCycleResult.cs` (extracted), `src/Solax.Worker/Program.cs`,
`src/Solax.Worker/NoListenServer.cs`, `src/Solax.Worker/Solax.Worker.csproj`,
`src/Solax.Worker/appsettings.json`, `src/Solax.Worker/HomeAssistant/HomeAssistantMqttWorker.cs`,
the new `src/Solax.Web/` project, the new `tests/Solax.Web.Tests/` project,
`SolaxLocalController.slnx`, `Dockerfile`, `Dockerfile.windows`, `README.md`, `docs/DECISIONS.md`.

## 2026-08-12 — The deploy guide described a Pi that no longer exists

Documentation only; no code changed. `deploy/README.md` was written against a Pi 3 B rooted on a
single USB SATA SSD running Bookworm. The host is now a Pi 3 **B+** on Trixie with a split boot, and
two of the nine preparation steps had become wrong rather than merely stale.

**Step 4 fails outright on Trixie.** It ran `dphys-swapfile swapoff`, and Raspberry Pi OS 13 does not
ship that package — the step dies with `command not found` before doing anything. The premise was
also false: the image already has swap. `/proc/swaps` shows `/dev/zram0`, ~905 MB, priority 100 —
zstd-compressed swap in RAM, with writeback to `/var/swap` through
`rpi-setup-loop@var-swap.service`. That `/var/swap` file is not a leftover to clean up; it is zram's
backing store, which is why `swapon --show` lists only the zram device. The step now verifies swap
instead of building it, and the optional disk swapfile it offers is explicitly gated on not being
SD-rooted.

**Step 3 edits a device the document never mentioned.** The cgroup instructions write
`/boot/firmware/cmdline.txt`, which on this host is the **SD card**, not the disk the OS runs from.
The M.2 still carries its own boot partition from the original image; editing that one is completely
silent. A new *Storage layout* section states the arrangement up front and step 3 links to it.

**Hardware quirk that forced the layout.** The Pi 3 boot ROM supports only USB Bulk-Only Transport
and gives the device roughly two seconds to enumerate. A Crucial P1 NVMe behind a Realtek RTL9210
bridge does not answer in time, so the board will not boot from it even with a byte-perfect image —
verified with a freshly flashed card whose `cmdline.txt` named a PARTUUID that existed at the time.
The Linux kernel drives the same adapter fine, so the SD boots and hands root to the NVMe. Recorded
in `docs/DECISIONS.md`.

**Also corrected:** the board is a Raspberry Pi 3 Model B+ Rev 1.3, not a Pi 3 B, in the prose and
the diagram. The distinction matters beyond pedantry — USB-boot OTP is set at the factory on a B+ and
must be burned by hand on a B, so the two boards fail to boot from USB for entirely different
reasons.

**Verified on the live host before writing any of it:** `/proc/swaps` and the `zram`/`rpi-setup-loop`
units; `findmnt` confirming `/` on `/dev/sda2` and `/boot/firmware` on `/dev/mmcblk0p1`;
`/proc/device-tree/model`; and that `cmdline.txt`, `fstab` and the on-disk PARTUUIDs all agree after
the first-boot resize renumbered them.

**Not verified:** whether `program_usb_timeout=1` or a powered hub would make the RTL9210 bootable.
Both are mentioned as untested options rather than recommendations.

**Files changed:** `deploy/README.md`, `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`.

---

## 2026-08-11 — The Windows entry in the manifest list had no build number

Found by inspecting the images the pipeline actually published rather than by reading the workflow.
The multi-platform index was correct in every visible way — `linux/amd64`, `linux/arm64` and
`windows/amd64` all present, every tag resolving, the amd64 image running and reporting the right
commit — but the Windows entry read:

```json
"platform": { "architecture": "amd64", "os": "windows" }
```

No `os.version`. `docker buildx imagetools create` drops it when it composes an index from tags, and
that field is how a Windows host picks an image it can actually run. With one Windows entry the
practical harm is small; with two — the `ltsc2022` + `ltsc2025` option considered when this was
designed — there would be nothing left in the index to tell them apart.

**`docker manifest` replaces `imagetools create` in the manifest job**, purely because it can set the
field: `manifest create`, then `manifest annotate --os-version`, then `manifest push`. The cost is a
push per public tag instead of one for all of them, which at this number of tags is not worth
optimising away.

**The build number is read off the built image, not hardcoded.** The Windows job now runs
`docker inspect --format '{{.OsVersion}}'` and exports it as a job output. A literal per ltsc release
would go stale on every base-image patch, and a stale value here would be worse than the missing
field it replaces — it would assert a specific host compatibility that is not true.

**The real lesson is that a green run proved nothing.** This defect shipped in the first release and
survived a second, because everything the workflow checked was fine. So the manifest job now ends by
asserting what it just published: every required platform present, and the Windows entry carrying a
non-empty `os.version`. `.github/scripts/verify-manifest.py` is a file rather than a heredoc — the
first attempt embedded it in the YAML and its unindented lines silently broke the block scalar, which
is its own small argument for not writing programs inside workflow files.

**Verified before pushing:** the script was run against the currently-published manifest, where it
correctly fails with exit 1 on the missing `os.version`; and against three fixtures covering a good
index, a Windows entry without the field, and a missing architecture. The good fixture also confirms
attestation manifests (`unknown/unknown`) are skipped rather than counted as platforms.

**Not verified:** the `docker manifest annotate` path itself, which needs a Windows image built on a
Windows runner. The next push to `main` exercises it — and unlike the daemon fix, this one cannot
pass silently, because the verify step fails the build if the annotation did not take.

Files added: `.github/scripts/verify-manifest.py`.
Files changed: `.github/workflows/publish-image.yml`.

---

## 2026-08-10 — The deploy path said `IMAGE_TAG=v1.0.0`, which would not have worked

An audit of the Raspberry Pi deployment files against the naming introduced in #35, prompted by the
question of whether they had kept up. Mostly they had. One thing had not, and it was the kind that
only fails at the moment you need it.

**`deploy/README.md` documented `IMAGE_TAG=v1.0.0` for deploying a release.** No such image exists.
Releases are cut as git tag `v1.0.0`, and `docker/metadata-action`'s `type=semver,pattern={{version}}`
strips the prefix, so the published image is `…/solax-controller:1.0.0`. The documented command would
have failed on the Pi with `manifest unknown` — during a rollback, which is exactly when nobody wants
to debug a tag string. The same file's own tag table two paragraphs later listed `1.0.0` correctly,
so the document contradicted itself; verified the stripping behaviour against the action's docs
rather than trusting either version of the file.

Both occurrences fixed, and the distinction is now stated where it can be tripped over: `v1.0.0` is
the git tag you check out, `1.0.0` is the image tag you pull. The one command that legitimately
contains both now says so inline.

**`deploy/.env.example` still described the pre-#35 world** — only `latest` and `sha-<short>`, no
released versions, no hint that the tag is platform-independent now. It is the file an operator
actually edits on the Pi, so it is the one place the scheme most needs to be right. It now lists all
three forms, carries the same no-`v` warning, and mentions the single-platform escape hatch for when
one platform holds up a release.

**`deploy/deploy.sh`'s usage header** gained the release form and a note that `IMAGE_TAG` names an
image tag rather than a git tag.

**The Linux `Dockerfile` header still read as the arm64 Dockerfile** — accurate about its mechanism,
but written when arm64 was the only target. It now says it builds both Linux architectures, points
at `Dockerfile.windows` for the OS it cannot build, and gives both `--platform` examples.

**Checked and correct, no change needed:** `deploy/docker-compose.yml`'s
`image: …/solax-controller:${IMAGE_TAG:-latest}` works unchanged with every new tag form and needs no
`platform:` key, because a manifest list resolves per host. The older `2026-08-02` decision record
still says CI builds `linux/arm64`; that file is append-only and the `2026-08-10` record supersedes
it, so it stays as written.

**A second pass checked the documentation against the code rather than against itself.** Three things
came out clean and are worth recording as checked, since "still accurate" is invisible otherwise:

- All 32 entities in the README's entity table map to an object id in `HaDiscovery` — 24 sensors,
  three numbers, the select, the switch, `battery_hold_target` and the two binary sensors. Nothing
  documented is gone; nothing published is undocumented.
- Every configuration default quoted in the README matches `appsettings.json`. The one apparent
  mismatch, `MaxChargingCurrentAmps` (class default 20, README 16), is not one: the README documents
  the shipped settings file, which sets 16 for the reference three-phase ID.4, and 20 is only the
  fallback when the key is absent.
- Every config key, mode, enum member and charger status named in the docs exists in `src/`.

The one real finding was self-inflicted, from the timezone work earlier today: `appsettings.json` had
gained a `"//TimeZone"` pseudo-comment key. It was the only such construct in the file — nothing else
in it carries a comment — and being a real JSON key it bound a junk config entry at
`Controller://TimeZone`. Removed. The explanation belongs where this project already puts it: the XML
doc on `ControllerOptions` and the README's Configuration section, both of which already had it.

Files changed: `deploy/README.md`, `deploy/.env.example`, `deploy/deploy.sh`, `Dockerfile`,
`src/Solax.Worker/appsettings.json`.

---

## 2026-08-10 — A running build can finally say which build it is

Until now nothing inside the running system knew its own version. The image tag knew; the process
did not. So a log file, or a `docker logs` dump pasted into an issue, could not be tied to a build —
and with three platforms behind one manifest list since #35, "which one is actually on the Pi"
had become a real question with no answer short of `docker inspect` on the device.

**The git tag is the source of truth.** `Directory.Build.props` holds `0.0.0-dev` as a deliberate
placeholder; CI passes `-p:Version=<tag minus the leading v>` on a `v*` build, so the number in the
binary and the number on the image come from the same place and cannot drift. The alternative — a
real version committed in the repo and bumped by hand — adds a commit per release whose only purpose
is to agree with a tag that already exists.

**The commit rides along.** `-p:SourceRevisionId=<sha>` makes the SDK emit
`AssemblyInformationalVersion` as `1.0.0+<sha>`, which `BuildInfo` splits apart again. The version
alone would not have been enough: every non-release build shares `0.0.0-dev`, and a release version
may be built more than once.

**The trap worth recording.** The image tag and the assembly version cannot be the same string. The
workflow's existing `version` output is what the *image* is called and is `main` on a branch push or
`release-1.3` on a release branch — neither is a legal assembly version. So the `version` job gained
a second output computed separately: the tag without its `v` on a release, the placeholder otherwise.
Passing the image tag straight through would have failed the build on every push to `main`.

Both Dockerfiles take `VERSION` and `SOURCE_REVISION` build args defaulting to the same placeholder,
so a plain `docker build` is honestly labelled a local build rather than silently inheriting whatever
CI last used.

**Verified end to end, not just unit-tested.** Built `linux/amd64` with
`--build-arg VERSION=1.2.3 --build-arg SOURCE_REVISION=$(git rev-parse HEAD)`, ran it, and the first
log line was `SolaX Local Controller 1.2.3 (31bf347) starting.` — the short sha matching the actual
commit. That is the part that could have silently produced an empty version, since it depends on the
SDK's attribute generation rather than on any code in this repo. 323 tests pass, 4 new.

Also surfaced in Home Assistant as the device's `sw_version`, so the running build is visible on the
device page without an ssh session. Device metadata, not an entity — it adds no row to the README's
entity table and nothing to any dashboard.

Files added: `Directory.Build.props`, `src/Solax.Worker/BuildInfo.cs`,
`tests/Solax.Worker.Tests/BuildInfoTests.cs`.
Files changed: `Dockerfile`, `Dockerfile.windows`, `.github/workflows/publish-image.yml`,
`src/Solax.Worker/Program.cs`, `HomeAssistant/HaDiscovery.cs`, `README.md`, `deploy/README.md`,
`docs/DECISIONS.md`.

---

## 2026-08-10 — The Windows publish job waits for a Docker daemon instead of assuming one

Follow-up to #35, whose first run on `main` failed in the `windows` job after 12 seconds:

```
failed to connect to the docker API at npipe:////./pipe/docker_engine;
check if the path is correct and if the daemon is running:
open //./pipe/docker_engine: The system cannot find the file specified.
```

Nothing to do with `Dockerfile.windows`, which was never reached. GitHub's Windows runners
intermittently start with the Docker service still stopped — an open upstream regression,
[actions/runner-images#13729](https://github.com/actions/runner-images/issues/13729), affecting
windows-2022 and 2025 on both standard and larger runners since February. The `Log in to GHCR` step
passed right before it because `docker login` talks to the registry, not the daemon, which is why the
failure looked like a build problem rather than an environment one.

The job now starts the service if it is stopped and polls the API until it answers, up to three
minutes, before doing anything else. It also asserts the daemon is in **Windows** container mode:
otherwise a Linux-mode daemon fails much later, deep in the build, complaining about the base image's
OS rather than about the runner.

**One line in that step is load-bearing and looks like noise:** `$PSNativeCommandUseErrorActionPreference = $false`.
pwsh 7.4+ turns a non-zero native exit code into a *terminating* error when
`$ErrorActionPreference` is `Stop`, so the probing `docker version` would have thrown on its first
failed attempt — the exact attempt the retry loop exists to survive. The retry would have been
decorative without it.

Also added `timeout-minutes: 60` to the job. Windows base images are large and this runner caches
them inconsistently, and the default job timeout is six hours.

**The failure did expose a real design consequence**, so it is now documented rather than discovered
twice: because the manifest job needs every platform, one flaky Windows runner holds back `:latest`
for the Pi as well. That is the intended trade-off — a `:latest` that quietly lost a platform is
worse — but the single-platform tags are pushed regardless, so the escape hatch
(`IMAGE_TAG=sha-abc1234-linux-arm64`) is in `deploy/README.md` now. The failed run confirmed it: both
Linux jobs went green and pushed `main-linux-arm64` and `sha-afef9d3-linux-arm64` before the Windows
job failed.

Files changed: `.github/workflows/publish-image.yml`, `deploy/README.md`.

---

## 2026-08-10 — Three platforms under one image name, and a timezone that is now configuration

Issue #35. The image was `linux/arm64` only. It is now `linux/arm64`, `linux/amd64` and Windows Nano
Server ltsc2022, all published under the one name `ghcr.io/mpospisil/solax-controller` as a
multi-platform manifest list — so `:1.0.0` pulls the arm64 image on the Pi and the amd64 image on an
x64 host, and `deploy.sh` needed no change at all.

**Naming was the part with an actual choice in it.** Three separate packages
(`…-linux-arm64`, `…-nanoserver`) would have meant three things to keep in version step and would
have discarded the platform selection Docker already does. One manifest list keeps a single name;
single-platform tags (`:1.0.0-linux-arm64`) still exist underneath it for pinning and for answering
"which one did it actually pull". `docker buildx imagetools inspect` lists what is behind a tag.

**The publish workflow went from one job to four:** `version` (one version string everything else
derives from), `linux` as a two-arch matrix, `windows`, and `manifest` folding the three
single-platform tags into every public name. The split is not cosmetic — the manifest job is what
keeps `:latest` pointing at the previous release until *all three* platforms of the new one exist, so
a half-finished matrix can never publish a partially-platformed release. Per-arch `scope=` on the
GHA cache was needed too; without it the two matrix legs evict each other.

**Windows needs its own Dockerfile, not a `--platform`.** A Dockerfile builds for one OS and a
Windows runtime stage can only be assembled on a Windows daemon, hence `Dockerfile.windows` on a
`windows-2022` runner with plain `docker build` — buildx has no usable Windows driver. ltsc2022 over
ltsc2025 because an ltsc2022 container runs on Server 2022 *and* 2025 hosts while ltsc2025 requires a
2025 host; Nano Server over Server Core for ~300 MB against ~2 GB. Note the `escape=` directive at
the top of that file: the default escape character is a backslash, which is also the path separator.

**The quirk this turned up is not a Modbus one for once.** `.NET` on Windows ignores the `TZ`
environment variable entirely — it reads the OS setting. The `TZ` line in `deploy/docker-compose.yml`
would therefore have done nothing, the container would have run in UTC, and since the forecast day
boundary, the daily loan-budget reset and the zone id recorded on every charging session all came
from `TimeZoneInfo.Local`, evening sessions would have been filed under the following day. Silently:
nothing logs a timezone. That is a data-correctness bug that only surfaces days later as charging
decisions nobody can explain.

So the zone became configuration. `Controller:TimeZone` resolves through `ZonedTimeProvider`, which
overrides `LocalTimeZone` on the `TimeProvider` the services already take and delegates the clock
untouched to `TimeProvider.System`. Routing it through the existing abstraction rather than adding a
second notion of "local" means all six call sites were fixed by one DI registration — except
`SolaxPollingService`, which was reaching for `TimeZoneInfo.Local` statically and now takes a
`TimeProvider` like everything else.

An unresolvable id throws at startup rather than falling back to UTC, because a quiet fallback is
precisely the failure this setting exists to prevent. Empty remains the default, so Linux behaviour
is untouched.

**Nano Server has no ICU**, which has one consequence worth knowing before deploying there: .NET
falls back to Windows NLS, so culture-aware formatting still works, but the IANA→Windows timezone
mapping does not — it is an ICU feature. `Controller__TimeZone` must be a Windows id there
(`Central Europe Standard Time`), not `Europe/Prague`. The same appsettings value is therefore not
portable between the Linux and Windows images. The worker logs a warning at startup if it finds
itself on Windows with the zone unset.

**Verified:** 319 tests pass. The `linux/amd64` image builds and starts; a bad zone id fails fast at
`ZonedTimeProvider.Resolve`. **Not verified:** the Windows build — there is no Windows daemon on the
development machine, so `Dockerfile.windows` and the `windows` job get their first real exercise on
the next push to `main`.

Also folded in from the branching discussion that prompted this work: `ci.yml` and the publish
workflow now trigger on `release/**` as well as `main`, so a release branch is gated and publishable.

Files added: `Dockerfile.windows`, `src/Solax.Worker/Configuration/ControllerOptions.cs`,
`ZonedTimeProvider.cs`, `tests/Solax.Worker.Tests/ZonedTimeProviderTests.cs`.
Files changed: `.github/workflows/publish-image.yml`, `ci.yml`, `src/Solax.Worker/Program.cs`,
`SolaxPollingService.cs`, `appsettings.json`, `README.md`, `deploy/README.md`, `docs/DECISIONS.md`.

---

## 2026-08-09 — Charging sessions are recorded to a local store

Issue #32. Every controlled charging session is now written to a SQLite file: when it started and
finished, which strategy drove it, how the delivered energy split between solar, grid and the home
battery, and a sampled trace of the whole thing.

**Where it plugs in.** `ChargeControlStatusHolder` already raised `Updated` with a full status snapshot
on every poll, and that record already carried nearly everything needed. So recording is a *subscriber*
— `SessionRecordingWorker`, alongside `HomeAssistantMqttWorker` — and `SolaxPollingService` is
untouched apart from one added field. The handler does nothing but drop the snapshot into a bounded
channel; attribution, tracking and SQLite all happen on the worker's own loop, so a slow SD card costs
latency there and nowhere else.

**The new logic is two pure classes in `Solax.Core`.** `ChargingSourceAttribution` splits the charger's
draw across solar, grid and battery — surplus PV first, then the pack, then the grid as the residual,
with the invariant that the three always add back up to the measured draw. `ChargingSessionTracker` is
the state machine: it opens a session when a controlling mode is driving a connected car, integrates
every poll into five `EnergyIntegrator` totals, stores a sample every 30 s *and* on every change, and
closes on unplug / mode-off / the car finishing / shutdown. A mode switched mid-session records an
event rather than splitting the session.

**Four charging figures per sample, not one.** Measured power, the actual current derived from it, the
charger's setpoint read back, and the current we commanded. The gaps are the point: target ≠ active
means our write didn't land, active ≠ actual means the car itself is the limiter. Nothing in the system
could tell those apart after the fact before this.

**`ChargeControlStatus.SessionCompleted` was added** because the information is otherwise destroyed:
the poll loop sets the mode back to `Off` when the fast mode ends itself, after which "the car filled
up" and "somebody selected Off" look identical downstream.

**Two things the tests caught.** `ChargingSessionDocument` originally had a convenience second
constructor, which makes it undeserializable by `System.Text.Json` — it would have failed in whatever
consumes the published object rather than here; it is a static `Create` now. And the day plan's
`NextFeasibleWindow` is a value tuple, whose members are fields, so it vanishes silently under a
default serializer configuration — `IncludeFields` is on, with a test that asserts the window survives
the round trip.

**Not done here:** the `data/` bind mount and its uid chown belong to `deploy/docker-compose.yml`, which
lives on the unmerged #26 branch. Recording works locally without it; in the container it needs that
mount or the history dies with the container.

Files added: `src/Solax.Core/Models/ChargingSession*.cs`, `ChargingSourceSplit.cs`,
`src/Solax.Core/Enums/ChargingSession*.cs`, `src/Solax.Core/Interfaces/IChargingSessionStore.cs`,
`src/Solax.Core/Strategies/ChargingSourceAttribution.cs`, `ChargingSessionTracker.cs`,
`src/Solax.Infrastructure/Sessions/*`, `src/Solax.Worker/Sessions/SessionRecordingWorker.cs`,
`src/Solax.Worker/Configuration/SessionStoreOptions.cs`, and tests for all of it.
Files changed: `ChargeControlStatus.cs`, `SolaxPollingService.cs`, `Program.cs`, `appsettings.json`,
`Solax.Infrastructure.csproj`, `README.md`, `docs/DECISIONS.md`.

---

## 2026-08-09 — Short entity names again; the explanations moved to the README

The previous entry named every entity `Label — what it means`, because HA's hover text is the friendly
name and there is no tooltip field. Seen in HA, that was the wrong trade: every card row was a
truncated sentence and the entity list stopped being scannable — a name that is really a paragraph
confuses more than it explains.

So the entity names are back to the short originals (`Grid power`, `Charging now`, `Required SOC
floor`, …), the `description` attribute and the `Describe` helper are gone from `HaDiscovery`, and the
two tests that enforced them are gone with them — `HaDiscovery.cs` and `HaDiscoveryTests.cs` are byte
for byte what they were before the change.

The explanations themselves were not lost. They are now a table in the README under *Home Assistant
(MQTT) → **What each entity means*** — one row per entity with its unit and meaning, split into the
always-present entities and the ones only the `Forecasted` mode populates. It keeps the detail that
was in the attributes: the enum states of `Control state`, `Charger status` and `Day outlook`, both
sign conventions, that the surplus is a smoothed 3-minute average, that `Active charging current` is a
read-back to compare against the target, that a working discharge hold still leaves a ~60 W trickle,
and that `Charging now` reports our own command rather than the car's draw.

Files changed: `src/Solax.Worker/HomeAssistant/HaDiscovery.cs`,
`tests/Solax.Worker.Tests/HaDiscoveryTests.cs`, `README.md`, `docs/DECISIONS.md`.

---

## 2026-08-08 — Home Assistant entities explain themselves

The entities published to Home Assistant showed their name and nothing else: hovering one gives a
tooltip identical to its title, which tells a reader nothing about what the number means or which way
its sign runs.

**Home Assistant has no description or tooltip field.** The frontend sets the hover text to the
friendly name so a truncated name can still be read in full; there is no per-entity description in
MQTT discovery, and adding one is
[an open feature request](https://community.home-assistant.io/t/add-description-for-each-entity-which-shows-in-the-gui-when-you-hover-over-the-name/622053).
The tooltip therefore cannot be changed except by changing the name — so that is what changed:

1. **Every entity is now named `Label — what it means`.** `Grid power` became `Grid power — positive
   while importing from the grid, negative while exporting`. HA truncates the label in a card and
   reveals the whole sentence on hover, which is the only tooltip mechanism it has. The label comes
   first so a truncated row is still scannable.
2. **The detail that will not fit on one line is an attribute.** `json_attributes_topic` points at the
   existing state topic and `json_attributes_template` is a **constant** — no placeholders, so every
   state message renders the same JSON. It is built with `JsonSerializer` rather than by hand so
   anything in the prose that would break the JSON is escaped; the only authoring rule is to avoid
   Jinja delimiters. It shows under Attributes in the more-info dialog and covers the enum states, the
   sign conventions, and the traps: the surplus is a smoothed 3-minute average, the active current is a
   read-back, a working discharge hold still leaves a ~60 W trickle.

A test enforces both halves — the name must be in `Label — meaning` form with a label short enough to
survive truncation, and the description must be present, valid JSON and not merely the name repeated —
so a new entity cannot be added without an explanation.

The binary sensor named `Charging now` was also a misnomer: it reports `HoldingControl`, whether *we*
are commanding a current rather than whether the car is drawing one. It now says so.

Renaming is safe for existing installs: `entity_id` is assigned when an entity is first discovered and
does not follow later name changes, so dashboards and automations keep working. A fresh install
derives its entity ids from the new names.

Files changed: `src/Solax.Worker/HomeAssistant/HaDiscovery.cs`,
`tests/Solax.Worker.Tests/HaDiscoveryTests.cs`, `README.md`, `docs/DECISIONS.md`.

---

## 2026-08-08 — Fast charge without the battery: the `FastNoBattery` mode (issue #28)

A fourth charge mode, and the first one that turns *itself* off. While it is selected the battery
discharge hold is armed automatically, the charger is pinned at `MaxChargingCurrentAmps` regardless of
sun, SOC or forecast, and when the car reaches its own charge limit the setpoint drops to the pause
current and the mode returns to `Off` — releasing the hold it armed.

### The one contract change

A controller could previously only say Charge / Pause / None. It now has a third thing to express, so
`ChargingControlDecision` gained `SessionComplete` and `ChargingControlInput` gained the two facts a
strategy needs to decide it: `EvDrewPower` and `EvIdleFor`. Both are defaulted, so the existing
controllers and their tests were untouched. The reasoning behind the completion rule — power
authoritative, `SuspendedEv`/`Finishing` corroborating, `ChargePaused` deliberately excluded because
it is what our own pause write produces — is in [DECISIONS.md](DECISIONS.md).

Cross-cycle state stays in `ChargingControlCoordinator`, next to the session-energy and loan tracking
it already owned: since when the car has been drawing nothing, and whether it ever drew at all. Both
reset on plug-in and on `ReleaseControl`, so a newly selected mode can't inherit the previous one's
verdict that the car has already charged and end itself on its first idle poll.

`FastChargingController` itself is the smallest strategy in the codebase — no smoothing, no
hysteresis, no SOC gate, because none of those inputs can change a constant setpoint.

### Ending the mode, in the right order

In `SolaxPollingService` the completion is handled *between* the charge cycle and the hold
reconciliation:

```
RunCycleAsync  -> Pause written, SessionComplete: true
_mode.Set(Off) -> mode := Off for the rest of this iteration
ApplyBatteryHoldAsync(mode: Off) -> release written on the same poll
```

Putting the mode change after the hold reconciliation would have left the inverter held for one extra
poll. Home Assistant needs nothing new: `PublishStatusAsync` already republishes the select's retained
state from `_mode.Mode` every status tick, so a controller-initiated change reaches the UI on its own.

`AutoHold` was generalised from "the forecast mode at its SOC floor" to "whatever the selected mode
wants", with `FastNoBattery` wanting it unconditionally, and now logs its automatic release as well as
its arming. The owner's manual switch is still OR-ed on top and is never released by a mode.

With `BatteryHold:Enabled` false the mode still charges and warns once on selection rather than
refusing to run — a select option that silently does nothing would be the worse failure.

### Hardware quirks and open verification

- **Nothing new is written.** The mode uses the same two write paths that already existed: the
  charger's current setpoint and the inverter's power-control command.
- **`MaxChargingCurrentAmps` becomes a supply limit.** The solar modes only reach the ceiling when the
  sun is that generous; this one sits at it for hours. On the reference install that is 16 A × 230 V ×
  3 ≈ 11 kW drawn continuously from PV and grid. Documented in both the README and the options class.
- **End-of-charge status is unverified.** No completed session has been logged through this controller
  yet, which is why the rule leans on power rather than on the charger's status enum. First live
  session should be logged end to end and the DECISIONS entry amended if the transitions differ.

### Tests

`FastChargingControllerTests` (13) covers the use-mode precondition, the clamped ceiling, indifference
to SOC and surplus, and every branch of the completion rule. `FastNoBatteryModeTests` drives the real
`SolaxPollingService` loop over a scripted telemetry sequence — a fake reader parks after the last
scripted reading, so the assertions need no timing assumptions — and checks the hold is armed with no
forecast at all, that a finished car pauses the charger, returns the mode to `Off` and releases the
hold in the same cycle, and that a hold the owner asked for survives all of it.

### Files changed

- `src/Solax.Core/Enums/ChargeControlMode.cs`, `EvChargerStatusExtensions.cs` (`IsChargeWindingDown`)
- `src/Solax.Core/Models/ChargingControlDecision.cs` (`SessionComplete`, `EvDrewPower`, `EvIdleFor`)
- `src/Solax.Core/Strategies/FastChargingController.cs` (new)
- `src/Solax.Worker/ChargingControlCoordinator.cs`, `ChargeControlStatusHolder.cs`,
  `SolaxPollingService.cs`, `Program.cs`
- `src/Solax.Worker/Configuration/ChargeControlOptions.cs`, `appsettings.json`
- `tests/Solax.Core.Tests/Strategies/FastChargingControllerTests.cs` (new),
  `tests/Solax.Core.Tests/Enums/EvChargerStatusExtensionsTests.cs`
- `tests/Solax.Worker.Tests/FastNoBatteryModeTests.cs` (new),
  `ChargingControlCoordinatorTests.cs`, `HaDiscoveryTests.cs`
- `README.md`, `docs/DECISIONS.md`

---

## 2026-08-08 — Five days of observation: #24 verified on hardware, forecast bias shape (issues #22, #24)

Read-only run 2026-08-02 09:26 → 2026-08-06 18:40, ~46,000 polls, charge mode `Off` throughout.
No code changes — this entry records what the run showed.

### The #24 reconnect fix is verified on hardware

The overnight run the #24 entry below asked for, four times over.

| Day | Polls | Failures | Transaction-ID | Rate | Worst gap |
|---|---|---|---|---|---|
| Aug 3 | 12,329 | 57 | 41 | 0.46 % | 52 s |
| Aug 4 | 11,995 | 92 | 76 | 0.76 % | 42 s |
| Aug 5 | 12,116 | 96 | 80 | 0.79 % | 43 s |
| Aug 6 (to 18:40) | 9,658 | 57 | 44 | 0.59 % | 43 s |

**Nothing ever got stuck.** Zero gaps over 60 s between successful polls across four full days, and
the failure-run distribution is almost entirely single polls:

```
Aug 3: {1 poll: 50, 2: 2, 3: 1}   Aug 5: {1 poll: 94, 2: 1}
Aug 4: {1 poll: 90, 2: 1}         Aug 6: {1 poll: 55, 2: 1}
```

Worst case in four days was three consecutive failed polls. Compare the pre-fix cliff: 43 successes,
564 errors, and zero successes for the last 50 minutes of the log. Traced end to end, one failure
costs exactly one poll:

```
16:14:24 [WRN] Failed to poll — Response was not of expected transaction ID. Expected 905, received 904.
16:14:31 [INF] SOC=99% BatteryPower=0W Solar=2093W ...
```

**But the underlying desync rate is climbing**: 0 (Jul 31) → 15 (Aug 1) → 41 → 76 → 80 → 44 per day.
The fix absorbs it at one poll each, so nothing is broken, but it is *masking* a trend rather than
addressing it. The cause is on the device or network side, not in this code. Worth its own issue if
it keeps rising.

### Forecast accuracy: totals are good, the intraday shape is not

Note the `Solar: Actual/Forecast` log line compares against **P50** (`EstimatedPowerWatts`), while the
planner uses **P10** — these numbers are median-vs-actual.

Daily energy on the three clear days: **+8.3 %, +6.5 %, +4.2 %** actual over forecast. Aug 6 (cloudy,
partial day) came in **−17.7 %**. Magnitudes are fine and err on the safe side.

The shape does not hold up. Hourly actual/forecast on clear days:

```
hour    07     08     09     10     11     12     13     14     15     16
Aug 3  0.67   0.88   0.99   1.07   1.06   1.06   1.19   1.10   1.29   1.14
Aug 4  0.68   0.86   1.01   1.09   1.11   1.12   1.12   1.12   1.11   1.10
Aug 5  0.68   0.84   0.97   1.06   1.10   1.14   1.12   1.12   1.09   1.18
```

**The 07:00 hour over-predicts by ~32 %, three days running, to within one percentage point** —
forecast ~1500 W against ~1000 W delivered. Midday is the opposite, a steady 6–14 % under-prediction.
A deficit that recurs at the same hour with the same magnitude on consecutive clear days is not
weather; it looks like morning shading the Solcast site model doesn't know about, or a wrong
azimuth/tilt in the site configuration.

**The single scalar bias cannot represent this.** The tracker whipsaws within each day — 1.00 at
start, down to 0.71–0.79 through the morning, back to 1.04–1.08 by evening — because no one number
is simultaneously +12 % and −32 %. Whichever value it holds is wrong for half the day, and applying
the evening value at 07:00 would make the over-prediction worse.

This lands where `SolarDayPlanner` is most sensitive: 1000–1500 W at 07:00 sits on the
shoulder/plateau boundary (surplus below vs above the charger's minimum power), so an optimistic
morning forecast is exactly what would open a charge window that cannot be sustained.

**Not yet a code change.** Check the Solcast site configuration first — azimuth, tilt, declared
capacity, horizon/shading if the plan offers it. If the site model is wrong, correcting it at source
beats compensating for it here. Only if the configuration is already right does per-period bias
(instead of one daily scalar) become the fix, and three clear days is thin evidence for that.

### Still not exercised

Across every log to date the charge mode never left `Off`, the battery hold was never armed, and
`ForecastedChargingController` has never run a cycle. The planner and accuracy tracker have been
validated read-only; **no feature that writes to hardware has been observed in a live run.** Every
outstanding verification item on #20 and #22 remains open for that reason.

---

## 2026-08-02 — Validation fixes after three days of observation (issue #22)

Branch: `feature/22-forecasted-charging`

Three days running in `Off` mode, ~34,000 polls. The service was stable — the #24 reconnect fix held
(22 transaction-ID errors, every one followed by successful polls) — and the forecast tracker proved
itself: Solcast p50 tracked reality within 5% all day, cumulative 50.0 kWh forecast against 51.1 kWh
actual. **p10 runs 13–16% low on this roof**, which is the insurance premium `ForecastConfidence: P10`
charges.

Four defects fell out of the logs.

### A. The house baseline ran away (the serious one)

`HouseBaselineEstimator` was one EWMA with a ~1.4 h time constant. That is slow per minute and fast
per day: it followed the diurnal curve, so by mid-afternoon it reported the afternoon peak and the
planner projected that flat across every remaining hour. Measured: **264 W at 05:00 → 2124 W at 11:00
→ 5406 W at 15:00**. The consequence, on a day whose forecast was accurate to 5%:

- 05:00 — "Window 08:00–16:30, 33.6 kWh available for the car"
- 12:00 — "No EV charging today", Plateau 0.0 kWh, window none, SOC floor 100%

Replaced by `HouseLoadProfile`: 24 hour-of-day buckets, each a slow EWMA (~3 days per bucket), seeded
from `BaselineHouseLoadWatts` until an hour has been observed. The planner now asks
`IHouseLoadProfile.ExpectedWattsAt(instant)` per forecast slice instead of taking one figure for the
whole day — which is the question it was always really asking.

### B. `ForecastToday` in the day summary was nonsense

`ForecastToday=6.6kWh ActualToday=52.7kWh (702%)`. Solcast returns only *future* periods, so by the
19:00 deadline "today's forecast" holds nothing but the evening. Both figures now come from the
accuracy tracker, which integrates them live period by period — the same numbers that were already
correct in the `Forecast check` lines.

### C. The day-plan line logged every poll

13,475 Information lines a day, 5–8 MB of log. The change-detection signature carried the budget to
0.1 kWh, which drifts continuously. Signature coarsened to whole kWh and whole percent, plus a
five-minute floor between lines — bypassed when the outlook changes or the plan becomes
usable/unusable, so the first real plan after startup is never held back. Measured after the fix: one
line per 90 s smoke run instead of eighteen.

### D. The outlook chattered

`Shortfall → Tight → Shortfall → Tight` inside three minutes, because the Tight/Shortfall boundary is
half the EV target and the day sat exactly on it. `Classify` now takes the previous outlook and
applies `OutlookHysteresisFraction` (0.05), so leaving a state needs the margin and entering it does
not.

### Also

- The forecast refresh now wakes 30 minutes *before* first light, so the day no longer starts on a
  stale forecast and the live-solar fallback (observed as an `Unknown` plan from 02:45 to 04:45).
- A once-daily `House profile:` line dumps the learned hourly shape, since that is the first thing to
  read when a day's decisions look wrong.

### Still open

**What draws ~5 kW at midday on the reference site?** The battery is full by 10:00 every day, and from
then on `OtherLoads` is ~91% of PV (r=0.69) against a 300 W night base and 47 kWh/day total. That
shape — load that appears exactly when surplus does — suggests a PV-surplus diverter. If so it is
self-fulfilling: the plan reads it as fixed house load, stands down, and leaves it the surplus it was
measuring. **This affects `Solar` mode identically** (its surplus was ~440 W at midday), so it is not
specific to the forecast strategy. Needs an answer from the site owner before the next measurement
round can be interpreted.

---

---

## 2026-08-02 — Raspberry Pi deployment: three containers, arm64 image from CI (issue #26)

Branch: `feature/26-raspberry-pi-docker-deploy`

The controller only ran from a developer machine, which contradicts the project's premise: a service
built to survive internet outages stopped when a laptop closed. This puts the whole system — the
controller, Home Assistant, and an MQTT broker — on a Raspberry Pi 3 B as three Docker containers.

### What changed

| File | |
|---|---|
| `Dockerfile` | Two stages; cross-compiles rather than emulating, runtime stage has no `RUN` |
| `.dockerignore` | Keeps `dev/`, `tests/`, and anything `*.env` out of the build context |
| `.github/workflows/publish-image.yml` | Builds `linux/arm64`, pushes to GHCR as `latest` / `sha-` / semver |
| `deploy/docker-compose.yml` | The three services, all state on bind mounts, per-service `mem_limit` |
| `deploy/deploy.sh` | tar-over-ssh + `docker compose pull && up -d`; refuses to guess if the Pi isn't prepared |
| `deploy/mosquitto/config/mosquitto.conf` | Authenticated broker, no host port, logs to stdout |
| `deploy/homeassistant/config/*.yaml` | Seed config with recorder tuning for a 1 GB board and an SD card |
| `deploy/.env.example` | Image tag, device addresses, MQTT + Solcast secrets, memory limits |
| `deploy/README.md` | Pi preparation, first run, operations, backup/restore, troubleshooting |
| `README.md`, `docs/DECISIONS.md` | Deployment section; the decision record for all of the above |
| `src/Solax.Worker/Program.cs` | Enable Serilog's `SelfLog` — the only `src/` change, see below |

The rationale for each choice is in [DECISIONS.md](DECISIONS.md).

### Rebased onto the session store (#32)

Two things main changed underneath this branch, neither of which git could flag:

- **`ChargeControl:Enabled` no longer exists.** The service boots in mode `Off` and takes control only
  when Home Assistant selects a mode, so the compose file was passing a setting that silently did
  nothing — and the deployment's safety claim rested on it. Replaced with `ChargeControl__DryRun`.
- **The SQLite session store needs a bind mount**, exactly as the #32 record predicted. `data/` is now
  mounted from `/opt/solax/data`, created in the image's build stage beside `logs/`, and covered by
  the same ownership handling — extended to a loop over both directories. SQLite makes it stricter
  than logs: `-wal` and `-shm` live beside the database, so the directory itself must be writable by
  uid 1654, and the documented backup stops the controller rather than copying a live database.

### Verified, not assumed

- **The arm64 cross-build works and is fast.** `docker buildx build --platform linux/arm64` completes
  in ~75 s from cold, with the `dotnet publish` step taking 3.5 s — proof it ran natively rather than
  under emulation. No QEMU is installed in the workflow.
- **The image runs as uid 1654 and writes where it should.** An amd64 build of the same Dockerfile
  started, logged, and created `/app/logs/solax-20260802.log` owned by `app` — which is what makes the
  bind mount over that path work once the host directory is chowned to 1654.
- **Bridge networking reaches the Modbus devices.** The smoke-test container, with no special network
  configuration, polled the live inverter and charger (`SOC=56% BatteryPower=-748W Solar=101W
  EvCharger=Available`). This was the main open question about the container topology, and it means
  host networking is not needed for either the controller or HA.
- **No log file is written inside any container.** With the logs bind mount in place, `docker diff`
  on the running controller is **completely empty** and `solax-<date>.log` appears on the host owned
  by 1654. HA logs to its own bind-mounted `/config`, and the broker only logs to stdout.
- **The way that breaks is silent, and is now guarded twice.** Given a root-owned logs directory —
  what Docker creates if the mount source is missing — the container runs happily, polls, reports
  healthy, keeps `docker diff` empty, and writes **no log file anywhere**; Serilog's file sink fails
  and the process never mentions it. Hence `Serilog.Debugging.SelfLog.Enable(Console.Error)` in
  `Program.cs` (the failure now appears in `docker logs` as `RollingFileSink: the target file could
  not be opened or created`) and directory preparation in `deploy.sh`. Both verified against the
  reproduction.
- **The compose file's required-variable guards fire.** Without `MQTT_USERNAME`/`MQTT_PASSWORD`,
  `docker compose config` exits 1 with `required variable MQTT_USERNAME is missing a value: set
  MQTT_USERNAME in .env`, rather than starting a broker nothing can authenticate against.

### Things worth knowing

- **The runtime stage deliberately contains no `RUN`.** It looks like an odd constraint until you
  notice that one `RUN mkdir` in an arm64 stage is enough to drag QEMU into the build. The logs
  directory is created in the build stage instead and `COPY --chown` does the ownership.
- **`mem_limit` is silently ignored on Raspberry Pi OS** until `cgroup_enable=memory cgroup_memory=1`
  is added to `/boot/firmware/cmdline.txt`. Easy to miss, and the failure mode is the whole board
  thrashing instead of one container being killed.
- **`deploy/` mirrors `/opt/solax` path-for-path.** An earlier version rewrote paths with `tar
  --transform` on the way over; making the two layouts identical deleted that cleverness.
- **The deploy script does no first-time setup.** Creating and chowning directories needs `sudo`, and
  a routine deploy should never be the thing that does it — so it checks, and prints the exact
  commands if something is missing.
- **HA's `.storage` is the one irreplaceable directory** (account, entity registry, MQTT integration).
  `deploy/README.md` documents the backup and the restore.

### Not done here

Hardware verification: the 72-hour soak, the reboot and power-cut tests, and the measured memory
headroom from issue #26's acceptance criteria all need the Pi itself.

## 2026-07-29 — Modbus reconnect on failure (issue #24)

Branch: `fix/24-modbus-reconnect`

A three-hour run produced 43 successful polls and 564 transaction-ID errors. Bucketed by ten minutes
it is not intermittent at all — it is a cliff:

| bucket | ok | errors |
|---|---|---|
| 18:50 | 4 | 0 |
| 19:00 | 39 | 10 |
| 19:10 | **0** | 91 |
| 19:20–20:00 | **0** | ~97 each |

### Cause

A late response left in the socket buffer puts the stream permanently one or more replies behind.
NModbus's own retries cannot escape it, and nothing tears the connection down — `IsConnected` is true
because the socket is fine. See [DECISIONS.md](DECISIONS.md).

### What changed

`ModbusTcpClient` rewritten around a single `ExecuteAsync` path: serialise on a `SemaphoreSlim`,
connect on demand, wait out `DeviceConfig.MinRequestInterval`, run the operation, and — on any failure
— invalidate the connection through an exception filter so the original exception still surfaces
unchanged. `DeviceConfig` gained `MinRequestInterval` (250 ms default).

### Things worth knowing

- **NModbus retries a mismatched response by re-sending the request**, so corrupting a single reply is
  self-healing and proves nothing. The tests had to model the *persistent* offset to reproduce the
  field failure — that discovery is baked into `FakeModbusTcpServer.Persistent`.
- **The tests need a real socket.** `FakeModbusTcpServer` implements enough MBAP framing for function
  codes 3, 4, 6 and 16, plus deliberate transaction-id corruption.
- **Verified as regression tests**: disabling only the invalidation makes 3 of the 9 fail; restoring it
  makes all 9 pass.
- **Not verified on hardware yet** — the fix wants an overnight run showing successful polls all the
  way to the end of the log. *(Done — see the 2026-08-08 entry above: four full days, ~46,000 polls,
  no gap over 60 s, worst failure run three polls.)*

### Files

`src/Solax.Infrastructure/Modbus/ModbusTcpClient.cs`, `src/Solax.Core/Models/DeviceConfig.cs`,
`tests/Solax.Infrastructure.Tests/{ModbusTcpClientTests,FakeModbusTcpServer}.cs`, docs.

---

## 2026-07-27 — Always boot in Off, with the battery free (issue #22 follow-up)

Branch: `feature/22-forecasted-charging`

The service used to seed its runtime state from configuration: `ChargeControl:Enabled` chose the boot
charge mode (`true` → Solar) and `BatteryHold:HoldAtStartup` could arm the discharge hold at startup.
Both are gone. The service now **always** starts with the charge mode `Off` and the hold `off`, and no
configuration key can change that.

### Why

A restart happens for reasons nobody chose — a crash, a power cut, a deploy — and in each case the
safe assumption is that the controller has no business acting until somebody asks it to. Seeding from
config inverted that: a machine rebooting at 3am would take control of the charger and, if
`HoldAtStartup` was set, immediately re-arm a hold that keeps the pack idle. The hold in particular is
a *command with a lifetime*, not a stored setting, so re-arming it on boot conflicts with the failsafe
that #20 was built around: stop renewing and the inverter returns to normal within `Duration`.

### Changed

- `Program.cs` seeds `ChargeControlModeSelector` with `Off` and `BatteryHoldSelector` with `false`,
  unconditionally.
- Removed `ChargeControl:Enabled` (it did nothing else) and `BatteryHold:HoldAtStartup`.
  `BatteryHold:Enabled` stays — it is a real master switch that decides whether the inverter's Modbus
  client is writable at all, and it supersedes the note in the #20 entry below about `HoldAtStartup`.
- Startup log lines now say what the state is *and* that the hardware is untouched until asked.
- README updated in four places; existing `.env` files carrying the removed keys are harmless (unbound
  configuration keys are ignored), but they no longer do anything.

---

## 2026-07-27 — Forecast-driven charge mode: `Forecasted` (issue #22)

Branch: `feature/22-forecasted-charging`

A third charge mode alongside `Off` and `Solar`, selectable at runtime from the Home Assistant select.
Where `Solar` waits for a 95 % battery and then follows the last three minutes of surplus, `Forecasted`
plans the whole remaining day from the Solcast forecast so the car can start hours earlier while the
home battery still reaches 100 % by a configured evening deadline.

### What was built

**`Solax.Core` (all pure, all unit-tested)**

- `SolarDayPlanner` — the heart of it. Slices the remaining forecast (prorating the period the plan is
  built inside), splits it into *shoulder* (surplus below the charger's minimum power) and *plateau*
  (at or above it), books the battery's need backwards from the deadline, and reports what is left as
  both an energy budget and a **deliverable** budget restricted to periods that clear the minimum
  power. Also produces the SOC floor, the next viable charge window, the shortfall and the outlook.
- `ForecastedChargingController` — decides the current from the plan. Hard stops (session ceiling,
  final guard, SOC floor, no window) bypass the dwell timers; soft reasons respect them and hold the
  session at 6 A rather than stopping inside `MinRunTime`. Grants the bounded battery loan. Delegates
  to `LiveSolarChargingController` whenever the plan is unusable.
- `ForecastAccuracyTracker` — accumulates today's actual against forecast energy per period, exposes
  the clamped bias, hands each closed period to the caller once for logging, and withdraws trust after
  a sustained breach.
- `EnergyIntegrator`, `HouseBaselineEstimator`, `SolarDayPlan`, `DayOutlook`, `ForecastConfidence`,
  `IForecastRuntimeSettings`, plus p10/p90 bands on `SolarForecastPeriod`.

**`Solax.Infrastructure`** — Solcast now parses `pv_estimate10`/`pv_estimate90` (only the median was
read before) and logs all three bands on refresh.

**`Solax.Worker`** — `DayPlanProvider` (baseline + accuracy + plan + all four log lines + day roll),
`ForecastRuntimeSettings` (the three HA-settable numbers), mode-keyed controller routing in
`ChargingControlCoordinator`, session/loan energy tracking, automatic arming of the #20 discharge hold
at the plan's SOC floor, daylight-only forecast refresh, and thirteen new HA sensors plus three number
entities.

### Things worth knowing

- **The SOC floor had to be redefined mid-implementation.** Deriving it from the energy *booked* for
  the battery made it equal the current SOC — a floor that forbids all discharge. It counts all
  remaining surplus instead; see [DECISIONS.md](DECISIONS.md).
- **`MaxLoanPowerWatts` defaults to 2500, not the 1500 the issue first proposed.** Bridging a typical
  2–3 kW surplus up to the ~4.2 kW three-phase floor needs ~2.2 kW; a 1.5 kW cap could never reach it,
  which would have made the loan silently useless.
- **The dwell timers change what a "pause" means.** Inside `MinRunTime` a soft pause holds the charger
  at 6 A instead of stopping. Five of the loan tests initially failed because of exactly this, which is
  the behaviour working as intended.
- **`ChargeControlStatus` and `ChargingControlInput` both grew.** The input gained defaulted
  parameters (plan, dwell, session energy, loaned energy) so the live-solar controller and its tests
  are untouched.
- **Nothing is persisted.** A restart loses today's totals and resets the bias to 1.0; it re-converges
  within a few forecast periods.

### Not done / open

- **Not verified against hardware.** No live day has run through this yet. `BatteryCapacityKWh` must
  be set to the real pack before the plan means anything, and the accuracy tracker should be left
  running read-only for a week (it works in every mode) to see whether p10 is systematically low for
  this roof.
- The undocumented interaction between an auto-armed hold and a manual one is resolved by OR-ing them
  (manual always wins), but has not been exercised live.
- Whether the pack curtails PV near 100 % SOC — the open question from #20 — still matters here: it
  would affect the trajectory's final approach.

### Files

`src/Solax.Core/{Enums,Models,Interfaces,Strategies}/*` (11 new, 4 changed),
`src/Solax.Infrastructure/Solcast/*` (2 changed),
`src/Solax.Worker/{Forecasting/*,Configuration/*,HomeAssistant/*,Program.cs,SolaxPollingService.cs,ChargingControlCoordinator.cs,SolarForecastRefreshWorker.cs,appsettings.json}`,
tests in all three test projects (48 new).

---

## 2026-07-27 — Battery hold verified on hardware; discharge deadband; grid-power sensor (issue #20)

Branch: `feature/20-battery-discharge-hold`

Follow-up to the entry below, which shipped the hold unverified. It has now been exercised against
the live inverter.

### What was found

The mechanism works. Arming the hold at dusk (PV ~360 W, SOC 87 %, no EV charging) moved the house
off the battery within a single poll: battery **−2846 W → −56 W**, grid **0 W → +1601 W**, solar
unchanged at ~370 W. Renewal at half the duration held it continuously with no observed lapse, and PV
was not curtailed. Full measurements are in [DECISIONS.md](DECISIONS.md).

### What changed

- **A 150 W deadband on the "hold armed but battery discharging" warning**
  (`SolaxPollingService.ResidualDischargeWatts`). A working hold still leaves a **50–65 W trickle**
  out of the battery — inverter standby draw, not load being served; it persisted while house load
  swung between 143 W and 2877 W. The warning originally fired on any negative value, so it fired
  every poll and drowned out the signal it existed to give.
- **Grid power exposed as a Home Assistant sensor** (`grid_w` in the state payload, `grid_power`
  discovery config), so the hold can be observed from HA rather than only from the log — watching
  import rise as battery discharge falls is the clearest evidence the hold is working.

### Consequences

- **Issue #20's "`BatteryPowerWatts` is never negative" acceptance criterion is not literally
  achievable** on this hardware, because of the standby trickle. The achievable guarantee is that the
  battery stops *serving house load*.
- Defaults are unchanged: `Enabled: false`, `DryRun: true`. Verification on one inverter and firmware
  says nothing about any other.

### Still unobserved

Behaviour under strong midday PV (does the battery still charge from surplus while held, and is PV
curtailed at full output), behaviour with the EV actually charging, and what the undocumented
`timeout` field does relative to `duration`.

134 unit tests pass.

---

## 2026-07-26 — Battery discharge hold (issue #20)

Branch: `feature/20-battery-discharge-hold`

A switch that stops the home battery discharging, so the EV charges from PV and grid while the
battery is still free to charge from PV surplus. Orthogonal to charge control: either can be on
without the other.

### What was built

**`Solax.Core`**

- `Enums/InverterControlRegister.cs` — the inverter's *holding* register space (a different address
  space from `InverterRegister`, which is input registers), carrying the Modbus Power Control block
  at `0x7C` and the "verify against your hardware" warning.
- `Enums/InverterPowerControlMode.cs`, `Enums/InverterPowerControlSetType.cs` — the device-level
  enums, with an explicit note on why there is no `No Discharge` value.
- `Strategies/BatteryDischargeHoldStrategy.cs` — pure, stateless computation of the `active_power`
  target: `-min(house load, PV)`.
- `Interfaces/IBatteryDischargeControl.cs`, `Interfaces/IBatteryHoldSelector.cs`,
  `Models/BatteryHoldState.cs`.
- `Models/EnergyState.HouseLoadPowerWatts` — total house load *including* the EV charger
  (`PV + Grid − Battery`), as distinct from the existing `OtherLoadsPowerWatts` residual, which
  excludes it. The hold needs the EV counted as load the grid may cover.

**`Solax.Infrastructure`**

- `RegisterMaps/PowerControlPayload.cs` — pure encoder for the 13-register block, 32-bit fields low
  word first.
- `BatteryDischargeControl.cs` — the write path on the keyed inverter client. Writes on arm, release,
  retarget beyond the threshold, and renewal; nothing in a steady state.

**`Solax.Worker`**

- `BatteryHoldSelector`, `Configuration/BatteryHoldOptions`, poll-loop reconciliation, and a Home
  Assistant `switch` plus **Battery power** and **Battery hold target** sensors.

### Architecture decisions

The central one — that the inverter has no `No Discharge` mode, so the hold is a computed
`Enabled Power Control` target rather than the fire-and-forget switch the issue described — is
recorded in [DECISIONS.md](DECISIONS.md) along with what it costs.

Two smaller ones worth noting here:

- **`BatteryHold:Enabled` is a real master switch, not a boot default.** `ChargeControl:Enabled`
  only seeds the mode, because Home Assistant can select `Solar` at runtime afterwards. That pattern
  can't hold here: issue #20 requires that `Enabled: false` performs no inverter writes *at all*, and
  a runtime-settable switch would break it. So while the flag is off the feature is entirely inert —
  no HA switch is published, the poll loop skips it, and the inverter's Modbus client is wrapped
  read-only. `HoldAtStartup` covers the boot value of the hold itself.
- **`WriteProofInDryRun` became `WriteProof`, taking an explicit `writable` flag.** It previously
  gated *both* device clients on `ChargeControl:DryRun`, which would have left the inverter writable
  whenever charge control was live — regardless of the battery-hold settings. Each device now derives
  writability from the feature that actually writes to it.

### Hardware quirks and edge cases

- **Holding register `0x7C` is overloaded**: written it is the power-control command, read it is the
  ARM firmware version. There is no read-back of the active command, so the HA switch reports what we
  last successfully wrote. A failed write therefore shows in HA as the switch returning to OFF rather
  than as an assumed success.
- **Nothing verified on hardware yet.** The register map comes from the upstream integration, not a
  SolaX document, and issue #20's Phase 0 observations are still outstanding. Hence
  `Enabled: false` + `DryRun: true` defaults. *(Superseded — see the 2026-07-27 entry above: the hold
  was subsequently verified on the reference inverter. The defaults stand regardless.)*
- **The compensating check for the missing read-back**: if the battery is discharging while we
  believe the hold is armed (and we are not in dry-run), the poll loop logs a warning. It is the only
  observable signal that the command isn't taking effect on this firmware. *(A 150 W deadband was
  added on 2026-07-27; a working hold still trickles 50–65 W.)*
- **Clock going backwards** (NTP step, telemetry timestamp jitter) is treated as "renewal due" rather
  than deferring renewal indefinitely.
- A failed write is not recorded as armed, so the next poll retries instead of reporting a hold that
  was never established.

### Verification performed

- 131 unit tests pass, covering the payload encoding field by field, arm/release/retarget/renew/
  no-change, duration clamping, dry-run, failed-write retry, the target strategy, the selector, and
  the HA discovery configs and state payload.
- Smoke-run against the live inverter with `Enabled: true` + `DryRun: true`, confirming the encoded
  block is logged (`registers [1,1,0,0,0,0,60,0,0,0,0,0,0] at 0x7C`) and that no write reaches the
  device — the `ReadOnlyModbusClient` tripwire warning never fires.
