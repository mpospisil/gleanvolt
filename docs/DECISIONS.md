# Decision records

Append-only. A new record goes here whenever we adopt a library or establish a core pattern.

---

## 2026-12-27 — The HTTP API's reference is a handwritten page, checked by tests

**Found.** `docs/HTTP_API.md` was a table of prose: it didn't show how to call most endpoints or what they return, and
parts were out of date (it described one price limit for each mode, after the limit had become one for all). The OpenAPI
document has every type and description, but no examples, needs a viewer to be read, and could only be had from a
running installation.

**Decided.** The page is for people and `openapi.json` is for tools.

- `docs/HTTP_API.md` is written by hand, with a request, a response and the errors for every endpoint.
  `HttpApiPageTests` sends every example request to the API's test host and compares every request body, response
  example and table with the generated document. HTML comments, which GitHub doesn't show, tell the tests what a table or an example
  is.
- `docs/manual/public/openapi.json` is the generated document, published with the manual. `PublishedOpenApiTests` fails
  when it no longer matches the code.
- No OpenAPI viewer. One can be put on top of the published file later.

**Consequences.** A change to the API also changes the page and the published file, or the build fails. Response values
aren't compared, only names and types, so the figures in an example are the author's to keep sensible. The meanings in
the tables are written twice, in plain words here and as C# comments there; the tests don't compare the wording.

---

## 2026-12-22 — The charging-mode pictures are generated from a model day

**Found.** The mode pages explained each mode only in words, and the reader had to imagine the day: when the sun comes,
who gets it, when the grid helps. Drawing five charts by hand, in English and Czech, light and dark, and a compact set for
the choosing page, is 50 files that would drift apart. Charts from the Pi's history would be noisy and need a suitable
day for every mode.

**Decided.** `docs/manual/scripts/mode-charts.mjs` simulates one idealised day per mode (`mode-charts/model.mjs`, a
simplified model of the rules the manual describes, not the controller's code) and draws every SVG from it. Its tests
pin what each chart must show (Solar's car waits for 95 %, Forecasted's battery is full at 19:00, Targeted delivers
22 kWh by 06:45). `npm run build` runs `charts:check`, which fails on a chart that no longer matches the generator.
`Solar` gets its own reference page, `docs/MODE_SOLAR.md`, so every mode has one page and one picture.

**Consequences.** The numbers are a model, tuned to read clearly (the battery at 25 % at 05:00, a 3 kW battery charge
rate, Fast on a morning, Targeted plugged in at 14:00 and paced as the planner's Cheapest); captions say "a typical sunny day", never an amount you will
get. Changing a chart means changing the model or the strings and running `npm run charts`.

---

## 2026-12-16 — Tesla is steered through the car over Bluetooth; the Wall Connector's local API only reads

**Found.** The Wall Connector Gen 3 / Universal local API reports vitals and cannot start, stop or set a current.
Those go to the car, which takes commands over Bluetooth LE.

**Decided.** A separate repository, `gleanvolt-tesla`, with two plugins: `tesla-wallconnector` (charger, port 8112)
reads the Wall Connector over the LAN and carries Gleanvolt's commands to the Tesla over Bluetooth; `tesla` (car, port
8113) reports battery level and charging state over the same link. The link is either TeslaBleHttpProxy (pinned
2.5.0) or an ESP32 with ESPHome and yoziru/esphome-tesla-ble (pinned commit). Both pair with the **Charging Manager**
role, the weakest key that can charge. The plugin **reports and does not enforce**: it never wakes the car on a timer,
and a visitor's plug-in may wake the owner's Tesla once. Both plugins are **Expected**.

**Rules settled while building.**
- The charger reading never has a null `CurrentAmps` or `ChargingAllowed` while the Wall Connector reads:
  `ExternalChargerDriver.ReadSettingsAsync` throws on null and Gleanvolt would stop deciding. The plugin reports the
  measured current when it set none, and "allowed" unless it holds a stop.
- A stop or pause reaches the Tesla only when that Tesla is the car charging.
- After the plugin's own stop, a self-start is adopted only after a 30 s grace.
- A start or setpoint with no vehicle on the Wall Connector fails without contacting the car.

**Consequences accepted.** If Gleanvolt goes away mid-charge the car keeps the last current. A command can fail while
the car wakes; the next poll retries, so the first setpoint may land a poll late. A sleeping car's battery level is
stale and shown with its age. On plug-in the car charges at its own saved amps until Gleanvolt's first decision. The
ESP32 backend depends on a community component we do not control. Lowest accepted amps, wake time and ESP32 memory are
unverified on hardware.

---

## 2026-12-16 — Charger plugins by strangers: a skill with a documentation-only route, and a stop held while Gleanvolt asks

**Found.** Two chargers considered first can't be driven: the **A-Z Charger Crystal** speaks only 433 MHz radio to
its A-Z Router Smart, whose local API is undocumented, sets power per phase and runs its own surplus control; the
**Tesla Wall Connector Gen 3**'s documented local API only reads. The **Alfen Eve** has a documented Modbus TCP
interface (behind a paid Active Load Balancing licence and Alfen's ACE Service Installer), but nobody here has one.
It also falls back on its own: without a fresh setpoint within its validity time it charges at its "safe current".
Gleanvolt reads the charger every poll (5 s), mode or not, as long as the inverter reads too, and sends a stop once.

**Decided** (user).
- A skill, `gleanvolt-charger-plugin`, with the inverter skill's fixed order and a third route, **documentation
  only**, which skips the live reads and commands and always ends **expected**. Tried first on the Alfen Eve, built
  by a fresh session that the maintainer runs; its fixes come in a later pull request.
- A plugin refreshes what it holds **only on Gleanvolt's reads**, never from a timer of its own, and never in dry run,
  so a charger with a fallback falls back when Gleanvolt is gone.
- For the Eve (option a of two): **a stop or a pause is held at 0 A for as long as Gleanvolt keeps asking.** The
  plugin can't tell Gleanvolt's Off from a stop in a Targeted wait, so it holds every stop. Before Gleanvolt's first
  command after the plugin starts, it writes nothing.

**Consequences accepted.** With such a charger, Off is a real stop while Gleanvolt runs: plugging in doesn't start a
charge by itself; the owner picks Fast or stops Gleanvolt. That differs from the SolaX, where Off writes a stop once
and leaves the wallbox to the owner. The charger's own fallback settings stay the owner's; the plugin's README says
what to set. The here and elsewhere routes are untested until a real owner uses them.

A Gleanvolt reads the charger only when the inverter reads too, so a test Gleanvolt borrows the owner's own
inverter plugin, stopped on their real Gleanvolt for the test (user, option A of three; a simulated inverter plugin
is gleanvolt-inverters#4, and Gleanvolt reading the charger without an inverter was declined as a product change).

---

## 2026-12-16 — Plugin skills test against a separate Gleanvolt from the release zip

**Found.** In the PVPC trial of `gleanvolt-grid-price-plugin` (#572), a fresh session followed the skill. The skill
started its test Gleanvolt with `docker run`, with no restart policy. Gleanvolt's **Restart** button restarts it by
exiting with code 75, so after setup it simply stopped. While it was down, the unpaired plugin went on searching:
`Gleanvolt:Endpoint` is only where the search starts, then `localhost:8090`, then every Gleanvolt on the network. It
knocked twice on the maintainer's production Gleanvolt, which was rejected there by hand. The inverter skill instead
tested on the owner's own Gleanvolt, installed any way, and needed Docker for the test. Docker is also a large
install for the skills' audience, people who have never used .NET, especially on Windows.

**Decided.** Every plugin-writing skill (inverter and grid price now, charger and car later) tests against a
**separate test Gleanvolt started from the release's self-contained zip**:
- the zips are `linux-x64`, `linux-arm64` and `win-x64`;
- it runs on port 8190, with `--Controller:TimeZone`, and no Solcast key;
- it runs in a shell loop that starts it again on exit code 75;
- Docker, with `--restart unless-stopped`, is the alternative for macOS, which has no zip, and for people who
  already use Docker.

The plugin starts only once the test Gleanvolt answers. It is accepted only there, after the code is checked. A
request from it that reaches the real Gleanvolt is rejected there. The inverter skill's "elsewhere" route keeps Docker
for building the lent computer's image.

**Consequences.**
- Nothing from a half-built plugin lands in the owner's history or settings. That matters most for grid prices: a
  recorded price is never rewritten, and only one provider of a kind is accepted.
- The battery hold's settings go on the test Gleanvolt's command line instead of the owner's `.env`.
- The knock on the real Gleanvolt stays possible; the skills tell the owner what to do. A strict "endpoint only"
  mode would be an SDK change, which was not made.
- The skills now depend on the release having zips.

---

## 2026-12-14 — Grid price plugins may send the whole energy price, with distribution set to 0

**Found.** The grid price kind said import final is before distribution: spot plus the supplier's fee, with
Gleanvolt adding the tariff's low/high distribution. Spain's PVPC, the first market after the Czech one, is
published with the network tolls and charges already in it (ESIOS archive 70 lists them, `TEUPCB`), and its
2.0TD tariff has three periods (P1, P2, P3) where Gleanvolt's tariff has two.

**Decided.** A second pattern, with no code change: a plugin may send the whole energy price as import final
(still without taxes), and its README tells the owner to set distribution to 0 for both low and high.
`TariffRules.CheckPrices` already accepts 0 (it rejects only negative prices), and the resolver then adds
nothing. Every grid price plugin's README states which pattern its import final follows. Recorded in
PROVIDERS.md, CONFIGURATION.md and the manual's Prices page (#572).

**Consequences.** The owner's setting lives in the plugin's README and page, not in Gleanvolt. The low/high
windows of such a market only label the display: P1 and P2 both show as high, and a weekly table shows a
national holiday as a weekday. Charging decisions don't depend on them, because the price limit compares
each slot's price.

---

## 2026-12-14 — Documentation written after a release republishes that release's manual, without a release

**Found.** The plugin-first documentation (its commits of 2026-12-13 and #567) was merged a day after 1.5.0. It changed only documentation;
the UI, screenshots and behaviour are those 1.5.0 ships. But `/v1.5/` and `/latest/` are built from the tag, so they
kept the old pages, and the links the new docs and skills give to `/latest/en/devices/add-your-own/` led nowhere.

**Decided.** The manual workflow's manual run takes an optional `ref` beside the tag: it builds that commit (e.g. main)
and publishes it as the tag's version and `latest`. It refuses when anything under `src/`, `deploy/`,
`tests/Gleanvolt.Web.Screenshots/` or `tests/Gleanvolt.Web.Tests/` changed between the tag and the commit, or when the
tag isn't an ancestor of it: a released manual never describes UI the release doesn't have. A patch release just for
docs was rejected: it would publish NuGet packages, a winget version (with another Defender report) and an image for
no change in the product.

**Consequences.** Once main changes the product, the guard refuses and documentation fixes for the released line need
a `release/X.Y` branch to build from (not created until then). A tag rebuild with `ref` replaces the release's
manual with the later text; the tag no longer reproduces what `/vX.Y/` shows, the commit in the gh-pages message does.

## 2026-12-13 — Documentation: plugins first; each device's setup is written once, in its plugin's README

**Found.** Since 1.5 every inverter, charger, car and data source reaches Gleanvolt through a plugin, but the
documentation still read as a SolaX controller with a few other brands: SolaX first in every list, "Verified"
defined by the SolaX reference install, and plugins mentioned inside the hardware table. A device's setup was
written in up to five places (the manual's preparing-devices page, `SUPPORTED_*.md`, `HUAWEI_SETUP.md`, the plugin
folder README, and the README's copied tables), so every new plugin meant several edits and a Gleanvolt release.

**Decided.**
- The documentation leads with the plugin architecture: anybody who can write a simple .NET application, or who uses
  an AI agent with Gleanvolt's skills, can add a device. Builders are asked to hand a plugin in as a pull request to
  the plugin repository for its kind; a plugin in its author's own repository is listed after an issue.
- **The manual explains, the plugin repositories list.** The manual's *Devices and plugins* section has three stable
  pages (how it connects, find your device, add your own). Each plugin repository's README lists its plugins, plugins
  by other authors, and "your device isn't here?". **Each plugin folder's README is the one setup page** for its
  device.
- Gleanvolt's `SUPPORTED_INVERTERS.md`, `SUPPORTED_CHARGERS.md` and `HUAWEI_SETUP.md` become pointers;
  `SUPPORTED_PV_SYSTEMS.md` keeps only what is device-neutral; brand lists are alphabetical.

**Consequences accepted.**
- The device lists are in English only; the Czech manual links to them.
- An owner clicks once more to reach their device's setup.
- A new plugin appears in its repository's list with the pull request that adds it, without a Gleanvolt release.
- The README's include blocks are gone, and with them `DocIncludeTests` and `scripts/sync-doc-includes.sh`.
- The per-register tables left the docs: the plugin code is their source.

## 2026-12-11 — Spot import has its own distribution prices

**Found.** On Settings → Forecast & prices the owner set Fixed import with a low-tariff price of 1 CZK/kWh, then
switched import to Spot. The boxes were relabelled **Distribution, low/high tariff** but still showed 1: the grid-price
design (2026-12-10) stored one low/high pair and read it as the whole price on Fixed and as the distribution on Spot.
The two are different numbers (a whole price is several times the distribution), so a switch silently turned one into
the other, and a switch back lost the distribution.

**Decided.** The tariff stores the distribution apart: `distributionLowPerKwh` and `distributionHighPerKwh` in
`tariff.json`, beside `lowPricePerKwh`/`highPricePerKwh`. `TariffSettings.PricesIn` answers the pair the import
pricing uses, so the schedule, the resolver, `GET /tariff` and the price limit see what they saw before. Only the pair
in use is shown and checked; the other is kept, as the export prices are under spot export. A file written before has
no distribution keys; on Spot import its low/high pair is read as the distribution. `PUT /tariff/settings` takes the
distribution only when `importPricing` is sent, so a client that sends none (the MCP server) keeps it.

**Consequences.** A client that set the distribution by sending `lowPricePerKwh` under Spot now sets the fixed price
instead; it has to send `importPricing` and the distribution fields. A migrated file keeps its old low/high values as
the fixed prices too, so a switch back to Fixed shows the distribution until the owner types the fixed prices.

---

## 2026-12-11 — One price limit for every mode, set on Settings

**Found.** On the Pi a FastNoBattery charge waited through a whole low-tariff afternoon. The tariff's low import
price is 3.574 CZK/kWh; the Fast tab's price limit field prefilled it formatted to two decimals, so ticking the box
saved **3.57**, and 3.574 > 3.57 held every slot back. The status said "Import price 3.57 above 3.57, no price known
after 16:50", which hid the rounding and read as "today at 16:50" when it meant the end of the 48-hour horizon. Behind
the bug was three separate limits (Fast, SolarGrid, each Targeted request), each with its own field, free to disagree.

**Decided.** One value, typed once at the top of Settings → Forecast & prices and kept to four decimals; each mode only
ticks it on the Charging plan, and its label states the value. `charge-settings.json` holds `priceLimitPerKwh` and an
on/off per mode; `LimitFor(mode)` combines them, so the price gate is unchanged. A Targeted request carries only its
on/off and compares with the shared value at every replan. Prices are written by one formatter (`PriceText`, 2–4
decimals) everywhere, the Home Assistant number states included. The wait message says "nothing at or under the limit
in the next 48 h" instead of a bare time.

**Consequences accepted.**

- Upgrading migrates once: the value becomes the tariff's low import price, else Fast's saved value, else SolarGrid's.
  An owner's deliberately typed per-mode value is replaced by the low rate if the tariff has one.
- The API's per-mode `maxPricePerKwh`, the Home Assistant `*_price_limit_max` numbers and a Targeted request's value
  are deprecated aliases for one release, each setting the one value; different values in one API request are a 400.
- A value can't be cleared while a mode has it ticked.
- gleanvolt-ha and gleanvolt-mcp still speak the per-mode shape until their own changes land; it keeps working
  through the aliases.

## 2026-12-11 — Inverter plugins by strangers: a published skill with a fixed order, verified only on hardware

**Found.** Gleanvolt reads every inverter through a plugin, and two families exist: SolaX (verified) and Huawei
(written from Huawei's documents, never run on a SUN2000). Every other inverter needs its owner to write one, and most
owners aren't developers. A fresh agent asked to write a GoodWe plugin without guidance (the baseline for this
skill) planned a second client of its own on the inverter, would have accepted GoodWe's UDP protocol, had no dry
run, didn't write a lasting setting back, and would have called an untested hold done.

**Decided.**
- A public agent skill, `skills/gleanvolt-inverter-plugin`, for an owner who has never used .NET. It ends with a pull
  request on gleanvolt-inverters, never with a release, and it covers inverters only.
- **A fixed order:** reach the device → find the registers → set up → read only → compare with the manufacturer's
  app → record → writes → the repo's standard → pull request. Nothing is written before the readings match the
  app, and the first real write of each kind needs the owner's yes while someone watches the app.
- **Verified means it ran on the device.** A write that wasn't tried on the device (no export price
  at the site, or an owner who declines) ships with its tests passing, marked *expected*, as Huawei's is. The battery
  hold can always be tried by hand: **Charging plan → Battery discharge hold**, with or without a car, once
  `BatteryHold__Enabled=true` and `BatteryHold__DryRun=false`.
- **Modbus TCP only.** A device that speaks something else stops the skill at step 2, with an issue on Gleanvolt
  offered. No transport workarounds inside a plugin.
- **Two routes:** the inverter on the owner's network, or elsewhere, by rounds with a lent computer and a
  plain-language handout for the person at the inverter.
- `references/` Markdown is allowed in a skill folder when `SKILL.md` would pass its 500-line limit.

**Consequences accepted.** The skill isn't on Agensi until it has produced a real plugin (GoodWe GW10K-ET, at a
friend's, through two lendings) and 1.5 is released. Until then only the "elsewhere" route will have been exercised
on hardware. A first live write at a friend's inverter is made by its owner, by hand, while watching their app;
the handouts never tell them to unplug the computer to stop one, because a lasting setting would stay as written.

---

## 2026-12-10 — A restart mid-charge stays two sessions

**Found (#551).** A restart during a charge closes the open session as `ServiceStopped`, and the resumed mode's
charge opens a new one. On the Pi on 2026-12-09 that was 28.47 kWh in one session, then the rest in the next. The
manual said the mode "carries on" and didn't mention the split.

**Decided.** Keep the split and document it: charging-plan.mdx's new *After a restart* section, and sessions.mdx.
Merging would mean reopening a closed session across the tracker, the session store, its samples and the
session-ended notification, which has already gone out by then. That is a feature with its own questions, not a fix.

**Consequences accepted.** A charge interrupted by an update shows as two rows on Sessions. The first ends with
"The service stopped", so the reason is visible. If one record per plug-in is wanted later, that is its own issue.

---

## 2026-12-10 — Shutdown work that reaches a device runs before the plugins' connections close

**Found (#540).**
- On the Pi, every redeploy during a charge logged `Failed to pause the charger on shutdown … ChargerNotConnectedException`
  (2026-11-28 and 2026-12-09, the second at 16 A).
- SignalR closes its connections in an `ApplicationStopping` callback. That runs before any hosted service's
  `StopAsync`, so by the time `PollingService.StopAsync` paused the charger, the charger plugin was already gone. The
  battery hold's release through an inverter plugin had the same problem.
- The pause was written for a charger Gleanvolt drove itself over Modbus. Since every charger became a plugin, it
  had not worked once.

**Decided.**
- **`BeforeConnectionsClose.Register`** puts the shutdown work on `ApplicationStopping` once the host has started.
  It is registered after SignalR's callback, and a token runs its callbacks in reverse order, so it runs first. It
  blocks the stopping thread until the work ends; the work keeps its own deadlines.
- **`PollingService` stops its loop first, then pauses and releases the hold.** The cycle in progress may finish,
  within 10 s, so no cycle sets a current again after the pause. `StopAsync` still runs the same work for a host
  without a lifetime; a flag keeps it to once.
- A test on the real charger hub covers both halves: once the host is stopping, a pause fails; work registered
  through the hook still reaches the plugin.

**Consequences accepted.**
- This relies on the callbacks running in reverse order of registration. That is long-standing .NET behaviour, not a
  documented promise, and the test would catch a change.
- A stop now waits for the cycle in progress. A cycle stuck on a dead device holds the stop for up to 10 s, well
  inside the 60 s `stop_grace_period`.
- The charger SDK still has no failsafe of its own, unlike the inverter's `GleanvoltWentQuietAsync`. A Gleanvolt that
  is killed rather than stopped still leaves the car at the last setpoint. Adding one is an SDK change for every
  charger plugin and is left as a follow-up.

---

## 2026-12-10 — Low tariff only becomes a price limit on the final import price

**Found.**
- With import priced by the tariff or by a grid price plugin (step 3), "low tariff only" asked a question Gleanvolt
  could now answer for any price: is this stretch cheap enough? The design planned rule kinds per mode (any time,
  low tariff only, at most a price, judged by the final or the spot price).
- The owner rejected the kinds: the tariff and the plugin both give prices, so the only comparison is between prices.
  "Low tariff only" is a limit at the low tariff's price.

**Decided.**
- **One rule: charge only while the final import price is at or under a limit.** On/off plus a limit, per mode
  (`FastNoBattery`, `SolarGrid`) and on a Targeted request. No rule kinds and no spot basis for charging. The final
  price is the tariff's price, or the plugin's price plus the tariff's distribution: what a kWh costs.
- **An unknown price waits.** In the poll it is a wait like a price above the limit; in a Targeted plan, stretches
  above the limit or without a price are forbidden windows, rebuilt each poll from the next 48 hours of prices. The
  old "ignored with no tariff, charge at any hour" is gone.
- **Prices are read every poll**, not only while a limit is on: the Targeted preview needs them before a request exists.
- **"The low tariff's price" has one definition** (`ChargePriceLimitRules.FromLowTariffOnly`): the low price, only
  with both prices entered (with one, the tariff prices nothing) and import priced by the tariff (under spot import
  its prices are distribution, which the final price always exceeds). The upgrade, the API and HA aliases, a Targeted
  limit on with no price, and the web prefill all use it; where it gives nothing, nothing is assumed.
- **The upgrade keeps what the owner meant.** A saved or configured `LowTariffOnly` becomes a limit at the tariff's
  low price; where there is none it is saved off, and the tab says so until a restart, so prices entered later never
  turn it on by themselves. Saving writes the old bool too, so a rollback keeps
  the setting. A Targeted request saved with `lowTariffOnly: true` becomes a limit on with no price of its own, read
  as the tariff's low price when the plan is built.
- **The old surfaces stay one release as aliases**: `/charging/low-tariff-only` (OpenAPI-deprecated), the Targeted
  `lowTariffOnly` field, the status's `lowTariff` block, and the HA low-tariff switches. Each maps to a limit at the
  low price.
- **Grid export keeps a price basis** (final or spot) for its minimum: export earnings are judged before fees by some
  owners. Spot is refused under fixed export prices, which have none, and an old slot without a spot price is no price.

**Consequences accepted.**
- A tariff price change moves every limit that means "the low price" only when it was set that way at use (Targeted
  on with no price); a mode's limit keeps the number it was saved with.
- An owner with low tariff only on and no tariff prices loses the option until prices are entered (the note says so).
- A limit with no known price holds the car, where low tariff only used to charge: safer for the bill, worse for a car
  that must be charged; the departure plan reports the shortfall.

---

## 2026-12-10 — The tariff names a pricing kind per direction; one resolver gives every price

**Found.**
- After step 1 the slot prices came from a plugin and the rate prices from the tariff, and each consumer combined
  them on its own: the Energy page, the export chart and grid export control each read the store directly.
- A site with a fixed export price (a supplier buying at a flat rate per NT/VT) had no way to say so, and grid export
  control refused to run without a plugin.

**Decided.**
- **`importPricing` and `exportPricing`, each `Fixed` or `Spot`, in `tariff.json`.** Import Fixed (the default) is
  the rate's price; import Spot is the plugin's import final plus the rate's price, which is then the distribution.
  Export Spot (the default, so existing sites see no change) is the plugin's export final; export Fixed is a price per
  rate, entered on the tariff or sent per window by an external tariff (`Tariff` 1.4, `exportPricePerKwh`).
- **`GridPriceResolver` is the one place prices are combined.** It cuts the day at every slot and window edge and
  returns `ResolvedGridPrice` per stretch. `IGridPriceTimelineSource` feeds it the stored slots and the tariff windows
  of each local day; the Energy page, the export chart, grid export control and the API
  (`GET /grid-prices/timeline`, the energy day, the deprecated `/export-prices`) all read through it. An import
  price is unknown when either half of a Spot import is missing; nothing guesses.
- **Grid export control needs an export price source, not a plugin.** `PriceFeedConfigured` keeps its name and now
  means: a configured plugin for Spot, or a tariff with an export price for Fixed.
- **Stored slots are read whether or not a plugin is paired**, so forgetting a plugin doesn't wipe the Energy history.

**Consequences accepted.**
- Past days are priced with today's tariff; rate prices aren't kept per day. The Energy page says so on a past day
  that uses tariff prices.
- Slots in another currency than the site's are dropped, so days from before a currency change lose their export
  prices and earnings (they used to show with a mixed-currency warning).
- `/export-prices` no longer answers 503 when the store fails; it answers what the resolver has.

---

## 2026-12-10 — One grid-price kind for import and export prices; Gleanvolt adds distribution

**Found.**
- Owners buy and sell on different terms: a fixed two-rate tariff, spot plus distribution and a supplier fee, or
  a mix of the two. Gleanvolt knew import only as a low/high rate and export only as a price from the
  `export-price` plugin kind. No source delivered a spot import price.
- A check of the Czech and German markets ([the design](superpowers/specs/2026-12-10-grid-price-design.md)) found
  that two prices per direction cover the built-in table. Germany's three-level §14a module 3 network charges and
  the EEG rule that pays nothing in negative-price hours are carried by plugins.

**Decided.**
- **`grid-price` (1.0) replaces `export-price`.** Each slot carries `import` and/or `export`, each as
  `{spotPerKwh, finalPerKwh}`. The SDK is still in 1.5 previews and Spotovky is the only implementation, so the kind
  is replaced rather than versioned. There is no alias.
- **Import final is before distribution.** A spot customer's distribution charge follows the low/high (HDO) times,
  which live in Gleanvolt's tariff, so Gleanvolt adds it. The plugin sends spot plus the supplier's fee and never
  asks for the HDO times. Entering the times twice would let them drift, and a drifted time means charging at the
  expensive rate.
- **The prices live in one table.** Schema v3 copies `export_prices` into `grid_prices`: every old row becomes export
  final with no spot. The old table stays, though nothing writes it any more, so a rollback to a v2 build
  still works. Every export consumer (the Energy page, the export chart, grid export control,
  `/export-prices`) reads the export final price through `GridPrices.ExportFinal`, so an import-only slot is
  never mistaken for an export price.
- **`GET /api/v1/grid-prices` is the API.** `GET /api/v1/export-prices` stays for one release, marked deprecated.

**Consequences accepted.**
- A paired export-price plugin has to move to the new SDK preview and be paired again. Until it does, the site has
  no export prices and grid export control holds export off.
- Spot history from before the change is unknown.
- In this step nothing acts on import prices yet: the tariff's pricing kinds and the grid energy rule follow in
  later PRs.

---

## 2026-12-09 — The export price lives on Grid export; the Energy page gets its own export chart

**Found.** #520 put the export price on the Energy day chart as a third axis (watts, per cent, CZK/kWh), which made
that chart hard to read, and the export price plugin's section sat on Settings → Forecast & prices, away from the
Grid export page that acts on the price.

**Decided.**
- **The Energy day chart is back to what it was before #520.** A second chart, *Export and price*, shows on days with
  prices: exported kWh per quarter hour as bars and the export price as a stepped line on its own axis. The table
  (price, earnings, the day's earnings) is unchanged.
- **The export price section moves to the top of Grid export** (`ExportPriceSection`): a chart of today's and
  tomorrow's prices, with a "now" rule and, while export control is on, the minimum dashed across; the plugin's own
  page under a collapsed *Plugin settings*. Settings → Forecast & prices no longer has it; the plugins list and the
  old `#export-price-editor` anchor point to `/grid-export`.
- **Grid export shows for a paired price plugin alone**, whatever the inverter can do: the page is where the
  prices and the plugin's settings live, and they serve the Energy page's earnings without export control too.
  "Paired" is `ExportPriceFeed.IsConfigured`, moved from Hosting to Core so the web UI and export control use one rule.
- The minimum is not drawn on the Energy chart: it is today's setting, and on a past day it would read as if it had
  been in force then.

**Consequences accepted.** A site without an inverter now has a Grid export page whose control part says export
cannot be switched. The minimum-price section's heading became *Minimum price*, so it does not read as a second
*Export prices*. Old bookmarks to the Settings section land at the top of Grid export.

---

## 2026-12-09 — The built-in inverter drivers are removed; an old inverter setting is ignored with a warning

**Found.** With the inverter plugins public (gleanvolt-inverters) and the solax-inverter plugin running on the Pi in dry
run, the built-in SolaX and Huawei drivers, the device search (`Gleanvolt.Discovery`, `gleanvolt-discover`, the wizard's
Search) and the register snapshot only kept a second path alive that 1.5 is not to ship (rollout step 6 of the
2026-12-08 decision).

**Decided.**
- **Removed:** `Gleanvolt.Devices.Solax`, `.Huawei`, `Gleanvolt.Discovery`, `.Discovery.Cli` and their tests; the
  inverter's keyed Modbus client, `WriteGateModbusClient`, `DriverStateFile`, the device snapshot; the switch
  `ExternalInverter:UsePlugin`. The inverter hub is always on and `ExternalInverterDriver` is always the driver.
- **The same rules as #445 for the charger.** `Pv:Inverter:Driver`, `Topology`, `Model`, `Host`, `Port` and `UnitId` are
  ignored, with a warning at every start naming the plugin that replaced the driver they chose and the address to enter
  on its page; `BatteryHold:Duration` and `TargetChangeThresholdWatts` are ignored with a warning naming the plugin
  setting that took over. A save on Settings drops the device keys; a setup file that sets one is refused, naming why.
  `Pv:Inverter:UnmeteredGridPhase` stays Gleanvolt's.
- **A Huawei hold left by a crash is named.** If the old driver's state file still holds the original maximum discharge
  power, the startup warning says to set it back to that many watts in the FusionSolar app: nothing else would.
- **No inverter is no failure.** Setup requires only the password; the wizard's Inverter step pairs the plugin and
  shows the old address, and Finish recommends an inverter plugin rather than requiring one. The recommendation is
  computed in the wizard from the live providers, not by the setup evaluator, which runs at startup when no plugin can
  have connected yet.
- `gleanvolt discover` stays, printing where the search went (each plugin's page) and exiting 1.
- `Gleanvolt.Devices.Abstractions` loses the driver factory, its options and topology, `IDriverStateStore` and its copy
  of the snapshot; `Gleanvolt.Devices.Hosting` has the snapshot.
- Deploy: compose (Pi and NAS) gains `gleanvolt-plugin-solax-inverter` and `-huawei-inverter` (profiles of the same
  names, ports 8107 and 8108); `_lib.sh` allows one inverter plugin, and an `.env` with `INVERTER_HOST` and no inverter
  plugin runs the one for `PV_INVERTER_DRIVER` and says so, as the charger upgrade does.

**Consequences accepted.** An upgrade to 1.5 reads nothing until the inverter plugin is installed and accepted, and its
address entered on its page: the wizard, the log warning and the deploy scripts each say so. On the Pi, the
hand-started `gleanvolt-plugin-solax-inverter` container has to be stopped before a deploy of this compose file, which
creates a service of the same name. The SolaX export end-to-end tests now run against a fake with the plugin's
semantics; the real control is tested in gleanvolt-inverters. The UnmeteredGridPhase check against the driver's phases
is gone with the driver. A third-party plugin built on the 1.5 Abstractions preview's removed types breaks at build.

---

## 2026-12-08 — The device pieces move to Gleanvolt.Devices.Hosting, shared by charger and inverter plugins

**Found.** The inverter plugins need what `Gleanvolt.Chargers.Hosting` gives a charger plugin besides the charger:
`ModbusDevice`, `DeviceAddress`, `LanScan`, `DeviceRecorder` and the recording section. Referencing the charger host
from an inverter plugin, or copying the pieces, would leave anyone writing a third kind of device plugin, and the
planned AI skills, without one place to start.

**Decided** (user, option 1 of three).
- A new MIT package **`Gleanvolt.Devices.Hosting`** holds them, the register snapshot (`RegisterSnapshotSpec`,
  `RegisterSnapshot`, `RegisterDump`, `/snapshot`, `IRegisterSnapshotSource`) and their English and Czech texts
  (`DeviceText`). `FoundCharger` is `FoundDevice` there.
- `Gleanvolt.Chargers.Hosting` builds on it and keeps charger plugins source-compatible: its `.targets` adds the new
  namespace and the alias `FoundCharger`, `SharedText` keeps its names as aliases, and a `RecordingSection` stays in
  `Gleanvolt.Chargers.Components` (Razor finds components by `@using`, not by global usings).
- A new **`Gleanvolt.Inverters.Hosting`** is the inverter's layer: `PluginHost`, `PluginInverter`, `PluginFrame`,
  `DeviceStateStore`. `Gleanvolt.Providers.Testing` gains `InverterPluginHarness` and `ReplayModbusClient`.

**Consequences accepted.** The charger plugins pick the move up when they go to SDK 1.5, with no source change
(checked by building gleanvolt-chargers against a local 1.5 pack). Their recording section now says "the device".
The snapshot code exists twice in Gleanvolt until the built-in drivers and `Gleanvolt.Devices.Abstractions`' copy
are removed (rollout step 6).

---

## 2026-12-08 — Inverters become plugins, one per device; Gleanvolt runs without one

**Found.** On 2026-11-23 the inverter drivers stayed built in while the chargers moved to plugins. Gleanvolt is meant to
be fully modular: anyone should be able to bring their own hardware, and the inverter is the last device only Gleanvolt
itself can drive. Spec: `docs/superpowers/specs/2026-12-07-inverter-plugins-design.md`. This reverses the 2026-11-23
decision.

**Decided.**
- **One plugin per device** (`solax-inverter`, `huawei-inverter`), not per vendor, on a new provider kind `inverter`
  (contract 1.0, `/providers/inverter`). The plugin reads the inverter on Gleanvolt's request (every poll sends a
  refresh and waits for the reading that quotes it), and carries out two commands, battery hold and export, each
  answered with the state after it. Features (hold, phase output, export control) and the device (driver, model, name,
  address) come in the hello; the device can be described again later.
- **The refresh is the heartbeat.** A plugin that hears no refresh for 2 minutes calls `GleanvoltWentQuietAsync` once,
  and ends whatever it holds on the inverter. Commands don't count: only a Gleanvolt that is still polling keeps a hold
  alive.
- **Gleanvolt runs without an inverter.** No plugin, a refused one or failing reads make the inverter unavailable after
  the grace period: a running mode is suspended like it is for a missing charger, no mode starts, the hold is released,
  and the Overview says why with a link to the plugins page.
- **The REST API is unchanged.** `/site` fills the inverter from the device the plugin described, kept on disk
  (`data/inverter-plugin.json`, `/var/lib/gleanvolt/` on a package install) so it is known before the plugin reconnects.
- **`ExternalInverter:UsePlugin` is only for the transition.** Off by default; on main and in local builds on the Pi.
  The built-in drivers are removed before 1.5 ships, which ships inverters only as plugins.

**Consequences accepted.** For a while main carries both paths, and the switch is read at startup, so changing it means
a restart. With the switch on, Settings still shows the built-in inverter form and the device snapshot fails, until the
Settings step. The Huawei plugin can't be verified on hardware here. An inverter that stops answering now stops the
charging plan instead of the charge carrying on with stale numbers.

---

## 2026-12-07 — One switch: export control is price control; the API mirrors the tab

**Found.** The tab had three ways to decide export (price control, an API client's on/off commands, the inverter), a
"Who controls export" line and a "Hand back to the inverter" button, and the API could do things the tab could not. The
owner: the API does what the tab does, nothing more. Without separate API commands, "Enable export control" already
says everything the price-control checkbox said. Spec: revision 4 of
`docs/superpowers/specs/2026-12-07-grid-export-control-design.md`.

**Decided.** This supersedes, in the records below, the controller (`inverter`/`api`/`price`), the API commands and hand
back.
- **Enable export control is price control.** Ticked, Gleanvolt sets the export limit to 0 below the minimum or with no
  price for now (also when the feed went away), and to the maximum export power at or above it. Ticking it needs an export
  price feed (`RefusedNoPriceFeed`, 400); unticking is always allowed and, with export at 0, writes the maximum once at the
  next poll.
- **The maximum only while off.** Save, on the tab and `maximumExportPowerKw` alike, is refused while export control is on
  (`RefusedWhileEnabled`, 409); the box shows the value, disabled, with "Untick Enable export control to change it."
  `PUT /grid-export/settings` applies `enabled: false` first and `enabled: true` last, so one request can still do both.
  The minimum can be changed any time.
- **Removed:** the **Control export by price** checkbox, **Who controls export**, **Hand back to the inverter**,
  `GridExportController` and the status's `controller`, the API command state, `POST /grid-export/on|off|release`, the
  `priceControl` request field, the reasons `released`, `apiCommand` and `keptAsLastSet` (`disabled` is the reason while
  export control is off). An old settings file's `gridExportController`/`gridExportApiCommand` are ignored on read.
- **The tab stays reachable** when the inverter supports it and there is a feed, or export control is on, or the driver
  still holds export off (`HoldsExportOff` in the status), so the owner can always get back to untick it.

**Consequences accepted.** No automation can switch export on or off through the API any more: Home Assistant can only
change the settings (enable, dry run, minimum, maximum), so export follows the price whenever it is enabled. Changing the
maximum means unticking export control first, which writes the maximum back if export was off. A file from an earlier
build with export control enabled now runs price control, whoever controlled export in it (the API, or nobody), and live
if its dry run was off: check the Pi's charge settings file before deploying a build of this.

---

## 2026-12-07 — The Maximum export power is the inverter's limit

**Found.** The owner wants to see the inverter's export limit in Gleanvolt and set it from there, as in the SolaX app,
accepting the risk. The design so far kept a hidden "original" limit for hand back and made the maximum a value Gleanvolt
only wrote when it switched export on, so the box and the inverter could disagree with no way to tell. Spec: revision 3
of `docs/superpowers/specs/2026-12-07-grid-export-control-design.md`.

**Decided.** This supersedes, in the three records below, the stored original (and "hand back writes the original"),
"a limit changed in the SolaX app is overwritten", the seed of the maximum, and the grid export half of the write gate.
- **The box is the limit.** The Maximum export power is the inverter's export limit. **Save** (and `PUT
  /grid-export/settings` `maximumExportPowerKw`) writes it at the next poll, like the SolaX app: under any controller and
  while export control is off. The save is persisted as pending until written. Under Gleanvolt's control export switches
  between 0 and it; a save made while Gleanvolt holds export off waits and is written when export turns on.
- **App changes are adopted, not fought.** A non-zero reading that differs from the maximum, with no save pending, becomes
  the maximum. A pending save wins over a reading (also across a restart).
- **A marker replaces the stored original.** The driver persists that *it* set the limit to 0, before writing the 0
  (rolled back if the write fails or is refused). When Gleanvolt stops controlling (hand back, or export control switched
  off) and the marker is set with the limit at 0, it writes the maximum once and clears the marker. The marker also drives
  `mayStillBeOff`. A held original from an earlier build counts as the marker; the old `solax:exportLimitOriginal` /
  `solax:exportLimitWritten` keys are removed when it is cleared.
- **Enabled no longer gates export writes; dry run does.** The inverter write gate is: battery hold live, **or** grid
  export dry run off. What is written is decided by the coordinator (above), so with export control disabled it only ever
  writes a pending save or the one-shot release.
- **The inverter's reading is published every poll** (`inverterLimitKw`, "Inverter's export limit now" on the tab), also
  while export control is off; reads are always allowed. It is the **real register, also in dry run**: the driver reads
  the register every call and reports it (`ExportControlState.RegisterWatts`), while its dry-run decisions keep running
  on the simulated limit. In dry run the status also carries the simulated limit (`DryRunLimitWatts`), and the tab says
  "Dry run: Gleanvolt would set it to … kW." when the two differ. Adoption still uses the reading the decisions run on
  (`ReadWatts`), so a simulated value (0 or the maximum) is never adopted, and a register value beside a simulation is
  not either.
- The "may still be off" warning is chosen by dry run: on, it says to untick dry run; off, that Gleanvolt could not set
  the limit back yet (see the error, or set the maximum export power) and tries again at the next poll.
- "On" with no maximum known (inverter at 0, nothing saved) is still `InverterAtZero`, now telling the owner to set the
  maximum export power.

**Consequences accepted.**
- **Save writes while export control is disabled.** Dry run is the only thing that stops a Save; an owner who wants
  nothing written leaves dry run on.
- **A limit set in the SolaX app becomes the maximum** at the next poll, so Gleanvolt raises export to it afterwards.
- **Stopping or uninstalling Gleanvolt while it has export off still leaves the inverter at 0.** Switching export
  control off first (and waiting a poll) writes the maximum back; the Enable (i) and the manual say so.
- **A Save made in dry run stays pending** (the box keeps the saved value) and is written at the first poll after dry run
  is switched off, not discarded.
- **The write gate opens for battery-hold writes too** when export control is disabled but its dry run is off. Checked:
  the hold gates itself on `BatteryHold:Enabled` and passes its own dry run to the driver, so the gate was only a
  backstop for it, and it was already open this way whenever export control was enabled and live.
- **"On" now raises a 0 somebody else set**, when a maximum is known: a behaviour change from the earlier "leave a
  foreign 0 alone". It follows from "export switches between 0 and the maximum": a 0 is "export off", whoever wrote it.

---

## 2026-12-07 — The owner sets the export power Gleanvolt switches to

**Found.** The owner wants to choose the export power Gleanvolt switches export on to, not only "whatever the inverter
had". The first design wrote only the stored original on "on" and never raised a cap (record below, "On writes only the
stored original"); this replaces that rule.

**Decided.**
- A **Maximum export power** (kW on the Grid export tab and in `PUT /grid-export/settings` as `maximumExportPowerKw`,
  watts inside). Under Gleanvolt's control, export on writes it and export off writes 0.
- Its default is the inverter's own limit (the stored original, else the reading), taken the first time Gleanvolt
  applies export control, enabled, live or dry run. Until then it is null and the box is empty. A value somebody set is
  never overwritten by the seed. On the owner's site it is 7.5 kW.
- Range 100 W up to `Pv:InverterCapacityKw` × 1000 when set, else 655 350 W (the register's maximum). Out of range is
  `RefusedOutOfRange`: HTTP 400 naming the range, and a message with the range on the tab. Settable while export control
  is off, like the minimum.
- While Gleanvolt controls export its maximum wins: a limit changed in the SolaX app is overwritten at the next "on"
  poll. A reading equal to the last value Gleanvolt wrote, or to the maximum asked for, is not "a cap changed by someone
  else". The tab's (i) says so.
- Hand back is unchanged: it writes the inverter's own original limit, not the maximum. An inverter at 0 with no stored
  original is still refused (`InverterAtZero`).

**Consequences accepted.**
- An owner can raise a grid operator's cap on purpose, in the box. The manual warns to keep the maximum within the
  operator's limit.
- A changed inverter capacity bounds the maximum only after a restart (`pv-system.json` is read at startup). A maximum
  saved before is not re-checked against a lowered capacity, at the restart or later: set it again.
- The seed is not range-checked: it is the inverter's own value, so an inverter limit above the configured capacity is
  kept as the default.

---

## 2026-12-07 — The inverter write permission becomes a runtime gate

**Found.** The owner tested the first grid export build: the register write works on his inverter (0, then 750
restored), but he wants setup (enable, dry run) on the Grid export tab with no restart. The first design made the inverter
client read-only at startup unless a feature was live, so a switch could not take effect without a restart.

**Decided.**
- Enabled and DryRun are runtime settings, persisted with the charge settings; `GridExport:Enabled` / `DryRun` only seed
  them (off / on). A change applies at the next poll. Settings (Installation, Inverter) is unchanged from main.
- The inverter client is a `WriteGateModbusClient`: a write is allowed iff (`BatteryHold:Enabled` && !`BatteryHold:DryRun`)
  || (grid export Enabled && !DryRun, read live). A refused write is logged at Warning and throws
  `ModbusWriteRefusedException`; `SolaxExportControl` reports it as an error. `ReadOnlyModbusClient` stays for discovery
  and the PV system editor; `WriteProof` is removed.
- While disabled, the API and page refuse on/off, release and switching price control on; switching it off and setting
  the minimum are allowed.

**Consequences accepted.**
- A write is refused at write time, not structurally impossible from startup. Both directions are tested.
- The battery hold is unchanged: its own switches decide its writes.
- A switch flipped mid-poll drops that one write as an error; the next poll retries.

---

## 2026-12-07 — Grid export control: fail closed, no restore on stop, its own write switch

Superseded in part: the "separate write switch" below is replaced by the runtime write gate (record above).

Design: `docs/superpowers/specs/2026-12-07-grid-export-control-design.md`. Gleanvolt switches grid export off
when the export price is below the owner's minimum (or on API request) and back on afterwards, by writing the
inverter's export limit (register facts in the SolaX record below).

**Decided:**
- **No price means export off.** Under price control, a current slot with no price (feed gone, slot missing,
  currency mismatch) switches export off. This is the owner's decision: an unpriced hour may be a negative one.
  The Dashboard and the Grid export page show a warning while that is the reason.
- **Stopping Gleanvolt never restores the original limit.** Only "hand back to the inverter" does. A shutdown
  cannot know whether the owner wants export back, and a restore on stop would race a crash or an uninstall.
- **Its own write switch.** `GridExport:Enabled` and `GridExport:DryRun` (default dry run) are separate from the
  battery hold's. The Modbus client is writable when either feature is live; each feature checks its own switch
  before writing, so a live hold never makes a dry-run export control write.
- **"On" writes only the stored original.** (Replaced: the owner's maximum export power, record above.) It never raises a limit the owner or grid operator lowered meanwhile:
  if the register is non-zero and differs from the stored original, the new value is adopted as the original and
  nothing is written. It refuses when the inverter is already at zero export (nothing to restore to).
- **Huawei deferred.** Candidate: register 47415, enum 5 = zero export (from huawei-solar-lib); address and login
  unverified, EMMA uses 40100–40109 instead, and there is no Huawei hardware here. Huawei reports
  `HasExportControl = false`.

**Consequences accepted:**
- Uninstalling or stopping Gleanvolt while export is off leaves the inverter at zero export until the owner
  hands back first or resets the limit in the inverter's installer settings. The Settings help and the manual say so.
- A feed outage costs export income for its duration (fail closed over fail open).
- Whether export really stops on all phases is unverified (meter blind on L3, no export in December).

---

## 2026-12-07 — SolaX export limit: read at 0x00B6, written at 0x0042, in tens of watts, no unlock

Grid export control (design `docs/superpowers/specs/2026-12-07-grid-export-control-design.md`) switches
export off by writing the inverter's export control user limit to 0 and back on by writing the original.
Confirmed on the owner's X3-HYB-G4 PRO (15 kW, ARM 2.03, DSP 2.07) before any code relies on it.

**Found:**
- The user limit **reads** at holding `0x00B6` (750 here), with the factory limit at `0x00B5` (30000).
  Holding `0x0042` **read** returns an unrelated 4750: SolaX's read and write maps differ.
- It is **written** with function 0x06 at `0x0042`. No unlock write is needed on G4. Writing 0 made `0x00B6`
  read 0 within 1.5 s; writing 750 restored it. The controller's polling ran on without an error
  throughout.
- **Units are tens of watts**, not watts. The register reads 750, yet `energy.db` holds 15-minute
  averages of 6.06 kW export (2026-09-20), and that is an undercount because the meter is blind on L3.
  So the limit here is 7.5 kW.
- The setting is shown only in the installer (Advanced) settings: not in SolaXCloud's User Settings.

**Decided:** `0x00B6` for reads and `0x0042` for writes. "Off" writes 0, "on" writes the stored raw
original. Scaling matters only for display (×10 W).

**Consequences accepted / still open:**
- Whether export actually stops on all three phases is unverified. The meter the inverter limits against
  sees 0 W on L3, and in December the site exports nothing (none since 2026-12-02). Check on the first
  sunny day with export, in dry run first, before relying on it.
- Whether the register lives in EEPROM is unknown, so writes stay change-only and "off" is spaced.

## 2026-12-06 — The site's currency is the owner's choice, suggested from the time zone

**Found.** `Tariff:Currency` was configuration, not a Settings field (#265, 2026-10-20): it defaulted to CZK in
`appsettings.json`, nothing in setup asked for it, and no user doc said how to change it. With export prices
(2026-12-05) and the Spotovky plugin, which sends CZK or EUR prices depending on it, a euro-area owner would have
every price labelled CZK, and stored export prices keep the currency they were stored with.

**Decided.**
- The currency is a site fact like the time zone: `Tariff:Currency` (same key, so `Tariff__Currency` still works)
  is one of the settings in `pv-system.json`, chosen in the wizard's Site step, on Settings → PV system next to the
  time zone, and by the CLI `setup`. A restart applies it, as it does the zone.
- Unset, it is what the site's time zone suggests: zone → country from tzdata's `zone.tab` (which keeps a row per
  country even for alias zones such as `Europe/Bratislava`) → ICU's `RegionInfo` currency; a small table of European
  zones where there is no `zone.tab` (Windows); **EUR** when nothing answers. `appsettings.json` no longer ships CZK.
- Any ISO 4217 code ICU knows is accepted; anything else is refused by the editor, the setup document and the CLI.
- A change later is allowed. Nothing is converted: the field warns that entered prices (the tariff's, an external
  tariff, a plugin's fee) are not, and stored export prices keep their own currency.

**Consequences accepted.** An installation that relied on the implicit CZK under a zone outside the Czech Republic
switches to that zone's currency on upgrade; the release notes say so. The owner, not Gleanvolt, re-enters prices
after a switch.

---

## 2026-12-05 — Export prices are their own provider kind, stored beside the energy intervals

**Found.** The owner sells surplus solar at a price that follows the Czech day-ahead spot market in
15-minute slots, and Gleanvolt knows how much was exported in each interval (`grid_export_kwh`) but not what
it was worth. The tariff kind could not carry it: the tariff is one selected source (an owner with a Table
tariff could not also have a spot export feed), and its Low/High rule and its no-gaps rule would have had to
bend around data that is not a tariff. A plugin keeping its own history would never reach the Energy page.

**Decided.**
- A separate kind, `export-price` (hub `/providers/export-price`, contract 1.0). The plugin applies the
  owner's export terms (spotovky: spot minus a fixed fee) and publishes the final price the owner is paid,
  which may be negative. Each future source plugin carries its own terms setting.
- Slots may have gaps (a missing hour is "no price", shown as a dash, never 0), last 5 to 60 minutes, and lie
  within 7 days either way of now.
- A slot that has ended is frozen: a later publish may fill a gap but never rewrites a stored price, so
  editing the terms changes the future only. The implemented rule is stricter than that wording: a slot is
  skipped when any stored slot it overlaps has ended, so overlapping rows never remain when a source changes
  resolution. This is deliberate.
- One provider is remembered (`RemembersProvider`), as for the charger and car: two feeds writing the same
  slots would make history depend on who published last.
- Storage is the `export_prices` table in the energy database, as schema migration 2, pruned with the energy
  rows. An interval's price is the time-weighted average of the slots that overlap it; an interval any part of
  which no slot covers has no price and no earnings.
- Phase 1 shows the price, the earnings and the price on the Energy chart only. No REST API, MQTT or Home
  Assistant exposure, and no charge control reading the price. The product line stays 1.4: no version bump,
  release or package push until the owner says so.
- **Provisional prices are deferred.** A per-slot flag letting a source replace an estimate after its slot
  ended (late-settling markets, spotovky.cz's 15:00 re-conversion) was left out on the owner's call; it would
  be a contract minor (an optional field older providers omit).

**Consequences.** Earnings are an estimate: `grid_export_kwh` is the grid meter's reading, and a meter that
misses a phase (the owner's misses L3) under-reads export by about a third; the page says so and does not
correct it. spotovky.cz re-converts today's CZK prices at 15:00 with the final ČNB rate, and slots that ended
before that keep the earlier rate (a small difference, accepted until Provisional exists). A new kind means a
new minor of the public SDK packages, shipped with the next Gleanvolt release.

---

## 2026-12-04 — The agent skills carry their own version, and are written to outlast a release

**Found.** `metadata.version` was the Gleanvolt release a skill had been checked against. When 1.4.0 came
out, that read as "re-create the skill for every patch". Yet the install commands already followed
`releases/latest` and looked the plugins' versions up when the skill runs, so a patch release changed
nothing the skill does. What actually made the skills stale was a change in how Gleanvolt installs and
sets up: the charger becoming a plugin (#445), the compose stack, the wizard losing its charger step.

**Decided.** `metadata.version` is the skill's own version, raised when the skill changes.
`metadata.gleanvolt-min` (a line, `"1.4"`) is the oldest Gleanvolt it works with; it replaces
`gleanvolt-checked-against`, and `check-skills.mjs` lints its form. The skills are written so that a
release doesn't stale them: commands take `latest`, versions appear only in examples, the setup file is
checked against `setup --print-schema` when the skill runs, and UI wording that changes often is a link
to the manual's page with a short summary.

**Consequences.** A Gleanvolt release no longer touches the skills. RELEASING lists what does: an install
path, the setup file or commands, the wizard's steps, a moved manual page. A skill that has gone stale
without one of those changing is not caught by any check; the manual's link check and the schema check
at run time are the only guards. The cost is a little less concreteness: an agent following a skill
reads the linked page for exact button names.

---

## 2026-12-03 — Charger availability in the Home Assistant integration is gated by the field, not the version (#513)

**Found.** The record below planned a version gate at 1.3.2 for charger availability. Two things were wrong
with that. First, the fields shipped in **1.3.1**: PR #448 (#441) is an ancestor of `v1.3.1` and not of
`v1.3.0`, and `v1.3.1`'s `StatusResponse` has all four. Second, a build from main reports the line's
`<major.minor>.0-dev` (`Directory.Build.props`, `publish-image.yml`) until the next release. The Pi runs such a
build, and it reports `1.3.0-dev` while serving the fields. A gate at 1.3.1 would hide the entities on the
very installation that has them.

**Decided.** `GleanvoltRuntime.has_charger_availability` checks whether the first `/status` (read before the
platforms are set up) contains `chargerState`. For releases it draws the same line as "1.3.1 or later". For a
dev build it follows what the build actually serves. The docs still state the requirement as a version
(1.3.1), because that is what an owner can check. The 1.3.0 settings gate stays a version check: `x.y.0-dev`
already passes it.

**Accepted.** Two kinds of gate in one integration. A new gate on a patch release should check the field, as
this one does. A gate on a minor version can stay a version check. As before, an upgrade adds the entities
only after a reload.

---

## 2026-12-03 — The Home Assistant integration gates a feature by Gleanvolt's version, not by a failing call (#394)

**Found.** The integration supports Gleanvolt 1.2.0 and later. The runtime settings (*Minimum battery SOC*,
*SOC resume margin*, *Min solar surplus*) exist only from 1.3.0 (#392). On 1.2, a `PUT /charging/settings`
answers 404, and the integration already reads a 404 as "the API is switched off". Creating the entities and
letting them fail would have shown three broken numbers, and the error would point at the wrong cause.

**Decided.** `GleanvoltRuntime.has_settings` compares the `version` from `/health` with 1.3.0, using the
version read at setup. Below it, the entities aren't created: they are absent, not unavailable. A reload reads
the version again, so updating Gleanvolt and reloading adds them. The panel leaves out any key the device
lacks, so its layout needs no version check of its own. Charger availability (#513, 1.3.2) gets the same kind
of gate.

**Accepted.** Updating Gleanvolt without reloading the integration doesn't add the entities until the next
reload or Home Assistant restart. A downgrade below 1.3 also needs a reload. Until then, the three numbers
fail with the controller's 404.

---

## 2026-12-03 — One setup guide per platform, shared steps written once; COMPOSE_PROFILES for plain compose

**Found.**
- Setting up 1.4 meant reading about six manual pages. Charger, car and weather are external plugins, and their
  install steps were repeated in platform tabs on each reference page. The Linux tabs on the charger and weather
  pages still said "Docker is simplest… or the zip", after the `.deb` plugins shipped.
- A Docker owner without the deploy scripts had no way to get the compose file, and the plugins' bind-mount
  folders come up root-owned. Tried on an offline docker:dind: the controller loops in `Restarting` with
  "Access to the path '/app/data/keys' is denied", and a plugin logs the same about `/data/keys`.
- `docker compose up -d --remove-orphans` doesn't remove a plugin whose profile was dropped. A service in an
  inactive profile isn't an orphan. `docker compose rm -sf <service>` does remove it.
- The NAS file (`docker-compose.nas.yml`) already fixes ownership with `gleanvolt-init`. Most NAS apps have no
  `.env`.

**Decided.**
- The four `installation/` pages (Linux and Raspberry Pi, Windows, Docker, NAS) became complete guides, from
  nothing to a first charge checked on the Overview. They keep their URLs. A guide has no platform tabs.
- The steps shared by all the guides are MDX partials in `docs/manual/src/partials/{en,cs}/`:
  - the password and the wizard;
  - the charger and car tables;
  - accepting a plugin;
  - the charger, car and weather setup;
  - the first charge and the next steps.

  Partials use relative links, which are valid because every guide sits at `<lang>/installation/<page>/`. The
  manual is served under `MANUAL_BASE`, and Astro doesn't rewrite root-relative markdown links.
- The reference pages (charger, car, weather) lost their install tabs and link to the guides.
- Plain compose:
  - The release attaches `docker-compose.yml`, and `.env.example` as `env.example`. `artifacts/*` and the
    checksum step skip dotfiles.
  - `.env.example` has a `COMPOSE_PROFILES=` line next to the deploy scripts' `GLEANVOLT_PLUGINS`. The scripts
    set their own profiles and ignore it.
  - Folder ownership is a `mkdir`/`chown 1654`/`chmod 700` step in the guide, not a root entrypoint in the
    images.
- The NAS guide keeps its own pasted file. Plugins are switched on by deleting their `profiles:` line, which
  works in every NAS app.
- `.env.example` no longer calls `GLEANVOLT_PROVIDER_TOKEN` required. Plugins pair by being accepted.

**Consequences accepted.**
- Four guides × two languages to keep in step. The partials carry most of the shared text.
- Plain compose doesn't enforce one charger plugin. Gleanvolt still accepts only the first, and says why it
  turns the second away.
- A misspelled profile starts nothing and gives no error. The guide says to check `docker compose ps`.
- The Docker guide's download links work from the first release that carries the two assets (1.4).

## 2026-12-03 — A taken web port is one line with the fix; the port never moves by itself (#509)

**Found.** With another program on port 8090, Kestrel's bind fails with an `IOException` wrapping
`AddressInUseException`. The .NET host logs it first, as "Hosting failed to start" with the whole stack
trace, under `Microsoft.Extensions.Hosting.Internal.Host` at Error. The `Microsoft: Warning` override doesn't
hide that, and `CannotStart` then logged the trace a second time. In a container both repeat on every
restart. Only the NAS page said what to change.

**Decided.**
- `WebPortInUse` recognises the failure by `AddressInUseException`, or a `SocketException` with
  `AddressAlreadyInUse`, anywhere in the inner exceptions.
- `CannotStart` logs one Fatal line instead of the trace. It names the port, the setting for the way Gleanvolt
  runs (`HostShutdown.CurrentSupervisor()`: the .deb's `Web__Port` in `/etc/gleanvolt/gleanvolt.env`, Docker's
  `WEB_PORT`, otherwise `--Web:Port=`), and the command that shows the program (`ss -ltnp` or `netstat -ano`).
- A Serilog filter drops the host's own event, but only when it comes from that category with an
  address-in-use exception. Every other start failure keeps its trace.
- The exit code stays 70, so systemd and Docker restart it as before.
- **Gleanvolt never picks another port by itself.** A port that moves breaks bookmarks, `gleanvolt.local:8090`
  and the plugins that look for 8090. The owner chooses.

**Consequences accepted.**
- The "Web UI enabled; listening on port …" line is still logged just before the failure. It is written before
  the bind, and the Fatal line right after it corrects it.
- `Urls` / `ASPNETCORE_URLS` need no handling of their own: `ListenAnyIP(Web:Port)` outranks them, so the web
  port has exactly one source. The plugin ports are #505.

## 2026-12-02 — Plugins log Microsoft at Warning, switched by a name without a dot (#503)

**Found.** On the second-Pi test of the 1.4 packages, about half of each plugin's journal was ASP.NET Core's
Information lines for its own page's requests: 164 of 341 lines for SolaX, 221 of 463 for Volkswagen. No plugin ships
an `appsettings.json`, so the shared host's defaults decided.

The plan was to raise `Microsoft.AspNetCore` alone to Warning. On that Pi (Debian 13, systemd 257), a unit given an
`EnvironmentFile` containing `Logging__LogLevel__Microsoft.AspNetCore=Information` ran without that variable, with no
warning, while a plain variable from the same file came through. An owner of a `.deb` plugin, whose settings are
`plugin.env`, could not have turned the requests back on.

**Decided.** `PluginWebHost.CreateBuilder` inserts the lowest configuration source with two defaults:
- `Logging:LogLevel:Microsoft` at Warning, as Gleanvolt's `appsettings.json` has it;
- `Logging:LogLevel:Microsoft.Hosting.Lifetime` at Information, because a plugin has no line of its own that says
  where its page listens, and Kestrel's "Now listening on" is it.

The owner's switch is `Logging__LogLevel__Microsoft=Information`, which has no dot. Any other source still wins.

**Accepted.** Other `Microsoft.*` Information lines go too, such as the data-protection key messages on the first
start. If one of them is ever needed, the same switch brings it back.

---

## 2026-12-02 — A single-file plugin runs from its install directory (#498)

**Found.** On a GitHub Windows runner, the SolaX plugin published single-file for win-x64 and started through a
symbolic link from another folder, as WinGet's `Links\` shim starts it, did not start at all:
`MapStaticAssets()` looked for `Gleanvolt.Plugin.Solax.staticwebassets.endpoints.json` in `C:\Links\`. On Windows,
`AppContext.BaseDirectory` and `Environment.ProcessPath` are the link's own path. Its `data` folder also went to the
current directory. Started directly from its own folder it worked. On Linux the same test passed, because the runtime
there resolves the link, so the bug shows only on Windows.

**Decided.** `PluginWebHost` does what Gleanvolt.Worker does for the same shim. For a single-file plugin it resolves the
link with `FileInfo.ResolveLinkTarget`, makes the real directory current before building the host, and maps static
assets from the manifest in that directory. Any other build (`dotnet run`, the image, the `.deb`) keeps the defaults.

**Consequences.** A winget-installed plugin keeps its settings in `data` beside the program, wherever it is started from.
This replaces the "directory it is started from" caveat of the record below. A plugin must be rebuilt on the SDK with
this fix before its `"winget"` flag is turned on. A relative `--DataDirectory` given to a single-file plugin is now
relative to the program's folder, not to the shell's.

---

## 2026-12-02 — Every plugin releases through one shared workflow, with a .deb and a winget package

**Found.** #445 (1.4) removes the built-in charger drivers. After it, someone who installed Gleanvolt from the `.deb`,
the manual's recommended Pi path, could only run the charger plugin from a zip started by hand, and nothing would restart
it after a reboot, so charge control would stop silently. Docker users were already covered by `GLEANVOLT_PLUGINS`.
GitHub's `releases/latest` in a repo holding several plugins is whichever was released last, so a naive one-line
install would install the wrong plugin.

**Decided.**
- **Approach B, a shared reusable workflow** in the public MIT repo `mpospisil/gleanvolt-plugin-release`, called as
  `@v1` by gleanvolt-chargers, gleanvolt-cars and gleanvolt-feeds. Not A (copy Gleanvolt's packaging into each repo):
  three near-identical copies drift apart. Not C (packaging as MSBuild targets in the SDK): it would build only the
  `.deb`, while publishing, attestations, the winget PR and hosting `install.sh` still need CI, so B is needed anyway,
  and a packaging fix would need an SDK release and a bump in every plugin.
- **One plugin per kind through `Provides`/`Conflicts`.** Every charger `.deb` declares `Provides` and `Conflicts`
  `gleanvolt-charger-plugin`, so apt replaces one charger plugin with another. The charger serves one Modbus client.
  Feeds declare neither, since several can run side by side.
- **`postinst` writes `page-url.env`, not the conffile.** The detected address (`<hostname>.local` with avahi, else the
  first non-loopback IPv4) goes to a file beside `plugin.env`, loaded before it, so `plugin.env` still wins. Editing
  the conffile in `postinst` would make dpkg ask about it on every upgrade.
- **An upgrade does not restart a plugin the owner stopped.** `postinst` starts the service on a first install only;
  on an upgrade it restarts it only if it was running.
- **The zip has a version-free folder and winget gets a single-file win-x64 exe.** The zip holds one folder named for
  the platform, so a pinned winget `NestedInstallerFiles` path survives a version bump. The exe is a single file
  because winget's `PortableCommandAlias` shim in `Links\` makes a split exe and dll apphost look for its dll in the
  wrong place, so the build must be single-file, as Gleanvolt's is.
- **`install.sh`** picks the newest non-prerelease release whose tag starts with `<name>-v` through the API, refuses
  while a Docker copy of a charger plugin runs, and takes `--repo owner/repo` for a third party's plugin.
- **The first `.deb` is proven on a clean second Raspberry Pi**, not the production one: Gleanvolt from a dry run's
  `1.4.0~dev` arm64 `.deb`, then the plugin by the one-liner, then pairing, the **Open** link from a phone, a reboot
  and `apt purge`. The production Pi stays on its Docker plugin.
- **Gleanvolt 1.4 waits for the four charger `.deb`s** and their `install.sh`. winget packages follow once #498 is
  fixed and their manual submissions are merged.

**Consequences accepted.**
- A fix to packaging is released as a new `v1.x` of the shared repo; a breaking input change is `v2`.
- gleanvolt-chargers, -cars and -feeds need the `RELEASE_TAG_TOKEN` and `WINGET_TOKEN` secrets before their first
  real release. Without the first, the workflow says in its summary that winget must be dispatched by hand.
- A plugin on Windows runs in a terminal and stops when the window closes, with its `data` folder in the directory it is
  started from. Keeping it beside the exe needs an SDK change, which is left for later.
- No Windows container image, no Windows service, no `.rpm`, no 32-bit ARM, and Gleanvolt itself stays off the shared
  workflow.
- 1.4 is held up by the plugin releases, and by the owner's decision to cut each only when asked.
- winget stays off for every plugin (`"winget": false` in each `plugins.json`) until the plugin SDK resolves WinGet's
  `Links\` shim for the content root and the data folder, as Gleanvolt.Worker does (#498). Single-file fixes only the
  dll; started through the shim from another folder, the page's static files are not found and settings land in the
  current folder. Until then the manual's Windows page falls back to the zip.
- Moving a Docker Gleanvolt's charger plugin to the `.deb` is manual: `install.sh` and the manual's Linux page tell the
  owner to remove it from `GLEANVOLT_PLUGINS` and clear `EV_CHARGER_HOST`, or the next deploy brings it back to fight
  the `.deb` over the port and the charger's single Modbus client. A guard in the deploy scripts is #499.
- The first `.deb` tags are `solax|huawei|goe|shelly-v1.4.0` (above the released 1.3.3, matching Gleanvolt 1.4),
  then `volkswagen-v1.0.2`, `skoda-v1.0.1`, `vwgroup-v1.0.1` and `openweather-v1.4.1`.

---

## 2026-11-29 — OpenWeather and the samples leave Gleanvolt for gleanvolt-feeds

**Found.** The OpenWeather plugin and the solar-forecast and tariff samples were the last plugins built in this
repository. OpenWeather was released with Gleanvolt from the same tag, so `IMAGE_TAG` pinned both and a weather fix needed
a Gleanvolt release. The charger and car plugins already ship from their own repositories, on their own tags.

**Decided.**
- **They move to `gleanvolt-feeds`** (`openweather/`, `solar-sample/`, `tariff-sample/`), released per plugin on tags
  like `openweather-v1.4.0`, each with its image and zips for win-x64, linux-x64 and linux-arm64. Gleanvolt's workflows
  no longer build them (#494), and `plugins/` is gone. The hub tests keep their own fixtures (a fake weather source and
  copies of the sample feeds) instead of referencing the plugins.
- **The image keeps its name**, `ghcr.io/mpospisil/gleanvolt-plugin-openweather`, and the same port (8096), `/data`,
  compose profile, provider id and key file, so an installation upgrades by pulling.
- **The version jumps to 1.4.0**, past the Gleanvolt versions the image was tagged with, so its tags keep rising and
  `latest` never steps back.
- **`OPENWEATHER_PLUGIN_TAG`** pins it in both compose files (unset is `latest`), as `SOLAX_PLUGIN_TAG` does for a
  charger plugin. `OPENWEATHER_BROWSER_URL` passes `Gleanvolt:BrowserUrl`, for when the plugin's own address can't tell
  it where Gleanvolt's login is.

**Consequences accepted.**
- A pinned `IMAGE_TAG` no longer pins the plugin: an installation that pinned both now follows the plugin's `latest`
  until it sets `OPENWEATHER_PLUGIN_TAG`. The plugin is held to Gleanvolt by the contract's major version instead.
- The manual's Windows and Linux steps download the zip from gleanvolt-feeds' releases, not Gleanvolt's.
- A change to the weather contract or `Gleanvolt.Feeds.Hosting` now needs an SDK release before the plugin can use it.
- No device code is touched, so there are no hardware findings in this change.

---

## 2026-11-29 — Feed plugins are a thin layer like cars, and a direct visit to a plugin page is redirected

**Found.** The weather, solar forecast and tariff plugins each set up their own web host, with their own page code, and
there was no shared layer for them as there is for cars (`Gleanvolt.Cars.Hosting`) and chargers. A plugin's page could
only be opened through Gleanvolt: a bookmark or the address typed in got `403`, and the owner had to go back to
Settings and follow the link for a ticket.

**Decided.**
- **Feeds are a thin layer on the shared plugin host**, like cars: the new MIT package `Gleanvolt.Feeds.Hosting`
  (namespace `Gleanvolt.Feeds`) has `FeedPluginHost` (one builder each for weather, solar forecast and tariff),
  `PluginFeed`, `FeedConnection`, `FeedFrame` and `FeedText`. It is packed and released with the other SDK packages.
- **A direct visit is redirected for a ticket.** A paired provider answers a `GET` or `HEAD` that accepts HTML, with no
  ticket, with `302` to Gleanvolt's `/external/<kind>/page`; Gleanvolt's web login returns the browser there with a
  ticket. The plugin has no password of its own.
- **A bad ticket is refused, never redirected.** A request that carries a ticket gets `403`, so a wrong address can't
  make the browser bounce between Gleanvolt and the plugin. An unpaired plugin shows its waiting view; a `POST`, script
  or image request still gets `403`.
- **The redirect address** is the Gleanvolt the plugin dials; a loopback endpoint becomes the host name the browser used
  plus Gleanvolt's port. `Gleanvolt:BrowserUrl` overrides it when the browser reaches Gleanvolt by another name
  (a container, a reverse proxy); only its scheme, host and port are used. A request with no `Host` is refused.
- **The ticket is taken out of the address** on a top-level navigation (`Sec-Fetch-Dest: document`, or none): the
  cookie is set and the browser is sent `302` to the same address without `gvticket`, so a later reload or bookmark
  carries no ticket that has run out. A frame keeps the ticket, since a cross-site frame over http can't keep the
  `Lax` cookie.
- **The feed plugins will live in a repository of their own**, `gleanvolt-feeds`, coming next, as for cars and chargers.

**Consequences accepted.**
- While Gleanvolt is down, a plugin page opens only on a still-valid 8-hour cookie; otherwise the redirect goes to a
  Gleanvolt that doesn't answer.
- Car and charger plugin pages can now be opened directly too, since the redirect is in the shared middleware.
- A host that serves two kinds keeps the first one's kind for the redirect.
- The redirect is by kind, and Gleanvolt serves one provider's page per kind. A paired plugin that isn't the attached
  one for its kind (a second car plugin, refused because another holds the kind) sends the browser to the other
  plugin's page; a paired but disconnected one to Gleanvolt's bare `404`. Documented in PROVIDERS.md; no guard.
- In Gleanvolt's frame, a reload after the cookie has run out is redirected too: the frame goes to Gleanvolt and comes
  back with a new ticket.
- No device code is touched, so there are no hardware findings in this change.

---

## 2026-11-28 — The car is a Settings tab, and a remembered car plugin is its feed

**Found.** The Car page had grown into a history of the feeds: a *What reads this car* choice, Ask the car, Running
and Feed sections, and a reading shown beside the plugin's own page. After #477 and #486 the choice was only
*A car plugin* or *Nothing*, which a plugin accepted under Settings → Plugins already says. The charger works that way:
the plugin Gleanvolt remembers is the charger.

**Decided.**
- **The car is Settings → Car** (`/settings/car`, second tab, after Installation) and leaves the top menu. `/car` and
  `/vehicle-portal` redirect to it.
- **A car plugin accepted under Settings → Plugins is remembered and is the car's feed**, as for the charger.
  To go back to kWh targets, stop the plugin, then press **Forget** on the Plugins tab; no restart is needed. A plugin
  that is still running reconnects and is remembered again. The tab keeps two sections: *The
  car* and *Battery level*, which shows one status line and the plugin's own page, or says no plugin is connected.
- **`Vehicle:External:Enabled` is ignored.** Ask the car, the Running and Feed sections, and the reading and Read now
  button on the plugin's page are gone; the plugin's page keeps its status, the Gleanvolt section and its own
  sign-in.
- **Home Assistant follows at restart:** the `car_feed` entity is published only while a car plugin is remembered.

**Consequences accepted.**
- An installation that had chosen *Nothing* while a car plugin was paired now gets that plugin as its feed.
- An old `Vehicle:External:Enabled` value, in either direction, has no effect.
- The Home Assistant entity appears or disappears only at the next restart, not when a plugin is accepted or forgotten.

---

## 2026-11-28 — The car's own MQTT topic is removed; the Car page offers a car plugin or nothing (#486)

**Found.** After #477 the Car page offered three choices, and the third, *A feed I publish myself*, was the car's
own MQTT topic (`Vehicle:Enabled`, `Ev:Vehicles:0:Telemetry:Topic`, the `Vehicle` broker settings). It's the
`VehicleMqttWorker`, the payload parser, and a *Vehicle telemetry* section on Settings → Integrations. A car plugin
can read anything Home Assistant can, and the reference Pi has had the topic off (`VEHICLE_ENABLED=false`) since the
Volkswagen plugin read the ID.4.

**Decided (with the owner).**
- **Removed:** the worker, the payload parser, the topic and broker keys, `EvInfo.TelemetryTopic`,
  `VehicleMqttDisplay`, the Integrations section and the `MqttConnection` component that only it used.
  `VehicleOptions` keeps `MaxAge` and `OnDemandOnly`.
- **Two choices, named for the question *What reads this car*:** **A car plugin** and **Nothing — targets in kWh**
  (Czech: *Plugin auta*, *Nic — cíle v kWh*). The section heading is *Battery level*, not *Manufacturer*.
- **An installation on the topic becomes charge-only.** `RetiredCarFeed` removes the topic and its switch from the
  overrides file (nothing can edit them there any more) with one warning, and `VEHICLE_ENABLED=true` in `.env` warns
  at every start. Compose still passes `VEHICLE_ENABLED`, and only that, so the warning can be given.
- **`Vehicle:Topic` is no longer a moved key** (its replacement is gone too); `Vehicle:BatteryCapacityKWh` and
  `Vehicle:ChargeEfficiency` still are.

**Consequences accepted.**
- An owner whose car arrived only over the topic loses the battery level until a car plugin reads it. The startup
  warning and the manual say so.
- A Home Assistant automation that published to the topic now publishes to nothing; it can be deleted.

---

## 2026-11-28 — The built-in car feeds are removed; a start moves an installation to its plugin once (#477)

**Found.** With the three car plugins shipped and the built-ins deprecated (#476), the built-ins were about a third of
the vehicle code: their clients, sign-ins, stores and options, the Car page's Account and Diagnostics, the editor's
secrets and cross-feed rules, and 26 test files. An installation that used one has its flag in `.env`
(`VW_WEBSITE_ENABLED`, `SKODA_ENABLED`, `VW_ENABLED`) or in the overrides file, and its password, session or key in
Gleanvolt's secret store. The Pi's `.env` has both `VW_WEBSITE_ENABLED` and `VW_ENABLED` on, and its Volkswagen plugin
is a hand-run container named `gleanvolt-volkswagen` on port 8095.

**Decided.**
- **Gone from Gleanvolt:** `Infrastructure/Vehicles/{VwWebsite,Skoda,VwGroup}`, `IVehicleAccountSignIn`,
  `IVehiclePortalReader` and their models, `VehicleAccount.razor`, `PortalDiagnostics.razor`, the built-in keys in
  `EvSettingKeys`, `VehicleFeed.{Volkswagen,Skoda,DataAct}`, the Car page's secrets, and the password configuration
  source (`VehicleAccountSecret`, now `SecretStoreLocation` with only the directory and the store).
- **The Car page offers *A plugin*, *A feed I publish myself* or *Another manufacturer — charge only*.** The owner's
  own MQTT topic stays a choice, as #477 says it stays: it is something the owner publishes, not a manufacturer feed.
- **The move happens once** (`RetiredCarFeed`, mirroring `WeatherSourceSelection`). A start that finds a built-in flag
  on and no `Vehicle:RetiredFeed` writes `Vehicle:External:Enabled`, `Vehicle:RetiredFeed` (the plugin's id) and
  `Vehicle:RetiredFeedNotice` to the overrides file, and warns. The composition root reads the same rule, so that
  first start already runs the plugin's feed. `Vehicle:RetiredFeed` is never removed, so an owner who later picks
  another feed is not moved back by a `.env` that still says so.
- **The notice stays until a car plugin connects** (`RetiredCarFeedWatcher` on the registry), across restarts.
- **The old flags are ignored with a warning at every start, not refused.** Compose keeps passing the three flags to
  the controller (and nothing else of the built-ins), because the move reads them and the deploy script runs the
  plugin from them. Passwords no longer reach the controller's environment.
- **The built-ins' secrets are deleted at every start that finds one**, whatever feed is chosen: `vehicle-account-password`,
  `vw-website-session`, `skoda-api-key`. Never handed to a plugin.
- **A setup document with any key of the three sections is refused,** naming the plugin.
- **The deploy script adds the plugin** for a flag on in `.env` or the overrides file when `GLEANVOLT_PLUGINS` names no
  car plugin, as #445 did for chargers. It skips it, saying so, while a container named `gleanvolt-<plugin>` that
  compose didn't start exists, so the Pi's hand-run plugin and the compose one never fight over port 8095.

**Consequences accepted.**
- An owner of a built-in loses car readings from the upgrade until the plugin runs and has the password again. The
  notice, the log, the deploy script and the manual all say so.
- `Vehicle:OnDemandOnly` changes nothing now: no remaining feed is polled. It stays for a polled feed later.
- `vehicleSource.source` in `GET /status` is only ever `external`; listed under the API's breaking changes.
- This must merge after the release that carries #476 is cut, so the deprecation ships on its own first.

---

## 2026-11-28 — The car plugins ship with compose; the built-in feeds are deprecated, not switched (#476)

**Found.** The three car plugins were released from gleanvolt-cars (volkswagen, skoda and vwgroup, 1.0.0), and the
Volkswagen plugin was verified on the reference Pi against the ID.4: it kept the old volume's sign-in and read the car
at once. An installation on a built-in feed has its VIN, username, brand and client id in `.env`, or only in the
overrides file when they were saved on the Car page. The Volkswagen plugin read none of them from configuration.

**Decided.**
- **Compose ships the plugins** as it ships the charger plugins: `gleanvolt-plugin-{volkswagen,skoda,vwgroup}` under
  profiles of the same names, on their own `*_PLUGIN_TAG`. At most one car plugin runs; the deploy scripts refuse two.
- **Compose carries the non-secret settings,** from the built-ins' own env names (`VW_WEBSITE_USERNAME`/`_VIN`,
  `SKODA_VIN`, `VW_USERNAME`, `VW_BRAND`, `VW_CLIENT_ID`, `VW_VIN`), into the plugin's settings. A value saved on the
  plugin's page wins. Passwords and the Škoda key never carry over.
- **The Volkswagen plugin learns `Volkswagen:Username` and `Volkswagen:Vin`** (gleanvolt-cars #3, to be released as 1.0.1).
  It uses them until an account is saved on its page.
- **A value only in the overrides file can't reach a plugin,** so the Car page lists the carried values with the
  deprecation notice, for the owner to copy.
- **Feed selection is unchanged.** The built-ins are labelled "(deprecated)", the notice names the plugin and links
  the manual, and the vehicle worker warns once at startup. Nothing switches an installation to "A plugin" in this
  release; the removal release does that.

**Consequences accepted.**
- An owner moving early has two feeds configured until they choose "A plugin". The built-in's account stays as a way
  back until the removal release.
- The Pi's hand-run Volkswagen container and the compose `volkswagen` profile both want port 8095. The deploy README
  says to stop the hand-run one first; the removal step replaces it.

---

## 2026-11-28 — The car plugins get a repository of their own, gleanvolt-cars (#474)

**Found.** With the car layer released as a preview (#473), nothing kept the Volkswagen plugin and the vehicle sample
here but that they were here. Gleanvolt's own tests used the sample's car, and the manual's screenshot used the
Volkswagen plugin's page.

**Decided.**
- **One public MIT repository for every car plugin, `gleanvolt-cars`,** laid out as gleanvolt-chargers. Each car has
  its own folder, solution, image, zips and tag (`volkswagen-v1.0.0`). The sample is not released.
- **The Volkswagen plugin keeps its identity across the move:** provider id `volkswagen`, section `Volkswagen`, port
  8095, and the files `account.json` and `session.json`. A data directory from before stays signed in.
- **It keeps the built-in's lockout rule on the car layer:** `OnFetchFailed` blocks for a sign-in instead of
  reporting `unreachable`, because a retry on a clock is how a VW ID gets a stream of emailed codes.
- **Gleanvolt's tests and the manual no longer depend on any car plugin.** The hub tests use a stand-in car. The
  manual's plugin-page picture is the car layer's shared page, with the Volkswagen plugin's sign-in drawn in its
  shape.

**Consequences accepted.**
- The manual's picture of a car plugin's page is a stand-in, and can drift from the Volkswagen plugin's real page.
- The new repository's CI needs an SDK preview on nuget.org, which the owner uploads by hand.
- A car plugin fix there no longer runs in this repository's CI.

---

## 2026-11-28 — A car plugin implements one read; the gate, the clock and the page are the car layer's (#473)

**Found.** Gleanvolt's own car feeds and the Volkswagen plugin each carry the same machinery around one request to the
car's maker: a gate so two reasons to read don't make two requests, a minimum time between requests, a stop while the
owner has to sign in, a clock that is faster while Gleanvolt charges, and the status Gleanvolt shows. With every car
feed moving to `gleanvolt-cars` (#478), each plugin would carry its own copy.

**Decided.**
- **`Gleanvolt.Cars.Hosting` (MIT, released with the SDK), on the shared plugin host (#472).** A plugin extends
  `PluginCar` with `FetchAsync`, and gets the gate (every read through it, so concurrent callers share one request),
  `MinimumTimeBetweenReads`, `Block`/`Resume`, `unreachable` on a failure, the clock (`CarPoller`), the page
  (`CarFrame`) and the status reporter.
- **The clock reads once at start,** so the page shows the car before the owner accepts the plugin; the SDK's publish
  on the welcome then falls inside the minimum and asks the maker nothing. The intervals are those Gleanvolt's own
  feeds used: 5 minutes while a session is open or the car charges, 15 otherwise, 30 seconds apart at least.
- **A block wins over what a read in flight brings back,** and over the exception that may follow it, so a car never
  waits for the owner while it says it is fine.
- **No recording for testers,** unlike the charger layer: a car's service is a cloud account, and a recording would
  hold the VIN and the owner's details. It can come later with a redaction rule.
- **The test hub checks readings as Gleanvolt does,** by a copy of the validator's rules (the testing package is MIT
  and can't reference Core) that a test holds to the original, so a plugin that passes there passes Gleanvolt.

**Consequences accepted.**
- Every SDK release pushes seven MIT packages to nuget.org.
- A change to `VehicleReadingValidator` has to be copied into `VehicleReadingRules`, or the parity test fails.
- A plugin whose maker gives nothing new returns null, and the last reading and status stay as they were: a feed that
  silently stops answering looks healthy until Gleanvolt's own age checks notice.

---

## 2026-11-28 — One host for every plugin kind; the charger package is its charger layer (#472)

**Found.** Car plugins are moving to a repository of their own, like the chargers (#478). Everything that makes a
charger plugin pleasant to run (it starts before Gleanvolt, finds it, waits to be accepted, frames its page for the
Gleanvolt that paired it) lived in `Gleanvolt.Chargers.Hosting`, behind a builder that takes a charger type. The other
plugins each set themselves up by hand, with Gleanvolt fixed at `localhost:8090` and the frame policy fixed at
startup.

**Decided.**
- **One shared host, `Gleanvolt.Plugins.Hosting` (MIT, released with the SDK), and a thin layer per kind.** The
  kind's layer hands `PluginWebHost.CreateBuilder` a callback that registers its provider, and adds its own base class,
  page and endpoints. Rejected: a car copy of the charger host (two copies drift, weather would make a third), and no
  shared host at all (every new car repeats today's gaps).
- **The charger package keeps every public name, so charger plugins only bump the SDK version.** It puts
  `Gleanvolt.Plugins` in scope through a packed `build`/`buildTransitive` `.targets` file (not `.props`, which the Razor SDK
  generates for a package with static web assets); `PluginSettings.Address` is a
  C# 14 extension property; `PluginInfo.DefaultDevicePort` is optional, and the charger layer refuses a charger plugin without it at start; `SharedText`'s moved entries are aliases.
- **The stylesheet is the shared host's,** at `_content/Gleanvolt.Plugins.Hosting/app.css`.

**Consequences accepted.**
- Every SDK release now pushes one more package to nuget.org (six MIT packages).
- The global using reaches every plugin on the package, so a plugin that declares a type of its own named like one in
  `Gleanvolt.Plugins` (`Words`, `PluginInfo`) now sees an ambiguity. None of the four charger plugins does.
- A plugin page that linked the old stylesheet path by hand breaks; none of the four charger plugins did.

---

## 2026-11-28 — Owners see "plugin"; pairing is the only path the owner docs describe (#470)

**Found.** Since 1.4 the charger is always a plugin and the wizard ends without one, so a new owner's first
Gleanvolt cannot charge, and the only clue was "No charger plugin is connected." The UI called the same thing
"External providers" and "provider token" while the manual and the plugins said "plugin". After pairing (#464) the
owner docs, the deploy script and the OpenWeather plugin still required a token copied by hand: the deploy refused to
start a plugin without `GLEANVOLT_PROVIDER_TOKEN`, and the repo's own plugins threw at start without one, so they
could not pair at all.

**Decided.**
- **One word for owners: plugin.** The Settings tab, headings, bands, messages and the "External" choices (now
  "A plugin") say plugin. "Provider" stays the developer's word: config keys, `/settings/providers`, API routes,
  contracts, the SDK and `PROVIDERS.md` keep it.
- **A warning, a tip and a link.** A warning says what is wrong, an (i) beside it says what that means, and the link
  at the end of the tip says how to fix it (`PluginHelp`). The charger's reason picks the target: no plugin → the
  manual's charger page (and the link shown beside the warning too: the first-run state), refused → a page of its
  own, a plugin that can't reach the charger → the plugin's page on Settings. Install steps stay in the manual.
- **Links go to whole pages, never anchors**, because Starlight builds anchors from heading text and the Czech
  anchors differ. A test checks every linked page exists in each manual language.
- **Pairing is the path; the token by hand is an aside.** The deploy script only notes a missing token, and every
  plugin in this repo starts without one.

**Consequences.** A `<details>` (the InfoTip) must not sit inside a `<p>`: the HTML parser moves it out on prerender,
so the help is a block beside the warning. The charger plugins in gleanvolt-chargers say "Settings → External
providers" until they are next released against an SDK with the new wording; their READMEs change when this
Gleanvolt release is out, so they never name a tab the owner's Gleanvolt doesn't have yet.

---

## 2026-11-27 — Shutdown work runs on its own deadline; the host's shutdown token is not a budget

**Found.** The host hands every hosted service's `StopAsync` one shared token, cancelled `ShutdownTimeout` (30 s)
after the stop began. That makes it a deadline for the whole shutdown, not for one step: anything that holds the stop
up before a step is reached spends it. In a field test a web UI restart held Kestrel's drain for the full 30 s (an
open WebSocket nothing closed), so the charger pause, the energy interval write and the charging session close were
each handed a token that had already run out, and none of them ran. The charger pause was linked to that token on
purpose, on the reasoning that "the host's own deadline still wins if it is the shorter". After a stall that reasoning
left a charging car under a setpoint nobody was driving any more.

Separately, `IHostApplicationLifetime.StopApplication()` looks like a non-blocking signal but runs every
ApplicationStopping callback on the calling thread, and SignalR's waits up to 5 s for its connections to close.

**Decided.**
- **Each shutdown step bounds itself.** A `StopAsync` step that must happen (pause the charger, write the part-finished
  interval, close the open session) uses a `CancellationTokenSource` of its own, sized to that step, and does not take
  or link the host's token. The sum of those bounds, not the host's token, is what keeps a stop inside the container's
  `stop_grace_period` and the unit's `TimeoutStopSec` (60 s). Today: pause 10 s, energy write 5 s, session close 20 s.
- **Nothing new gets in once stopping.** `UseGleanvoltShutdownGate()` is the first middleware and answers every request
  503 once ApplicationStopping has fired, so a reconnecting client cannot open a connection Kestrel then waits out. It
  answers 503, never 401: a provider plugin forgets its pairing on 401.
- **The stop is requested off the caller's thread.** `HostShutdown` calls `StopApplication()` on the thread pool,
  because its callers (a Blazor circuit, the MQTT client's callback) are often what the stopping callbacks wait for.

**Consequences accepted.**
- A new shutdown step has to choose its own bound and keep the total inside 60 s. Adding up the bounds is now a review
  question, where before the host's token appeared to answer it.
- After a stall, a step still runs although the host's 30 s are gone. That is the point of the decision, but a slow
  step now lengthens the stop instead of being skipped.
- During the drain every page, API call and provider gets a bare 503 with no body. A browser shows Blazor's reconnect
  prompt or the restart page's "Restarting…" line, as before.

---

## 2026-11-25 — The charger's address, port and search belong to the plugin, not the SDK (#459, #461)

**Found.** The SDK's `PluginFrame` gave every charger plugin the same address section: one box, with the port only
as an unexplained `host:port`, so the owner was never told which port was used. It also gave every plugin the same
search: a scan of the LAN on one port, with the plugin only answering whether each address was its charger. All four
plugins had the port gap. The search fitted only chargers found by an open port, and Shelly had none.

**Decided.** The address and the port are the charger's, and only the plugin knows how its charger is found. The
frame renders neither section any more. `AddressSection`, `SearchSection` and `IChargerSearch` left the SDK. Each
plugin puts its own address section (Address and Port fields, the unit id on Modbus) and its own search in the
frame's `Settings`. `PluginSettings`, `DeviceAddress`, `LanScan` and the shared texts stay as helpers. The saved
setting keeps its `host:port` form, so saved addresses and `<Section>:Host` go on working.

**Accepted.** It is a breaking change to the SDK's API: a plugin built on 1.3.2 that passes `Check` to the frame or
registers an `IChargerSearch` does not build on the next SDK. The four plugins in gleanvolt-chargers move with it.
Their address and search sections are near-identical copies, one per plugin, so they can differ where a charger
needs it (no search on Shelly; mDNS later).

## 2026-11-24 — The built-in charger drivers are removed; the charger is always a plugin's (#445)

**Found.** After #444 every built-in charger driver had a plugin in gleanvolt-chargers, and the Pi already ran its
SolaX charger through one. What kept the drivers alive was the overlay (`ExternalCharger:UsePlugin`) that stopped
them and the plugin from both opening a charger that serves one Modbus client. That safety depended on a deploy
setting being right, and every charger fix still had to be made twice.

**Decided.**
- **No charger code in Gleanvolt.** Gone: `Gleanvolt.Devices.GoE`, the SCharger driver and its register map, the
  SolaX charger driver, its register map and use-modes, `IEvChargerDriverFactory` with `EvChargerConnection` and
  `EvChargerTransport`, `ChargerDrivers`, the charger HTTP client, the HTTP dump, the charger's register snapshot
  (#350) and the charger rules in discovery (SolaX charger serials, the SCharger's phase voltages, go-e's API).
  `IEvChargerDriver` stays as the control path's seam, with one implementation, `ExternalChargerDriver`.
- **Gleanvolt opens no connection to the charger.** No keyed Modbus or HTTP client for it, in any mode. The charger
  hub is always on. A test asserts the container has no charger client.
- **`Pv:Chargers` is ignored with a warning, not refused.** Unlike a retired key, it can't run the controller
  against the wrong device any more, and an upgraded `.env` still has `EV_CHARGER_HOST`, which the plugin's container
  reads. The warning names the plugin that replaced the driver it chose (`ChargerPlugins.Replacing(driver, host)`:
  an empty driver with a host was SolaX). A charger saved on Settings in 1.3 is dropped from `pv-system.json` by the
  next save of Settings → Installation, since nothing else can remove it.
- **The upgrade is the deploy script's.** With `EV_CHARGER_HOST` set and no charger plugin in `GLEANVOLT_PLUGINS`, it
  runs the plugin for `PV_CHARGER_DRIVER` (`solax` when unset) and says so. `ExternalCharger:UsePlugin` and
  `GLEANVOLT_CHARGER_PLUGIN` are gone.
- **Startup no longer checks `ChargeControl`'s limits;** the hub does at the plugin's hello (#440), by the same
  `PvSystemRules.CheckChargeLimits`, which now takes a name and capabilities instead of a driver description.
- **The site API drops `chargers` and `chargerDriver`,** and `PvSystemInfo` its `Chargers`. Discovery's roles keep
  `PvDeviceRole` with only `Inverter`, so a result still says what it found.

**Consequences accepted.**
- A breaking release: the API's site response, the `Gleanvolt.Devices.Abstractions` package (no factory, no
  connection types, no `ProbeAsync`) and the end of the `Gleanvolt.Devices.GoE` package.
- The wizard's search no longer tells a charger from an unknown device. A charger shows as *not an inverter
  Gleanvolt knows*, which still stops it being picked as the inverter; each plugin has its own search.
- An installation run by hand that set none of this up has no charger until a plugin connects, and no mode starts
  until then (#441). The warning at startup says which plugin to start.
- Settings → Installation's "Test connection" probes only the inverter.

---

## 2026-11-24 — In charge-control dry run, no mode holds the battery

**Found.** On the Pi, a dry-run FastNoBattery charge armed the battery discharge hold, because the hold has its
own dry-run setting and that one was off. The charger was never started, so for half an hour the house drew about
3.2 kW from the grid while the car charged nothing.

**Decided.** The modes' holds exist for the car's draw: FastNoBattery's for the whole charge, and Targeted's and
Solar + grid's for a grid block or a bridge. In charge-control dry run there is no draw, so none of them arm. The
owner's hold switch is not a mode's hold, and keeps working. `BatteryHold:DryRun` keeps its meaning: decide and
log, but don't write to the inverter.

**Consequences accepted.** A dry run of a charge no longer exercises the hold on the inverter. Testing the hold
before going live means switching it on by hand, which shows on the battery's power the same way.

---

## 2026-11-23 — The built-in charger drivers are deprecated, and the charger plugins ship (#444)

**Found.** Every built-in charger driver now has a plugin in gleanvolt-chargers (#443). Owners need a way to move
that doesn't depend on getting the order of two changes right. A Pi running a SolaX charger has its address in `.env`
(`EV_CHARGER_HOST`), perhaps a brand saved on Settings, and a charger that serves one Modbus client. If the built-in
driver and the plugin both opened it, the charger would drop one of them, unpredictably.

**Decided.**
- **The built-in drivers keep working in 1.3,** and every start logs which plugin replaces the one in use. Settings
  says so beside the charger's brand, with a link. Removal is #445, in 1.4.
- **The charger plugins ship,** restating #426's rule (only a plugin that replaces or stands in for a built-in ships):
  these replace the built-in drivers. They are released from gleanvolt-chargers on their own tags, not with
  Gleanvolt's: a charger fix needs no Gleanvolt release, so their image tags are `<NAME>_PLUGIN_TAG`, not `IMAGE_TAG`.
- **The switch is one setting, `ExternalCharger:UsePlugin`,** applied as an overlay on `Pv:Chargers:0:Driver` before
  the installation is resolved: at startup, in setup's evaluation and in the partial view. It wins over the
  environment and over the overrides file. The deploy scripts set it (`GLEANVOLT_CHARGER_PLUGIN`) exactly when
  GLEANVOLT_PLUGINS names a charger plugin, and refuse two. Moving is therefore one line in `.env`, and moving back is
  taking it off.
- **The charger's address travels:** each charger plugin's container gets `EV_CHARGER_HOST` as `<Section>:Host`. One
  saved on the plugin's page wins.

**Consequences accepted.**
- Run by hand without the scripts, with the profile but without `GLEANVOLT_CHARGER_PLUGIN=true`, the controller keeps
  its built-in driver. That is still safe: the charger hub is then off, so Gleanvolt refuses the plugin, and a plugin
  reads its charger only when Gleanvolt asks.
- A charger address saved on Settings (in the overrides file) doesn't reach the plugin; the owner enters it on the
  plugin's page.
- The images exist only after each plugin's first release; until then a deploy with a charger plugin fails at the
  pull.

---

## 2026-11-23 — The charger plugins get a repository of their own, gleanvolt-chargers (#443)

**Found.** With the SDK on nuget.org (#439), contract 1.1 (#440), availability (#441) and setup without a charger (#442),
nothing kept the charger drivers in this repository except that they were here. Every charger fix meant a Gleanvolt
release. The one charger plugin, the Shelly TopAC, lived in `plugins/` and doubled as the test plugin for the charger hub.

**Decided.**
- **One repository for every charger plugin, `gleanvolt-chargers`, MIT,** on the SDK from nuget.org (pinned to
  `GleanvoltSdkVersion`, 1.3.1, the first with contract 1.1). Each plugin has its own image
  (`ghcr.io/<owner>/gleanvolt-plugin-<name>`, amd64 + arm64), its own self-contained zips (win-x64, linux-x64,
  linux-arm64), and its own tag (`solax-v1.0.0`). A charger fix ships without a Gleanvolt release, and one plugin's
  release ships nothing of the others.
- **The shared plugin host is a package, `Gleanvolt.Chargers.Hosting`, MIT, released with the SDK from this
  repository** (the owner's choice over publishing it from gleanvolt-chargers, which would need a second Trusted
  Publishing policy). Anyone can write a charger plugin in a repository of their own, on nuget.org alone. It holds the
  host and its guarded page, the charger base and its status, the page frame, the setting store, the Modbus device, the
  LAN search and the recording for testers; a plugin keeps only its device. `Gleanvolt.Providers.Testing` gains
  `PluginHarness` and `FakeModbusServer`, so such a plugin is tested without Gleanvolt too. A change to the host ships
  with a Gleanvolt release.
- **A solution per charger in gleanvolt-chargers:** each charger is a folder with its own `.slnx`, its plugin, its test
  project and its README, referencing only the packages. It is laid out as a plugin in its own repository would be,
  and can be lifted out into one unchanged.
- **The ports keep what the drivers learnt, register for register.** SolaX reports "allowed" only for Fast and never
  decides from a junk use-mode; Gleanvolt goes on judging the owner's intent over time. Huawei converts at the
  welcome's phases and voltage and reports Unknown without power. go-e pauses with the force state.
- **The register snapshot (#350) becomes each plugin's recording for testers:** every exchange, as sent and received,
  for 15 minutes, downloaded from the page, never with a password.
- **Shelly moved,** with two of #437's open items: the charger's password (Shelly's digest) and the recording.
  Hardware verification stays open. `ExternalChargerTests` here now uses a fake plugin charger; the Shelly-specific
  tests went with the plugin.

**Consequences accepted.**
- The new repository's CI restores the SDK from nuget.org, so it is red until Gleanvolt 1.3.1 is released. Until
  then, a developer packs the SDK into `artifacts/feed/`.
- The built-in drivers stay until #444 deprecates them and #445 removes them. Until then a fix to one is made twice.
- Discovery here still finds chargers for the built-in drivers; each plugin has its own search.

---

## 2026-11-23 — The wizard sets up only Gleanvolt: Inverter → Site → Finish, and no charger means the plugin's (#442)

**Found.** The wizard had six steps: Devices (inverter and charger), Site, Forecast, Car, Extras and Finish.
`PvSystemRules` required a charger, so a fresh install couldn't start without one. With every charger becoming a
plugin with its own setup (#438), Gleanvolt has nothing to ask about the charger. The plugin connects whenever
it is started, and #441 already handles a charger that isn't there. Forecast, Car and Extras were Settings
forms repeated in the wizard.

**Decided.**
- **The wizard is Inverter → Site → Finish.** Inverter is the old Devices step without the charger. The search
  still lists a charger it finds, so the two can be told apart, but offers only **Use as inverter**. Forecast,
  Car and Extras leave the wizard. Finish lists them as optional, each linking to its Settings section or the
  Car page.
- **No charger configured is the charger behind a plugin.** No `Pv:Chargers` entry, or one with neither a
  driver nor a host, resolves to the `external` driver. An empty driver *with* a host is still SolaX, so every
  existing installation (the Pi's included) keeps its charger unchanged. A built-in driver chosen explicitly
  without a host is still an error. `PvSystemRules.ChargerDriverId(driver, host)` is the one rule, used by the
  resolver, the Settings form and the editor's probe.
- **`SetupArea.Charger` is gone,** and so is the `Config.PvNoCharger` problem. A built-in charger configured
  wrong, or limits it can't meet, is a `Configuration` problem, fixed on Settings.
- **Finish says how to add a charger:** a plugin with its own page, the provider token (or **Make the token**),
  and a link to a new manual page, *Your charger*. No per-platform commands and no catalog in Gleanvolt.
- **`gleanvolt setup` asks only for the inverter and the site.** A setup file with `Pv:Chargers:…` keys is
  refused with a message saying why, not as an unknown key. `--print-schema` no longer lists them.
- **Settings → Installation keeps its Charger section** for the built-in drivers until they are removed
  (#444, #445). A fresh install shows **External plugin** there.

**Consequences accepted.**
- A fresh install starts with the charger hub on and no plugin: the charger is `NoPlugin`, and no mode starts
  until one connects (#441).
- Old wizard addresses (`/wizard/devices`, `/solcast`, `/car`, `/extras`) land on Inverter or Finish.
- The shipped `appsettings.json` and compose file still carry a charger entry with the model
  "SolaX X1/X3-HAC" and no host. It resolves to the plugin; the model is only a label.

---

## 2026-11-23 — The charger's availability: a running mode is suspended, not cancelled, and nothing starts without the charger (#441)

**Found.** With every charger behind a plugin (#438) and the charger out of setup (#442), Gleanvolt can run with
no plugin connected, a refused one, or a plugin that reports an error. Until now a charger that couldn't be read
was only a poll that reads Unknown and makes no decision. That was right for the SolaX link's dropouts (about 45 a
day, mostly a poll or two), but wrong for an outage lasting hours. A running mode kept the battery hold armed
for a car Gleanvolt couldn't control, and a mode could be started onto nothing.

**Decided.**
- **One availability, in one place:** `IChargerAvailability` (Core), implemented by `ChargerAvailabilityMonitor`
  and fed by every poll. Four states, the ones Home Assistant shows: `Available`, `NoPlugin`, `NeedsOwner`
  (refused, or the plugin asks for its owner) and `Error` (unreadable, or the plugin reports a problem). Each
  comes with a reason in English and as a phrase. The control loop, the start action, the web UI, the API and
  Home Assistant all read it.
- **The read error travels in `EnergyState.EvChargerReadError`**, so an unreadable charger is told apart from
  Huawei's legitimate `Unknown` status.
- **A grace period, `ChargeControl:ChargerUnavailableAfter` (2 minutes),** applied once, in the monitor. A
  shorter outage reads as available, so the dropouts behave as before. The outage's start is kept through a
  change of reason.
- **Suspend, not cancel.** The mode stays selected and the cycle is skipped (state `Suspended`). The hold is
  reconciled as for `Off`, which releases every hold a mode armed, and the coordinator releases its claim. When
  the charger is back, the mode is started through `IChargeActions.StartAsync`, the path the restart resume
  (#413) and a button use, so the charger is allowed again, the restart wait applies and the mode's first cycle
  re-arms its hold. Off while suspended ends it. The mode file keeps the mode, so a restart while suspended
  resumes too, and the restart resume waits for the charger instead of using up its ten minutes.
- **Starting is refused at the one way in, `ChargeActions.StartAsync`.** `ChargeActionResult.ChargerUnavailable`
  marks it, the API answers `409`, the web UI disables the start buttons with the reason, and Home Assistant's
  start buttons get a second availability condition on the state payload (`charger_available`).
- **This applies to every charger driver, built-in ones included**: an unreadable SolaX for 2 minutes suspends
  the mode too. That is the point of the grace period, and the built-ins are leaving anyway (#444).

**Consequences accepted.**
- While suspended, the charger follows its own settings, and many start a car at full current on plug-in.
  Gleanvolt says the charging is unmanaged; it can't stop what it can't reach.
- The plans keep metering while suspended (a targeted request's delivered energy counts what the charger
  delivered unmanaged), so a resumed target doesn't promise again what the car already has.
- The **Charger** entity isn't in the Home Assistant integration yet; the API carries what it needs.
- The Targeted tab's **Cancel** shares the start buttons' disabled state while the charger is unavailable; the
  header's **Off** still stops it.

---

## 2026-11-23 — Charger contract 1.1: the charger's capabilities in the hello, the limits checked there, and the first plugin remembered (#440)

**Found.** `ExternalChargerDriver` took every plugin's charger to be 6 to 32 A on three phases, which is wrong
for a single-phase charger such as Huawei's 7KS. `ChargeControl`'s limits were checked at startup against a
driver list compiled into Gleanvolt, and once every charger is a plugin (#438) that list says nothing about the
charger. Any plugin with the token could also take over the charger hub whenever the remembered one was not
connected, a sample started by mistake included, and this kind writes to a device.

**Decided.**
- **The hello carries the charger's capabilities** in a typed `charger` field (`ChargerCapabilities`:
  `minCurrentAmps`, `maxCurrentAmps`, `phases`, `pauseCurrentAmps`, `canSwitchPhases`), not in the hello's
  `capabilities`, which is already the list of feature names every kind shares. A 1.0 plugin that sends none is
  taken as `ChargerCapabilities.Default`, the old 6 to 32 A on three phases. Charger contract 1.1.
- **The SDK asks `IChargerSource.Capabilities`**, a required member, at every hello, rather than an option set
  once at registration (as the issue proposed). A plugin learns its model on its own page (#442/#443), so what it
  can do may only be known after it started, and the next reconnect sends the new answer.
- **The limits are checked at the hello**, by `PvSystemRules.CheckChargeLimits`, the rule the built-in drivers
  are checked by at startup. A mismatch is refused with the new code **`limits`**, and the reason names the
  setting. Startup no longer checks a plugin's charger. `ChargerLimitsRules` in the contracts gives the same
  English for a plugin's tests, and a test keeps the two in step.
- **The first plugin is remembered** as `ExternalCharger:PluginId` in the overrides file. Any other id is
  refused with `another-provider`, connected or not, until the owner presses **Forget** on Settings → External
  providers. Forget also closes the remembered plugin's session, so the next hello wins. The mechanism is in
  `Gleanvolt.Providers.Server` for any kind (`ProviderKind.RemembersProvider`, `IRememberedProviders`), and
  only the charger turns it on.
- **The last refused hello is kept** in each kind's status (`LastRefusal`, with phrases) and shown on Settings
  and in the API. Otherwise a `limits` refusal would only be in the plugin's log.

**Consequences accepted.**
- A Shelly TopAC under the default `ChargeControl:MaxChargingCurrentAmps` of 20 A is now refused: the TopAC
  says 16 A. The owner lowers the setting on the Car page and restarts. This is the check working, and the
  plugin's README says so.
- A refused plugin retries after the SDK's `RefusedRetryDelay` (5 minutes), so a plugin started after Forget,
  or after the limits are fixed, can take up to 5 minutes to get in.
- `ExternalCharger__PluginId` set in the environment pins a plugin, and Forget then lasts only until the next
  start, because the environment is read again then.
- `canSwitchPhases` and `pauseCurrentAmps` are carried and checked but not acted on yet: nothing in Gleanvolt
  switches phases, and a pause is still 0 A.

---

## 2026-11-23 — The plugin SDK on nuget.org, with a test hub and the Modbus client, all MIT (#439)

**Found.** Charger plugins are to live in a repository of their own (#438), and every charger, the SolaX and
Huawei ones included, is to become one. Three things stood in the way. The SDK was only attached to the
release (`release.yml`: "there is deliberately no package feed"), so another repository had nothing to
restore. The Modbus client every Modbus driver needs, with the teardown of 2026-07-29 and the late-reply fix
of #433, was in `Gleanvolt.Infrastructure`, under this repository's licence. And a plugin could only be tested
end to end against Gleanvolt's own hub, as `ExternalChargerTests` does here.

**Decided.**
- **nuget.org, for the MIT packages only:** `Gleanvolt.Providers.Contracts`, `.Client`, `.Testing` and
  `Gleanvolt.Modbus`. `release.yml` pushes them, with their symbol packages, after the release is created,
  with `--skip-duplicate`, by **Trusted Publishing**: a policy on nuget.org for this repository and
  `release.yml`, and `NuGet/login` trading the job's OIDC token for a key that lives one hour. No API key is
  stored; nuget.org discourages them for CI. Without the `NUGET_USER` variable nothing is pushed. Every other
  package stays on the release and goes to no feed.
- **`Gleanvolt.Modbus`, MIT:** `IModbusClient`, `ModbusDeviceException` and `ModbusTcpClient` move there
  unchanged in behaviour, in namespace `Gleanvolt.Modbus`. The client takes a `ModbusEndpoint` (host, port,
  unit id, request spacing, reconnect backoff) instead of Core's `DeviceConfig`, which gains `ToEndpoint()`.
  Gleanvolt's own drivers use it, so there is one copy. `ReadOnlyModbusClient` stays in Infrastructure: dry
  run is Gleanvolt's guarantee, not a plugin's.
- **`Gleanvolt.Providers.Testing`, MIT:** `ChargerTestHub`, a real SignalR charger hub on a loopback port.
  The plugin connects with the ordinary SDK, so the test covers the wire as Gleanvolt sees it. It checks the
  hello as Gleanvolt does and every reading by the contract's rules. It does not imitate Gleanvolt's
  safeguards (threshold, clamp, dry run), which a plugin never sees.
- **The reading rules move into the contracts** as `ChargerReadingRules`: the limits and an English check.
  `ChargerReadingValidator` keeps its translated phrases but takes the limits from there, and a test asserts
  both refuse the same readings in the same words.
- **Versions:** the SDK packages carry Gleanvolt's version, from the same tag. Whether a plugin works with a
  Gleanvolt is decided by the kind's contract major, not by the package version.
- **SourceLink:** the release build sets `ContinuousIntegrationBuild`, so the symbols point at the commit on
  GitHub. ci.yml builds as before.

**Consequences accepted.**
- **`Gleanvolt.Devices.Abstractions` is no longer reference-free.** It references `Gleanvolt.Modbus`, and
  NModbus with it. The point of #317 (a driver never sees the controller's domain) still holds.
- **A version on nuget.org is permanent:** it can be unlisted, never replaced. That is why the push comes last.
- **The Modbus client's code is now MIT.** Code under this repository's licence can't be taken back from the
  package once it is published.
- **Three things for the owner, outside the repository:** reserving the `Gleanvolt.` ID prefix on nuget.org,
  the Trusted Publishing policy there, and the `NUGET_USER` variable here (docs/RELEASING.md). Until the
  variable is set, a release pushes nothing and says so.

---

## 2026-11-22 — Chargers as plugins: a charger provider kind, with the safeguards kept in Gleanvolt (#435, #429)

**Found.** #429 planned the Shelly TopAC as a seventh in-tree driver over the HTTP transport go-e added.
Every new charger family so far has meant a Gleanvolt release, and the families still to come (#347) are
mostly HTTP APIs that change with their makers' firmware. The provider hubs (#386) already carry tariffs,
forecasts, cars and weather from programs outside Gleanvolt, so a charger can be one too.

**Decided.**
- **A fifth provider kind, `charger` 1.0 at `/providers/charger`.** A plugin answers `RefreshRequested`
  with a `ChargerReading` (OCPP status, W, setpoint, allowed, the charger's own ceiling) and carries out
  `SetCurrent` and `SetChargingAllowed`, answering each with `CommandDone`. Same handshake, token, status
  and page as every kind; the SDK has `AddGleanvoltChargerProvider<T>` and `IChargerSource`.
- **A charger driver `external`, picked like a brand.** `ExternalChargerDriver` implements
  `IEvChargerDriver` over `ExternalChargerLink`, so nothing downstream of the driver changed. It has
  transport `External`: no address, no connection, Settings hides the address fields, the resolver
  doesn't require `Host`. Choosing it is the kind's switch; it takes the restart every driver change takes.
- **The safeguards stay on Gleanvolt's side.** The setpoint threshold, the clamp (to the reading's
  `maxCurrentAmps`), dry-run (no command is sent at all, and the would-be values stand in) and "a charger
  it could not read is Unknown" live in `ExternalChargerDriver`, not in the plugin. A plugin cannot get
  them wrong, and dry-run doesn't depend on a plugin honouring a flag.
- **Reads are pulled, each poll.** The control loop's own cadence drives the plugin; a reading received in
  the last 2 s serves the settings read that follows the status read in the same tick, and any command
  marks it stale. The link waits on the host's side (5 s for a read, 10 s for a command); the hub never
  waits, as for every kind.
- **The driver's contract is the plugin's contract.** Pause is 0 A, the plugin maps it (the TopAC, like the
  go-e, turns its switch off and remembers); `SuspendedEv`/`Finishing` mean the car is done and nothing
  else does. Written into the contract's docs rather than left to each plugin.
- **#429 is the first plugin**, `plugins/Gleanvolt.Plugin.Shelly`, referencing only the MIT SDK. Its own
  page holds the charger's address. Not shipped: only a plugin that stands in for a built-in ships (#426).
- **`ChargerDrivers.Factories` take the container** (`IServiceProvider?`) instead of a logger factory, so
  the plugin's factory can reach the link; null still describes a driver without making one.

**Consequences accepted.**
- **A round trip per poll:** Gleanvolt → plugin → charger → plugin → Gleanvolt. On a LAN it is tens of
  milliseconds; a plugin that is slower than 5 s is a charger read as unknown.
- **One more process to keep running.** A plugin that is down stops charge control's decisions, as an
  unreachable charger does; it does not stop Gleanvolt.
- **Commands are not idempotent across a restart of the plugin.** A pause it held is forgotten, as go-e's
  driver forgets one; the charger then reads as stopped, which the control loop handles as a stop.
- **No register snapshot, no discovery** for a charger behind a plugin. A plugin can offer its own.
- **Untested on hardware.** The TopAC's recordings are synthetic, from Shelly's documentation, and the
  `total_power` unit is decided at run time by comparing with V × I rather than assumed.

---

## 2026-11-22 — A Modbus reply older than its request is read past (#433)

**Found.** A tester's SUN2000-10KTL-M1 behind an SDongle failed 1,971 inverter reads in one night
(Gleanvolt 1.2.0). 1,859 were "Response was not of expected transaction ID" with the received id 2–4
below the expected one. The dongle answers after the 5 s timeout. NModbus repeats the request, reads the
late reply first, rejects it, repeats again, and runs out of attempts still behind. 61 more carried ids far
above ours, climbing steadily from 84 to 9,951 over the night: a second Modbus master polling the dongle,
whose replies the dongle sometimes sends to our connection. The teardown of 2026-07-29 recovered each
time, but only after the poll had failed.

**Decided.**
- **`RetryOnOldResponseThreshold` = 16 on every connection** (`ModbusTcpClient.OldResponseThreshold`). A
  reply whose id is up to 15 behind the request is skipped and the next one read. A foreign reply still
  fails one attempt, and the repeat reads past the late reply to the attempt before.
- **For every device, not only Huawei.** Skipping a reply that is not for the request is always right,
  and #24's SolaX desync was the same late reply.
- **The teardown stays.** Any exchange that still fails invalidates the connection, as before.

**Consequences accepted.**
- A device that answers every request with a wrong old id now fails by timing out: four 5 s timeouts
  instead of four quick rejections. It is the same cost as a device that does not answer.
- A foreign reply that happens to carry exactly our id, with the same function and length, would be taken
  as ours. Modbus TCP gives no way to tell. Our ids restart at one with every connection, and the foreign
  counter seen was in the thousands. The docs say to run one client or a proxy.

---

## 2026-11-18 — The built-in OpenWeather removed; the plugin is the only way (#425)

**Found.** After #424 and #426 the OpenWeather plugin did everything the built-in did, shipped wherever
Gleanvolt does, and could be fixed without a Gleanvolt release. Keeping both meant two copies of the
OpenWeatherMap client, the key on two pages, and a third choice on Settings that only differed in where
the same call ran.

**Decided.**
- **Removed:** `OpenWeatherMapService`, `WeatherKeyStore`, `WeatherKeyEditor` / `IWeatherKeyEditor` and
  the key models, the OpenWeather HTTP client, the key form on Settings and in the wizard (now
  `WeatherForm`, the source and the provider's page), the CLI's key question, `Weather:ApiKey` in setup
  documents, and `WeatherOptions.ApiKey`/`BaseUrl`/`Units`/`RequestTimeout`. `WeatherOptions` moved to
  `Gleanvolt.Hosting.Weather`.
- **`WeatherSource` is `NotProvided` | `External`.** Unset means `NotProvided`; it no longer follows a key.
- **Migration, in `WeatherSourceSelection` at start:** an installation that used the built-in
  (`Weather:Source` = `OpenWeather`, or unset with a key on Settings or in `Weather:ApiKey`) gets
  `External` written to the overrides file, one warning in the log, and `Weather:BuiltInRetired` = `true`
  beside it, which keeps a notice on Settings across restarts until a weather provider connects
  (`ExternalWeatherSelectionWatcher` clears it). Done when the selection is built, so nothing reads a
  source before the move.
- **The old key is deleted, not handed over.** The secret store's `weather-api-key` is removed at the
  first start, whatever the source. Gleanvolt has no channel to give a plugin a secret, and adding one
  for a single migration would outlive it. The owner enters the key on the plugin's page.
- **`Weather:ApiKey` still reaches the controller, for recognition only.** As first merged, the Pi's
  compose file stopped passing `WEATHER_API_KEY` to the controller, and the Pi, whose key lived only in
  `.env`, stayed on NotProvided with no notice. The line is back; the key is used only to recognise the
  installation and is never sent anywhere.
- **`Weather:ApiKey` is ignored with a warning, not refused.** Unlike the moved keys in
  `RetiredConfigurationKeys`, it decided nothing that would now silently point elsewhere, and the Pi's
  compose file still passes `WEATHER_API_KEY` on, to the plugin, so `.env` keeps working.
- **`openWeather` leaves the API's `WeatherSource`.** Breaking for a client that matched on it; noted in
  HTTP_API.md's new "Changes that can break a client". Neither gleanvolt-ha nor gleanvolt-mcp reads it.
- **Setup documents** with `Weather:Source` = `OpenWeather` or a `Weather:ApiKey` are refused, with a
  message pointing at the plugin, rather than quietly migrated: a document is written now, by someone
  who can be told.

**Consequences accepted.**
- After the upgrade an installation records no weather until the plugin runs and has a key. The notice
  and the log say so; the release notes should too.
- A key that lived only on Settings has to be typed again on the plugin's page.
- A choice of `OpenWeather` set in the environment (`Weather__Source`) is overridden by the overrides
  file's `External` and stays in the environment until removed; it does no harm.

---

## 2026-11-17 — Shipping plugins: an image and a compose profile each, a zip for Windows (#426)

**Found.** Plugins were built with the solution and run by hand; none was in an image, a release or
`deploy.sh` (#410's "no way to ship a plugin"). #425 removes the built-in OpenWeather, so the plugin from
#424 has to reach installations the way Gleanvolt does. Two things made a plugin beside Gleanvolt awkward
to configure: its page needed an address the owner's browser reaches (`Gleanvolt:PageUrl`), and a list of
the names Gleanvolt is opened at (`Gleanvolt:FrameAncestors`), both of which the person deploying had to
know and type.

**Decided.**
- **Which plugins ship:** only those that replace or stand in for a built-in. OpenWeather first. The
  samples and the Volkswagen copy don't, until chosen.
- **Container (Pi, NAS):** one image per shipped plugin, `ghcr.io/mpospisil/gleanvolt-plugin-<name>`,
  from `publish-image.yml`'s new `plugins` job, `linux/amd64` and `linux/arm64` in one buildx push, with
  the controller's public tags (`latest`, the version, `major.minor`, `major`, branch, `sha-…`). No
  Windows container: the controller's Nano Server image stays alone.
- **Compose:** a service per plugin under a profile named after it (`openweather`), on the host's network
  like the controller, `Gleanvolt:Endpoint` at `http://localhost:<WEB_PORT>`, its data a bind mount
  `plugins/<name>` (uid 1654, mode 700), the token from `GLEANVOLT_PROVIDER_TOKEN` in `.env`, and
  `OPENWEATHER_API_KEY` falling back to `WEATHER_API_KEY` so the built-in's key carries over. The NAS
  compose file has it too, under the same profile, and `gleanvolt-init` prepares its directory.
- **Turning one on:** `GLEANVOLT_PLUGINS=openweather` in the Pi's `.env`, read by both deploy scripts,
  which add the profiles to their own, refuse to start a plugin without the token (it would stop and
  restart every few seconds), prepare its directory, pull and recreate it with the controller from the
  same `IMAGE_TAG`, and remove a plugin taken off the list. A list in `.env`, not a third script: which
  plugins run is a property of the installation, not of a deploy.
- **A plugin on Gleanvolt's machine needs no addresses.** When a provider connects from a loopback
  address and its `pageUrl` is loopback, Gleanvolt's `/external/<kind>/page` redirect puts in the host
  name the browser used for Gleanvolt, keeping the page's port. The page is then same-site with Gleanvolt
  whatever the browser called it, so its cookie works over `http`. The SDK's
  `ProviderPageFraming.Sources` makes the matching `frame-ancestors`: any host on Gleanvolt's port when
  the endpoint is loopback. Checked in Chrome: `http://*:8090` lets the page be framed from
  `127.0.0.1`, `localhost` and the LAN address, and refuses another port.
- **Windows, and Linux without Docker:** a self-contained zip per RID on each release,
  `gleanvolt-plugin-openweather-<version>-<rid>.zip`, smoke-tested from the zip like Gleanvolt's
  (it starts, waits for an absent Gleanvolt, serves its page behind the ticket and Blazor's script).
  Started by hand, not by Gleanvolt; not in the winget package, whose asset pattern is now anchored on
  `gleanvolt-<version>` so the plugin's zip can't become a second installer; not in the `.deb`.
- **Version coupling:** the plugin is released with Gleanvolt from the same tag and should run at the
  same version. Independent plugin releases are a later step.

**Consequences accepted.**
- A new token on Settings disconnects the plugin until `.env` has it and a deploy has run. Gleanvolt
  doesn't hand the token to a plugin it didn't start.
- Any page on port 8090 of any host may frame a plugin page on the same machine. The ticket still decides
  who sees it, and the page acts only for a browser Gleanvolt sent.
- On Windows the owner runs a second program in a second terminal, and its page is reachable only from
  that PC unless it is started listening on all interfaces. Gleanvolt starting shipped plugins itself
  would remove both, and is not done.
- A new GHCR package is private until made public once in its package settings.
- `docker compose up` on a NAS UI that ignores profiles starts the plugin with everything else; without a
  token it restarts in a loop. The NAS docs say to set the token or delete the service.

---

## 2026-11-17 — The weather as an external provider: a pulled kind, chosen on Settings (#424)

**Found.** The weather was the last data source only one built-in service could supply:
`OpenWeatherMapService` behind `IWeatherService`. It is not a forecast. The session recorder asks for
the current conditions twice per charging session, and `GET /forecast?weather=true` asks too; nothing
in charge control reads them. That is unlike the other kinds: the tariff and the solar forecast are
held and planned on, and the car pushes when it changes. The stored figures were also not nullable,
and OpenWeather's own mapping turned a missing cloud cover into 0 %, a clear sky.

**Decided.**
- **One switch, `Weather:Source`** = `NotProvided` | `OpenWeather` | `External`, chosen on Settings
  (and in the wizard and `gleanvolt setup`), saved in the overrides file and applied at once. The
  kind's `IsEnabled` reads it, as for the tariff and the solar forecast.
- **Unset follows the key.** An installation that never chose gets OpenWeather while a key is
  configured and `NotProvided` otherwise, worked out on every read. An upgrade changes nothing, and a
  key saved later turns the weather on as before. No migration writes anything.
- **One `IWeatherService` follows the choice** (`SelectedWeatherService`), over the built-in and
  `ExternalWeatherService`. The recorder, `/forecast` and `/health` didn't change; `/health` gained
  `weatherSource`.
- **Pulled, with a short hold.** A reading received in the last 10 minutes is used as is; otherwise the
  host sends `RefreshRequested` and waits up to 15 s, host-side, for a publish quoting it. Judged by when
  the reading arrived, not by its `observedAt`: OpenWeatherMap's observation is often 15 minutes old the
  moment it is read, and asking again would fetch the same one. No answer means no weather on that
  session, as a failed OpenWeatherMap call meant before. No fallback to the built-in.
- **SI on the wire**, as `WeatherObservation` stores it. A reading in °F or hPa is refused by range,
  not converted. Everything but `observedAt` is optional and absent means unknown, so temperature,
  pressure, humidity and cloud cover became nullable through the model, the store reader (the columns
  were already nullable), the API (`WeatherResponse`) and the session line, which leaves out what is
  missing.
- **The plugin is a copy** (`plugins/Gleanvolt.Plugin.OpenWeather`), as #410 copied volkswagen.de.
  The built-in stays until #425; its README lists what the copy changed. The main ones: failures
  become a status Gleanvolt shows (a refused key needs the owner), at most one call per 10 minutes
  since the SDK also asks after every hello, and the key lives in the SDK's secret store.
- **The provider page frame takes an intro.** `ExternalProviderPage` said "sign in to the car's
  account"; the weather passes its own line.

**Consequences accepted.**
- A session can wait up to 15 s for the weather at open and close with External chosen and a silent
  provider. The recorder runs on its own loop, so charging is not held.
- `weatherConfigured` is true with External chosen whether or not a provider is connected, because the
  provider, not Gleanvolt, knows whether it has a key.
- The OpenAPI document changed: four weather figures may now be `null`, and `/health` has
  `weatherSource`. A client that assumed the figures were always numbers must allow null.
- Phase 2 (#425) can't remove the built-in until #426 ships plugins.

---

## 2026-11-17 — The runtime charge settings outlive a restart (#421)

**Found.** Since #413 a restart resumes the mode with its target or limit, but the numbers that tune it
came back at their configured values: minimum battery SOC, SOC resume margin, min solar surplus and
low tariff only for FastNoBattery and SolarGrid. A Forecasted charge set to keep 40 % in the battery
came back with the configured floor after a deploy, and nothing said so. The rule they followed,
"runtime only, like the battery hold", made sense while the mode itself came back Off.

**Decided.**
- **Kept in `data/charge-settings.json`** (`ChargeControl:SettingsStatePath`), separate from
  `charge-mode.json`: the settings hold with no mode running and are kept whether or not the mode is
  resumed. Written atomically on every change; changes are rare, so there is no refresh timer.
- **Only values somebody changed are stored.** Each field is null until set from the web UI, MQTT or
  the API, and a null keeps following its configuration, so a config edit still reaches every value
  nobody touched. A changed value wins over the config until it is changed again.
- **Nothing resets them automatically.** The startup log names each value taken from the file with the
  configured one beside it. Deleting the file while Gleanvolt is stopped goes back to config.
- **A file that can't be read** is logged and ignored: every value comes from configuration, and the
  next change replaces the file.
- **The battery hold stays out**: it is a command to the inverter with a duration, off at every start
  on purpose. Fast's basis, amount and departure and the target drafts also stay out; they belong to
  the next press, not to the house.

**Consequences accepted.** Nothing in the web UI shows that a value differs from the configured one;
the log does. A value set back to exactly its configured number stays stored, so a later config change
doesn't reach it. A failed write is logged and the change applies until the next restart.

---

## 2026-11-17 — A restart resumes the mode that was running (#413)

**Found.** On 2026-11-16 at 22:49 Gleanvolt was restarted during a FastNoBattery charge (16 A, 5.9 kWh
in). The shutdown paused the car, the start came back Off, and the car stayed `ChargePaused` until
the mode was picked again four minutes later. Unattended, it would have stayed paused until morning.
The rule that every start is Off (decided with the mode selector, kept since) made any `deploy.sh` run
cost a charge. Only Forecasted until full (#279) was exempt.

**Decided.**
- **The running mode and what it needs go to `data/charge-mode.json`**: the mode, Targeted's request,
  the fast limit, until full, and the energy each had delivered. The poll loop writes it when any of
  these change, every 5 minutes while a mode runs, and once more on a clean shutdown. That last write
  is also the "last seen up" time the absence is measured from.
- **Resumed as if selected again**: the target or limit is put back with its original activation, its
  meter seeded with what was delivered, then `IChargeActions.StartAsync(mode, "restart")`. The charger
  goes to Fast, the restart wait (#192) and the hold follow from the mode as for a button press. A
  refused start is retried every poll for 10 minutes; a mode the owner picks first wins.
- **When not:** a Targeted or scheduled-fast departure that passed while down, an amount already
  delivered, or an absence longer than `ChargeControl:ResumeWithin` (12 h; 0 turns resuming off).
  Targeted, a scheduled fast charge and until full ignore the absence limit; their own end decides.
  The car being unplugged doesn't matter: the resumed mode waits, as one picked by hand does.
- **The shutdown pause and the hold release stay**, for the Gleanvolt that doesn't come back.
- **A new session**: the old one ends `ServiceStopped`, the resumed mode opens another. Continuing it
  would mean reopening a closed row for a gap of seconds.
- **`until-full.json` stays, for the day count only**; with no `charge-mode.json` (an upgrade) it
  still resumes its session once.
- **Not the runtime settings (#392).** Minimum SOC, low tariff only and the solar-grid minimum still
  come back at their configured values; they belong to a separate decision on settings, not to a
  running charge.

**Consequences accepted.** After a power cut, up to 5 minutes of delivery is lost from the count, so a
target or an amount can be overshot by that much. A resumed mode with no car plugged in holds the mode
until the car comes or the owner stops it, as a picked one would. The Overview says the mode was
resumed until the mode changes; Home Assistant and the API don't get a new field.

---

## 2026-11-17 — A secret store in the provider SDK, its own rather than Gleanvolt's (#416)

**Found.** Gleanvolt keeps its car accounts and session cookies in `ISecretStore`: `0600` files on
Linux, DPAPI on Windows. The SDK had nothing like it. The Volkswagen plugin (#410) wrote its account,
password included, and its session with its own `DataFiles`: `0600` on Linux, but on Windows
readable by anyone the folder lets in. Every provider holding an account would have had to get this
right alone.

**Decided.**
- **The SDK's own store, not Gleanvolt's moved.** `IProviderSecretStore` and `ProviderSecretStore` in
  `Gleanvolt.Providers.Client` (MIT), registered with `AddGleanvoltProviderSecrets(directory)`.
  Gleanvolt's `FileSecretStore` and `DpapiSecretStore` stay in Infrastructure, under its own licence.
  Moving them would have relicensed that code and made Gleanvolt's secret handling a public package's
  API. The two are small enough that two copies cost less than that.
- **The same protection as Gleanvolt's store:** owner-only files (`0600` in a `0700` directory) on
  Linux and macOS, not encrypted; DPAPI for the current user on Windows, with entropy of its own. An
  atomic write (temporary file, then a move) leaves the old value after a crash. An unreadable value
  reads as absent, as in Gleanvolt: the owner is asked again rather than the provider failing.
- **DPAPI directly, not ASP.NET Core Data Protection.** Data Protection on Linux keeps its keys as
  plain files beside the data, which is no better than `0600` files and adds key handling. The cost
  is a `System.Security.Cryptography.ProtectedData` reference, which Infrastructure already has.
- **A name is a plain file name** (letters, digits, `.`, `-`, `_`, not `*.tmp`), checked on every call,
  so no name reaches outside the directory. Names map to files unchanged, so the Volkswagen plugin's
  existing `account.json` and `session.json` read as they are. On the Pi that means no new sign-in.
- **Secrets only.** The store doesn't cover a provider's other state. A provider with settings that
  aren't secret can keep them however it likes.

**Consequences accepted.** On Windows, a value written before the store (plain text) doesn't open,
and the owner signs in once more. The Windows half is tested only on Windows, and CI runs Linux.

---

## 2026-11-17 — A provider's status in the viewer's language: codes Gleanvolt words, detail per language (#415)

**Found.** `ProviderStatus.Message` was free English text. The built-in feeds report with `Phrase`s,
so a Czech Gleanvolt showed the Volkswagen plugin's "Stopped reading the car until…" in English on the
Car page, on Settings and in the band asking for the owner. The provider can't translate it for the
reader: one status goes to every viewer. The plugin's own page got `culture` from Gleanvolt and
ignored it.

**Decided.**
- **Codes and per-language detail, both** (tariff, solar-forecast and vehicle 1.3). `ProviderStatus`
  gains `Code`, from a fixed list in `ProviderStatusCodes` that Gleanvolt words itself in every
  language it ships (`not-set-up`, `needs-sign-in`, `needs-code`, `unreachable`, `rate-limited`,
  `refused`, `service-changed`), and `Messages`, the provider's detail keyed by language tag. Codes
  alone would cover the common cases but say nothing specific. Messages alone would make every
  provider translate the common cases.
- **With a known code, `Message` isn't shown.** It stays the whole English sentence for an older
  Gleanvolt. Shown beside Gleanvolt's words for the code, it would say the same thing twice. Without a
  code (or with one Gleanvolt doesn't know), the detail is `Messages` in the viewer's language, or
  `Message`.
- **One phrase argument for someone else's translations.** `PhraseArg.Translations(texts, english)`
  renders the viewer's tag, then its language, then `en`, then the English. It is stored with
  phrases, so it compares by value and has a JSON tag. `ProviderStatusText.Of` builds the phrase
  (`ProviderStatus.WithDetail`: Gleanvolt's words, then the detail). `ExternalProviderStatus.StatusSaid`
  carries it to the Settings panel and to the car feed's health and owner action.
- **Kept as sent, within bounds.** A code over 64 characters is dropped. At most 16 languages of
  1 000 characters each are kept; a key that isn't a language tag, or an empty text, is dropped
  rather than refusing the status. The API returns `statusCode` and `statusText` (English as
  Gleanvolt words it) beside `statusMessage`.
- **The plugin's page in English and Czech without resource files.** `Words(En, Cs)` holds both
  texts side by side; the page renders the current UI culture, and a status sends both as `Messages`.
  Request localization takes `?culture=` from Gleanvolt's redirect, and a culture cookie carries it
  to Blazor's circuit, whose requests have no query. A `.resx` and a localizer would be the norm in
  Gleanvolt.Web. For a sample plugin of about sixty texts, the pairs side by side are easier to keep
  in step.

**Consequences accepted.** A provider that wants its detail in Czech has to send Czech: Gleanvolt
translates only its own codes. The list of codes grows only with Gleanvolt, and a provider that
needs another code says it in the detail until then. The MCP server's checked-in OpenAPI copy lags by
two fields until it is regenerated.

---

## 2026-11-17 — The car provider is told when a charging session is open (vehicle 1.2, #414)

**Found.** The built-in car feeds read every 5 minutes while Gleanvolt's charge control has a
session open, and every 15 otherwise. A provider couldn't see the session, so the Volkswagen plugin
went by the car's own last charge state. On the Pi on 2026-11-16, the first reading after a
FastNoBattery charge started still said *Idle*. The next read was due up to 15 minutes later.

**Decided.**
- **State, pushed.** Vehicle 1.2 puts `session` (`open`, `since`, `mode`) in the welcome and sends
  `ChargingSessionChanged` on a change. The rule is the built-in feeds' own, now one property:
  `ChargeControlStatus.ChargingSessionOpen` (a mode other than Off, the car connected, the mode not
  ended). VW and Škoda read it from there too.
- **Open or closed, and the mode's name as text.** The mode is for logs and display. A string keeps
  new modes out of the contract. Energy and targets stay out until a provider needs them.
- **Gleanvolt doesn't send a `RefreshRequested` when a session opens.** A refresh is Gleanvolt waiting
  60 s for an answer and marking the feed *didn't answer* without one. A session opening needs neither.
  The provider decides: the Volkswagen plugin reads at once, within its 30-second floor.
- **The car's own state still counts.** The plugin reads every 5 minutes while a session is open
  **or** the car says it is charging, as the Škoda feed does. A charge Gleanvolt didn't start (from
  the car, at a public charger) is followed too. With a Gleanvolt older than 1.2, only the car decides.
- **Only to a provider at 1.2 or later.** `ProviderSessions` keeps the minor from the hello. A 1.1
  client would only log that it has no handler.
- **One send at a time, always the latest state.** Charge control reports every few seconds, and the
  state is also said when a provider attaches, to cover a change between its welcome and its attach.
  Two fire-and-forget sends could arrive out of order and leave the provider with the older state. A
  test caught that. Each send now reads the state when it goes, under a semaphore, and an unchanged
  state isn't sent to the same connection twice. The SDK ignores a state it already holds.

**Consequences accepted.** Closed → open → closed within one send can reach the provider as a
single "closed": it is a state, not a stream of events. A provider disconnected while a session
opens keeps its last state until its next welcome.

---

## 2026-11-16 — On the device, the plugin's page needed framing allowed and Blazor's script restored (#410)

**Found.** The first run of the Volkswagen plugin on the Pi, against the real ID.4:
- The page rendered, but no button worked: the image had no `_framework/blazor.web.js` (404). The
  SDK adds the pack that carries it only when it sees `.razor` files at restore, and the Dockerfile
  restores from the project file alone, before the sources are copied. A local `dotnet run` or
  `publish` has the files, which is why it worked in the debugger.
- The frame stayed empty ("refused to connect"). A Blazor page sends `X-Frame-Options: SAMEORIGIN`
  (antiforgery) and `Content-Security-Policy: frame-ancestors 'self'` (interactive server rendering),
  and Gleanvolt on :8090 is another origin than the plugin on :8095. After that was allowed for the
  endpoint, it was still refused: the owner opens Gleanvolt as `gleanvolt.local`, and the endpoint the
  plugin connects to is `192.168.2.7`.
- Once those were fixed: the cold sign-in asked for the emailed code once, the browser was
  remembered, readings arrived. During a FastNoBattery charge the car showed *Idle* until the car
  itself reported again: the reading's time is the car's last report, which predated the charge.

**Decided.**
- **Keep the frame.** Dropping it for the *Open in a new tab* link alone was considered. The faults
  were configuration, not the design, and the frame works once the addresses are right.
- `RequiresAspNetWebAssets` in the plugin's project file, so the script is in the image however the
  restore is run.
- The plugin turns off antiforgery's `X-Frame-Options` and sets `frame-ancestors` to `'self'` plus
  Gleanvolt's endpoint, or to `Gleanvolt:FrameAncestors` when set. It is not opened to every site:
  over https the plugin's cookie is `SameSite=None`, so a page anywhere could frame a working
  *Sign in* button.

**Consequences accepted.** Whoever runs a plugin with a page has to name the addresses the browser
opens Gleanvolt at, and give the page the same host name, or the frame is refused or a reload in it
answers 403. *Open in a new tab* works regardless. Gleanvolt could pass its own browser origin in the
signed ticket so the plugin needs no setting. That is not done.

---

## 2026-11-16 — A provider brings its own page, shown in a frame; the Volkswagen feed copied into a plugin (#410)

**Found.** #408 let a program outside Gleanvolt read the car, but the car feed that matters here,
volkswagen.de, needs its owner: a cold sign-in always makes Volkswagen email a one-time code, and the
built-in feed has Gleanvolt's Car page for that. A plugin had nowhere to ask. Drawing a sign-in in
Gleanvolt for every plugin's account would put each provider's flow (codes, consent screens, pairing)
into the protocol. Copying the built-in feed into `plugins/Gleanvolt.Plugin.Volkswagen` showed what
else a car feed leans on that the SDK doesn't give it.

**Decided.**
- **The provider serves its own page; Gleanvolt frames it.** `ProviderHello.PageUrl` (optional; tariff
  and solar-forecast to 1.2, vehicle to 1.1) says where. The Car page shows it in an `iframe` with
  *Open in a new tab*, and Settings → External providers links to it, while the provider is connected.
  Gleanvolt draws nothing of it and the protocol carries no sign-in messages.
- **A ticket, not a login of the plugin's own.** The browser reaches the plugin directly, so its URL is
  open to the LAN, and a *Sign in* button pressed over and over is how a VW account gets locked. The
  frame and the link point at Gleanvolt's `/external/<kind>/page`, behind the web login, which
  redirects to `PageUrl` with `gvticket` (expiry and provider id, HMAC-SHA256 under the shared provider
  token, 2 minutes), `theme` and `culture`. The ticket is never in Gleanvolt's HTML, and the frame's
  `src` stays the same across renders, so a status change doesn't reload the plugin's page mid sign-in.
  `UseGleanvoltProviderPage()` in the SDK checks the ticket, sets the plugin's own 8-hour cookie and
  answers 403 otherwise; static files and Blazor's `/_framework`, `/_content` and `/_blazor` need none,
  since an interactive component can only start from markers rendered into a page that needed the
  ticket. Whoever can open Gleanvolt's Car page can therefore use the plugin's page: the same trust,
  not a second one.
- **The SDK references the ASP.NET Core shared framework.** The middleware needs it. One package
  rather than a second `.Pages` package; the cost is that every provider, page or not, runs on the
  ASP.NET Core runtime.
- **The Volkswagen plugin is a copy.** The built-in `Vehicle:Website` stays; the plugin is built with
  the solution, never packed, never in the image or the release, and runs only with *An external
  provider* chosen, so the two never share the VW account. Its README lists every change from the
  built-in and why.

**What moving a car into a plugin cost.** The built-in's 1 140 lines became about 1 730 in the plugin
(its page, storage, poller and `Program.cs` included); the login chain and the page parser are
unchanged. What changed: the account moves from Gleanvolt's settings and secret store
into the plugin's page and a `0600` file; the reading is the contract's (and a time to full over 48 h
is dropped rather than sending a reading Gleanvolt refuses whole); the sign-in states lose their
phrases and Czech; the poll cadence decides from the car's own charge state; a read within 30 s answers
with the last one, since the SDK asks after every hello; any exception stops the feed, not only HTTP
failures; and the page resumes the feed directly. Plus a page (one Blazor component) and a container
of its own, outside `deploy.sh`.

**Gaps in the SDK, found by the copy.**
- **No secret store.** The plugin writes the password and the session cookie jar as `0600` files, as
  Gleanvolt's store does on Linux, but without DPAPI on Windows and with no shared place a plugin could
  ask for. A provider author has to get this right alone.
- **No "is a charging session open".** The built-in reads every 5 minutes while Gleanvolt's charge
  control has a session open. The plugin can only go by the car's last report, so between plugging in
  and the car's first "charging" it reads every 15. A field in the vehicle welcome, or a message when a
  session opens and closes, would close it.
- **No phrases.** `ProviderStatus.Message` is English, so a Czech Gleanvolt shows the plugin's status in
  English; the built-in has `Phrase`s. The page gets `culture` but has no resources of its own yet.
- **No way to ship a plugin.** It is built and loaded by hand, and `deploy.sh` doesn't know it.

**Recommendation.** Keep the built-in car feeds in Gleanvolt for now, and make new cars plugins. Move
volkswagen.de and MyŠkoda out only after the plugin has run against the real ID.4 through charges
(plugged in → charging → complete), and after the SDK has a secret store, a charging-session signal in
the vehicle contract, and status phrases, so a moved feed loses nothing an owner sees. What moving would
gain is real: the login scraping, which breaks when Volkswagen changes its site, could then be fixed
and shipped without a Gleanvolt release.

**Consequences accepted.** The plugin's page must be reachable from the browser, not just from
Gleanvolt. A Gleanvolt opened over HTTPS blocks an `http://` page as mixed content (the new-tab link is
the way out). A page that sends `X-Frame-Options: DENY` can't be framed; Gleanvolt sends no CSP, so
nothing on its side blocks one. In the frame, a page on another host than Gleanvolt's is a third party,
and over `http` the browser won't send its cookie there: it works for the ticket's 2 minutes plus the
Blazor circuit, and a reload in the frame can answer 403. On the same host (the Pi) the cookie works.

---

## 2026-11-15 — The car as an external provider: a feed that pushes, and `NeedsOwner` on every kind's status (#408)

**Found.** Every car Gleanvolt can read so far needed code in Gleanvolt: a client per manufacturer
(#170, #193, #140) or the owner's own MQTT topic. Tesla over BLE (#194), Hyundai/Kia clouds and OBD
dongles each want a different stack, none of which belongs in the controller. The provider framework
(#386) already carries the tariff and the solar forecast from outside. The car differs from both in
two ways: its data arrives when the car changes, not on a schedule, and its commonest failure is a
login only the owner can renew, which the framework's `Healthy = false` could not tell apart from a
cloud that is merely down.

**Decided.**
- **External is a feed, not a new path.** `ExternalVehicleFeed` is one more `IVehicleUpdateService`
  in `ConfiguredVehicleFeed`, chosen on `/car` as `VehicleFeed.External` (`Vehicle:External:Enabled`)
  and, like every feed choice, applied at a restart. The Overview card, the feed band, Health, *Ask the
  car*, the HA **Car feed** and `VehicleSocBasis` needed no change. One car, one feed: it is refused
  beside `Vehicle:Website` or `Vehicle:Skoda` (startup and the `/car` form), sets the Data Act portal
  aside, and may run beside the owner's MQTT topic, where the newest `CapturedAt` wins.
- **Push, not poll.** `IVehicleUpdateService.IsPushed` (default false) tells `VehicleUpdateWorker` to
  leave the feed alone; it logs that once. `FetchAsync` runs only for *Ask the car* or a plan: it sends
  `RefreshRequested` through `IHubContext` and waits up to 60 s **host-side** for a publish quoting the
  id. The hub never awaits; a missed answer ends `Degraded` "didn't answer" and keeps the reading.
- **A reading is validated against the holder.** `VehicleReadingValidator` (Core) refuses an older
  `CapturedAt` than the one held, from any feed, but accepts the same one: an unchanged car is a valid
  answer to a refresh. With the MQTT topic beside it, a provider can therefore be refused for being
  behind the topic; that is shown as a problem, not hidden.
- **`ProviderStatus.NeedsOwner`**, an optional field, default false, for every kind: tariff and
  solar-forecast go to contract 1.1, vehicle starts at 1.0 with it. It counts only with
  `Healthy = false`. For the car it maps to `VehicleSourceState.NeedsOwner`, so an expired login on the
  provider's side shows the sign-in band and sets **Car feed** = `NeedsOwner`; `Healthy = false` alone
  is `Degraded`. The panel shows it in red for every kind.
- **Read-only and advisory.** No commands to the car. Nothing that writes to hardware reads it, and
  no fallback to a built-in feed while the provider is away.

**Consequences accepted.** Choosing External takes a restart, unlike the tariff and the forecast,
because the feed is composed at startup with the other feeds. `VehicleChanged` exists in the contract
but is never sent yet: the car is read at start, so a change arrives as a new welcome. A disconnected
provider leaves the Overview showing an ageing reading and a `Degraded` feed, never a different source.

---

## 2026-11-15 — One token for every external provider (reverses #386's token per kind)

**Found (#406).** With a second kind (#388), the token per kind that #386 chose meant a token to make,
copy and keep for each plugin, made in each kind's own Settings section. The owner wants one key for
all of Gleanvolt's plugins. The per-kind token bought only this: a leaked tariff token could not
publish a forecast. In practice the plugins run side by side on the same machine and their tokens
are kept in the same place, so whoever reads one reads both.

**Decided.**
- **One secret, `provider-token`.** `ProviderTokens` has no kind; `IExternalProviders` has
  `HasToken`, `ReadToken()` and `CreateTokenAsync()`. A new token closes every kind's session with
  `token-replaced`.
- **The hub path still decides the kind.** The authentication handler puts the kind of the hub that
  was asked for into the identity, as before, so a connection can only reach the hub it connected to.
  `wrong-kind` stays in contract 1.x but is no longer sent.
- **Migration at start.** When there is no shared token, the first kind's own token found
  (registration order: the tariff, then the solar forecast) becomes it, so a plugin already set up
  keeps connecting; then every `provider-token-<kind>` secret is deleted. A second plugin with its own
  old token has to be given the shared one. The adoption is logged.
- **Settings → External providers**, after the tariff: the address, the token behind Reveal/Copy,
  Make a new token, and a table of the kinds with their hub and session. The kinds' own panels keep
  their hub and session in detail and link there for the token, as a warning while there is none.
- **The API is unchanged**: `hasToken` stays on each kind in `GET /providers`, now the same for all.

**Consequences accepted.** A leaked token lets its holder publish any kind's data, not one. Making a
new token disconnects every plugin, not just the leaked one's. A host with no kinds shows no section.

---

## 2026-11-15 — The solar forecast as an external provider kind; provider hubs take 1 MiB messages

**Found (#388).** With the store split from its sources (#387), an external forecast is one more
source plus a hub, following the tariff's pattern (#401). Two things did not carry over as planned.
First, SignalR's default receive limit is 32 KB, and a week of half-hour periods with both bands is
about 45 KB: the sample's first publish closed its connection ("Connection closed with an error"),
and the SDK reconnected and tried again forever. The tariff's few windows never came near the limit.
Second, `SolarForecast:Source` was plain configuration, and the overrides file Settings writes
(`pv-system.json`) is read only at start, so saving there alone could not switch the source at once.

**Decided.**
- **A `solar-forecast` kind** at `/providers/solar-forecast`, contract 1.0. The welcome carries the
  site (`PvSite`: coordinates, kWp, azimuth, tilt, IANA zone) so it is not configured twice. A
  period is stamped by its end and carries its length, P50 and optional P10/P90, as Solcast's are.
  The client may also receive `SiteChanged`, which this host does not send yet: the site is resolved
  once at start, and a change arrives as a new welcome after the restart.
- **`SolarForecastValidator` (Core)** refuses a forecast whole: empty, over 5000 periods, not UTC,
  a period outside 5–60 min, a negative or non-finite power, bands out of order, an overlap or wrong
  order, nothing still to come, beyond 14 days, or a P50 peak over 1.2 × the installed kWp. Gaps are
  allowed. Single-period problems are listed up to ten and the rest counted.
- **`ExternalSolarForecastSource`** sends `RefreshRequested` through `IHubContext` and returns; the
  worker's schedule is unchanged. The hub publishes to the store with origin `external` and the
  provider's name, dated by the provider's `issuedAt` (clamped to now), so the planner's staleness
  rule judges a provider's forecast the way it judges Solcast's fetch.
- **The selection is the switch.** Settings → Solar forecast writes `SolarForecast:Source` to
  `pv-system.json` for the next start and calls `SolarForecastSources.Select`, which wins over the
  configuration for the rest of the process. The kind is on while `external` is active; choosing
  another source closes the session. While External is active, Solcast is not called, including by a
  save of the Solcast account.
- **Provider hubs accept messages up to 1 MiB** (`ExternalProviderExtensions.MaximumMessageBytes`),
  set per hub, so the web UI's circuit keeps SignalR's default. 14 days of 5-minute periods with
  both bands fit.

**Consequences accepted.**
- No automatic fallback to Solcast when the provider disconnects: the last forecast stays in use and
  the Overview says it is from a disconnected provider.
- Unlike the external tariff, the forecast is not saved across a restart. A restarted Gleanvolt has
  no forecast until the provider's publish after its hello, which is seconds when it is running.
- A choice saved on Settings outlives a reload of other configuration until the next start, when the
  saved value is read anyway. A key set in the environment for `SolarForecast:Source` is overridden
  by the saved one, as every key in `pv-system.json` overrides the environment.
- The status a control action answers with has `forecast` null; `GET /status` fills it.

---

## 2026-11-15 — The solar forecast is held by a store, and sources only publish to it

**Found (#387).** `SolcastForecastService` was both the store (the cached forecast, the history and
every `ISolarForecastService` query) and the source (the HTTP fetch, the account, a refused key). An
external forecast (#388) needs somewhere to put its data that the planner already reads, and that
place should not be inside the Solcast client.

**Decided.**
- **`SolarForecastStore` (Core) holds the forecast** and implements `ISolarForecastService` and
  `ISolarForecastRefresh`. Its state (forecast, origin, received-at, the retained history as an
  immutable forecast, the day summaries) is one value behind one volatile field, replaced whole by
  `Publish(forecast, origin)`. Readers never take a lock; writers serialise on a lock of their own.
  `Forget()` drops the forecast and keeps the history, as before.
- **`ISolarForecastSource` (`Id`, `RequestRefreshAsync`) is where a forecast comes from.**
  `SolcastSource` is what was left of `SolcastForecastService`: the account, the fetch, the refusal
  memory, the status line. It ends with `store.Publish(...)`. Its `Forget()` drops the held forecast
  only if Solcast published it.
- **`ISolarForecastRefresh` loses `RefreshAsync`.** It is now only what the worker reads to pace
  itself (`ExpectedPowerWattsNow`, `NextDaylightStart`), served by the store. Asking is the source's.
- **The active source is `SolarForecast:Source`** (`solcast`, the default when unset; matched
  without regard to case), read through `IOptionsMonitor` by `SolarForecastSources`, so a
  configuration change switches it without a restart. A switch wakes the worker to ask the new source
  at once. An unknown id is logged and nothing is fetched.

**Consequences accepted.**
- The tariff's selection lives in `tariff.json` and is saved on Settings; the forecast's is plain
  configuration until #388 adds a control for it.
- A switch does not drop the previous source's forecast: it is served until the new source
  publishes, and its origin says where it came from.

---

## 2026-11-15 — External data providers: SignalR hubs on the web port, one session per kind, the tariff first

**Found (#389, #386, #401).** Gleanvolt's read-only inputs (tariff, solar forecast, weather, the car)
each came from built-in sources only. Owners want to plug in their own: spot prices, another
forecast, a car Gleanvolt can't read. Loading their code into the controller would let a bad
provider stall the control loop, and would tie every provider to this repository's licence.

**Decided.**
- **Providers run outside the process and connect in.** Gleanvolt is the server; a provider is any
  program, anywhere, that connects to the web port. A hung or crashing provider can only make its
  own data stale.
- **SignalR, on the existing web port.** gRPC was rejected: its two-way streaming needs HTTP/2, which
  would mean a second port or TLS on the web UI, and gRPC-Web has no two-way streaming. SignalR is
  already in the stack for Blazor Server, works over HTTP/1.1, and has typed hubs, a connect and
  disconnect lifecycle, and reconnecting. The hubs are at `/providers/<kind>`, mapped wherever the
  port is open (web UI or API), and not in setup mode.
- **One hub and one contract per kind**, with a major/minor version each. A different major is
  refused at the hello.
- **Messages only, no client results.** Hub methods only receive: check, store, return. A host
  request (`RefreshRequested`) goes out from a host-side service through `IHubContext` with a request
  id, and the answer is an ordinary publish quoting it. A request with no answer in 2 minutes is
  shown as unanswered. Nothing waits on the other side inside a call.
- **One active session per kind.** The same provider id reconnecting replaces its old session (the
  reconnect arrives before the old connection times out); a different provider is refused; a
  disconnect from an already-replaced connection is ignored.
- **One token per kind**, made on Settings and kept as it is in the secret store, like the API keys,
  so a signed-in owner can reveal and copy it again behind the same masked control. It was first
  kept only as a SHA-256 hash and shown once; the owner wanted to read it back when setting up a
  provider, and the secret store already protects the API keys, which grant more. It is never shown
  without a web login, and never by the API. It is checked, in constant time, against the hub's own
  kind, as a bearer header or as `access_token` in the query, by its own authentication scheme, so
  the web UI's cookie stays the default for everything else.
- **The kind decides when it is on.** There is no separate enable switch: the tariff is on while
  `External` is the selected tariff, and a save that selects something else closes the session.
- **The host owns the data.** A publish is checked against fixed rules and stored as one immutable
  snapshot; the control loop reads the store and never awaits a client.
- **`Gleanvolt.Providers.Contracts` and `Gleanvolt.Providers.Client` are MIT**, with their own
  `LICENSE` and README in the package, so a provider can use any licence. `Gleanvolt.Providers.Server`
  is a third package under the repository's licence, because `Gleanvolt.Hosting` depends on it. All
  three target `net10.0` only for now.
- **The tariff is the first kind, not the solar forecast.** The tariff already had a runtime-switched
  strategy seam (`ITariffProvider`, `IRefreshingTariffProvider`, `TariffSchedule`), so an external
  tariff is one more strategy and needs no refactor first. The forecast needs its store split from
  Solcast (#387), so it is planned separately (#388).

**Different from the issues.**
- The host does not send a `RefreshRequested` when a session attaches. The SDK publishes after every
  accepted hello instead. A request sent from inside the hello can reach the client before the
  hello's answer does, and the client can't build a tariff before it knows the time zone and
  currency.
- "Settings refuses to enable a provider while the web listener is off" was dropped: Settings is only
  reachable while the listener is on, and the hubs are mapped whenever it is.

**Tariff rules (#401).** Windows in UTC, at least 5 minutes long, touching with no gap or overlap,
covering the moment of publishing and no more than 7 days ahead, at most 1000, in `Tariff:Currency`,
negative prices allowed. Neighbours on the same rate at the same price are joined; at different
prices they are refused, because every `ITariffProvider` promises that no two neighbours share a rate.

**Consequences accepted.**
- Per-slot spot prices can't be expressed until that `ITariffProvider` rule is relaxed.
- **Start order and restarts.** A provider and Gleanvolt start and stop independently. The SDK
  treats "Gleanvolt is not running" like any lost connection: it connects again with its backoff
  (2 s doubling to 1 minute), for as long as it runs, and says hello and publishes on each new
  connection. SignalR's automatic reconnect is not used: it gives up after four tries in about 40
  seconds and ignores the provider's delays, and a reconnect needs a new hello anyway.
- **The external tariff survives a restart.** The last accepted windows are kept in
  `external-tariff.json` beside `tariff.json` and restored before anything reads the tariff, checked
  again against the current time and currency. Kept in memory only, a restarted controller would have
  had no tariff until the provider was back, and no tariff is no restriction: a *low tariff only*
  charge could have run at the high price in that gap. Until the provider reconnects, the Overview
  says it is disconnected and when its windows run out.
- A disconnected provider's windows still count until the last one ends. There is no automatic
  fallback to the table.
- `Microsoft.AspNetCore.SignalR.Client` is pinned at 10.0.13 or later: earlier 10.0 versions are
  affected by CVE-2026-70159 (denial of service). The server side comes from the shared framework,
  which the image's floating `10.0` tag and the release's `10.0.x` SDK already bring up to date.

---

## 2026-11-14 — Agent skills for installing and setting up, in the Agent Skills format Agensi lists

**Found (#390), from Agensi's own guides** (`/learn/skill-md-format-reference`,
`/learn/skill-md-creator-checklist`, `/learn/how-agensi-security-scan-works`,
`/learn/how-to-sell-skills-on-agensi`), and the [Agent Skills specification](https://agentskills.io/specification)
they follow:
- A skill is one folder named after it, with `SKILL.md` at its root, YAML frontmatter, and a Markdown
  body. Only `name` and `description` are required. `name` is lowercase letters, digits and single
  hyphens, at most 64 characters, and matches the folder. `description` is 1–1024 characters and says
  when to use the skill. Agensi asks for one to three sentences. The other spec fields are `license`,
  `compatibility` (at most 500), `metadata` (string to string) and `allowed-tools`. Agensi's guide
  mentions a `version`, but the spec has no such top-level key, so the version goes under `metadata`.
- Agensi takes a zip with a single top-level folder. No symlinks, hidden files or unexpected binaries.
  A free listing needs no payout method.
- Every version goes through an 8-point scan (prompt injection, exfiltration, dangerous commands,
  hardcoded secrets, obfuscation, suspicious network access, zip structure, `SKILL.md` validity), then
  a manual review. "Execute arbitrary code from remote URLs" and "download scripts at runtime" are
  flagged.
- None of the guides describes how to update a published listing. RELEASING.md records the expected
  route (upload the new zip to the listing) until the first update confirms it.

**Decided.**
- **Two skills in `skills/<name>/`, `gleanvolt-install` and `gleanvolt-setup`, with `SKILL.md` only:**
  no scripts and no reference files. Every command is written out, so the scan has nothing opaque to
  read and a user can read exactly what the agent will run.
- **The Linux path doesn't pipe `install.sh` into a shell.** The skill repeats the installer's steps
  where they can be seen: download `SHA256SUMS`, pick the `.deb` for `dpkg --print-architecture`,
  check it with `sha256sum -c`, and `apt-get install` it with the installer's options. That gives the
  same result without the remote-code pattern the scan flags. The manual keeps the one-line command for
  people typing it themselves.
- **The manual stays the source of truth.** Each step links to its page under `/latest/en/`, and the
  skill tells the agent to follow the manual when the two disagree. The Czech page is the same link
  with `/cs/`. Nothing is translated.
- **`gleanvolt-setup` configures through a setup file,** not by guiding clicks. The agent asks for the
  site, finds the devices with `Gleanvolt.Worker discover --json`, and picks the inverter and the charger
  by the `role` each one reports, which guards against a swapped pair better than a click does. It writes
  `site.json` and checks it with `setup --validate`, which works as any user. The user then runs one sudo
  block, because `setup --file` refuses anyone but the service user: install the file for that user,
  `setup --file`, `set-password`, delete the copy, restart. That is one restart to a running controller,
  where the password set in the browser afterwards would need a second one. Everything the command line
  route needs shipped in 1.1.0 (#303). Nothing was added for the skill. The browser wizard stays as
  the route for a NAS, or where the agent has no shell on the host.
- **Secrets.** The agent never handles the web UI password or the recovery key: `set-password` asks and
  prints them in the user's own terminal. The Solcast and OpenWeatherMap keys go into the file only when
  the user agrees to give them, after being told that a key in the chat stays in the conversation and
  passes through the AI service. The file is written under `umask 077` and deleted after it is applied.
- **Left to the browser:** the car (its feeds include an emailed Volkswagen code and a Škoda key that
  only the Car page takes), Home Assistant/MQTT, and API access. The setup skill also tells the agent not
  to open its own Modbus connection to the devices, because the charger serves one client.
- **`metadata.version` is the Gleanvolt release the skill was last checked against** (`gleanvolt-install` is published at `1.2.0`, the release both test runs installed; `gleanvolt-setup` stays at `1.3.0` until it is checked and published).
  Re-publishing is a manual release step, taken only when an install path, the wizard or a linked page
  changes.
- **The manual's build lints the skills** (`scripts/check-skills.mjs`): frontmatter keys and limits,
  folder match, no hidden files or symlinks, under 500 lines, and every manual link resolved against the
  built `dist/`, Czech included. Running it in the manual's build, rather than in a separate job, means
  the links are checked against the pages built from the same commit. `yaml` is now a direct dev
  dependency, at the version Astro already pulled in.

**Consequences accepted.**
- The skill's Linux steps and `install.sh` are two copies of the same procedure. A change to the
  release's file names or to the installer's apt options has to be made in both. RELEASING.md's
  `install.sh` row now says so.
- The skills link to `/latest/`, so between a release that changes a page and the skill's re-check, an
  agent can read a page newer than the skill. The skill tells it to follow the page.
- The README and the manual link to the `skills/` folder on GitHub until the Agensi listings exist. The
  listing links replace them then.
- The skills carry no `license` field, so the repository's licence applies to them.

## 2026-11-14 — An empty Home Assistant or API setting means unset, and a failed start exits

**Found (#396).** Switching off *Publish to Home Assistant* on Settings on the Pi wrote every MQTT field
into `data/pv-system.json` as `""`, the broker settings having come from `.env` until then. The next
start failed binding `HomeAssistant:BrokerPort` (`''` is not an `Int32`), and the controller stayed
down. `IntegrationsEditor.Save` stored `""` as an override whenever the layer below held a value, and
`Check` waved an empty port through while Home Assistant was off. How the form came to send the fields
empty was not identified: it sends only fields that differ from what it loaded. The failure surfaced
in `host.Run()`, past the `cannot start` catch around `Build()`. .NET then ends the process with
`abort()`, and in the container the worker is PID 1, which ignores that signal. Reproduced on the Pi
with the 1.2.0 image: without an init the container stays up indefinitely, and with `--init` it exits
at once.

**Decided.**
- **Empty means unset for the Home Assistant link and the API.** Every key there is a flag, a port or a
  broker setting, and none means anything empty. A save removes the key instead of storing `""`, so the
  environment or the default applies, and it removes any empty one an earlier version left. The
  installation's keys keep their meaning: there an empty string deliberately blanks what `.env` sets,
  and that form's check already binds the `Pv` section the way the next start does.
- **A file 1.2.0 wrote doesn't stop 1.3.** `PvSystemOverridesProvider` leaves out an empty value for
  those keys and records it, and the startup log says which keys were left out and how to clear them.
- **The port is held to being a port whenever it is set,** empty included, whether Home Assistant is on
  or off.
- **A failure while the host starts is returned, not thrown:** `78` when it is the configuration, with
  the `cannot start: …` line the build path already logs, and `70` otherwise. A returned code ends the
  process the same way as PID 1 or not.
- **`init: true`** in both compose files, and `--init` in the `docker run` example, so that any other
  abort also ends the container.

**Consequences accepted.**
- An empty Home Assistant field on Settings can't blank a value `.env` sets. Clearing the username
  falls back to `.env`'s; to run without one, remove it from `.env`.
- A configuration that can't be started on is a restart loop under `on-failure`: visible, and logged
  each time, but a loop. The same was already true of a refusal found while building the host.

## 2026-11-13 — A native Home Assistant integration, in its own repo, on the 1.2 HTTP API

**Found.** Home Assistant could only reach Gleanvolt through MQTT discovery (#17), which needs a broker.
MQTT discovery also can't report an error to the person who pressed a button, has no date-time platform
(the departure is text), and has no service actions with typed fields. The HTTP API (1.2.0) already
covers every reading and every action a Home Assistant user needs, apart from three runtime settings.

**Decided (#391, step 1: #393).**
- **A separate repo, `gleanvolt-ha`** (MIT, Python, domain `gleanvolt`), installed through HACS, or
  through the Marketplace that replaced it in Home Assistant 2026.11 and reads the same `hacs.json`. HACS
  wants one integration per repo with `custom_components/<domain>/` at the root, and Home Assistant
  integrations are Python. It references nothing in this solution: HTTP is the only seam, the same one
  `gleanvolt-mcp` uses.
- **Gleanvolt 1.2.0 is the minimum, and the integration needs no change to Gleanvolt.** The config flow
  reads `version` from `/health` and refuses anything older, naming what it found. Later features are
  enabled from the version `/health` reports, so an older installation keeps working without them.
- **The API is the only interface, and the integration adds no capability.** Anything it can't do goes
  into the API first. Minimum battery SOC, SOC resume margin and min solar surplus are left out until
  1.3 adds them to the API (#392, #394).
- **Polling, not push.** `/status` every 10 s (5 to 60 s), the slower endpoints every minute, `/health`
  every five minutes, and never `/forecast?weather=true`. SignalR push can come later, on #386.
- **One key, named `home-assistant`**, so the log and the sessions name the source of an action.
- **The mode is a select; parameters are held in Home Assistant.** Picking a mode calls
  `POST /charging/start` with what the integration's own entities hold, and `Off` calls
  `/charging/stop`. The held values are HA-side drafts, restored across an HA restart and sent only at a
  start. They are not a controller setting, so the controller still boots in `Off`.
- **Errors reach the user.** A 400, a 409, or a 200 with `succeeded: false` raises `HomeAssistantError`
  with the controller's message.
- **Starting mirrors the web UI's tabs, in a panel the integration ships.** Testing on the Pi showed the
  device page lists every entity at once, unlike the web UI, which shows one mode's form at a time. An
  integration can't hide entities by another's state, but it can ship a front-end module. So a held
  **Mode to start** select (the tab) and a **Start** button were added. A module served from the
  integration registers a **Gleanvolt** sidebar panel and a configuration-free card. Both are built
  from Home Assistant's own entities, conditional and vertical-stack cards, and find entities by
  `translation_key`. A YAML card for users to paste was tried first and dropped: nobody should have to
  edit entity ids.
- **Plan figures follow their mode.** `/status` carries every plan in every mode, so the integration
  gates `dayPlan`, `targetedPlan` and `fastCharge` on `mode`, as the MQTT worker does.
- **One device per installation**, keyed by `systemId` from `/health`, so a new host keeps the history.
- **A drift guard.** `contract/openapi.json` from 1.2.0 is checked in, and a test checks every route,
  field read and field sent against it, as in `gleanvolt-mcp`.
- **MQTT discovery stays.** It suits installations with a broker. The docs say to use one or the other,
  since both together make two devices.

**Consequences accepted.**
- Up to 10 s of lag on live data, and a minute on the car, the tariff and the option flags. An action's
  own answer updates the entities at once.
- *Fast departure* is a real date-time but can't be emptied, so a departure already past means "charge
  now".
- The three runtime settings stay MQTT-only until 1.3 and the integration release after it.
- Screenshots of Home Assistant itself aren't generated like the web UI's; the manual page shows the web
  UI's API access section.
- The panel relies on Home Assistant's front-end internals: `loadCardHelpers`, loaded through the panel
  resolver when no dashboard has been opened. A Home Assistant release that changes them can break the
  panel without breaking the entities. The panel then shows the error rather than a blank page.

## 2026-11-11 — Targeted's low tariff only is a request constraint, a full pause, and forbidden windows for the plan

**Found.** Fast and SolarGrid have *low tariff only* as a per-mode setting (`ILowTariffSettings`, #274)
read live through `TariffWait`. Targeted is a planner: if it only waited live, the plan would still
count on high-tariff hours and the preview would promise energy the wait then never delivers. Targeted
already has a per-request constraint set (`TargetedChargeConstraints`, #128), and its planner already
honours `ForbiddenWindows` by cutting them out of the slices, with what no longer fits reported as
shortfall.

**Decided (#382).**
- A `LowTariffOnly` flag on `TargetedChargeConstraints`, carried by the request like Sun only, not a
  mode setting in `LowTariffModes`. The web form and the HA activate button set it together with the target.
- The request stores the wish, not the hours. `TargetedChargeProvider` adds the tariff's high windows to
  `ForbiddenWindows` on every plan build (`WithHighTariffForbidden`), so a tariff edited on Settings moves
  the plan with it.
- Live, `TargetedChargingController` uses the same `TariffWait` as Fast. PollingService opens the gate
  for Targeted from the active request.
- A **full pause**, sun or not, as the owner asked ("identical to Fast"). Stopping only the grid import
  in high tariff while still taking solar would need a per-window grid budget, which the constraints
  cannot express.
- Sun only wins when both are set (`Normalized`), since it already buys nothing at any hour.

**Consequences accepted.**
- A sunny high-tariff afternoon is lost to a low-tariff-only target, the same trade SolarGrid's option made.
- The tariff wins over the deadline: a plan out of time still waits in high tariff, and the shortfall is
  shown in the preview rather than bought.
- Past the end of the tariff timeline (end of tomorrow for the Table strategy) nothing is forbidden; a
  36-hour target can reach slightly past it.
- Like Sun only, the option doesn't survive a restart, because the request doesn't.

## 2026-11-11 — A use-mode reading not yet believed changes nothing, the charging state included

**Found.** The Fast charge of 10–11 November ended as `ChargerTakenOver` when the car was in fact full
(26% → 80%, 41.2 kWh). The full-car rule from #280 expects this wallbox to go from `Charging / Fast` at
full power straight to `Finishing / Stop / 0 W` in one poll. That was true for every earlier ending.
This time one poll landed between the two: `Charging / Stop / 6.8 kW`, with the car still slowing down.
The ownership guard answered that poll with "not allowed to charge; leaving it untouched" (a None,
within the 2-minute grace). The coordinator treated every None as "no longer charging", so on the
Finishing poll that followed the full-car rule did not run. Two minutes later the guard ended the
session as taken over. The Chargers 1 refactor did not cause this: it only renamed `Mode == Fast` to
`ChargingAllowed`. It is the first such poll in the logs kept since 29 October.

**Decided.** The guard's grace-period None now carries `Unconfirmed`. For an unconfirmed None the
coordinator changes nothing, and in particular keeps counting itself as charging. The setpoint it
wrote is still in force, and a reading not yet believed is ignored completely, not half ignored.

**Consequences accepted.**
- A full car is judged on the Finishing poll whether or not the wallbox showed Stop one poll early.
- A junk use-mode blip after a Modbus dropout (about 45 a day) no longer restarts
  `TimeInCurrentState`. Run-time and pause minimums now measure real changes of state only.
- If the service stops during a grace period, the shutdown pause writes 0 A to a charger that may be
  in Stop. That is a pause, harmless on a charger that is not charging.
- As before, the owner pressing Stop while the car draws and the wallbox then showing Finishing would
  read as a full car. The existing rule already accepted that ambiguity.

---

## 2026-11-10 — The web UI links to the online manual for its own version; the docs/ pages stay as reference

**Context.** [Issue #329](https://github.com/mpospisil/gleanvolt/issues/329), step 6, and its open question:
should the web UI's help open the published manual for the running version and language, or should the
app carry its own copy for use without internet?

**Decision — link out, per version and language.** `ManualLinks` builds
`https://mpospisil.github.io/gleanvolt/<folder>/<en|cs>/<page>/`, where the folder is `v<major>.<minor>`
of the running build, `next` for a `0.0.0` development build, and `latest` when the version can't be read.
Every release tag publishes its own folder, so a release's link always exists. The UI language picks the
manual's language, with English for any other. `ManualLink` renders one, looking the build up optionally
so a host or test without `WebBuildInfo` still links. The menu gets a **Manual** link, and the
unmetered-phase help on Settings, the one link that went to GitHub Markdown, now opens its manual page.
A bundled copy was not chosen: the app works offline, but its help is read rarely and online, and
shipping the site would add Node to the .NET build. It can be added later behind the same `ManualLinks`.

**Decision — `/latest/` is filled from `main` until the first release.** README, wiki and pointer links
go to `/latest/`. Until a tag has published it, a push to `main` publishes there as well as to `/next/`.

**Decision — the user pages in `docs/` get a pointer, not a deletion.** Each page the manual covers starts
with a line linking its manual page and calling itself the reference. They hold the configuration keys,
the reasoning and the edge cases the manual leaves out, other pages and the code's comments link to them,
and the issue's approach keeps them for the advanced reader. Slimming them further can follow.

**Consequences accepted.** Eight links no longer fit the bar at 64rem, so it folds behind **Menu** below
74rem (measured: they need about 72rem). A help link from an offline browser fails. A link from a build
whose version has no published manual (none so far: every release from now on publishes one) would 404.

---

## 2026-11-10 — The manual's screenshots replay the page's charts

**Context.** [Issue #329](https://github.com/mpospisil/gleanvolt/issues/329), the "Using Gleanvolt"
chapter. The Overview, Forecasted, Energy, Forecast and session pages draw their charts in the browser,
with uPlot through `charts.js`, from data the page passes over JS interop. The captured pages ran no
scripts, so every chart would have been an empty box.

**Decision.** `ScreenshotTest.Capture` takes bUnit's recorded `solaxCharts.render*` invocations (the last
one per chart element), serialises their arguments the way Blazor does (`JsonSerializerDefaults.Web`), and
writes them into the captured document as calls made on `load`. The page loads the web UI's own vendored
uPlot and `charts.js`. `charts.js` joins `site.css` in the fingerprint, so a chart change is caught by
the pull-request check like a markup change. Two smaller rules came with it: the capture opens a
`<dialog>` it is asked to picture (the Targeted preview is one, opened by `dialog.js` in the app), and
Chrome runs with `LANG=en_GB.UTF-8`, since a date input formats in the browser's own locale (US order
otherwise) whatever the page says.

**Consequences accepted.** The picture shows what `charts.js` draws from what the page passed, not what a
live circuit might redraw later. A chart that the page renders only after a later event needs the test to
raise that event before capturing. uPlot's legend under a chart shows "--" values, as it does in the app
before the pointer is over the chart.

---

## 2026-11-10 — The manual's links are checked on the built site, not by starlight-links-validator

**Context.** [Issue #329](https://github.com/mpospisil/gleanvolt/issues/329), the Installation chapter. The
skeleton relied on `starlight-links-validator`, with `errorOnRelativeLinks: false`. A deliberately broken
link proved it checked nothing: with that option it skips relative links, and the manual's links are all
relative. It checks only absolute links, and only when they include Astro's `base`, which is different
for every published version (`/gleanvolt/next/`, `/gleanvolt/v1.4/`, …). Written that way, a link would be
right in one version and broken in the others.

**Decision.** The plugin is removed. `docs/manual/scripts/check-links.mjs` runs after `astro build` as part
of `npm run build`. It reads every `<a href>` in `dist/`, resolves it the way a browser would under the
build's `MANUAL_BASE`, and fails when the page is missing or the `#anchor` is not an id on it. That covers
the links Starlight generates (sidebar, language picker, pagination) and the Czech fallback pages too.

**Consequences accepted.** A broken link is reported against the built page (`en/installation/docker/
index.html`), not the source line. Links to other sites are not checked.

---

## 2026-11-10 — The user manual: Starlight on gh-pages, screenshots from bUnit

**Context.** [Issue #329](https://github.com/mpospisil/gleanvolt/issues/329): a user manual for people with
no technical background, with search, several languages and a screenshot for each step. The pages in
`docs/` are references for technical readers and stay as they are.

**Decision — Starlight (Astro) in `docs/manual`, built by its own workflow.** It gives search (Pagefind,
built with the site, no outside service), light and dark themes, a language picker with an English
fallback and a mobile layout. Node is used for the manual only, pinned by `package-lock.json`, and
`docs.yml` is separate from `ci.yml` so the .NET build doesn't need it. `starlight-links-validator` fails
the build on a broken link or anchor.

**Decision — every version is a folder on a `gh-pages` branch.** `actions/deploy-pages` replaces the whole
site on each deploy, so it can keep only one version. The workflow builds with Astro's `base` set to the
folder and commits it: `/next/` from `main`, `/vX.Y/` and `/latest/` from a tag (one manual per minor
version, the latest patch's). The root redirects to `/latest/`, or to `/next/` until a release has one.
**URLs are `/<repo>/<version>/<language>/<page>/`**, which is what in-app help links would need.

**Decision — screenshots rendered, not taken.** The app has no demo mode, and a running app needs devices
and spends a Solcast call. `tests/Gleanvolt.Web.Screenshots` renders the real pages through bUnit inside
`MainLayout`, from a fixed fixture with the real driver lists, and writes standalone HTML that loads the
web UI's own CSS and fonts. `docs/manual/scripts/screenshots.mjs` opens each in the installed Chrome
(`puppeteer-core`, no browser download) and saves a PNG. Without `GLEANVOLT_SCREENSHOTS` the tests only
render, so `ci.yml` catches a fixture a UI change broke.

**Decision — the check compares what a picture is made of, not its pixels.** `fingerprints.json`, written
with the PNGs, holds a hash of each page's HTML, its framing and `site.css`. On a pull request,
`screenshots:check` renders the HTML again and fails on any difference. Found on the first CI run: the
runner's Chrome anti-aliases text differently from a desktop's, so 1–2 % of every picture's pixels
differed with nothing changed, and a tolerance wide enough for that would also pass a changed word. bUnit's
`blazor:*` attributes (element reference ids, new each run) are stripped from the HTML to make it stable.

**Consequences accepted.** No scripts run in the captured pages, so a picture shows what the server
rendered, not a state reached by JavaScript. The recovery key appears only in answer to the setup form's
POST, which bUnit does not make, so that picture rebuilds the branch of `Setup.razor` with the same
component and card; a change to that branch has to be mirrored in `SetupScreenshots`. The pictures are
made on a contributor's machine, so their anti-aliasing is whatever that Chrome does. A change to the
fonts or the uPlot stylesheet is not in the fingerprint; only `site.css` is.

---

## 2026-11-10 — Found on the LAN as gleanvolt.local, by a responder of our own

**Context.** [Issue #363](https://github.com/mpospisil/gleanvolt/issues/363): after an install, the user
had to find the machine's IP address before opening the setup wizard. A Docker or NAS user never sees the
.deb's banner, and DHCP can move the address.

**Decision — advertise from inside the process, over mDNS.** The web host claims `gleanvolt.local` and
registers `_http._tcp` (any Bonjour browser) and `_gleanvolt._tcp` (our own tools), with a TXT record of
`path`, `version` and `setup=pending|done` and nothing else. In-process, so it is the same on the .deb,
Docker with the host network, a NAS and Windows. Rejected: an avahi service file in the .deb (covers only
the .deb, and gives no name of our own), a broadcast beacon with a finder tool (a phone with only a
browser can't use it), and a cloud rendezvous (breaks "no cloud required").

**Decision — our own name, not the machine's.** The machine's name belongs to avahi or Bonjour on the
host; two responders defending one name fight. `Web:AdvertiseName` (default `gleanvolt`) is ours, and a
second instance probes, finds it taken and becomes `gleanvolt-2.local`.

**Decision — our own responder, not a library.** `Makaretu.Dns.Multicast` has had no release since
2019; its fork (`Makaretu.Dns.Multicast.New`) since 2024-11. Either would decide how probing and conflicts
behave — the part the acceptance criteria are about — from code we would have to read and then trust. For
one host name and two services, RFC 6762/6763 is small: about 1,200 lines, comments included, in
`Gleanvolt.Infrastructure/Mdns` (a message codec, a transport, a responder). Left out, as unneeded for one
appliance on a home LAN: simultaneous-probe tie-breaking (two instances started in the same quarter
second may both back off), random answer delays, truncation and the IPv6 transport (AAAA records are
still answered, over IPv4).

**Found on the real network, and the consequences accepted:**
- **Probes are answered by multicast, never unicast to port 5353.** A unicast answer to port 5353 reaches
  one of the sockets sharing that port on the asker's machine — often avahi's or Chrome's — so a second
  instance on the same machine never saw the name was taken. Legacy resolvers (asking from another port)
  still get a unicast answer.
- **Our own echo is recognised by its bytes, remembered for one second.** Multicast loopback stays on, so
  that avahi on the same machine hears us; comparing source addresses cannot tell our echo from a second
  instance on the same machine. With a longer memory, that instance's probes — byte-identical, since it
  has the same addresses — were taken for our own and ignored.
- **An answer carries only the addresses of the interface the query came in on.** Asked from the machine
  itself, avahi queries every interface, Docker bridges included, and may pick a 172.x address; asked
  from the LAN, the answer is the LAN address (verified from another machine).
- **Registered by the host a process builds** (`AddGleanvolt(WebApplicationBuilder)`), not in the
  service registration test hosts share, so a test run never multicasts on its network; after setup
  mode's worker removal, so it runs in setup mode.

---

## 2026-11-09 — Discovery finds the SCharger by its voltages and a go-e by its API

**Context.** [Issue #353](https://github.com/mpospisil/gleanvolt/issues/353), the last step of charger
drivers, as #324 was for the Huawei inverter.

**Decision — the SCharger is the last Modbus check.** It keeps no serial number and no model name, so after
the SolaX serials and Huawei's model name have failed, the scan reads `0x1000`–`0x1005` and takes a mains
voltage on L1 (the driver's own probe range) for an SCharger. L2 or L3 live picks `huawei-22kt`, L1 alone
`huawei-7ks`; a 22KT on one phase reads as a 7KS, and the note says to check the label. A device with a
SolaX serial never reaches this check.

**Decision — a go-e is asked on a web port, through its driver's probe.** Port 80 is already scanned for
the SolaX dongle's page. A host that answers HTTP and is not a dongle is asked for go-e's filtered
`/api/status`, on a read-only client; only a recognised answer is reported (finding `GoeCharger`, no unit
id, driver `goe`). Routers and printers, and a go-e with its API off, say nothing: every LAN has web
servers, and a row for each would bury the devices.

**Decision — a found charger brings its brand.** `DiscoveredDevice.Driver` now names the charger driver too,
and a SolaX charger maps to `solax` as a SolaX inverter does. The wizard's **Use as charger** fills the
brand through the form's own drop-down logic, and only for a device the scan found as a charger. A charger
found over HTTP is offered only as the charger, and leaves the unit id alone. The `.env` lines carry
`Pv__Chargers__0__Driver` when it is not SolaX, and no unit id for a go-e.

---

## 2026-11-09 — go-e over its HTTP API: reads are marked, a pause is the force state, and two keys are written

**Context.** [Issue #352](https://github.com/mpospisil/gleanvolt/issues/352), the first charger reached over
HTTP. The source is go-e's API v2 documentation ([goecharger/go-eCharger-API-v2](https://github.com/goecharger/go-eCharger-API-v2)):
`/api/status?filter=…` reads, `/api/set?key=value` writes, both GETs. evcc's go-e driver was read to confirm
which keys it uses (`car`, `alw`, `nrg[11]`, `frc` 1/2, `amp`); no code was taken from it.

**Decision — reads are marked, not writes.** Modbus has separate function codes; go-e's writes are GETs. The
driver builds every read with `ChargerHttp.Read`, which marks the request, and the host's dry-run client
(`ReadOnlyHttpHandler`) passes only marked GETs. An unmarked request is dropped with a warning and answered
`{}`, as `ReadOnlyModbusClient` drops a write. A driver that forgets the mark is refused, never let through,
and the conformance suite counts any unmarked request as a write, so "reading writes nothing" checks the mark.

**Decision — the host builds one `HttpClient` per controlled charger**, keyed as the Modbus client is, base
address `http://host:port/`, a 5 s timeout. A Modbus family never resolves it. The driver's `Defaults` give the
port (80) to the resolver and the Settings placeholder; the unit id and spacing are unused. In setup mode the
client refuses every request. "Test connection" probes over HTTP on a read-only client, with its own messages
(the run-mode wording is Modbus's).

**Decision — status from `car` and `alw`.** 1 Available, 2 Charging, 5 Faulted, 0 and null Unknown. 3 (waiting
for the car) is Preparing while `alw` is true, and 4 (finished, car connected) SuspendedEV; with `alw` false both
are SuspendedEVSE, because the charger is holding the car and our own stop must never read as "the car is full".
`frc` On is "charging allowed"; Neutral is not, because then the owner's own logic is in charge.

**Decision — a pause is the force state Off, and the driver remembers it.** The charger refuses a setpoint
below 6 A, and the control loop pauses by writing 0. So `SetCurrentAsync` below the minimum writes `frc=1` and
the driver keeps "paused": settings then read allowed at 0 A, which is what the loop wrote, and the next
setpoint of 6 A or more writes `amp` and `frc=2` in one request. A start under a pause leaves it off; a pause
under a stop writes nothing. After a restart the memory is gone and a paused charger reads as stopped; the
controller starts in Off, so the next start rewrites both. The shared suite gained "a pause reads back as
allowed at the pause current", which SolaX and the SCharger already met.

**Decision — two keys are ever written, and only on a change.** API v2 documents no transient current: v1's
`amx` is gone, `tcl` has no documented type, and `amp` and `frc` are both configuration the charger keeps. So
the driver writes `amp` and `frc` and nothing else (no `psm`, no `ama`), the setpoint only past the threshold,
and the shared suite gained "a steady control loop writes nothing", twenty polls with no write. Whether the
charger's flash minds `amp` at the loop's rate is for a tester to confirm (#354); evcc writes the same key.

**Decision — phase switching is reported, not commanded.** `CanSwitchPhases` is true and `psm` is in the
recording; the command is a follow-up, as the epic's decision 3 allowed.

**Decision — the HTTP recording.** `HttpDump` (`gleanvolt-http-dump`) holds each request's JSON body by path and
query; `HttpSnapshotSpec` names the requests, and `IEvChargerDriverFactory.HttpSnapshot` (default null) gives
it. Settings → charger → "Save register snapshot" saves `gleanvolt-http-goe-charger-<time>.json`. The driver's
filter leaves out the serial number, Wi-Fi and cloud keys, so there is nothing to redact. The charger suite is
now `ChargerConformanceTests<TFactory, TRecording>`, with a Modbus and an HTTP subclass each adding its
snapshot checks; existing driver tests did not change.

**Decision — one driver id, `goe`, 6–32 A, three phases.** An 11 kW unit (`var` 11) or a lower `ama` caps the
setpoint from the last status read. **Expected tier**: every fixture is synthetic, until a tester's snapshot.

---

## 2026-11-09 — Huawei's SCharger: two driver ids, no status, and a setpoint in kilowatts

**Context.** [Issue #351](https://github.com/mpospisil/gleanvolt/issues/351). The register source is Huawei's
*Northbound Modbus-TCP Interconnection Protocol for AC Chargers* V1.0 (2023-08-04). Its whole signal list
is the phase voltages and currents, the total power in tenths of a kW, a maximum charge power in tenths of a
kW, and a charging control (standby, pause, resume). There is no status, no model and no serial number.
The EMMA's interface gives the model and energy, but no power, status or control. The findings are on the
issue.

**Decision — power or current reads Charging, anything else Unknown.** No car and a car waiting both read
0 W. `Available` would say the car is gone, and the controller acts on that. `Unknown` is never taken for
a car that is gone (`IsCarKnownDisconnected`). `EvChargerCapabilities.ReportsStatus` (default true, false for
the SCharger) says which kind a family is. The conformance suite expects `Unknown` where it would otherwise
expect `Available` or a plugged-in state.

**Decision — one driver id per model: `huawei-7ks` and `huawei-22kt`.** A factory's capabilities are fixed,
and the two differ in phase count. Two factories keep the contract unchanged, and the configuration check
then refuses `ChargeControl:Phases: 3` on the single-phase model.

**Decision — the setpoint converts at the control loop's phases and voltage.**
`EvChargerDriverOptions` gains `Phases` and `NominalVoltage`, which the host fills from `ChargeControl`. A
one-phase car on the 22KT draws on one phase. Converting at three would write three times the power, and
the car would take up to its own limit. Writes are capped at the protocol's 22.0 kW.

**Decision — the probe reads phase L1's voltage.** It is recognised when it is a mains voltage (180–265 V).
The SUN2000 and the SolaX inverter and charger keep nothing at `0x1000`, so they refuse the read.

**Decision — Expected tier, readings only.** Start, stop and the setpoint are implemented as the protocol
describes. Nobody has confirmed them on hardware. Owners in evcc's tracker report port 502 refused on
2023/2024 firmware. Every fixture is synthetic until a tester (#354) records one. Behind an EMMA the
charger is the EMMA's to manage.

---

## 2026-11-09 — Charger snapshots go through the controller's own connection, and every charger driver passes one suite

**Context.** [Issue #350](https://github.com/mpospisil/gleanvolt/issues/350), as #319 was for inverters. The
SolaX charger serves one Modbus client at a time: its snapshot for #319 could only be taken with the
controller stopped.

**Decision — one snapshot service for both devices.** `IInverterSnapshot` became `IDeviceSnapshot`, which
takes the device role; the charger's snapshot reads the configured charger driver's `RegisterSnapshotSpec`
on the controlled charger's keyed client, so it queues behind the poll loop instead of opening the second
connection the charger drops. Settings shows **Save register snapshot** under the charger as well as the
inverter; the file is `gleanvolt-registers-<driver>-charger-<time>.json`. A charger driver without a spec
(one reached over HTTP) is refused with a message that says so.

**Decision — the HTTP recording waits for go-e.** The issue foresaw a second dump format for HTTP drivers.
No such driver exists yet, so the format would be designed against nothing; it comes with go-e (#352), and
the conformance suite is Modbus-only until then.

**Decision — `EvChargerDriverConformanceTests<TFactory>`** in `Gleanvolt.Devices.Testing`, on three recordings
(idle, a car plugged in and waiting, charging) and another family's. Idle reads `Available` and about 0 W;
plugged in reads a connected state with about 0 W; charging reads `Charging` and positive power, and no
reading exceeds the capabilities' current times phases times 250 V, which catches a power in the wrong unit.
The setpoint is written on a change and not otherwise, and in dry-run reads back clamped to the capabilities.
Start and stop each write, and write different things; they read back, and leave the setpoint alone. The
issue said start and stop "write only on a change", but #348 made `SetChargingAllowedAsync` unconditional
(stop must stop whatever the device already says), so the suite holds drivers to the contract. Dry-run writes
nothing, reading and probing write nothing, the probe refuses the other family, and the snapshot covers every
register read and keeps only the serial prefix. The serial-redaction and coverage checks are shared with the
inverter suite.

**Decision — SolaX's charger fixtures start synthetic, as the inverter's did.** Their input registers are the
reference charger's real idle read (from #319's swapped-address recording) with RunMode and power set to the
state; the holding registers were never read and are made up. The other family is the real SolaX inverter
recording. Real charger snapshots replace them once the button is deployed.

---

## 2026-11-09 — The charger driver is chosen in configuration, and the charge limits are checked against it

**Context.** [Issue #349](https://github.com/mpospisil/gleanvolt/issues/349), as #318 was for inverters.
After #348 the charger sat behind a driver contract, but the host always picked SolaX.

**Decision — `Pv:Chargers:0:Driver`, beside the charger's other keys.** The issue said
`Pv:Charger:Driver`, but chargers are a list (`Pv:Chargers:N:…`), and a driver is per charger. Empty means
`solax`; values are lower-cased; an id no registered driver has is a configuration problem that lists the
ones there are. The resolved id is on the charger's `PvDeviceInfo.Driver`, and the driver's
`ModbusDefaults` fill an empty port and unit id, so `appsettings.json` no longer fixes 502 and 1 for the
charger. Compose passes `PV_CHARGER_DRIVER` (and `PV_INVERTER_TOPOLOGY`, which #322 left out).

**Decision — the charge limits are a rule on the driver's capabilities.**
`PvSystemRules.CheckChargeLimits` refuses `ChargeControl:MinChargingCurrentAmps` below the family's lowest
setpoint, `MaxChargingCurrentAmps` above its highest, and `ChargeControl:Phases` above the phases it
supplies. `ChargerDrivers.CheckLimits` runs it from the resolver and the setup status, so a start, the
setup page and a Settings save refuse the same thing. Today's defaults (6–20 A, one phase) pass for SolaX
(6–32 A, three phases).

**"Test connection" for the charger is the driver's probe,** on a read-only client, as the inverter's is.
Settings and the wizard get a **Charger brand** drop-down; the port and unit id placeholders follow the
selected driver. `SiteResponse` gains `ChargerDriver`.

## 2026-11-09 — The charger is a driver behind a contract, and start and stop are one switch

**Context.** [Issue #348](https://github.com/mpospisil/gleanvolt/issues/348), the first step of charger
drivers ([#347](https://github.com/mpospisil/gleanvolt/issues/347)), as #317 was for inverters. The SolaX
X3-HAC was compiled into Core and Infrastructure: `EvChargerMode` (its use-mode register) and
`EvChargerRegister` sat in `Core.Enums`, `EnergyStateReader` read its registers, and `EvChargerControl`
wrote them.

**Decision — the contract, in `Gleanvolt.Devices.Abstractions`.** `IEvChargerDriver` has `ReadAsync`
(status, power in W, setpoint in A, and the family's mode name for display), `ReadSettingsAsync` (what the
control loop compares against), `SetCurrentAsync`, `SetChargingAllowedAsync` and `ProbeAsync`, and
`EvChargerCapabilities` (min, max and pause amps, phases, phase switching, whether there is a use-mode).
`IEvChargerDriverFactory` makes one from an `EvChargerConnection`. `EvChargerStatus` moved there too: it
is OCPP's status names, and mapping onto it is each driver's job. A charger that cannot be read is still
`Unknown`, never a car that is gone: the driver throws, and `EnergyStateReader` reports `Unknown`.

**Decision 1 — start and stop are `SetChargingAllowedAsync(bool)`** (the epic's option A). SolaX maps it
to Fast and Stop. `EvChargerSettings` carries `ChargingAllowed`, which is what every controller and
`ChargerOwnership` now read instead of "the use-mode is Fast". Eco and Green are SolaX's, read as a mode
name for the log and never written. Keeping `EvChargerMode` in the contract (option B) would have made
every other family pretend to have SolaX's four modes.

**Decision 2 — the connection is transport-neutral** (option A). `EvChargerConnection` holds a Modbus
client or an `HttpClient`, and the factory says which it needs (`Transport`), so go-e's HTTP API v2 fits
without changing the contract. The host owns both. Only Modbus is built today.

**Decision 3 — phase switching is a capability now, a command later.** `CanSwitchPhases` is in
`EvChargerCapabilities`, so configuration can be checked against it; the command arrives with go-e (#352),
the first family that has one.

**What moved, unchanged.** `SolaxChargerDriver` in `Gleanvolt.Devices.Solax` holds the register map, the
setpoint's hysteresis, dry-run's simulated values, and the encodings. `IEvChargerControl` stays in Core as
the control loop's narrower view, and `EvChargerControl` is now a pass-through to the driver. Start and
stop are still written on transitions only, by the actions and the coordinator. Log lines are the same,
except the two ownership reasons, which say "not allowed to charge" instead of "not Fast", and a failed
start or stop, which no longer names the use-mode. The tests
still describe the charger in SolaX's words (a test-only `SolaxMode`), because "left alone in Green" says
what they are about. The driver is always SolaX until the configuration can name one (#349).

---

## 2026-11-09 — The SolaX probe also asks for the serial number's model prefix

**Context.** [Issue #319](https://github.com/mpospisil/gleanvolt/issues/319). The SolaX inverter probe
("Test connection", and the conformance tests) read one input register, `0x001C`, and accepted any value
of 100 or less as a state of charge. The synthetic charger fixture put 4096 there. The real one, taken
from the reference installation's X3-HAC, reads **24**: the probe would have taken the charger for an
inverter, which is the swapped-address mistake it exists to catch.

**Decision.** After a plausible state of charge, the probe reads the first two holding registers at
`0x0000`, where the inverter keeps its serial number, and recognises the device only if they hold a
4-character model prefix (upper-case letters or digits, e.g. `10K0`). The charger refuses that address,
and a refusal reads as "not recognised", not as an error. Four characters is also what a register
snapshot keeps (`SolaxInverterDriver.ModelPrefixLength` drives both), so the probe still recognises the
committed, redacted recordings. The LAN scan already identified devices by their serial number and is
unchanged.

**Taking the charger's snapshot.** The charger serves one Modbus client at a time: a second connection
is dropped on its first request. Its recording was read with the controller stopped for about a minute.

---

## 2026-11-09 — The Huawei hold is a lasting setting, so its original is kept on disk

**Context.** [Issue #323](https://github.com/mpospisil/gleanvolt/issues/323). Huawei has no lapsing
power-control command like SolaX's. The hold writes the battery's maximum discharging power (`47077`,
uint32) as 0, as evcc does, and the original back to release. If Gleanvolt dies in between, the battery
stays blocked.

**Decision — the driver keeps the original through the host, not the disk.** `IDriverStateStore` is in the
contract and `InverterDriverOptions.State` carries it. The host's `DriverStateFile`
(`BatteryHold:StatePath`, default `data/inverter-state.json`) writes atomically and flushed to disk, and
throws on failure. The hold stores the original *before* writing 0, so a failed store means no write.
The file exists only while a hold is on.

**Decision — three restore paths.** The hold is released when the controller releases it. It is also
released on a normal stop, through a new `IBatteryDischargeControl.ReleaseOnShutdownAsync`: a default
no-op that SolaX keeps, because its command lapses, and that `PollingService.StopAsync` calls when the
hold is enabled. And it is restored on the first reconciliation after a start: with an original stored,
a register at 0 and no hold due, the original goes back; a hold still due carries on; a register no
longer at 0 means someone else restored it, and the stored value is dropped. A register already at 0
with nothing stored is never treated as ours: 0 is never stored as an original, and that register is
left alone on hold and on release.

**Decision — only on a change, and arming spaced.** A steady state reads and writes nothing. Whether
`47077` lives in EEPROM is unknown, so arming waits at least one minute after the last write. Releasing
never waits. The controller's active-power target is not used: the register is a limit, and the hold
blocks discharge outright.

**Untested.** `HasBatteryHold` is true, so the existing `BatteryHold:Enabled` and `DryRun` (default on)
gate it as they gate SolaX's. Docs list it as Untested until a tester's dry-run and live run (#325).

## 2026-11-08 — Huawei behind an EMMA: two unit ids on one connection, and a topology per driver

**Context.** [Issue #322](https://github.com/mpospisil/gleanvolt/issues/322). Newer Huawei installations
have an EMMA energy manager. Gleanvolt then talks to the EMMA: the grid from its own sensor on unit 0,
PV and the battery from the inverter through it, on the unit id the EMMA assigned. The EMMA resets any
second Modbus TCP client.

**Decision — `IModbusClient.ForUnit`.** A view of the same connection addressed to another unit id:
the one socket, the one request gate and the one spacing, so the EMMA is never opened twice. It is a
default interface method that throws, so a client that cannot do it (and every test fake) needs no
change. `ModbusTcpClient`, `ReadOnlyModbusClient` (still unable to write on any unit),
`NotConfiguredModbusClient` and `ReplayModbusClient` implement it. A register dump keeps other units'
tables under `units`, and a `RegisterRange` can name a unit, so a snapshot behind an EMMA replays.

**Decision — the topology is the driver's to declare.** A factory lists the ways its inverter is reached
(`Topologies`; Huawei: `dongle`, `emma`), the first being the default, and `Pv:Inverter:Topology` picks
one. The rules refuse a value the driver does not list, and any value for a driver reached one way.
Settings shows the field only for a driver with topologies, so nothing in the page knows it is Huawei
except the EMMA's one-client note. `Pv:Inverter:UnitId` keeps meaning the inverter's unit id; the EMMA's
is fixed at 0. `IInverterDriverFactory.SnapshotFor(options)` lets the snapshot follow the topology: behind
an EMMA the inverter's meter block is replaced by the EMMA's grid block.

**Not done here.** Finding the inverter's unit id by trying ids belongs with discovery (#324). The EMMA's
grid sign is assumed to be the meter's until a tester's dump confirms it (#325).

## 2026-11-08 — Huawei SUN2000 readings, and what a slow gateway needs from the host

**Context.** [Issue #320](https://github.com/mpospisil/gleanvolt/issues/320), the first Huawei driver: a
SUN2000 M1/MAP0 hybrid through the SDongle. Nobody on the project has one, so it ships in the "Expected"
tier with readings only, from Huawei's interface definitions and evcc's `huawei-sun2000-hybrid.yaml` (MIT).

**Decision — three reads a poll, holding registers, high word first.** PV input power (`32064`), the meter
(`37113`) and the battery block (`37760`–`37766`: state of charge to charge/discharge power) are in three
ranges. The meter counts export as positive and is negated; the battery already counts charging as
positive. A negative PV input (standby draw at night) reads as zero. No battery hold, so the host runs
its `NoBatteryHold`, which never writes; and no output per phase, so `UnmeteredGridPhase` is refused for
`huawei` by the existing capability rule.

**"Device busy" is the driver's to repeat.** The SDongle answers Modbus exception 0x06 when a request
arrives while it is still forwarding another. `ModbusDeviceException.IsBusy` names it, and the driver
waits 1 s, then 2 s, and repeats; a third busy answer fails the poll. The client still drops the connection
on it, as on every failed exchange (2026-07-29): an exception response cannot desynchronise the stream, but
relaxing that rule is not this driver's call, and a reconnect after the odd busy answer is cheap.

**Reconnect backoff is a family default, off for SolaX.** `ModbusDefaults.ReconnectBackoff` reaches
`DeviceConfig` like the request spacing does. With it set, a failed connect blocks the next attempt for the
backoff, doubling with each further failure up to 2 minutes, and a successful connect starts it over. A
dongle that takes few clients does not recover while it is reconnected to every 5 s. Only a failed connect
counts: a failed exchange still reconnects at once. Huawei sets 5 s, and 1 s between requests; the 5 s
request timeout is the client's default. SolaX keeps 0, so nothing changes on the reference installation.

**The probe reads the model name, then the state of charge.** Recognised when the name starts with
`SUN2000` and the state of charge is a percentage. A device that keeps nothing at `30000` refuses the read,
which "Test connection" reports as no answer.

**Synthetic dumps until a tester's.** The fixtures are generated from the interface definitions and say
so. Both signs are exactly what they cannot prove; a real snapshot (#325) replaces them before the family
moves above "Expected".

## 2026-11-08 — Drivers are tested against recordings of real devices

**Context.** [Issue #319](https://github.com/mpospisil/gleanvolt/issues/319). Huawei support (#316) will
be written by people without the hardware, and tested by people without the code.

**Decision — a recording is the test basis.** A `RegisterDump` is a JSON file of a device's holding and
input registers, keyed by hex address, with the driver id, the configured model, the Gleanvolt version,
the time and a note on what was happening. `ReplayModbusClient` answers from one. An address the dump
lacks is refused with "illegal data address", as the device refuses it. Writes are recorded, never read
back. `InverterDriverConformanceTests<TFactory>` holds every driver to the same checks against its
recordings: import and charging are positive, readings are in range, capabilities match behaviour, dry-run
and steady state write nothing, release writes, the probe refuses another family, and the snapshot covers
everything the driver reads.

**`ModbusDeviceException` in the contract.** A driver has to tell "this family keeps nothing there" from
"nothing answered" without knowing NModbus. `ModbusTcpClient` now translates NModbus's `SlaveException`
into it, still invalidating the connection first, as every failed exchange does. The LAN scan catches the
new type. The replay throws the same type, so a driver's error handling is tested exactly as it runs.

**The snapshot is a Settings button, not a tool.** Testers already have the web UI, and the owner prefers
operator features there. Each factory names its ranges and where its serial number is
(`RegisterSnapshotSpec`). The host reads them on the inverter's own client, so the read waits its turn
with the poll loop rather than opening a second connection. The serial number is cut to its model prefix
before the file reaches the browser. The button is offered on Settings only to a logged-in UI, and never
in the wizard, where there is no running inverter.

**The kit lives under `tests/`.** `Gleanvolt.Devices.Testing` ships nothing, so it stays out of the image
and the packages until the contract is published with it (#316, out of scope).

## 2026-11-08 — The driver is its own field, and the host tells the rules which drivers exist

**Context.** [Issue #318](https://github.com/mpospisil/gleanvolt/issues/318). With SolaX behind a driver
contract (#317), the configuration needs a way to name the driver.

**Decision — `Pv:Inverter:Driver`, not `Model`.** One driver covers every model of a family that shares
its registers (every SUN2000 hybrid, every SolaX G4), so selecting by model would need an alias list that
grows with each model sold, plus a migration for the free text already saved in `Model`. Empty means
`solax`, so no existing configuration changes. `Model` stays a label, and its doc comment no longer
promises to become a selector.

**The rules stay in Core and are handed the drivers.** `PvSystemRules.Resolve` takes the known drivers as
`InverterDriverInfo` (id, display name, Modbus defaults, capabilities), the same way it already takes the
inverter's device id. Core cannot see the driver assemblies, and must not, because the portal links it.
The host's one list, `InverterDrivers`, feeds the rules, the container and the Settings drop-down, so a
driver added there exists everywhere at once. An unknown id is an ordinary configuration problem: a
startup failure naming the known drivers when headless, a problem on the inverter step in setup mode.

**The driver supplies the address defaults.** An empty `Port`, `UnitId` or `MinRequestInterval` takes the
driver's `ModbusDefaults`. The shipped `appsettings.json` now leaves the inverter's port and unit id
`null`, because explicit `502`/`1` there would have overridden every driver's defaults. For SolaX the
effective values are unchanged.

**Capabilities are known before a driver exists.** The factory declares them, so a blind grid phase
configured for a driver with no per-phase output is refused when it is saved, rather than discovered at
the first poll. That closes the gap #317 left with a warning.

## 2026-11-08 — The inverter is a driver behind a contract, in assemblies of its own

**Context.** [Issue #317](https://github.com/mpospisil/gleanvolt/issues/317), the first step of Huawei
support ([#316](https://github.com/mpospisil/gleanvolt/issues/316)). SolaX was compiled into
Infrastructure and Core: its register enums sat in `Core.Enums`, `EnergyState.FromRawRegisters` decoded
SolaX raw values, and `EnergyStateReader` did the block read.

**Decision — two new assemblies.** `Gleanvolt.Devices.Abstractions` holds the contract: `IModbusClient`,
`IInverterDriver` and its reading, `IInverterDriverFactory`, `IBatteryDischargeControl` with
`BatteryHoldState`, and `GridPhase`/`PhaseWatts`, which the reading carries. It references nothing.
Core references it, not the other way round, so it can later be published on its own for third-party
drivers. `Gleanvolt.Devices.Solax` holds the register map, `PowerControlPayload`, the decoding, and
`BatteryDischargeControl` as the driver's hold. The compiler enforces the boundary: Core no longer
compiles against a SolaX type. Folders inside Infrastructure would have been cheaper, but the boundary
would have leaked quietly.

**One contract, fixed units and signs.** A driver returns watts and percent, with grid import positive
and battery charging positive. `EnergyStateReader` composes: driver, then charger (best-effort, as
before), then the blind-phase correction when the reading has per-phase output, then `EnergyState`.
Nothing past the driver knows the brand.

**The host owns the client.** A driver is handed the inverter's client as registered: read-only unless
the battery hold is enabled and out of dry-run. Its factory takes `ILoggerFactory` from the container
rather than through the contract, which keeps Abstractions free of even the logging package. "Test
connection" builds a driver on a read-only client for the address under test and asks its probe.

**Kept as it was:** log text (the default Serilog template has no source context, so moving a class to a
new namespace changes no line), entities, the API and configuration. The grid-register debug line now
comes from `Gleanvolt.Devices.Solax`, so that is the category to raise to Debug.

## 2026-11-04 — A phrase is stored, and a configuration problem carries one

**Context.** [Issue #292](https://github.com/mpospisil/gleanvolt/issues/292), the rest of the service
text the web UI shows: the car's feeds and sign-in, the secret store, settings validation, and the
marks on a session's chart.

**A phrase is persisted, so it is tagged.** `PhraseArg` is a `[JsonPolymorphic]` type with a `type`
discriminator. Untagged, an abstract argument wrote as `{}` and could not be read back: since #290 a
session's opening plan carries a phrase, and every session read would have thrown. A plan written that
way is read without its phrase. Session events keep theirs in `session_events.detail_phrase_json`
(store schema v5), and the published document's schema is 5. An event recorded before keeps its
English, which is what was said at the time.

**Validation problems are `ConfigurationProblems`**, a `List<string>` that can also carry a phrase per
problem, so the startup refusal and every caller that only wanted sentences read it as before. The
resolvers throw `ConfigurationRefusedException`, an `InvalidOperationException` with the same message
that keeps the problems: a settings page used to split that message back into lines and would have
lost the phrases doing it.

**What stays English is quoted, not translated**: a manufacturer's or portal's own answer, an
operating system's error, the VW Group portal client's diagnostic detail. Each is an argument of a
translated sentence (`PhraseArg.Text`), never the sentence.

## 2026-11-04 — The web UI is translatable; everything below it stays invariant English

**Context.** [Issue #290](https://github.com/mpospisil/gleanvolt/issues/290). The UI was English
literals, and the process was pinned invariant by a module initializer that happened to live in
`Gleanvolt.Web`: services were culture-free by accident of which assembly loaded first.

**Decision — localization is the web UI's alone.** `Gleanvolt.Worker` pins the process to the
invariant culture as its first lines. Request localization runs for every path except `/api`, so a
page and the circuit it opens are in the viewer's culture and nothing the API, MQTT, Home Assistant
or the logs say ever is. CA1305 is an error in Core, Infrastructure, Api and Hosting, and every
formatted interpolation there is `FormattableString.Invariant`: a service method a page calls runs on
that page's circuit, in its viewer's culture, and an `{x:F1}` there used to write "6,0kWh".

**Per browser, by cookie, then `Accept-Language`, then English.** Two people on one roof may read
different languages. The picker appears only when there is more than one language to pick.

**`.resx` with generated, public, typed accessors** (`DashboardText.Title`), one file per area,
rather than `IStringLocalizer` by key: a missing key is a compile error, and the narratives — static
classes with nothing to inject a localizer into — read text the same way the pages do. Public only
because DataAnnotations reads messages from public properties.

**Whole sentences with numbered placeholders**, never fragments glued around a value; markup inside
a sentence is a placeholder too (`Localized.Rich`), so a translator can reorder it and cannot break
it. Counted phrases carry one/few/other forms, because Czech is the first language after English.

**A service says things as a `Phrase` beside its English** — a key and typed arguments (an energy in
Wh, a moment, a span) — and the UI writes the numbers. The English stays what the log and the API
carry; a key the UI does not know shows that English rather than nothing, so a phrase can ship before
its translation. A phrase is excluded from a record's equality where it restates a string field.

**A render the poll asks for runs in the poll thread's culture.** Found on a live circuit, not in a
test host: a pseudo-localized page turned English with the first poll. Components that follow an
event capture the viewer's culture on their circuit (`ViewerCulture`) and apply it inside the
dispatched work, never on the calling thread.

**Guards.** A pseudo-locale (`qps-ploc`) generated from the English, built in every configuration but offered only in Development, which each page's
fixture renders once and fails on any plain English outside a translated string; key, placeholder and
plural-form parity for every translation; every enum the UI names has every value named; every phrase
key a service uses has a template.

## 2026-11-02 — The Pi's containers run on the host's network, and the broker can be anywhere

**Context.** The 2026-08-02 record below put the three services on a compose network and kept the
broker off the LAN. Two things followed that fit only that all-in-one layout
([issue #268](https://github.com/mpospisil/gleanvolt/issues/268)). The controller cannot see the LAN
it runs on: its only interface is the container's own `172.x`, so anything that works out the LAN's
range from the interfaces finds Docker's network (`gleanvolt-discover` today, the scan on `/pv-system`
next). And `HomeAssistant__BrokerHost` was pinned to the service name `mosquitto`, so adding only the
controller beside an existing broker meant editing the compose file.

**Decision — `network_mode: host` for all three services**, not only the controller. With the
controller alone on the host it would reach a bridged broker through a published `1883` anyway, so the
broker's port is on the LAN either way; doing all three keeps one rule. It is also Home Assistant's own
recommended way to run in Docker. **This supersedes Decision 5's "no host port" for the broker.** The
part that mattered, authentication, stays: the broker refuses anonymous clients, and a broker other
devices use has to be reachable.

**One broker address, `MQTT_BROKER_HOST` (default `localhost`)**, feeds both MQTT links.
`VEHICLE_BROKER_HOST`/`_PORT` still win for the car's link when set, so no existing `.env` changes.

**The name `mosquitto` keeps resolving for Home Assistant** (`extra_hosts: mosquitto:127.0.0.1`).
Home Assistant stores its broker address in `.storage`, and every existing install has `mosquitto`
there; without the mapping an upgrade would silently cut it off from the broker.

**The discover tool's container warning stays, but not on the host network.** A container on the
host's network sees the host's Docker bridges (`docker0`, `br-…`); a bridged one never does. So a
bridge in the interface list means the LAN interface beside it is real.

Consequences:

- `8090`, `1883` and `8123` are the Pi's own ports. A second program on one of them is a crash loop
  with "address already in use" in that service's log; the deploy README's troubleshooting says how
  to find it. A host that already runs its own broker or Home Assistant wants the controller-only
  deploy with `MQTT_BROKER_HOST`, not a second copy.
- Docker Desktop on Windows is untouched: `Dockerfile.windows` is a Windows container, not this
  compose file.

---

## 2026-11-02 — Sun only on a targeted charge, from the web UI and Home Assistant

**Context.** The #249 record below left one case API-only: *"this much from the sun, and I'll accept
falling short"*, which is `Targeted` with `maxGridEnergyWh: 0`. Someone using the web UI or Home
Assistant could not ask for it ([issue #251](https://github.com/mpospisil/gleanvolt/issues/251)).

**Decision — one boolean, not a grid budget.** The useful choices are "grid allowed" and "sun only". A
kWh cap would put a third number beside the amount and the departure, and it is one the owner can't
easily estimate, so it stays API-only. **Sun only** is a checkbox on the *Targeted* tab and the
`target_sun_only` switch in Home Assistant, and maps to `TargetedChargeConstraints.SunOnly`
(`MaxGridEnergyWh: 0`). Unticked leaves `Constraints` null, as before.

**All three surfaces compose through `TargetedChargeRequestFactory`**, which now takes the constraints.
The API passes its full `editable` set, and the form and HA pass sun only or nothing. Home Assistant's
**Activate target** used to build its request by hand; it goes through the factory now too. So it also
refuses a departure past `MaxHorizon`, as the form and the API already did.

**Sun only rules out Just in time.** Holding the last stretch back to the departure, with no grid to
make up a cloudy hour, can only lose sun. The form greys the choice out and says why. HA can't grey a
select, so the press charges as `Cheapest` and logs a warning. The factory does not refuse the
combination, because the API has accepted it since #128 and the MCP server relies on that.

Consequences:

- Nothing new while it runs. With nothing planned from the grid `plan.ImportsFromGrid` is false, so
  the grid bridge never arms; a test now pins that on sun too weak for the charger's floor.
- A cloud the 3-minute average hasn't caught up with can still import a little while the car runs at
  its floor. The hint says "close to none", not zero.

---

## 2026-10-26 — Forecasted, until full: one session over several days, and the one mode that survives a restart

**Context.** A car left at home over a weekend or a week rarely fills on one sunny afternoon, and
`Forecasted` ended itself at nightfall as `NoSunLeftToday` (#280), so the owner had to start it again
every morning ([issue #279](https://github.com/mpospisil/gleanvolt/issues/279)).

**Decision — an option, *Until full*, that changes one step.** With it on, the end of the day stands the
charger down instead of ending the mode: `ChargerWait.DayIsOver` returns a stand-down, through the same
wait rule as every other wait, rather than the ending. Nothing else in the controller knows about it: by
day the plan, floor, loan, dwell timers and final guard are unchanged, and the live-solar fallback
without a usable forecast reads the same flag, so it stands down through the night too. The morning
re-arm is the new day's plan having a window and the sun clearing it, which is what re-arms a charger
stood down for sun already. The host sets the flag on the controller's input only while `Forecasted` is
the mode driving, so the rule cannot leak into Solar or SolarGrid, which share the step. The name says
when the session stops, which is what the owner is choosing; *multi-day* only says how long it might
take.

**The night's end is an estimate.** The outlook only covers today, so with the option on and today
spent, the provider reads tomorrow's first stretch that clears the mode's minimum from the cached
forecast, which reaches past midnight. That time is `WaitUntil`, for the surfaces to say "~09:40
(tomorrow's first window)", and decides nothing: a wait that long is a stand-down whatever the time.

**Decision 1 — persist the mode, but only this one (a).** The mode selector stays unpersisted, as it
was decided for every other mode: a restart never grabs the charger. A session meant to last a week,
though, is ended by any deploy or reboot. So a running
`Forecasted` session with the option on, and nothing else, is kept in `data/until-full.json`, written
when it starts and deleted when it ends, and on startup the mode is started again through
`ChargeActions`, the path a button takes, so the charger is armed in Fast and the first poll stands it
down again if it is night. Considered and not taken: (b), not persisting and warning on the Overview,
which leaves the owner to notice and start it again, the chore the option exists to remove. The
charger's Modbus link drops about 45 times a day, so a refused start is retried every poll for ten
minutes, the file kept meanwhile; after that the mode stays Off and the file follows it.
The file holds when the session started, so the day count carries on across a restart.

**The cost we accept.** The restored start writes Fast before the first poll can stand the charger
down, so at night a car can be offered current for one poll interval: the same moment the charger's own
plug-in start already gives it. The session history records the restart as a new session, as it does
for any restart; the day count is the one thing kept.

**Decision 2 — one session, not one per day.** Each night's stand-down and morning's re-arm are events
on it (#280), and the Overview's card reads *"Forecasted · until full · day 2"*. "Filled over three days"
is one story about one car, like "Forecasted, then FastNoBattery at 17:00".

**Decision 3 — no limit on days.** The car's own limit, unplugging, a takeover or Off ends it, and a
charger stood down costs nothing. An owner-set "give up after N days", with its own end reason, can be
added if one is wanted.

**The flag is a runtime setting** like low tariff only: seeded from `ChargeControl:Forecast:UntilFull`
and set from the web UI, the **Forecasted until full** switch and `PUT /charging/until-full`. The switch
is allowed past #89's guard on the same terms as the low-tariff ones: it only changes how a mode a button
started ends, and starts nothing.

**Later, not now.** SolarGrid ends on the same step and could take the same option.

---

## 2026-10-26 — Every mode waits and ends the same way

**Context.** Every mode talks to the same wallbox, but each one waited and ended in its own way, and
some got it wrong ([issue #280](https://github.com/mpospisil/gleanvolt/issues/280)). Held in Fast at
0 A, the wallbox ends the session itself after about seven minutes, reports `Finishing` and switches its
own use-mode to `Stop` (#135). On a full car it does the same in a single poll: `Charging / Fast` at full
power, then `Finishing / Stop / 0 W`, with no taper and no `SuspendedEv`. Either way the mode saw Fast →
Stop, and two minutes later `ChargerOwnership` filed it as `ChargerTakenOver`. All three
`ChargerTakenOver` endings in the Pi's logs for 13–26 October were a full car. Solar, Forecasted and
Targeted's wait for sun paused however long the wait, and Forecasted lost the charger this way every
evening.

**Decision — one rule for waiting (`ChargerWait`).** A controller decides only "not now", and until
when if it knows. The helper picks the action: a **pause** when the next change is under 15 minutes
away, a **stand-down** when it is 15 minutes or more, or unknown, and a stand-down for any pause that
has already lasted **5 minutes**. Fifteen minutes is SolarGrid's existing figure (`StandDownAfter`,
moved here): long enough that a cloud inside a sunny period or a forecast period a few minutes off
costs no use-mode writes. Five minutes sits under the wallbox's timeout of about seven with a poll or
two to spare, so a short wait that keeps getting longer ends in our `Stop` and not the wallbox's.
`TariffWait` goes through it, and SolarGrid's waits with it. A charger already stood down stays down
until a charge re-arms it; going back to Fast only to sit at 0 A would be two writes for nothing.

**The cost we accept.** "Unknown" includes every wait with no forecast behind it, so `Solar` without a
forecast, and SolarGrid with an unusable one, now stand the charger down on the first cloud instead of
pausing it: two use-mode writes per cloud rather than two setpoint writes. With a forecast, a dip inside
a sunny stretch is still a pause, for up to five minutes.

**Decision — appointments are one-way, waits are not.** The fast mode's deferred start and the targeted
mode's held tail were already stood down, and their release latches (`WaitAlreadyReleased`) so a start
time recomputed from a rising charge rate cannot stand the charger down again seconds after starting
it. Now that a targeted charge can also be stood down overnight for sun, a re-arm out of that wait
must not latch, or the held tail later that day would never be kept. A decision says which it is
(`ChargingControlDecision.Appointment`), and only an appointment's re-arm latches.

**Decision — one rule for "the car is full", in `ChargerOwnership.Check`.** Asked in this order:

1. The charger reports `Finishing` or `SuspendedEv`, the mode was asking the car to charge, the car was
   drawing on the poll before (`EvWasDrawing`, the last poll the charger answered), and we did not stand
   it down: `SessionComplete`, at once. Our own 0 A timeout reads the same, but after a pause with
   nothing drawing, which is what tells the two apart. This is before the ownership guard, because the
   wallbox has already left Fast by the time it is seen.
2. The ownership guard, unchanged.
3. An unplugged car, and the car drawing nothing for `CompletionDwell` while being asked to charge: the
   fallback for a wallbox that stays in Fast at 0 W. Fast, Targeted and SolarGrid each kept a copy of
   these; Solar and Forecasted had none, and now end on a full car too.

A mode's own endings come first: the energy delivered and the departure passed. For Fast that now
includes the ownership guard, so a met amount ends the mode even while a junk use-mode is read. Ending
writes nothing a takeover would not, two minutes later.

**Not known yet.** Whether an owner pressing Stop in the SolaX app looks the same as a full car, mid-
charge. If it does, that session is labelled "car full" rather than "taken over"; the mode ends either
way. To be checked once on the real charger.

**Decision — one rule for the end of the day.** Solar and Forecasted end themselves as `NoSunLeftToday`
once the forecast has nothing left today that clears what they can charge on, as SolarGrid did. The
outlook SolarGrid already built is now built for all three, each against its own minimum: the charger's
6 A floor for Solar, and for Forecasted the least the battery loan will bridge (the floor with the loan
off), so a day the loan could still use is never written off. Without a usable forecast they stay on,
stood down, until the owner switches them off. Asked only of waits for sun or for the battery, never of
a restart dwell: a mode in the sun now ends on the next poll the sun is not enough.

**Surfaces.** The status carries whether the charger is stood down and until when; the Overview says
"stood the charger down until 09:40", and the session records the stand-down and the re-arm as events,
since on the chart a stand-down and a pause look the same. No Home Assistant entity changes.

---

## 2026-10-22 — Fast and SolarGrid can wait for low tariff; a wait is not a finished car

**Context.** With the grid tariff known (#273), `Fast` and `SolarGrid` could buy their grid share in low
tariff. The owner wants an option per mode, **low tariff only**
([issue #274](https://github.com/mpospisil/gleanvolt/issues/274)).

**Decision — SolarGrid: high tariff pauses the car, sun or not (option (a)).** The issue offered (a),
the literal "charge only in low tariff", and (b), where high tariff only forbids the grid top-up and a
surplus that clears the 6 A floor on its own still charges. It recommended (b). The owner chose (a), so
with the option on SolarGrid follows the same rule as Fast, and the option is one sentence. **The cost**,
accepted knowingly: on a sunny high-tariff afternoon the surplus goes to the home battery or the grid
instead of the car. The mode's end-of-sun exit still applies, so the option narrows when it charges and
never keeps it alive past its sun.

**Decision — a wait is decided as a pause or a stand-down, never a charge.** One rule,
`TariffWait`, for both modes: a stand-down (use-mode `Stop`) for a wait of 15 minutes or more, a pause
for less, SolarGrid's existing rule for waiting on sun, because this wallbox tolerates 0 A in Fast for
minutes, not hours (#135). That is also **why a tariff pause is not read as a full car**: both modes
judge "finished" only while the coordinator says it is asking the car to charge, and a wait says it is
not. On the low edge the coordinator rebases the idle clock, so the car gets a fresh `CompletionDwell`
to spin up in. A test drives exactly this through the real poll loop: a high-tariff pause, twenty idle
minutes, the low edge, a minute of no draw, then the car draws, and the mode is still Fast.

**Decision — the discharge hold is released through a wait, against the issue's guess.** The issue
expected the hold to stay armed through a tariff pause: nothing is drawing, so it costs nothing. It
costs a lot. The hold keeps the pack out of the house as well as out of the car, so armed through a high
tariff it runs the house on the grid at the expensive rate for as long as the wait lasts. A departure
wait already releases it for that reason (#122), and a tariff wait now does the same. Two inverter
writes per edge are the cheaper side by far.

**Decision — the flags are runtime settings, ignored without a tariff.** Like the SolarGrid minimum,
each is seeded from configuration (`ChargeControl:Fast:LowTariffOnly`, a new section, and
`ChargeControl:SolarGrid:LowTariffOnly`), set from the web UI, Home Assistant or the API, and not kept
across a restart. With no tariff to wait for, a flag that is on changes nothing; the controller does not
refuse it, and every surface says it is being ignored, rather than pretending the mode is waiting.

**Decision — Home Assistant gets two switches.** #89 kept every switch out of discovery, so that
nothing but a button could start charging. These two cannot start anything; each only holds back a mode
a button started. The guard test is narrowed to them, as #101 narrowed it for the priority select.

**Known limitation.** A Fast charge with a departure time plans its latest start as if the car could
charge at any hour. A wait for low tariff can then leave it short of time. The plan reports the shortfall
rather than hiding it; planning around the tariff is what `Targeted` and its `ForbiddenWindows` are for,
a follow-up on #265.

---

## 2026-10-21 — The grid tariff is an owner-entered table, behind strategies switched at runtime

**Context.** Gleanvolt had no idea what grid energy costs at a given hour. On a Czech two-rate tariff
(HDO: low rate NT, high rate VT), `Fast` and `SolarGrid` could buy their grid share in low tariff if
they knew when it is ([issue #265](https://github.com/mpospisil/gleanvolt/issues/265), part one
[#273](https://github.com/mpospisil/gleanvolt/issues/273)).

**Decision — the owner types the table, rather than a distributor's feed providing it.** The issue
began with EG.D's public HDO feed as the first provider. ČEZ's equivalent endpoint now rejects requests
without a CAPTCHA (checked 2026-10-21), and automating past one is not something to build on. No feed
covers every owner; a table the owner fills in from the distributor's HDO page does. Feeds stay possible
as further providers, or as a way to pre-fill the table.

**Decision — providers are strategies, selected by id and switched at runtime.** Each way of knowing is
an `ITariffProvider` registered in DI: `None` and `Table` today. `TariffSchedule` asks whichever one the
saved settings select, on every expansion, so a change on Settings applies without a restart. Ids are
strings, not an enum, so a new provider edits no shared type. One that fetches implements
`IRefreshingTariffProvider`, and one worker refreshes only the selected provider. Settings builds its
choice from the registered providers, and each brings its own panel through a DI registration. A new
strategy is a class, its registration and optionally a panel; nothing that reads the schedule changes.
A shared contract test holds every provider to the same rules: windows tile without a gap, neighbours
never share a rate, and `Expand` neither throws nor does I/O.

**Decision — two rates for control, an optional price per window.** Fast and SolarGrid will act on
`Low` / `High` only. A window may also carry its own price, which `PriceAt` prefers over the shared
price of its rate. That is how a spot price fits without a third rate: the strategy decides which slots
count as low, and the real price travels with each one.

**Decision — the file keeps every provider's settings.** `data/tariff.json` holds the selection and the
shared prices at the top, and each provider's settings under its own key (`"table"`). Prices are shared
because a feed knows the times, not what the owner pays. A section for a provider this build does not
have is carried through every save, so switching away and back, or an older build, never loses anyone's
settings.

**Decision — `None` means no restriction, and so does every failure.** A missing or unreadable file, a
selected provider this build lacks, one that throws, and one with nothing fetched yet all give no
timeline, with `ITariffSchedule.Unavailable` saying why. Never "always low", and never "always high":
in Home Assistant the three entities read *unknown*, not `OFF` or zero.

**Decision — a period belongs to one day, and the expansion joins them.** 22:00–06:00 is two rows,
22:00–24:00 and 00:00–06:00. One rule (start before end) is easier to check, explain and draw than a
period that may or may not wrap. The expansion joins touching low windows across midnight, Friday into
Saturday and Sunday into Monday included, so the next change after 23:00 is 06:00. Edges go through the
zone's rules rather than adding hours: one in the skipped spring hour moves to 03:00, one in the repeated
autumn hour is the first time round.

**Decision — small calls.** A low price above the high one is a warning, not a block: nothing acts on
prices yet. Like the rest of Settings, the tariff is read-only without a login, because #274 makes it
steer charging. `Tariff:Currency` (default `CZK`) is configuration, not a Settings field: it labels
prices and converts nothing.

**Not decided here.** Waiting for low tariff in `Fast` and `SolarGrid`, and what a high-tariff edge does
to `SolarGrid` (#274). Public holidays on the weekend list, seasonal tables, and feeding high-tariff
windows to `Targeted`'s `ForbiddenWindows` are follow-ups on #265.

---

## 2026-10-21 — Units are the UI's concern: one base unit per quantity below it, one formatter in it

**Context.** About twenty private `Kwh` / `Kw` / `Watts` / `Duration` helpers in `Gleanvolt.Web`, each
with its own precision and its own idea of a missing value, and a few kWh / kW / km / minutes figures
below the UI and in the HTTP API ([issue #263](https://github.com/mpospisil/gleanvolt/issues/263)).

**Decision — the base units.** Power in **W**, energy in **Wh** (not J: meters, inverters, tariffs and
Home Assistant all speak Wh), durations as **`TimeSpan`**, percentages **0–100** (`…Percent`; a fraction
0–1 only where the name says so, as `ChargeEfficiency` does), temperature in **°C** (not K: every source
and every display is °C), distance in **metres**, current in **A**. The unit stays in the name
(`…Watts`, `…Wh`). Typed quantities (`record struct Power`, UnitsNet) would be a much larger change for
little gain over a suffix that the compiler can't check but every reader can.

**Decision — one formatter, `Units`, in `Gleanvolt.Web`.** It is the only code that scales a figure for a
person or reads one back from a form, so no component divides by a thousand or appends a unit itself.
Power and energy scale themselves: below 1000 as whole W / Wh, from there in kW / kWh to one decimal,
decided on the rounded figure. A missing value is always "—", a rounded zero has no sign, and an optional
signed form marks direction. Tables whose header names the unit use the fixed-unit forms, so a column
never mixes Wh with kWh. Durations read in their two largest useful units ("1 min 30 s", "1 h 05 min",
"3 days"); a reading's age is coarse on purpose ("3.5 h"). Numbers format by the current culture, which
stays pinned to invariant: a locale or a unit choice (°F, miles) later is a change in one place.

**Decision — the exceptions.** `EnergyInterval` and the `energy_intervals.*_kwh` columns stay in kWh: it is
the analytics surface, and rescaling it would break SQL people already run against it. The settings keys
(`Vehicle:BatteryCapacityKWh`, `Pv:CapacityKwp`, `Pv:InverterCapacityKw`) keep their names and scale,
since renaming them breaks installs and docs; they are converted at the options boundary. Home Assistant
keeps publishing kWh: it is another display edge, and changing a sensor's `unit_of_measurement` makes HA
flag its long-term statistics for repair by hand.

Below the API, the complete list of what is not in its base unit, and why:

| Where | Unit | Why |
|---|---|---|
| `EnergyInterval.*Kwh`, `energy_intervals.*_kwh` | kWh | The analytics surface, above. |
| Options bound from settings keys: `Ev:Vehicles:0:BatteryCapacityKWh`, `Forecast:BatteryCapacityKWh`, `Forecast:MaxDailyLoanKWh`, `Pv:CapacityKwp`, `Pv:InverterCapacityKw`, `*PollIntervalSeconds`, `*RetentionDays`, `Forecast:HouseLoadHistoryDays` | as named | The keys are what installs and docs hold. The resolved models (`EvInfo`, `PvSystemInfo`) and the options' `…Wh` properties are what code reads. |
| SQLite columns `charging_session_samples` remaining time (minutes) and weather pressure (hPa) | min, hPa | Existing data; the store converts on the way in and out. |
| Wire DTOs of the car feeds (km, minutes), Solcast (kW), OpenWeather (hPa) | theirs | Someone else's format; each mapper converts to base. |
| HA numbers and sensors, log messages | kWh, kW | Display edges. |

**Step 2 found a bug at one of those edges.** The Home Assistant worker read the car's pack from
`VehicleOptions`, the feed's section, which has refused `Vehicle:BatteryCapacityKWh` since #124. So the capacity
was always 0 there. A fast charge to a battery % from HA was refused, and a just-in-time Targeted hold from HA
charged without the hold. It now reads `EvInfo`, as the web UI and the API do.

**Decision — the HTTP API carries base units only.** It is not a UI. Fields become `…Wh`, `…Watts`,
`…Metres` and `…Seconds` (`peakPowerWatts`, `inverterCapacityWatts`, `chargeTimeRemainingSeconds`), and a
kWh value still in the domain is converted at the edge, never the other way round. The routes stay
`/api/v1`: the only client is `gleanvolt-mcp`, which is updated in the same step, and the release notes
call the break out, and the product line moves to 1.1 with it.

**Order.** (1) the formatter, which changes no value below the UI; (2) the domain and options to base units;
(3) the API, the OpenAPI copy and the MCP server.

---

## 2026-10-20 — The LAN scan finds devices with a TCP connect, and can only read

**Context.** Setting Gleanvolt up starts with the inverter's and the charger's address, port and unit id,
which the owner often does not know ([issue #267](https://github.com/mpospisil/gleanvolt/issues/267)).
`gleanvolt-discover` scans the LAN for them: `Gleanvolt.Discovery` holds the scan and its result records,
`Gleanvolt.Discovery.Cli` is a thin console, and `/pv-system` is meant to call the same library later.

**Decision — a plain TCP connect, not ICMP or ARP.** Every host is probed with a connect to each
candidate port (502, 8899, 80), closed at once. A ping sweep or an ARP scan needs raw sockets, so root on
Linux, an administrator on Windows, and `NET_RAW` in a container, and a SolaX that drops ICMP would be
missed anyway. A connect needs none of that, behaves the same on all three, and answers the question that
matters: is something listening on the Modbus port? A dead host costs one connect timeout per port, bounded
to 64 in flight. Only hosts with an open port are spoken Modbus to, and only one connection at a time each:
unit ids in turn, the 250 ms SolaX pause between requests kept across them, every connection closed before
the next one opens. A running Gleanvolt is then locked out for one probe at most.

**Decision — read-only by construction.** The scanner wraps every client it speaks through in
`ReadOnlyModbusClient` itself, whatever the client factory returns, so a scan of someone's LAN cannot write
to a device even through a bug in the scan. It reads three things: the serial number (holding registers
`0x00` for the inverter, `0x600` for the charger, upstream's addresses), and the input register
`/pv-system`'s probe already reads to tell the two apart. That check moved from `PvSystemEditor` to
`DeviceRoleCheck` in `Gleanvolt.Infrastructure`, so both use one copy. It went there rather than into
`Gleanvolt.Discovery` so that `Gleanvolt.Hosting`, which is packaged, does not start depending on a library
that is not.

**A Modbus exception is not a device.** An RS485 bridge answers on the TCP side for every unit id, with
exception `0x0A` or `0x0B` for an address nothing is at. Those count as "not there". Any other exception
(an illegal address, say) does count: something is at that unit id. A port that accepts the connection and
never replies is reported as *port open, no Modbus reply*, with the question whether Gleanvolt or Home
Assistant holds the connection, because that is the usual cause and "not a SolaX" would be wrong.

**Cost.** A device that answers on none of the candidate ports, or on a unit id not in the list, is not
found; `--ports` and `--unit-ids` cover it. The serial-prefix table is a second copy of
`SUPPORTED_PV_SYSTEMS.md`, kept in step by a test in one direction only (every prefix in code is in the
doc). The port-80 dongle check looks for "SolaX" in the page and has not been tried on a real dongle yet,
so a dongle that does not say so is simply not reported.

---

## 2026-10-17 — `Forecasted` never arms the battery hold

**Context.** On 2026-10-17 the charger started the car at plug-in and took the pack to 11% before a mode
was picked. `Forecasted`, selected at 08:48, paused the car and armed the hold at once: 11% against an
88% floor. The car stayed paused all day, because the floor rose with the day ahead of SOC, and so did
the hold. By 12:20 the pack was at 84% when a ~4 kW load came on (the oven). The hold kept the pack
out of it, and the house took 1–2.6 kW from the grid while the pack sat still.

The first fix released the hold whenever the car was paused, as `SolarGrid` and `Targeted` do
([2026-09-15](#2026-09-15--the-bridge-hold-arms-on-the-cars-live-shortfall-and-lets-go-after-a-dwell)).
That still left it armed in the one place it could act: a car charging on the floor, where it sends the
car's dips to the grid instead of the pack.

**Decision — no automatic hold in `Forecasted` at all.** The mode is there to store as much of the sun
as it can and import as little as it can. Some days that is not possible, and then it imports; it should
never import to protect a battery that is there to be used. It already pauses the car at the plan's
floor, which is what protects the evening. A hold on top of that only ever swaps pack for grid. A
manual hold still applies.

`AutoArmBatteryHoldAtFloor` and `HoldReleaseMarginPercent` are removed, along with the floor they put
under `FloorResumeMarginPercent`: the resume margin was kept above the hold's release margin so the car
never came back while the pack was still held, and there is no hold left to wait for.

**Cost.** A car charging on the floor through a cloud, or inside the minimum run time below the owner's
clamp, now draws on the pack for those minutes. It is stored sun, and the floor's pause ends it.

---

## 2026-10-13 — `Forecasted` drops the session energy target too; the car's own limit is the ceiling

**Context.** Issue #249. #217 took the daily EV target out of `Forecasted` and kept the **session
energy target**, on the argument that a ceiling is not a request. That leaves the mode with one
number in kilowatt-hours beside `Targeted`'s, and an owner can't see a difference between them
that the UI never explains. So the three reasons it stayed were checked again:

| #217's reason | Why it no longer holds |
|---|---|
| It stands in for "charge to 80%" on a charger that cannot read the car's SOC | The car has a charge limit of its own and stops drawing at it. That is the decisive action, and nothing here needs to predict it. With vehicle telemetry, `Targeted` takes an SOC directly. |
| `Targeted` needs a departure, and "stop at 10 kWh, whenever that happens" has none | A departure can be up to `MaxHorizon` ahead. When the forecast covers the amount in that window, the pace is zero and the grid bridge is refused, because the plan imports nothing. The car waits for the sun and buys nothing. |
| It resets per plug-in | So does a `Targeted` request. It ends when the target is reached or the departure passes. |

**Decision — `Forecasted` takes no amount at all.** It reports what the day can give, and `Targeted`
takes requests. The ceiling goes everywhere it appears: the hard stop in
`ForecastedChargingController`, `ForecastedChargingOptions.SessionEnergyTargetWh`,
`IForecastRuntimeSettings`, `ChargeControl:Forecast:SessionEnergyTargetKWh`, the Home Assistant
number and the Forecasted tab's input. The mode is left with two runtime numbers, both protecting
the battery: the SOC floor and the resume margin. Its hard stops are now the floor, the final guard
and the evening guarantee — promises about the home battery, none of them about the car.

**Nothing is lost, but one case moves out of reach of the web UI and Home Assistant.**
*"Solar only, stop at X kWh, and I don't mind falling short"* is `Targeted` with
`maxGridEnergyWh: 0`. The plan is then met from the roof or not at all, and the gap is reported as
shortfall rather than bought. That limit is only settable through the API today (and so through the
MCP server), and it still needs a departure, which can be up to `MaxHorizon` ahead. From the web UI or
Home Assistant, the nearest thing is `Forecasted` plus the car's own charge limit.

Consequences, deliberately accepted:

- **The `session_energy_target` number is retired, not merely dropped.** Its config topic joins
  #217's in `RetiredDiscoveryTopics()`, so Home Assistant deletes the entity on its own.
- **`SessionEnergyTargetKWh` is dropped from `appsettings.json` with no migration.** Bound options
  ignore unknown keys.
- **Behaviour change:** a `Forecasted` session no longer stops on an amount. The car takes surplus
  until the plan, the floor, the final guard or its own charge limit stops it.
- The **Session energy** sensor stays. It is a measurement, not a limit. The API never exposed the
  ceiling, so the OpenAPI contract does not change.

---

## 2026-09-23 — The loan is measured against what the pack cannot absorb, not against a constant

**Context.** Issue #223, from a session chart: charging stopped for want of surplus while the home
battery was full or nearly so. The instinct behind the report — *lend it and recharge the pack later* —
is what the battery loan already exists for, and `RequiredSocFloorPercent` already is the "100 % by the
end of daylight" condition, recomputed every poll. The wiring was what was wrong, in two ways.

**The bug: a paused session could never restart on a loan.** The loan was sized to reach exactly
`MinChargePowerWatts` (4140 W on three phases) and never more — deliberately, it is a bridge. But a
restart had to clear `MinChargePowerWatts + ResumeHysteresisWatts` = 4340 W. Both rules were sensible
and jointly fatal: **the loan could sustain a charge and could never start one**, whatever the state of
the pack. No test caught it because every loan test passed `charging: true`; with these numbers the
restart path had no behaviour to exercise. The loan now bridges to the threshold actually in force. The
hysteresis exists to stop a marginal *surplus* flapping the charger, and a loan is not marginal
surplus — it is a decision, steady for as long as it is granted.

**Decision — the plan gains a spill term, and it is the loan's real question.**
`SpillWh = max(0, Σ slice.SurplusWh − BatteryToFullWh)`: remaining surplus the pack has no room for. At
100 % SOC that is every watt still coming, and each of those watts goes to the car or out of the meter.
The old reasoning behind `MinBridgeSurplusWatts` — "lending into no sun would be a battery-to-car
transfer, paying a round trip for nothing" — assumes the energy lent would otherwise have been *kept*.
On a spilling day it would not, so the round trip buys back energy that was leaving the house. Hence
two floors: `MinBridgeSurplusWatts` (2 kW) when the pack has room, `SpillBridgeSurplusWatts` (400 W)
when it has not. Not zero, because cycling the pack to chase noise is wear either way.

**Decision — one helper for the effective minimum charge power.** `SolarDayPlanner.IsFeasible` counted
a period chargeable from `MinChargePowerWatts − MaxLoanPowerWatts` (1.64 kW) while the controller
refused to lend under 2 kW. Every slice between the two was **drawn as chargeable on the forecast page
and silently was not**. `BatteryLoanRules` now owns both figures and both callers use it, so a window
the plan promises is a window the controller enters.

**Decision — the shortfall veto goes; the floor was already doing the work.** "No loan on a shortfall
day" read as prudence and was mostly a veto on the midday spill: at 100 % SOC shortfall reduces to "the
evening house load outruns the remaining sun", true on most afternoons after 16:00. Where it did
describe a real inability to repay, the floor gate has already stopped the session — a day that cannot
refill the pack puts the *trajectory* floor above the current SOC by construction, which is a harder
stop than refusing a loan. Likewise the plan-level "no deliverable budget left today" stop, which ran
*before* the loan was considered and wrote off exactly the day the loan exists for: it no longer applies
while the day spills, because "nothing deliverable" is a statement about the forecast and a pack with no
room is entitled to let the live surplus answer for itself.

**Decision — the daily cap counts outstanding lending, not cumulative.** `MaxDailyLoanKWh` measured
everything ever lent in the day, so a pack that lent 4 kWh in the morning, was refilled to 100 % by one
o'clock and met a 3 kW afternoon was refused while physically in the state it started in. `BatteryLoanLedger`
keeps both halves — lent, for the owner's figure, and lent minus recovered, for the cap. Recovery is
clamped every cycle rather than netted over the day, so charging *before* a loan earns no credit against
lending nobody has asked for. `MaxLoanPowerWatts` rises 2500 → 3800 in the same breath: at 2500 against
a 4.14 kW floor nothing under 1.64 kW could ever charge, whatever the spill floor said.

**Why no new safety argument is needed.** Lending down to the floor is, by that floor's definition,
lending exactly what the day can repay. Repayment needs no machinery either: lending drops SOC, which
grows `BatteryToFullWh`, which books more of the late production for the pack in the backward pass,
which raises the floor, which squeezes the car out earlier. The loop was already there and already
self-correcting; what was missing was permission to enter it. `BatteryLoanDaySimulationTests` runs the
real planner and the real controller through a whole day at the poll cadence and checks the pack still
ends it full — the floor is undershot by no more than the dwell timer is entitled to hold for, which is
the one inherent slack in enforcing a floor per poll.

**Observability, because this took a code read to answer.** `SpillWh` and the loan headroom are on the
plan, in `SolarDayPlanResponse`, on the Forecasted tab, in the day-plan log line and as two Home
Assistant sensors; the session chart draws the plan's floor beside the SOC it judges and shades the loan
under the surplus. Every one of those figures was already on disk.

---

## 2026-09-23 — `Forecasted` stops asking how much the car wants; a request is what `Targeted` is for

**Context.** Issue #217. `Forecasted` carried a **daily EV target** and `Targeted` takes an amount by
a departure time. Both asked the owner the same question in the same units, and only one of them did
anything with the answer: `Targeted` paces the charge to meet it, buys grid for the remainder, places
that grid as late as it can and reports the gap when the time will not stretch. The daily target
printed a sentence. It never stopped the charger, never paced anything and never bought a watt — past
it the car went on taking whatever surplus the plan allowed, and lowering it sent the car no less. A
yardstick wearing a request's clothes, and the clothes were the problem: they taught the owner that
`Forecasted` takes requests, which it does not.

**Decision — one mode takes a request; the other reports what the day can give.** The daily EV target
is removed everywhere it appeared: `IForecastRuntimeSettings.DailyEvTargetWh` and its setter,
`ChargeControl:Forecast:DailyEvTargetKWh`, the Home Assistant number, the web input and
`SolarDayPlannerOptions.DailyEvTargetWh`. `evDeliveredTodayWh` goes with it — it was a parameter of
`SolarDayPlanner.Plan` for the shortfall maths and nothing else. `DayPlanProvider` keeps its day
integrator for the daily summary line ("the car took 9.4 kWh today" is worth having in the journal)
but stops feeding it to the planner.

What is left is the mode in one line: **charge the car from the surplus the forecast says the home
battery will not need, and keep the battery above the floor that still gets it to 100% by the
deadline.** Nothing load-bearing left with the target. The forecast slicing, the battery loan, the
trajectory floor, the dwell timers and the evening deadline all implement that sentence already.

**Decision — `DayOutlook` goes entirely, rather than shrinking to fit.** `Surplus`, `Tight` and
`Shortfall` are verdicts on sufficiency; with no request there is nothing to be sufficient *for*, and
two of the four became unreachable the moment the target was gone. What would have been left — is
there a window, and how much is in it — is already on the plan as `NextFeasibleWindow` and
`FeasibleEvEnergyWh`, so keeping a three-value enum that restates two existing fields would be the
same overlap one layer down. `TightOutlookFraction`, `OutlookHysteresisFraction`, the
`previousOutlook` parameter and `DayPlanProvider._lastOutlook` go with it. The hysteresis was
earned — the outlook chattered on the boundary, three changes inside three minutes — but it was
hysteresis on a verdict, and the verdict is what is being deleted. `DayPlanProvider`'s "material
change" log trigger keyed on the outlook moving; it now keys on the plan becoming usable or unusable,
the window appearing or going, and the budget moving by a whole kWh.

**Decision — the two overlapping gates in `ForecastedChargingController` collapse into one, and it is
soft.** The controller gated the car twice on the same fact: `Outlook == NoChargeToday` was a hard
pause above the dwell timers, and `FeasibleEvEnergyWh <= 0` a soft one subject to them — and the hard
gate already swallowed the soft one, since the expected energy it tested was `min(want, feasible)`.
One gate now, on `NextFeasibleWindow is null || FeasibleEvEnergyWh <= 0`, and it is the **soft** one.
"No window right now" is a weather condition like any other and belongs on the dwell timers with the
rest of them; the hard stops above it are promises — the battery's evening guarantee, the final guard,
the session ceiling — and weather is not a promise. **Behaviour change:** a day with no chargeable
window used to end the session outright and now pauses through `MinRunTime` like a passing cloud.

**Decision — the session energy target stays, because a ceiling is not a request.** A strict reading
of "amounts live in `Targeted`" would take it too, and this is the reason it does not. It is a ceiling
on one session rather than a request for an amount: it resets per plug-in, it stands in for "charge to
80%" on a charger that cannot see the car's own SOC, and `Targeted` cannot express it at all —
`Targeted` needs a departure time, and *"stop at 10 kWh, whenever that happens"* has none. `Forecasted`
is left with three runtime numbers, no two of which answer the same question: one ceiling, and two
battery-protection numbers (the SOC floor and the resume margin).

> **Superseded on 2026-10-13** by
> [the record at the top](#2026-10-13--forecasted-drops-the-session-energy-target-too-the-cars-own-limit-is-the-ceiling):
> the ceiling goes as well. The car's own charge limit is the "charge to 80%", and `Targeted` with a
> far departure charges from the sun alone when the forecast covers the amount.

**`ShortfallWh` loses its EV term** and becomes `expectedHouse + batteryToFull − remainingPv`: how far
today falls short of the house plus a full battery, with above zero meaning the evening 100% is at
risk. That is what the API contract's own doc comment already claimed it was; the code had drifted
from the description, and this closes the gap rather than widening it.

Consequences, deliberately accepted:

- **A breaking API change.** `EvTargetWh`, `EvExpectedTodayWh` and `Outlook` leave `SolarDayPlanResponse`,
  and the `DayOutlook` enum leaves the document. The MCP server's checked-in OpenAPI copy regenerates
  with it.
- **Three Home Assistant entities are retired, not merely dropped.** The `daily_ev_target` number, the
  `day_outlook` sensor and the `ev_expected_today` sensor are added to `RetiredDiscoveryTopics()`, the
  way the charge-mode select was in #89. Their configs are retained on the broker, so without that
  every existing installation would keep three ghosts nothing ever writes to again.
- **`DailyEvTargetKWh` is dropped from `appsettings.json` with no migration.** Bound options ignore
  unknown keys, so a leftover entry in an existing config file is silently ignored.
- **The Forecasted tab's headline changes kind.** It was a verdict — *"Today covers 9 of the 15 kWh you
  drive"* — and is now a forecast: *"Today gives the car about 9 kWh, in a window from 10:20 to
  15:40."* Which is the only sentence the mode was ever entitled to.

**The honest limit, written down rather than left to be re-discovered as a bug report.** "No grid" is
only as tight as the meter. The mode never *decides* to import — it modulates against measured surplus
and has no grid bridge at all. But on the reference installation the grid meter reads 0 W on phase T,
so roughly a third of the EV's load is invisible and the surplus the mode acts on is optimistic while
the car is drawing. Some import at the margin is a property of the measurement, not of the plan.

---

## 2026-09-22 — One secret store, owner-only on Linux, DPAPI on Windows, and no claim of encryption we cannot keep

**Context.** Issue #215. Three files under the data directory are bearer-equivalent and were all
plaintext, each with its own hand-rolled file I/O: `vw-website-session.json` (a live volkswagen.de
session), `skoda-api-key.json` (a key that starts and stops charging), and — once #214 lands — a
vehicle account password in `pv-system.json`. "Should we encrypt the password?" is the wrong question
while the session cookies sit in plaintext beside it: whoever can read the directory reads the car
either way. It is all three or none.

**The constraint that decided the shape.** The controller must come back from a restart with nobody
present — `Restart=on-failure`, and the point of #214's restart button — so the key that decrypts a
stored secret has to be readable by this process, on this machine, at boot, unattended. Encryption a
service can undo unattended is obfuscation. Rejected for that reason: a key file beside the data
(file A encrypted with a key in file B, in the same backup), ASP.NET Data Protection (the same thing
wearing a framework — on Linux its keyring is plaintext XML in the same directory), a passphrase at
start (kills the unattended restart), and `systemd-creds`/TPM (the credential must be named in the
unit, and `ProtectSystem=strict` stops the service writing under `/etc`, which is incompatible with
editing it in the web UI). Full-disk encryption is the effective answer against a stolen SD card and
is not ours to implement; it belongs in the install docs, where it now is.

**Decision — one seam, `ISecretStore`, in `Gleanvolt.Core`.** `Read`/`Write`/`Delete`/`Describe`, by
name. `SkodaApiKeyStore` and `VwWebsiteSessionStore` keep their own types and their own
semantics — an expiring key, a cookie jar — and stop doing file I/O. Nothing throws out of the seam: a
secret that cannot be read is null, which every caller already turns into *sign in again*, and a
write that does not stick is false, which the caller reports as "a restart will ask for it again".

**Decision — `FileSecretStore` is the default and not a stopgap.** Plaintext JSON, `0600`, atomic
write, one file per secret named after it. On a Pi where the service user owns the data directory
that defends against the one adversary a local key file would also defend against: another
unprivileged account. Root is outside both. One file per secret, under the names the two hand-rolled
stores already used, is also what makes the upgrade free — nothing moved, so nothing is migrated.

**Decision — `DpapiSecretStore` on Windows installs, `CurrentUser`, and never in a container.** The
zip and winget installs keep `data\` inside a package directory that an upgrade may replace and that
people copy around wholesale; there DPAPI earns its place, because the key is the OS's and there is
no key file to lose. `LocalMachine` scope is refused: it is decryptable by every account on the box,
weaker than the `0600` it was meant to improve on. In a Windows container it is deliberately off —
Nano Server runs under a built-in account that does not survive the container being recreated, and a
secret sealed to it is *unrecoverable*, turning "my session expired" into "my session is gone
forever". The selection is a pure function of (configured, isWindows, inContainer), logged with its
reason, never inferred from `OperatingSystem.IsWindows()` alone; `Dockerfile.windows` sets
`DOTNET_RUNNING_IN_CONTAINER` itself rather than trusting the base image. A payload marker
(`GV-DPAPI-1:`) is what lets a plaintext file be recognised and re-sealed instead of being fed to
`Unprotect` and coming back as a crypto exception.

**Decision — honest naming, everywhere.** Nothing in the UI, the logs or the docs says *encrypted at
rest*. `Describe()` returns what is true — *owner-only files (0600) in the data directory*, *Windows
DPAPI, this user* — and the startup log, `/health` and the web health page all quote it. A claim of
encryption that a local root can undo is worse than no claim, because it is the sentence someone
repeats when deciding where to put a backup. Tests assert the absence of the word.

**Consequences accepted.** `Vehicle:Website:SessionPath` and `Vehicle:Skoda:KeyPath` are retired in
favour of one `Secrets:Directory`, and a build that still sets them refuses to start naming the
replacement — silently reading secrets from somewhere else than the operator's file says would cost a
fresh sign-in with nothing in the log to explain it. `System.Security.Cryptography.ProtectedData` is
a new package reference (DPAPI is not in the shared framework, even on Windows). The DPAPI store's
own behaviour can only be asserted on Windows; the decision that keeps it out of the container is a
pure function, and that is tested everywhere.

---

## 2026-09-22 — One car, one feed: the live source when there is one, the Data Act portal otherwise

**Context.** Issue #212. An ID.4 installation ran two manufacturer feeds, `vw-website` (live, only while
charging, #170) and `vw-group` (the Data Act portal, a delayed batch), and a Škoda could do the same
with `skoda` beside the portal. The holder kept the newest reading whoever produced it (#141), so the
dashboard's source changed under the owner: volkswagen.de during a charge, the portal while parked. The
feed health beside the reading was `FirstOrDefault()` of the registered services, which need not be
the feed that produced it. The comparison those two feeds existed for (#141/#180) is over, and its
answer was the live feed.

**Decision — the configuration picks exactly one manufacturer feed.** `Vehicle:Website` configured
means `vw-website`; `Vehicle:Skoda` configured means `skoda`; the portal runs only when neither is.
A portal that is switched on beside a live feed is **skipped with one startup log line, not refused**,
so an existing ID.4 `.env` with both keeps booting. The MQTT topic is out of scope and may still run
beside the one feed; the holder's newest-wins rule stays for it.

**Decision — the feed is a resolved type, `ConfiguredVehicleFeed`, not an enumerable a page picks
from.** The dashboard, the sign-in banner, Health, Home Assistant and `IVehicleStateRefresh` all take
it. It also carries the set-aside sentence the worker logs at startup.

**Decision — owner-facing words live on the feed contract.** `IVehicleUpdateService` gains
`DisplayName` (*volkswagen.de*, *MyŠkoda*, *Data Act portal*) and `OwnerAction`, the card's sentence
for a feed blocked on its owner. Both are defaulted, and both are display only: nothing dispatches on
them, which keeps the rule that `Manufacturer` is never dispatched on.

**Decision — volkswagen.de is read continuously, and any failure stops it for the owner.** It is now
the ID.4's only feed, and a plan is made before the charge, after a drive, so a feed gated to charging
would leave plans on the last charge's SOC. It is read every `PollInterval` (5 min) while charging and
every `IdlePollInterval` (15 min) otherwise. A one-time code wanted, an answer that is not a reading,
or no answer at all sets *NeedsOwner* and the worker stops asking. The client counts successful
sign-ins; the feed unblocks when the count moves, so signing in again on the vehicle page resumes it
without a restart. Rejected: asking the car once before each plan, which spread the question over
every planning surface (tabs, API, Home Assistant) instead of answering it in the feed.

**Consequences.**

- The ID.4 loses the car's own target SOC, which only the portal carried. Nothing reads it today, so it
  becomes unknown.
- A lapsed volkswagen.de session now stops the feed even when no charge is running, so the owner is
  asked to sign in again more often than before, when only a charge could reveal a lapse.
- `DeliversOnlyWhileCharging` is removed from the feed contract: no feed is gated to charging any more.
- "What each feed says", `/vehicle-feeds`, `VehicleFeedComparison` and `VehicleFeedReport` are removed.
  With one feed there is nothing to put side by side, and the comparison had no other reader.

---

## 2026-09-21 — The installation is edited in the web UI into an overrides file, and applied by a restart

**Context.** Issue #204. `/pv-system` was read-only because every value on it is resolved once at startup
and the Modbus clients are built from it. Correcting a tilt angle or moving the charger to a new address
meant SSH, an editor and `docker compose up -d`.

**Decision — a save writes the configuration the next start reads; a restart applies it.** The running
process never edits a decision it has already made. The web UI writes the edited keys to an overrides
file, and the page shows *Saved, not applied* until a restart has picked them up. Scope is the `Pv`
section as `/pv-system` shows it. Secrets, `ChargeControl`, `BatteryHold`, `Ev` and `HomeAssistant` can
follow on the same mechanism later.

**Decision — the file's location is a setting, `Pv:OverridesPath`.** The default is
`data/pv-system.json`, resolved against the content root like the SQLite stores, which lands on the
existing bind mount under Docker. The .deb's content root is a read-only `/opt` under
`ProtectSystem=strict`, so its unit sets `/var/lib/gleanvolt/pv-system.json`. `PackagingTests` already
requires a unit line for every `…Path` setting, which enforces it. Writing into `.env` or
`/etc/gleanvolt/gleanvolt.env` was rejected: the container cannot see `.env`, and the service cannot
write under `/etc`.

**Decision — the file sits after environment variables and before the command line.** Compose always
sets the device addresses and models from `.env`, falling back to defaults when `.env` is empty. If the
environment won, the fields most worth editing could never be edited. The cost is that an `.env` edit
can be silently shadowed. The file therefore holds only the keys that differ, each field names its
source, **Revert** removes a key, and the startup log line names every key the file overrode.

**Decision — a save runs the startup resolver on the merged candidate.** The editor predicts the next
start by walking the process's own configuration providers in order, reading the file afresh where it
sits. The merged result goes through `PvSystemResolver`, and a refusal writes nothing. The alternative
was a file that stops the controller from starting, and the only remedy for that is SSH.

**Decision — restart is its own exit code, 75 (`EX_TEMPFAIL`).** `restart: on-failure` and systemd's
`Restart=on-failure` restart it, and it is distinguishable from 0 (Stop, stays down) and 143 (SIGTERM).
It goes through the same graceful shutdown as Stop. Where nothing supervises the process (`dotnet run`,
a plain `docker run`, the Windows zip) it simply exits, and the confirmation says so. Two alternatives
were rejected. Relaunching our own executable would race the old process for the port and the Modbus
connections. Rebuilding the host in a loop inside `Program.cs` would give up the fresh process that a
restart is supposed to mean, since Serilog's static logger and the variables loaded from `.env` would
carry over.

**Decision — editing needs a login; restarting does not.** Device addresses decide where Modbus writes
go, so with `Web:AuthenticationRequired` false the form is shown read-only and says why. Restart follows
Stop, which an open UI already offers.

**Consequence.** A changed device address is probed once before saving, with one read of a register
whose range tells an inverter from a charger. It warns and never blocks, because a charger can
legitimately be offline. After a restart the browser watches for the controller to go away and come
back, then reloads, because Blazor's reconnect gives up on a circuit the new process never had.

---

## 2026-09-16 — Linux gets a .deb from the release, installed by one script; not AppImage, not an APT repository yet

**Context.** Issue #205. A Linux user had the container image, which assumes Docker, a `.env` and chowned
bind mounts, or a self-contained zip, which is a folder with no service, no fixed place for settings or
data and no way to upgrade. Neither is an install. The controller is a headless service that has to start
at boot, run as its own user and keep its settings across upgrades.

**Decision — a `.deb` for amd64 and arm64, built by `release.yml`.** It is the same publish output the zip
carries, wrapped by nfpm. The two Linux legs install it on their own runners, smoke-test the running
systemd service (the same assertions as the zip, from the same script) and purge it, before anything is
released. That covers Debian 12+, Ubuntu 22.04+ and Raspberry Pi OS 64-bit, which is every system the Pi
and x64 deployments are realistically on. `.rpm`, musl and `armhf` are left out until someone asks.

**Why not AppImage.** AppImage is for desktop programs a user starts. It creates no user, installs no
unit, has no conffiles and needs FUSE, which Raspberry Pi OS Lite and Ubuntu 22.04+ do not install. An
installer script would have to do everything a `.deb` does, by hand and with no upgrade or removal
handling. For "run it anywhere" the zips already exist.

**Decision — GitHub Releases, with `install.sh` attached under a fixed name.**
`releases/latest/download/install.sh` never changes, and the script finds the package and its checksum by
name in `SHA256SUMS`, so it needs no API call. Rerunning it is the upgrade. **An APT repository is
deferred, not rejected.** It needs a signing key to guard and an index to rebuild on every release, and on
a machine with unattended upgrades it would update charger-driving software with nobody watching. The
script is the only entry point users type, so moving to a repository later changes what the script does,
not what users run.

**Decision — the default configuration, unedited.** Installing starts the service with the shipped
`appsettings.json`. That means the web UI with no login, mode `Off`, the hold disabled, and no Home
Assistant, MQTT or vehicle feed. `PackagingTests` checks that nothing in the package switches on a broker.
The device addresses stay the reference install's, and the settings template and the post-install
message name them as the first thing to change. Clearing them would have changed `dotnet run` for
everyone.

**Decision — the content root stays in `/opt`, and every writable path is set absolute in the unit.**
`appsettings.json` and the Blazor assets are found through the content root, but relative data paths
resolve against two different roots (the SQLite stores against the content root, the vehicle files
against the working directory). The unit therefore sets `ASPNETCORE_CONTENTROOT=/opt/gleanvolt`, runs in
`/var/lib/gleanvolt`, and gives each `…Path` setting an absolute value. `PackagingTests` fails if a new
one appears in `appsettings.json` without a line in the unit. The unit uses `ProtectSystem=strict`, so a
missing line fails on the first write rather than silently writing into `/opt`.

**Decision — `Type=notify`, and the exit-code contract unchanged.** `AddSystemd()` makes a refused startup
a failed `systemctl start`; outside systemd it does nothing. `Restart=on-failure` reads exit 0 (Stop from
the UI) and 143 (SIGTERM) the way compose's `restart: on-failure` does. `SuccessExitStatus=143` keeps a
normal `systemctl stop` from being logged as a failure. The maintainer scripts carry the rule through
upgrades: a stopped service stays stopped, and a running one is stopped gracefully before its files are
replaced and started again after.

**Logs go to files as well as the journal.** The issue proposed the journal alone, with the package
making it persistent. Changing journald's global storage is not a package's business, and the Pi's RAM
journal is the reason the file log exists (`HostShutdown`). Serilog's file sink therefore stays, pointed
at `/var/log/gleanvolt` with its own 14-day retention.

---

## 2026-09-16 — A Škoda is read through its owner API with a pasted key, and a feed a key unblocks resumes by itself

**Context.** Issue #193. On 2026-08-31 Škoda published the MyŠkoda Public API: documented, keyed per owner
and VIN, 20 requests an hour. `vw-website` is volkswagen.de and cannot read a Škoda, so a Škoda had only
the Data Act portal's batch. The sign-in seam (`IVehicleAccountSignIn`) had one implementation and said it
would stay unfrozen until a second one argued with it.

**Decision — the contract grows by what a key needs.** `VehicleSignInStatus.KeyRequired` beside
`CodeRequired`; `SubmitCodeAsync` becomes `SubmitAsync`, answering whichever the state asked for; the
paragraph under the page's heading is the sign-in's `Explanation`. No credential-kind enum. The key lives
in `data/skoda-api-key.json`, never in configuration: keys expire, and one place to renew one beats a
`.env` edit plus a restart.

**Decision — the feed is chosen by `Vehicle:Skoda`, and `Vehicle:Website` beside it is refused.** They are
live sources for two different cars; an installation has one. `Ev:Vehicles[].Make` still selects nothing.

**Decision — a blocked feed is re-checked, not only reminded about.** `VehicleUpdateWorker` used to park a
`NeedsOwner` feed until restart. The Škoda feed stops being blocked the moment a key is pasted into the
store it reads, so the worker now looks at `Health` once a minute (a property read, no request) and resumes
when it clears. The VW feeds change health only inside a fetch, so they resume only if an on-demand ask
succeeds — which is the owner having done their part too.

**Decision — unlike `vw-website`, it polls between charges.** A key has no session to spend and an idle read
costs one request; a Škoda has no other live source for the SOC a plan starts from. 15 min idle, 5 charging,
the clock stops once three requests are left in the window, `Retry-After` honoured, `RateLimit-Remaining`
read from every response rather than counted.

**Not verified on a car.** Everything is built from the published spec with spec-built fixtures. The
`state` → charge/plug mapping, the per-key-or-per-VIN quota and the charging capture cadence wait on a Škoda
owner.

---

## 2026-09-16 — With a full pack, the hold's target reaches past PV, or it caps PV

**Context.** On 2026-09-16 SolarGrid started a charge at 12:13 with the pack at 99% and 6.1 kW of sun. The
hold armed on the car's shortfall and wrote `-min(house load, PV)`. A full pack takes nothing, so the target
capped PV at the reading it came from. The pack's 326 W standby trickle let the next reading come in lower,
and each target followed it down: Solar read 5992, 4995 … 1618 … 407, 177 and 116 W, and the targets were
−5162, −4995 … −1618 … −407 and −177 W. For seven minutes the car took 4.2 kW from the grid under a clear
sky. SolarGrid paused at 12:23:54, the hold released, and PV read 5.9 kW on the next poll. The 15-minute
restart dwell then kept the car off. 2026-09-12 12:19 shows the same: 3777 → 792 W in four minutes, 3764 W
on release. The 2026-07-26 record below left upstream's full-pack branch out "pending observation of
whether PV curtailment actually occurs on this hardware". It does.

**Decision — reach past PV while the pack is full.** When PV reads under the load, SOC is at or above
`BatteryHold:FullPackSocPercent` (95) and the pack takes no more than 100 W, the push is
`min(house load, PV + min(FullPackHeadroomWatts, forecast now − PV))`, with a 1000 W default. PV the target
had capped climbs back by that margin at each write. If the sun really is that weak, a full pack covers
the margin. The breach warning's allowance widens by the same amount, since that discharge was asked for.

**Why bounded by the forecast.** A fixed offset lends from the pack at dusk and at night, when the hold
runs under `FastNoBattery` for hours. There the forecast gap is zero. With no forecast for the moment there
is no headroom, so a site without Solcast keeps the old behaviour.

**Why not upstream's `-PV - 150` at SOC ≥ 98%.** 150 W is less than this pack's trickle, so the reading
would still fall, only more slowly.

**Why not drop the hold at a full pack.** A cloud edge would put the car on the pack, which is what #197
set out to stop.

**Not changed.** With PV at or above the load the push is still the whole load, so a held full pack still
exports nothing.

---

## 2026-09-15 — A mode that ends itself says why, and the session records that reason

**Context.** On 2026-09-15 SolarGrid ended its session at 17:00 because the forecast had no sun left
that day. The car was at 75%. The session was recorded as `SessionComplete` — *"The car finished
charging"* — and the log said *"(charging finished)"*. `ChargingControlDecision.SessionComplete` was one
flag that twelve different endings set, and the tracker read it before `CarConnected`, so even a car the
mode saw unplugged was filed as finished (#198).

**Decision — the decision carries the reason.** `ChargingControlDecision.EndsSession`,
`ChargeControlCycleResult.EndsSession` and `ChargeControlStatus.SessionEndReason` replace the flags, and
the old flag names remain only as properties computed from them, so a completion cannot be written
without saying which one it is. The tracker takes the controller's reason first.

**Decision — append to the enum, and keep `SessionComplete` for what its name says.** It now means the
car stopped drawing on its own limit. `TargetReached`, `DeparturePassed`, `NoSunLeftToday` and
`ChargerTakenOver` are new; a controller-detected unplug uses the existing `CarUnplugged`. The enum is
stored by name, so rows written before this still parse. They keep `SessionComplete` whatever ended them,
because nothing stored says which it was.

**Decision — one wording.** `ChargingSessionEndReason.Describe()` is the clause used by the log (*"set to
Off by SolarGrid (no sun was left to charge on today)"*), the session's end event and the session page.

---

## 2026-09-15 — The bridge hold arms on the car's live shortfall, and lets go after a dwell

**Context.** The daylight check in #191 found the home battery giving 0.80 kWh to a 30.6 kWh SolarGrid
charge, although the grid is the only source that mode promises for a bridge. The hold armed on
`GridBridgeWatts > 0`, and the bridge is decided on the 3-minute average surplus. When a cloud cut the
roof, the average stayed over the 4.14 kW floor for tens of seconds, the bridge read zero, and the
inverter covered the car from the pack: 25 episodes, 0.49 kWh, down to −4.1 kW. Released on the first
poll without a bridge, the hold also followed an average hovering on the floor: 22 arms and releases,
five of them re-armed within 12 s, each a write to the inverter (#197).

**Decision — arm on the live shortfall as well as the bridge.** In `SolarGrid` and `Targeted`, while the
mode is charging, the hold arms when the car draws more than `BatteryHold:BridgeShortfallWatts` (300 W)
beyond the instantaneous surplus. Charging decisions stay on the average; only the hold reads the live
figure, because the hold is what keeps the pack out and has to act in the cycle the shortfall appears.
Arming on the battery actually discharging was rejected: it is the direct evidence, but always a poll
late by construction.

**Decision — let go after a dwell, but only while charging.** The hold stays armed for
`BatteryHold:BridgeReleaseDwell` (3 min, the averaging window) after the last bridge or shortfall. A
charge that pauses, stands down or ends releases it in the same cycle, as before: with nothing being
charged, holding the pack only puts the house on the grid. The cost is the house on the grid for up to
three minutes after a shortfall — a few Wh, against kilowatts from the pack.

**Not changed.** `Forecasted`'s SOC-floor hold, `FastNoBattery`'s switch-driven hold, and the hold's power
target. The target is computed from the current poll, so a solar ramp before the next write can let the
grid charge the pack for a poll or two (0.10 kWh that day); #197 records it to be measured again.

---

## 2026-09-13 — The restart dwell guards the running mode's own charge, in every mode that has one

**Context.** `MinPauseTime` (15 min, 2026-08-08) keeps a paused charge from being restarted on every
passing cloud: each stop and start is a contactor cycle and a vehicle wake. It was written as a *restart*
guard, but each mode gated it its own way and each got the first start wrong differently. This charger
starts a car by itself when it is plugged in; the owner plugged in at 10:37 and selected SolarGrid a
minute later, and the mode's first decision found a car that "had drawn power" — a flag scoped to the
plug-in — wrote 16 A → 0 A and waited with 2.3–4.4 kW of surplus (the same on 2026-09-12). `Forecasted`
had no gate at all, so its dwell counted from the moment it was selected, every time. `Targeted` gated on
energy delivered since activation, which also counts a charger-started draw.

**Decision — one rule, `RestartDwell`, asked by every mode.** The wait holds only while paused, after the
car has drawn power at this mode's request since it was selected, and for less than `MinPauseTime`. The
coordinator tracks that as `ChargedThisMode`, reset on Off and on a switch between controlled modes, which
does not pass through Off. SolarGrid, Forecasted and Targeted all ask the rule and none defines "restart"
itself, so no mode can drift back into the lost start on its own. `EvDrewPower` keeps its meaning: telling
a finished car from one that has not started is exactly where a charger-started charge should count.

**Decision — where the rule is asked stays in the mode.** The coordinator does not turn a Charge into a
Pause, because it cannot know why the mode wanted to charge. Forecasted's hard stops still pause
regardless; Targeted still never defers a pace the charger can hold outright, and additionally requires a
charge under the current target, so re-activating a target starts fresh.

**Not changed: the 15 minutes.** No measurement or manufacturer limit backs the value. Changing it is a
tuning decision for all three modes and belongs in its own change.

---

## 2026-09-12 — A blind meter phase is estimated from the inverter, not believed as zero

**Context.** On the reference install the grid meter's L3 clamp (SolaX "T") reads 0 W: register 0x86
against the inverter's own 1.7–2.3 kW on that phase at 0x74. Everything on L3 is invisible — a third of a
three-phase charge, and whatever the inverter exports there — so the house-load residual (PV + grid − EV −
battery) went several kW negative while the car charged and sat at ~90% of PV on every sunny afternoon for
at least twelve days. Every solar mode decides on it. SolarGrid showed it most plainly: paused on a cloud
and never restarted with 4–5 kW on the roof. The "PV diverter" open question in the implementation log
was this.

**Decision — correct the grid figure in the reader, once, behind an explicit setting.**
`Pv:Inverter:UnmeteredGridPhase` names the blind phase; with it set the reader replaces `GridPowerWatts`
with an estimate and keeps the meter in `MeteredGridPowerWatts`, which the poll log prints beside it.
Correcting the one input rather than each consumer means surplus, the house profile, the battery hold,
energy intervals, session attribution and Home Assistant all read the same corrected number. Not
auto-detected: a phase reading 0 W can also be a phase with nothing on it, and a guessed correction is far
harder to spot than a configured one.

**Decision — the blind phase's flow is the inverter's output there, the car's share, and half the metered
house.** Only the house load on the blind phase is measured nowhere. Half of what the other two carry is
wrong for any single large load and right for none, but it is bounded by the house — the kilowatts of
inverter and charger power that made the old figure wrong are measured. The car is spread over the phases
it charges on, a single-phase car on L1.

**Decision — the real fix is the clamp.** This is a workaround for wiring and says so wherever it is
documented; once the meter is repaired the setting goes back to empty and nothing else changes.

---

## 2026-09-12 — Solar with grid help: reality starts the car, the forecast only ends the day

**Context.** A mode was asked for that takes both solar and grid, pauses when the sun is below an
owner-set minimum — judged over several samples, the way the other modes ride out a cloud — and stops
once the forecast has no energy left for the rest of the day.

**Decision — the minimum is on the smoothed surplus, and the grid only bridges to the floor.** The same
3-minute average, hysteresis and dwell timers every solar mode uses; nothing new about clouds. Above the
minimum the car follows the surplus, and a surplus under the 6 A floor is topped up to the floor and no
further — the `Targeted` grid bridge, and the hold arms on it the same way. A minimum at or above the
floor turns the bridge off without a second setting.

**Decision — the forecast is consulted only once the live gate is closed.** It decides what an idle car
does (wait, stand down, or end), never whether a car getting real sun may charge. Ending the day on a
sunny afternoon because a forecast wrote it off is the expensive mistake, so the band defaults to the
median, not the day plan's P10.

**Decision — a stale forecast is believed about the evening.** The refresh worker stops spending calls
once there is no sun worth refreshing for, so "stale after four hours" would have made the mode unable to
end after dark — the one time it is sure to be right. An old forecast with no PV at all left today in its
optimistic band still ends the day; one with any sun left is not believed.

**Decision — it ends itself on a finished or unplugged car, unlike `Solar` and `Forecasted`.** A full car
held at a bridged 6 A keeps the hold armed and the house on the grid for nothing; the pure solar modes
have no such cost, and keep following the sun.

**Decision — a forecast wait is a stand-down, a cloud is a pause.** Sun more than 15 minutes off is a
wait in half-hours, which this wallbox will not spend in Fast at 0 A (#135). A shorter gap stays a pause,
so a passing shadow costs no use-mode writes on a link that already drops ~45 times a day.

---

## 2026-09-09 — Two feeds is the steady state, and a feed declares its own silence (issue #180)

**Context.** #141 ran the MQTT topic against the manufacturer's portal for a week and handed over. The
plan after that was to delete `/vehicle-feeds`, on the assumption that a handover leaves one feed.
**That was wrong.** What it left was two internal services with different jobs:

| | `vw-group` (EU Data Act portal) | `vw-website` (volkswagen.de, #170) |
|---|---|---|
| Asked | always, every 15 min | only while a charge is running |
| Lag behind the car | hours — its own batch cadence | seconds |
| Plug state | never seen one | yes |
| Target SOC, time left | yes | — |

Neither carries everything, so both stay. The page keeps its subject and needed re-framing rather than
deleting.

**Decision — the page is an instrument, not a countdown.** Every sentence written for a bake-off with
an end date is gone: the closing "when the week is boring" section, the hints that offered to decide
which feed was right, and the framing that treated a second feed as temporary. What replaces them says
what each feed is *for* before it says any number about it, because one of these feeds is meant to be
idle and its figures mean nothing until you know that.

**Decision — a feed declares whether it only delivers while charging; the page does not infer it.**
`IVehicleUpdateService.DeliversOnlyWhileCharging`, defaulting to false. Only the service knows:
volkswagen.de's gate is the *controller's* session — mode not Off, car connected, session not
completed — and not the car's self-reported charge state, so nothing downstream could work it out from
a reading. Inferring it from `VehicleState.ChargeState` would have measured the wrong predicate and
mislabelled the portal, whose idle gaps really are dropouts.

A row is matched to its service on the leading manufacturer name, which is how both services
**compose** the source id rather than a guess about it — `vw-website` reports exactly that, the portal
reports `vw-group …1234`. This is not the dispatch `Manufacturer` warns against: nothing is selected
by the name, it only decides how a gap is described, and a feed that fails to match is described as an
ordinary one. That is the safe way round — an unmarked designed silence is a puzzle, a marked dropout
is a lie.

**Decision — label the silence rather than exclude it.** The issue allowed either. Excluding would
mean deciding, for each interval between two deliveries, whether a charge was running in the middle of
it — and the comparison only ever sees the instants at its ends. Inventing a session model inside an
observation-only instrument to remove numbers from a page is a poor trade against captioning the
numbers that are there. So the marked feed's rows say *while charging only*, its longest gap says
*between charges*, and the bands say that everything past two hours is one entry per charging session.

**Decision — the regression column and the coverage table stay, and the page now says why.** With the
MQTT feed off, the holder keeping the newest reading is the only thing refusing a backward one, and
nothing else anywhere reports that it happened. Coverage stops being a week's finding and becomes the
standing reference for which feed carries what — it is what showed the portal has never once reported
a plug state.

**Decision — every feed's readings are logged at the same level, and that level is Information.** They
were not. The portal's every reading was `Information` and the MQTT feed's were `Debug`, which is off
in production, so through the comparison week one feed was fully recorded and the other invisible —
and the two were then compared as though the record were even. #141 reached a wrong verdict partly on
that asymmetry. Information for all of them, because a feed logged at Debug is unmeasurable after the
fact, and being able to audit the comparison is the whole point of keeping one.

Not taken: deleting the page, and changing the `BothFeedsSeen` gate on the dashboard's per-feed
sections. The gate is still right — two feeds is still the arrangement — but what the sections *mean*
changed, so their wording did.

---

## 2026-09-09 — A stale car must not silently become a target (issue #179)

**Context.** Reverses [a decision from 2026-08-22](#2026-08-22--the-car-answers-what-it-can-and-the-plan-is-quoted-before-it-is-promised),
and the reversal is the interesting part: the original reasoning was sound and its premise expired.

That record said a stale reading is *flagged, not withdrawn* — stale means "the feed may be dead", not
"the number is wrong", since a parked car's SOC does not drift, and withdrawing the basis would only
push the owner into doing the same arithmetic in their head from the same figure. That argument
survived on an unstated condition: **two** feeds wrote to one holder and the newest won, so one of them
was usually recent.

[#141](https://github.com/mpospisil/gleanvolt/issues/141) removed the condition and measured what was
left. The MQTT feed is off, `vw-website` is silent unless the car is charging, and for most of the day
the portal is the only thing reporting — at a **median 5 h 10 m old when it arrived**, worst case
**2 d 22 h**. There is no second opinion left to correct a stale or regressed reading, and `MaxAge` only
ever greyed a number on a card.

**Decision — a percentage target refuses to convert from a reading older than `Vehicle:MaxAge`.** In
the terms it was asked in, with both figures and the setting name in the sentence: what the car said,
how long ago, what the limit is. "I cannot tell you what 80% is in kWh right now" is a better answer
than spending yesterday's percentage, because the amount is fixed at that moment and nothing downstream
ever re-derives it. That one-shot rule is what makes the guard necessary rather than merely tidy — if
the number is fixed for good, the reading it is fixed from has to be worth fixing on.

**Decision — the guard lives on a `VehicleSocBasis`, not in the factories.** The percentage travels
with its age and the limit it is judged against, replacing the bare `double?` both
`TargetedChargeRequestFactory` and `FastChargeLimitFactory` used to take. A percentage on its own
cannot answer the only question that matters at the moment of conversion — *is this still true?* —
and the refusal wording lives there too, so the three doors (web tabs, HTTP API, Home Assistant
button) cannot word it differently. `Vehicle:MaxAge` rides on the basis rather than on
`VehiclePackLimits`, because it describes the **feed** and the pack figures describe the **car**: two
configuration sections, and that split is deliberate.

**Decision — absent is not stale, and is refused in its own words.** An installation with no feed is
fully supported ([#137](https://github.com/mpospisil/gleanvolt/issues/137)) and sees no change at all.
The two failures look alike from the arithmetic's side — neither yields a number — and want opposite
things from an owner: one a feed, or asking in kilowatt-hours for good; the other the portal button
pressed and the same request again. `VehicleSocBasis.None` is explicitly not stale, and a reading
carrying range and a plug state but no percentage is not stale either, whatever its age.

**Decision — it guards a conversion; it does not gate charging.** The feed stays advisory and nothing
on a hardware path may depend on it — which was the second reason [#101's gates](#what-we-deliberately-did-not-build)
were declined: *a gate on an advisory feed fails the wrong way*, refusing valid charges whenever the
cloud session lapsed. This is not that gate. Asking in kilowatt-hours never reads the car, and `Full`
on a fast charge asks it for nothing, so a dead feed cannot stop a charge — only a *percentage* one,
and only by naming the reason.

**Decision — a just-in-time tail on an energy request still splits from whatever reading there is.**
The one place a stale percentage is deliberately still used. An energy request's amount is what the
owner typed, so the reading can only shift *when* the held stretch lands, never how much is delivered.
Refusing there would gate charging on the feed; silently dropping the hold would change behaviour
without saying so. A plan that holds the wrong stretch back still delivers the energy asked for.

**Decision — the form says so before the button does.** Both tabs' `SocConversionHint` went through
the same guard. A hint reading *"From 42% now, that is about 32.5 kWh"* above a Start that refuses is
the page contradicting itself, and the hint is where an owner reads the conversion first.

Not taken: [#101](https://github.com/mpospisil/gleanvolt/issues/101)'s impossible-target gate. This
gives it the trigger it was waiting for — the portal does carry `settings.target_soc` — but that is a
different decision about a different number, and it is still deferred.

---

## 2026-09-03 — A download you can check, and an -rc that cannot take `latest` (issue #148)

**Context.** Two defects in what the release step published, both cheap. Someone downloads a ~100 MB
zip from a web page and runs it with the privileges of whatever it controls, and there was nothing to
check it against. And `gh release create` infers nothing from a tag, so a `v0.1.0-rc1` would have
published as a full release and taken `latest` — which is what `docker pull …:latest` and every "get
the newest one" instinct then follow.

**Decision — `SHA256SUMS` over the final artifact set.** Generated in the release job after the
artifacts are collected and checked, written outside `artifacts/` and moved in, because a checksum
file that lists itself is a checksum file that can never verify. It lists bare filenames rather than
paths so that `sha256sum -c` works in whatever directory the download landed in, and the notes give
the line with `--ignore-missing`, because a user has taken one file and not all thirteen.

**Decision — `--prerelease` derived from a hyphen in the version.** SemVer's prerelease marker, and
the build numbers this workflow derives never contain one — so this is a guard on the product line
rather than a routine path. It is worth having precisely because the day it matters is the day nobody
is looking.

**Decision — build provenance attestation, which the issue left open.** Taken.
`actions/attest-build-provenance` over each zip and `.nupkg`, costing `id-token: write` and
`attestations: write` on the release job alone, and free for a public repository.

The reasoning is that checksums and attestation answer different questions. `SHA256SUMS` proves a
download matches what the release page claims; it says nothing about whether the release page is
telling the truth, and it is served by the same host as the thing it vouches for. An attestation is
signed by GitHub against the workflow run and the commit, and `gh attestation verify` checks it
without trusting the page at all. That is the same argument `SourceRevisionId` already makes for the
assembly — a version number is shared by every build that carries it, and the commit is what makes
one build identifiable — carried out to the file someone actually downloads. For a binary that
controls mains electrical hardware, that is worth four lines of YAML.

Not over `SHA256SUMS` itself: an attestation there would add nothing the attestations over the
artifacts do not already say.

**Consequences.**

- The release job now holds three permissions rather than one. Still only that job; the jobs that
  merely build a binary continue to run under `contents: read`.
- The notes gained a "Verify your download" section carrying both commands, including the Windows
  one, since `win-x64` exists for people who have never heard of .NET and will not have
  `sha256sum`. It also says that PowerShell prints the hash in upper case and the file lists it in
  lower, which is the first thing that would otherwise look wrong.
- `SHA256SUMS` covers the `.snupkg` symbol packages too. They are attached, so they are checksummed;
  only the attestation is narrowed to the things people consume.

---

## 2026-09-03 — A build nobody has started is not a build (issue #147)

**Context.** Nothing in the pipeline had ever executed a produced binary. Everything the release
workflow checked, a compiler had already checked. The failures that actually reach a user are the
other kind: Blazor's client script not surviving a self-contained publish, a missing native
dependency, ICU absent so a named timezone throws, an arm64 build that is quietly x64, or a binary
reporting a version nobody built.

**Decision — the publish matrix extends over runner as well as RID.** `linux-x64` on `ubuntu-latest`,
`linux-arm64` on `ubuntu-24.04-arm`, `win-x64` on `windows-latest`, all free for a public repository.
The publishes become native as a side effect, which is welcome but not the point; the point is that a
binary can now be *started* on the platform it names. Cross-compiling for arm64 and never running it
on arm64 was the specific hole.

**Decision — the smoke test starts from the zip, not from the publish directory.** What a user
downloads is the archive. Unpacking it and running what comes out proves the archive is complete, and
on Linux that the executable bit survived — a zip that unpacks to a non-executable binary is a
download that answers "Permission denied", and nothing else in the pipeline would notice.

**Decision — one Python script, not a shell script per runner.** The four assertions are a contract,
and two implementations of a contract drift. Only archiving is split per platform, because there the
platforms genuinely differ: `zip` records Unix permission bits and `Compress-Archive` is what always
exists on Windows.

**Decision — the version assertion is equality with the number this run built.** The issue asked for
"not `0.0.0-dev`", which was the right test when a placeholder existed. Since #145 the version is
known before the build starts, and a dispatch legitimately produces `1.0.5-dev` — so "not -dev" would
fail every dry run while still passing a build stamped with the wrong number. Equality is both
correct in each mode and strictly stronger, and it is asserted in the two places the version appears,
the startup log line and `/api/v1/health`, because different mechanisms stamp them.

**Consequences.**

- The controller is pointed at `127.0.0.1:1` for both inverter and charger. Refused immediately
  rather than routed and dropped, so the unreachable-hardware path is exercised in milliseconds.
  Surviving that is the first assertion: a controller that dies when its inverter is absent is broken
  in a way worth failing a release for.
- `Controller__TimeZone` is set to a named IANA zone rather than left empty. It is the cheapest
  exercise of the ICU data a self-contained build has to carry, and it is one of the failure modes
  the issue names.
- The smoke test blanks `Solcast__ApiKey` and `Weather__ApiKey` rather than assuming they are unset.
  CI has no `.env`, but a developer running the script locally has one somewhere above them, and
  Solcast's daily quota is small enough that spending a call on a smoke test is a real cost.
- The cheap file-existence check on `blazor.web.js` added in #146 is **removed**, being strictly
  weaker than asking a running binary for the file. That is not a theoretical difference: deleting
  the file and re-running produced a **200 with an empty body**, not a 404, because the static asset
  manifest still lists it. The HTTP check therefore also asserts a non-zero length, which is the only
  thing that catches that case — and an empty 200 is exactly the dead page the
  `RequiresAspNetWebAssets` comment in `Gleanvolt.Worker.csproj` warns about.
- The API is switched on for the test, because `/health` lives on it, which means a key must be
  configured: enabled with no key is a deliberate startup failure.

---

## 2026-09-03 — One job per runtime identifier, so a broken target names itself (issue #146)

**Context.** All three self-contained publishes ran in one `for rid in ...` loop inside a single job.
Three consequences, and the first is the one that matters: a `linux-arm64` failure read as "Release
failed" in the checks list, and which target broke was a line in a log rather than a thing on the
page. They were also serial when they are entirely independent, and all three built on the same
runner — correct for a cross-publish, and the reason nothing could ever *start* a `win-x64` binary.

**Decision — the workflow is four jobs, each answering one question.** `version` decides the number,
`build` builds and tests and packs, `publish` is a matrix over the three RIDs, `release` tags and
publishes. The split is by question rather than by convenience: reading the checks list should tell
you what failed without opening anything.

**Decision — `version` is its own job.** The publish matrix must not recompute the build number:
three legs each reading the tag list is three chances to disagree, and the zips would be named
differently from the packages. One job derives it, every other job is handed it. Same reasoning as
the `version` job in `publish-image.yml`, and now the same shape.

**Decision — `fail-fast: false`, stated rather than inherited.** The guarantee that matters — no
release carrying two zips instead of three — comes entirely from the `release` job's `needs:` on the
matrix, which a failed *or* cancelled leg breaks either way. Given that, cancelling the siblings buys
a few runner minutes and costs the answer to "is this one target or all three?", which is the exact
question splitting the job up was meant to answer. The issue suggested fail-fast contributed to the
safety property; it does not, and `needs:` alone is load-bearing.

**Consequences.**

- Each leg uploads its own artifact (`release-zip-<rid>`), and the packages theirs
  (`release-packages`). The `release` job collects them with `pattern: release-*` and
  `merge-multiple: true` — a pattern rather than "everything", so an artifact added later does not
  silently become a release asset.
- A new step asserts the three zips and five `.nupkg` files are actually present before the tag is
  pushed. The matrix cannot reach the release job half-finished, but it can be *edited*
  half-finished: a RID dropped from the list and left in the release notes would promise a download
  that is not attached.
- `permissions` is now `contents: read` at the workflow level, with `contents: write` asked for by
  the `release` job alone. Nothing that merely builds a binary holds a token that can push a tag.
- The publish still cross-compiles all three RIDs on `ubuntu-latest`. #147 extends the matrix with a
  runner per RID, which is what the matrix makes possible and the loop did not.

---

## 2026-09-02 — The product line is in the repository, the build number is not (issue #145)

**Context.** The 2026-08-10 record below made the git tag the single source of truth and kept a
`0.0.0-dev` placeholder in `Directory.Build.props`, reasoning that storing a real version "adds a
commit per release whose only job is to agree with a tag". That reasoning holds for the *whole*
version and fails for half of it. A tag name is typed by a human, so the number that reaches the
packages, the image and the release is whatever that human typed — the placeholder guaranteed the
parts agreed with each other, but nothing guaranteed any of them was the number intended. And `v*` as
a trigger meant the only way to find out was to create something permanent.

**Decision — the version is split by who decides it.** The major and minor are an editorial claim
about the product, so they live in `Directory.Build.props` as `<MajorMinorVersion>`, in a commit,
reviewable. The build number is bookkeeping, so nobody types it: `release.yml` reads the tags already
on that line and takes the lowest number not yet claimed. The old objection is answered rather than
overridden — there is still no bump commit, because the half that would need one is the half a
machine now supplies.

**Decision — the tag is an output, not a trigger.** `release.yml` is `workflow_dispatch` only. It
builds first and tags afterwards, with the number it just used, so a tag cannot name a build that
does not exist. `push: tags: ['v*']` is gone: it was a second entrance that derived a version from a
name, which is exactly what this removes. The `release` input separates the two things a dispatch can
mean — off, it proves the build and creates nothing; on, it tags and publishes.

**Decision — `VersionPrefix`, never `Version`.** The SDK derives `AssemblyVersion` and `FileVersion`
from the prefix and composes `Version` as prefix + suffix. Setting `Version` outright leaves the
other two reading the SDK's own `1.0.0` default, so a package called `1.0.7` would contain an
assembly stamped `1.0.0` — agreement broken in the one place nobody looks.

**Consequences.**

- A build with no `-p:BuildNumber` is stamped `-dev` and is self-evidently local: `1.0.0-dev`. The
  suffix is set *before* `BuildNumber` is defaulted, so it reads the caller's value rather than the
  fallback. That single condition is the whole local-versus-CI distinction.
- A dispatch that will not tag still builds the exact number it would have used, stamped `-dev`:
  `1.0.5-dev` proves the build-number path without producing a filename that claims a release.
- Two release runs at once would read the same tag list, so the job is serialised by a `concurrency`
  group. The tag push is the backstop: it is rejected if the tag exists.
- `.dockerignore` keeps `Directory.Build.props` out of the image build context, so both Dockerfiles
  mirror the product line as an `ARG VERSION` literal. A mirror drifts, and this one would drift
  silently — a locally built image reporting the previous line at startup is not a build error.
  `DockerfileTests` asserts the literal against the props, the same guard already used for the
  hand-written `COPY` list.
- `publish-image.yml` off a tag now reports `<line>.0-dev` rather than `0.0.0-dev`, which is the same
  string a developer's own build produces.
- **A tag pushed with `GITHUB_TOKEN` starts no other workflow.** So `release.yml` tagging does not
  wake `publish-image.yml` on its own. Setting a `RELEASE_TAG_TOKEN` PAT makes it automatic; without
  one the release still completes and the run summary says the image needs a dispatch, rather than
  leaving the gap to be discovered by its absence.

Supersedes the placeholder half of
[2026-08-10](#2026-08-10--the-git-tag-is-the-version-the-build-carries-it-and-says-so). The other
half of that record stands unchanged: the commit still travels with the version, and one invocation
still makes every artifact.

---

## 2026-09-02 — Two feeds run together, the week is counted, and the handover is a setting (issue #141)

Phase 3 of #137, and the only phase whose deliverable is a measurement. The MQTT source and
`VwGroupUpdateService` run side by side on the reference install; nothing is decided until a week of
real data exists; and whatever is decided, **no code is deleted**.

### The measurement is instrumented rather than eyeballed

`VehicleFeedComparison` counts what each feed actually delivered, and `/vehicle-feeds` is where the
figures are read off. Four questions, four sets of numbers: cadence, agreement, coverage, survival.

Three decisions inside it are not obvious.

**It lives inside `VehicleStateHolder` rather than beside it.** The holder keeps the newest reading and
discards an older one — so a feed that is consistently *second* leaves no trace anywhere else in the
process, and "consistently second" is exactly the finding that would decide the handover. The only
place a losing reading is still visible is the method that throws it away. Owning it there also means
it cannot be missed by being resolved out of the container after the first readings have gone past.

**A reading is not a delivery.** The portal is asked every fifteen minutes and will hand back the
bundle it handed back last time; a retained MQTT message is replayed on every reconnect. Counting those
as deliveries would report a cadence the car never had, so the cadence is measured between *distinct*
capture times and a re-delivery is counted separately as a repeat. This is the difference between
measuring the car and measuring our own polling loop.

**Everything is since the process started.** The temptation was to persist it, so that a week survives
a redeployment. It was refused, and the reason is that it would make the measurement *worse*: a gap
that spans a restart is the restart, and folding the two together turns a deploy into evidence against
a portal. The claim being tested is an unattended week — the session count is already per-process for
the same reason — so a week means a week of one process, and the page says how long it has been
counting before it says anything else.

### Agreement is reported twice, and the parked half is the one that answers

Where two feeds' capture times land within half an hour of each other, their states of charge are
compared, and the mean keeps its **sign**: the finding is not that two numbers differ but that one
differs the same way every time, and an unsigned average would hide precisely that.

The pairing window is deliberately wide — the portal is a quarter-hour batch and the integration behind
the topic has a lag of its own, so a narrow window would mostly measure which feed happened to land
first. The cost is paid back by reporting the mean separation beside every figure, and by splitting out
the readings where **neither feed said the car was charging**. A parked car's SOC does not drift, so a
difference there is one of the two feeds being read wrong; a difference measured across twenty minutes
of charging is the car doing its job. Without the split the second would be reported as the first.

### The handover is performed by configuration, and there is no irreversible step

`Vehicle__Enabled=false`, stop the Home Assistant vehicle automation, leave
`Vehicle__DataAct__Enabled=true`. That is the whole of it. `VehicleMqttWorker`,
`VehicleTelemetryPayload`, `Vehicle__Broker*`, `Vehicle__Topic` and the per-car `Telemetry:Topic` stay
in the tree and keep working, and are covered by tests that do not know the portal exists.

Nothing is retired, for two reasons that outlive this site. If the portal disappoints in month two, the
old feed is one setting away. And it remains the answer for every car nobody has written a service
for — which is still most of them.

One change was needed to make the week countable at all: a reading published to the MQTT topic without
a `source` is now labelled `mqtt`. The payload contract is untouched — `source` was optional and stays
optional — but a feed that names itself nothing cannot be told from another feed that names itself
nothing, and the tally is grouped by that name.

### "Own a schema, not a client" is partly walked back, for one manufacturer

Worth stating plainly rather than leaving in the diff. #73 set the rule: this codebase owns a
*schema* — `captured_at`, `soc_percent`, and the rest — and every car's adaptation happens in Home
Assistant, so a second car costs no code. `VwGroupUpdateService` is a client. It has credentials, a
session, its own failure modes and a form flow that VW can change without notice, and it is exactly the
kind of thing that rule existed to keep out.

The justification is narrow and does not generalise: the EU Data Act portal is the **documented
statutory interface**, not a reverse-engineered app API. It is the owner's own data by law, free of
charge, and if it breaks it breaks in public with a regulator's attention on it — which is a different
risk from an undocumented endpoint that can be withdrawn in a release note, as VW's WeConnect OAuth
client was in May–June 2026.

The rule still governs everything else. A manufacturer with no statutory portal, or one whose portal we
have not written, is a Home Assistant automation publishing to a topic — and that path is still here,
still tested, and still one setting away.

### What the week measured, and what it decided

Both feeds ran from 2026-09-02 22:28 to 2026-09-08 21:24 — 5 d 23 h, and **not unattended**: ten feed
starts, so the "seven consecutive days" the issue asked for was never achieved. Everything below is
measured within continuous stretches and stands regardless, but the survival claim is weaker than
intended and this record says so rather than rounding it up.

| | VW portal (`vw-group …4196`) |
|---|---|
| Read attempts / produced a reading | 564 / 547 (97%) |
| Failures | 13 `SessionExpired`, 3 `UnusableData`, 1 transient |
| Distinct capture times | 76, of which 59 were forward deliveries |
| Gap between deliveries — median / longest | 59 min / 14 h 16 m |
| Gaps over 45 min | 30 of 58 |
| Steps backwards | **132**, worst −2 d 20 h |
| Sign-ins | **193** (median session 1 h 00 m, max 1 h 45 m) |
| Reading superseded by the MQTT feed | 311 of 547 (57%) |
| `settings.target_soc` | 80%, on every read |
| Charge-time-remaining | carried on every read — the MQTT feed never carried it |
| Plug state | **never** carried — 568 of 568 reads `Unknown` |
| Charge state | carried on 557 of 568 |

**Handover accepted.** `Vehicle__Enabled` off, the Home Assistant automation stopped, the portal feed
left on. No code deleted, and the MQTT path is one setting away exactly as promised.

**And by the time it was made, the portal was no longer the only internal feed.** #170 added
`vw-website`, which reads volkswagen.de directly: it polls fast **while the car is charging** and
returns nothing when it is not, and its readings arrive with roughly twenty seconds of lag rather than
hours. So the site now runs two manufacturer services with different jobs, and the handover replaced
one feed with a pair:

| | `vw-group` (Data Act portal) | `vw-website` (volkswagen.de) |
|---|---|---|
| When | always, every 15 min | only while charging; idles at 1 min |
| Lag | hours — the car's own batch cadence | ~20 s |
| Plug state | never | yes |
| Target SOC / time remaining | yes | — |

That pairing is why the loss of the MQTT feed's plug state costs nothing in practice, and it is also
why the two-feed comparison built for #141 keeps its subject: there are still two feeds to compare,
they still disagree about the same battery, and one of them is silent most of the day by design.

### The reading that nearly went the other way, and why it was wrong

The first pass over these numbers **declined** the handover, on the figure that looks most damning:
the portal's reading was already a median of **5 h 10 m old when it arrived**, and only 3% of reads
were less than half an hour old. Against a feed assumed to be live, that is disqualifying.

The assumption was never checked, and it was false. The retained MQTT message at the moment of the
decision was `2026-09-08T15:54:16Z` — 4 h 26 m old — while the portal was holding `19:17:18Z`, an hour
old. **The portal was three and a half hours ahead of the feed it was being measured against.**

Then the reason, which is the finding worth keeping:

| MQTT capture | Nearest portal capture | Difference |
|---|---|---|
| 09-04 08:09:34 | 09-04 08:09:34 | 0 s |
| 09-04 16:16:10 | 09-04 16:16:14 | 4 s |
| 09-05 16:31:05 | 09-05 16:31:11 | 6 s |
| 09-06 18:17:34 | 09-06 18:18:22 | 48 s |
| 09-07 16:08:20 | 09-07 16:09:50 | 90 s |
| 09-08 15:54:16 | 09-08 15:54:20 | 4 s |

Six of seven within ninety seconds. **The two feeds carry the same car reports** — `volkswagen_connect`
and the Data Act portal both ultimately surface the ID.4's own `car_captured_time`, by different roads.
Neither can be fresher than the car chooses to be, and the five-hour median is the **car's** reporting
cadence rather than either feed's lag.

Two lessons, and the second is the expensive one:

- **A comparison measures both sides or it measures nothing.** The instrument counted the portal
  exactly as designed and the analysis still reached the wrong verdict, because the benchmark was
  assumed rather than read. `VehicleFeedComparison` records per-source cadence honestly; what it could
  not do was stop somebody reading one column and calling it a comparison.
- **The MQTT feed's per-reading log line is `Debug`**, so a week of it is invisible in a production log
  while the portal's is `Information`. That asymmetry is what made the wrong reading easy, and it is
  worth fixing before the next feed is judged this way.

### What is genuinely wrong with the portal, and survives the correction

- **193 sign-ins in six days**, a session lasting an hour. Self-healing — every bounce recovered in
  about a second, no OTP and no CAPTCHA all week — and invisible to the owner, but "one sign-in is the
  healthy answer" was wrong by two orders of magnitude, and #138's question now has a real number.
- **132 backward steps.** The feed repeatedly produced a capture time older than one it had already
  delivered. Through the week this was cosmetic: `VehicleStateHolder` keeps the newest capture and
  refuses an older one, so the dashboard never regressed — and it still refuses with one feed, which is
  what makes the handover safe. What it costs is deliveries: a feed that goes backwards is a feed not
  advancing.
- **No plug state, ever.** 568 reads, 568 `Unknown`. The MQTT feed carried it and the portal does not,
  so the handover loses that field outright. The charger's own view of whether a car is connected is
  unaffected, and is the one that matters.

### "Own a schema, not a client" is partly walked back, for one manufacturer, after the week

Worth stating plainly rather than leaving in the diff. #73 set the rule: this codebase owns a
*schema* — `captured_at`, `soc_percent`, and the rest — and every car's adaptation happens in Home
Assistant, so a second car costs no code. `VwGroupUpdateService` is a client. It has credentials, a
session, its own failure modes and a form flow that VW can change without notice, and it is exactly the
kind of thing that rule existed to keep out.

The justification is narrow and does not generalise: the EU Data Act portal is the **documented
statutory interface**, not a reverse-engineered app API. It is the owner's own data by law, free of
charge, and if it breaks it breaks in public with a regulator's attention on it — which is a different
risk from an undocumented endpoint that can be withdrawn in a release note, as VW's WeConnect OAuth
client was in May–June 2026.

The rule still governs everything else. A manufacturer with no statutory portal, or one whose portal we
have not written, is a Home Assistant automation publishing to a topic — and that path is still here,
still tested, and still one setting away. **That is the reason the MQTT feed is switched off rather
than deleted**, and the reason it must stay that way: the day this becomes a two-car installation, it
is the only thing that works.

---

## 2026-09-02 — The interval belongs to the service, and "needs you" is not a slower retry (issue #140)

The VW portal now feeds the dashboard on its own clock. Three decisions in it are not obvious, and one
of them reverses a smaller one from #139.

### The cadence is the service's, and is not configurable

The host asks a service how long to wait and honours the answer. It does not own an interval and
neither does the configuration file.

The reason is that no single figure is right twice. VW's portal is a fifteen-minute batch delivery, so
asking faster achieves literally nothing; polling a sleeping Tesla wakes it and costs its owner range,
so asking *at all* has a price. A host-level `PollInterval` would have to be wrong for one of them, and
whoever set it would have no way of knowing which. `NextDelay` is re-read after every fetch, so a
backoff is the service moving its own number rather than the host inventing a policy for an API it
knows nothing about.

Not exposing it as a setting is the other half. An owner who shortens the interval to five minutes gets
the same data three times and three times the sign-ins; the number is a fact about the portal, and the
place to change a fact about the portal is the file that knows about the portal.

### A failure the owner must fix stops the feed, rather than retrying more slowly

`SignInRejected`, `OwnerActionRequired` and `NoDataRequest` set `NextDelay` to
`Timeout.InfiniteTimeSpan`, and the worker ends that service's loop until the process restarts.

The tempting alternative — retry once an hour, or once a day — is worse in both directions. A refused
password replayed on any schedule is how an account gets locked, and the schedule only decides how long
that takes. A consent screen is a legal act that no number of retries answers. And the state that
*deserves* the owner's attention is precisely the one a quiet hourly retry would keep looking like
weather.

What makes the full stop affordable is that a retry already exists and costs nothing: the
`/vehicle-portal` button, with its own fresh session. Clear the screen, press the button, restart.

**A state that never clears itself has to be said until it is fixed**, so it is said in four places: a
band in the web UI's layout — every page, not only the dashboard card it belongs to — a `Car feed` row
on Health, the `Car feed` entity for an automation to notify on, and a warning in the log **repeated
every six hours**. The repetition is the part worth defending: a warning written once has scrolled out
of `docker logs --tail` by the time anybody looks, and a stopped feed is otherwise silent in a way
indistinguishable from a parked car. It is a log line and never a request, so "it stopped asking"
remains literally true.

An emailed one-time code is this case exactly, and it is also detected **structurally** rather than only
by prose. `CanSignIn` — the guard that stops the word "consent" aborting a sign-in on a client literally
named "GIS Consent Portal" — counts every rendered input, hidden ones included, so an OTP page carrying
the address in a hidden `email` would have read as an ordinary sign-in page and been posted to. A field
named `otp` or `emailOtp` says "a person is required" in every language a needle list would have to be
translated into. `code` is deliberately excluded: it is OAuth's own parameter name, and a false positive
would abort a working sign-in — worse than the false negative it prevents.

`NoDataAvailable` is deliberately on the other side of the line and does not even back off: a newly
created data request takes hours to fill, and backing off would take hours more to notice that it had.

### A reading is assembled from several deliveries, and dated by what contributed to it

The first live read settled a question the fixtures could not. The portal's newest delivery for the
reference ID.4 carried 47 fields — a real odometer (53,065), a real charge target (80), doors, windows,
parking lights, climate consumption, charge-mode settings, error codes — and **no state of charge, no
range, no plug state and no charging state**. Nothing was a sentinel and nothing was misspelled: the
vocabulary matched what was there. The battery simply was not in that delivery.

That is what `type: partial` means, and it had been read as "the newest delivery is the car". It is
not: each delivery carries the reports that changed, so which report type you get is a coin toss.

**So a read merges deliveries, and does it adaptively.** The newest first; older ones only while the
merged reading still has no state of charge; never more than four, which is an hour of a fifteen-minute
request and the span over which a parked car's SOC does not meaningfully move. A car whose newest
delivery carries the battery downloads exactly one ZIP, as before — the budget is a ceiling, not a cost.
Merging itself needed no new rules: several snapshots, sentinels filtered first, newest real value wins
is what the mapper was already built to do, which is the whole reason #139 wrote those tie-breaks
before anything needed them.

**What merging did make load-bearing is the dating.** The mapper used to stamp a reading with the
newest snapshot in the pile. Within one delivery that is minutes of slack and pedantic to argue about;
across merged deliveries it is the difference between honest and not — a state of charge from 10:14
carrying a 10:29 status report's clock is a stale reading wearing a fresh face, and freshness is the
one thing this feed exists to let an owner judge. A reading is now dated by the newest snapshot that
actually **contributed a value** to it.

**And the diagnostics grew the half they were missing.** The unrecognised-names list answers "what did
you not read", and on its own it cannot distinguish "the bundle never carried that field" from "it
carried it and the value was a sentinel" — opposite problems with opposite fixes. Both surfaces now
also report what *was* recognised, with each field's raw value, quoted. The same reasoning applies to a
report dropped for having no timestamp: it used to vanish whole, taking its field names out of the
unrecognised list too, so a battery report under an unfamiliar timestamp spelling looked exactly like a
bundle that never carried a battery.

### The energy contents are not a state of charge, and the measurement is why we know

They were surfaced precisely to answer whether a percentage could be divided out of them for a
delivery that carried no SOC. The live read answered it: `328.5` of `738.0` is **44.5%**, against the
**50** the same car's `battery_state_report.soc` reported in the same read. The units are not
kilowatt-hours and the pair plainly does not describe the same quantity the percentage does — a reserve
below the usable window would explain it.

Had that division shipped on the plausibility of the names alone, it would have been wrong by five and
a half points in the one number every kilowatt-hour target is computed from, and wrong *silently*. The
fields stay recognised and unread, which is what `KnownButUnused` is for.

### A merged reading is dated by its state of charge

The merge budget was justified as "four deliveries is an hour of a fifteen-minute request". The live
portal then offered **thirty** deliveries whose newest four spanned most of a day: it delivers when the
car reports, not on a clock. So a state of charge can be hours older than the status report merged
beside it, and dating the pair by the newer of them would show an old percentage as minutes fresh.

The reading is therefore dated by the **state of charge's own snapshot**, falling back to the newest
contributing field only when there is no SOC at all. Everything else on a `VehicleState` is display;
the percentage is what a target is computed from and what `MaxAge` is judged against, so it is the
field the timestamp belongs to. The budget bounds what a read costs over a domestic uplink and says
nothing about how old the answer is — the answer says that itself.

### The session is held — reversing #139's "sign in afresh every time"

The on-demand reader builds a cookie jar per press, and #139 recorded why: a held session that has
quietly expired fails in a way that looks like bad credentials, and nobody knew how long one lived.

On a clock that trade inverts. Signing in afresh every fifteen minutes means ninety-six password
replays a day at a real identity provider, which is the thing #137 was most careful about. So the feed
holds one session, and the client's existing "sign in when bounced" behaviour — already exactly once
per call — handles expiry.

**And it measures.** Nobody could answer #138's session-lifetime question because nothing had ever kept
a session; the first thing that keeps one is the first thing that can measure one, so
`VwGroupPortalClient` gained a `SignedIn` event and the service times the gaps. It is a lower bound by
construction: a session is discovered dead only when it is next used. The client got no clock — it says
*that* it signed in, and whoever cares what time it is timestamps it.

### Precedence between two sources belongs to the composition root

`VehicleStateHolder` is last-write-wins, so "if both feeds are on, the manufacturer's wins" cannot be
expressed inside either worker without one of them learning about the other. It is decided where both
are registered: with `Vehicle:DataAct:Enabled` on, `VehicleMqttWorker` is not registered at all.

Silence is the failure mode that mattered here, so `VehicleUpdateWorker` logs at startup when
`Vehicle:Enabled` is still true — an MQTT automation that is publishing to a topic nobody subscribes to
otherwise looks exactly like a working feed.

### The card shows the car because it is defined

The vehicle section used to hide until a reading arrived, which made three situations identical: no
feed, a feed that has not spoken yet, and a feed that has stopped. The car is configuration and the
feed is an attachment, so the card shows the car and then names the feed's state — with *stale* and
*sign-in required* rendered differently, because they need opposite things from the owner and a charger
sitting idle is already the most convincing impersonation of a fault this controller can produce.

### What was kept small on purpose

`IVehicleUpdateService` has five members and no credential abstraction, no capability taxonomy and no
auth-model enum. What it exposes about authentication is not *how* a service authenticates but whether
it currently can. One implementation cannot tell you what a second one wants, and the second one — a
car that must be woken to answer — is the argument that should shape any of that.

---

## 2026-09-01 — The VW portal is reachable headlessly, and five of our assumptions about it were wrong (issues #137/#139)

The EU Data Act client now signs in and reads the reference ID.4 from a button on `/vehicle-portal`.
Getting there took a live trace of the whole flow, and almost every failure was ours rather than the
portal's. Recorded because each one is invisible from the outside and expensive to rediscover.

### The sign-in

- **`redirect_uri` is exactly `{portal}/login`.** A locale segment spliced in — `/de/en/login`,
  matching the paths the portal serves pages under — is answered `400 invalid_request, "Mismatching
  redirection URI"` before any credential is sent. The client id is registered against one string.
- **`state` is not a nonce.** It is `country__language__BRAND` (e.g.
  `de__en__VOLKSWAGEN_PASSENGER_CARS`), and the portal's `/services/callbacklogin` decodes it to route
  the callback. With a random state the flow completes at the identity provider, lands back on the
  portal, and every `proxy_api` call then answers 401 with no session cookie set — a failure that
  looks like anything except a malformed request.
- **The portal must be primed** with a `GET /` on the same cookie jar first; its callback needs the
  AEM cookies that sets. `prompt=login` is sent too, because the portal's own client sends it.
- **The CSRF token is a JavaScript variable**, single-quoted, named by `csrf_parameterName` — not a
  hidden input and not in the template model. The identifier page *also* renders `_csrf` as an input,
  so step one works without reading it and hides the gap; the password page renders no inputs at all
  and answers `400` with a `generalErrorBranded` page.
- **The password page ships no `<form>` and no `<input>`.** `useClientRendering: true`, and everything
  is in `templateModel` — which a lazy `{.*?}` regex truncates at the first `}`, inside the nested
  `clientLegalEntityModel`. Its `postAction` is relative to the sign-in service's *client root*, not
  to the page.
- **"Signed in" is a question of host, not path.** The landing page is `/de/en/user.html`; a check for
  `/login` in the path gets it wrong in both directions.
- **This client is named "GIS Consent Portal".** Its ordinary email form therefore says "consent" six
  times — in the app name, the template model and the visible subtitle *"Welcome to Consent
  Portal"*. A consent-screen detector that searches page text aborted every sign-in before the first
  field was filled. The rule that replaced it: **a page you can sign in on is a sign-in page**,
  whatever words are printed on it.

### The delivery

- The data request identifier lives on `/datarequest/vehicles/{vin}/metadata/partial` as
  `Identifier`. **It is not on the vehicle list**, and reading it from there reported "no data
  request" for a car that had had one since August.
- The dataset list returns `{name, createdOn, size}` and **no download URL**. The download is a
  separate call whose dataset is chosen by a **`filename` request header**; `type: partial` is
  required on both.
- `/proxy_api/consent/me/vehicles` requires `?viewPosition=FRONT_LEFT` or answers 400.

### The vocabulary, from a real bundle

Ours was written from a description and was camelCase; the portal's is snake_case, so essentially
nothing matched. A live capture (committed, sanitised, as `id4-live-capture.json`) corrected it:

| | Real |
|---|---|
| State of charge | `battery_level_HV.value` — **not** the documented `hv_soc`, which this car does not send |
| Odometer | `mileage.value` |
| Charge state | `charging_state_report.current_charge_state` |
| Target SOC | `settings.target_soc` |
| Captured at | `car_captured_time` |

**`remaining_charging_time_complete` is `"9900s"`** — seconds, unit attached to the digits, where the
dictionary documents minutes. A plain numeric parse rejects it, and #73's present-but-unusable rule
then discards **the whole bundle**: one suffix costing every field. Durations are now parsed
unit-aware.

VW's own Data Dictionary V5.0 (1,142 fields) is the authority, and evcc keeps a transcription at
`vehicle/vw/eudataact/datadictionary.json`. It is worth consulting before guessing a field name —
though note it documents what the *programme* can emit, not what a given car does.

### What this says about the bet in #137

**Unattended re-login works.** Six sign-ins from a cold cookie jar with only an email and a password,
no OTP and no CAPTCHA. That is the fact the stored-credentials decision was resting on, and it holds
— which also means the ~15 h expiry recorded in #73 is a property of how the session was kept, not of
what the portal demands.

Against that: five undocumented behaviours in one sign-in flow, none discoverable without a live
trace, all of which VW can change without notice. The "own a schema, not a client" rule was walked
back for this one manufacturer on the grounds that it is the statutory interface. That reasoning
stands, and so does its price — this file is now part of the maintenance cost.

---

## 2026-09-01 — A configured secret reaches the UI only when the host has decided a login is enforced (issue #143)

`/pv-system` had to show the MQTT broker credentials, and the same question is queued for the API key
(issue #142). The web UI is an **open LAN dashboard by default**: no `Web:PasswordHash` means
`WebOptions.AuthenticationRequired` is false, the default policy admits everyone, and the `[Authorize]`
on the page permits an anonymous visitor. `MQTT_PASSWORD` is not a read-only credential — it is the
account that publishes to the `.../set` topics, which start and stop the car. Rendering it on an
unauthenticated page would hand the wallbox to anything that can reach port 8090, which is the outcome
`HomeAssistant:Enabled = false` and the API's fail-fast on a missing key both exist to prevent. A page
cannot be the reason a surface that defaults to closed ends up open.

**So the decision is not shown in the markup.** The composition root knows both `WebOptions` and the
secret; it builds the display record with a `null` secret unless a login is actually enforced, and the
page renders what it was given. That is the same shape as `ReadOnlyModbusClient`, and for the same
reason: a component that *cannot* do the wrong thing beats one that remembers not to. An `@if` in a
Razor file is a rule someone deletes while rearranging markup, and its failure mode is silent and
network-wide.

Three consequences worth stating:

- **Withheld and absent must not render alike.** "A password is set and you may not see it" and "the
  broker is anonymous" are different facts about the installation, so the record carries both the
  nullable secret and a `HasPassword` flag, and the withheld case names `Web__PasswordHash` as what
  makes it readable.
- **Masked even when permitted.** A login is not a closed door; a shoulder and a screenshot are a
  different threat from the network. The value renders behind *Reveal*, with *Copy* beside it so the
  common task — pasting it into a config file — never requires putting it on screen.
- **The name is not the secret.** Usernames, client ids and topics stay visible unconditionally. They
  are what makes the section useful for the "why is the broker refusing us?" question, and none of
  them is a credential.

The next surface that has to print a secret should reuse this rather than re-deciding it: build the
record in the host, gate it on `AuthenticationRequired`, and hand the page a value or a null.

---

## 2026-08-26 — An edited plan is constraints, not a schedule to replay (issue #128)

The ask was "let the caller edit the plan it was quoted and send it back". The obvious implementation —
accept the blocks and execute them — cannot work here, and the reason is the mode's whole point.

**A plan is a derived value, rebuilt on every poll.** `TargetedChargeProvider` calls the planner each
cycle with a refreshed forecast and the measured delivery. That is what lets a sunnier afternoon than
forecast shrink the grid block before any of it is bought. A plan quoted at 22:00 is stale by 22:05, by
design. Replaying one gives that up — and goes silently wrong besides: the blocks were computed against
a `deliveredEnergyWh` and a forecast that stop being true immediately, so a replayed plan keeps buying
grid for energy already in the car, and reports no shortfall, because shortfall is *also* a computed
field of the plan it is no longer computing.

So what a caller edits becomes `TargetedChargeConstraints` and the planner keeps planning inside them.
The window is the owner's; what happens in the window is still the forecast's to decide.

**Applied by narrowing the slices, not by post-processing the answer.** Everything in the planner flows
from one list of forecast slices — the pace, the blocks, the solar/grid split, the ceiling, and
therefore the shortfall. Trimming that list is the whole of honouring a time constraint, which is why a
constraint cannot make the plan lie: there is no second path that ignores it. Two things had to be got
right around that:

- **Reserve before you narrow.** The home battery books its share against the whole window, then the
  car sees the subset it is allowed. Reserving inside a shrunken window concentrates the pack's entire
  need into the hours the owner happened to allow the car, and reads as a day with no surplus in it.
- **Pace to the window that exists, not the deadline.** `hoursLeft` was measured to the deadline, so a
  `notAfter` that ended the window early computed an average over hours the charger was not allowed to
  run in — delivering a fraction of the target and calling it paced. Now the pass clamps its horizon to
  the last slice it was given, which is identical to the deadline whenever nothing has been cut.

**The grid cap is spent as the pass goes, not subtracted from the total.** The first implementation
capped by asking for less energy overall; that also cut the *sun's* share, which is the opposite of
what "buy no more than this" means. It is now a budget the pacing draws down, so a cap of zero means
sun-only rather than nothing-at-all.

**Only the impossible is refused.** A limit that makes the request partial is a legitimate thing to
ask for and comes back as a shortfall. What is refused, before anything starts, is a window with no
time in it — which would otherwise start a mode that sits idle until the departure and then reports it
delivered nothing.

**And the shape is additive.** The limits ride on the existing request body, so the preview and the
start take the identical body — what you quote is what you commit to, the limits included — and
`/charging/start` gains the capability without an existing caller moving endpoints. The first attempt
wrapped the preview body in a new object and would have broken every caller of it.

---

## 2026-08-26 — Documentation that cannot be found is not documentation (issue #126)

Two faults, one symptom, and the symptom was that everything looked fine.

**`GenerateDocumentationFile` set in `Directory.Build.targets` does nothing.** The flag evaluates to
`true` and the compiler writes the `.xml` — into `obj/`. The SDK turns that flag into a
`DocumentationFile` and into the `DocFileItem` that copies it beside the assembly, and it does both
while importing its own targets, which happens *before* `Directory.Build.targets`. So the copy has
nothing to copy. `Gleanvolt.Api` had worked around it in its own `.csproj` for long enough that the
workaround's comment explained the cause correctly — and `Core`, `Hosting`, `Infrastructure` and `Web`
never got the same treatment.

It now lives in `Directory.Build.props`, **unconditionally**. Not conditioned on `IsPackable`, because
a per-project opt-in is exactly what produced the trap, and a documentation file for a test project
costs a file nobody reads.

**An `IOpenApiSchemaTransformer` cannot describe an enum.** It is never invoked for one hoisted into
`components/schemas`; the obvious implementation compiles, registers, runs, and changes nothing at all.
That cost an hour, and the note is here so it costs nobody else one. A **document** transformer works:
by then the component is an ordinary object in a dictionary.

**The transformer only ever adds.** The built-in generator reads the same comments at compile time and
does describe enum *types* once their XML is findable; what it never produces is the per-value legend,
which is the half that matters — `one of: off, solar, forecasted, fastNoBattery, targeted` is a list of
words to guess between. So the type summary is kept exactly as the generator left it and the legend is
appended. Two consequences: this can never silently disagree with the compile-time reading of the same
source, and an SDK that starts doing it properly leaves this with nothing to do rather than something
to fight.

**Every failure path ends in "no description."** Missing file, malformed file, trimmed publish. A
document without descriptions is poorer; an API that refused to serve its own schema because a comment
file was absent would be worse.

**And it is asserted, not assumed.** The whole failure mode is that it looks correct from every angle
the build can see — so the tests read the *served document* and check the descriptions are in it. One
trap worth knowing when writing such a test: OpenAPI 3.1 renders a nullable reference as
`oneOf: [null, $ref]` and hangs the property's description on the branch rather than on the property,
so the naive check reports two dozen false positives. It reported mine.

---

## 2026-08-26 — The car is described once, and a car can only narrow a limit (issue #124)

#111 gave the installation one description. The car never had one: its usable pack and charge
efficiency sat in the `Vehicle` section — which is about an **MQTT feed** — and the three settings that
actually decide how it is charged were the *charger's*, borrowed and used as though they were the
car's.

That last part is the reason this was not a tidy-up. `ChargePowerConverter` is built from
`ChargeControl:Phases`, documented as the number of phases **the charger** charges on, and every
watts↔amps conversion in the controller runs through it. A single-phase car behind a three-phase
wallbox therefore had every power figure overstated threefold — #122's deferred charge starting hours
late, the day plan budgeting energy the car could never take. Invisible on the reference install only
because its car happens to match its wallbox. That is luck, not design.

**The rule that took the most care is that a car can only ever *narrow* a limit.** The installation's
maximum is the site's supply and the wiring in the wall; the car's is a second constraint, never a
replacement. So `ChargingLimits.Intersect` takes the higher floor, the lower ceiling and the fewer
phases — and lives in **one** place. That last part is not fastidiousness: the rule is three lines, it
would be entirely reasonable to write inline at each of the six call sites, and that is precisely how
six call sites come to disagree about whether "the maximum" means the wallbox's or the car's.

**An unstated figure narrows nothing, and an absent section changes nothing.** `EvInfo.Unknown` is a
first-class state rather than a null, so every consumer reads a car whether or not one was described.
`IsConfigured` is judged on the values rather than on reference identity, because the two ways of
saying nothing — no section at all, and one entry with every field defaulted — must read the same. The
second is what the shipped `appsettings.json` produces, so it is the case every default install runs.

**A band that inverts is a startup failure.** A car whose floor is above the installation's ceiling can
never charge, and every symptom of that is silence: press the button, nothing happens, no error
anywhere. Caught in the resolver naming both keys, which is the same posture `PvSystemResolver` takes
and for the same reason.

**The feed keeps its section.** `Enabled`, the broker, the credentials, `MaxAge` and
`ReconnectInterval` describe the *feed*; only `Topic` moved onto the vehicle, because two cars on one
broker are two topics. Moving the rest would have repeated the mistake being fixed — filing a thing's
properties under whatever happens to report on it.

---

## 2026-08-26 — A fast charge can be deferred, and deferring is not planning (issue #122)

The pack, not the price, is the reason. A lithium cell ages faster the longer it is held high, so the
20 points above 80% are worth buying as late as possible — and a fast charge pressed at 22:00 for an
07:00 departure spends nine hours at 95% to do two hours of work.

**The obvious objection first: `Targeted` with `JustInTime` already does most of this.** It holds a
tail back to land at the deadline, measured down from a rest SOC that defaults to 80%, and on a sunny
day it is strictly better because it buys the first 80% from the roof. That was raised in the issue
before anything was written, and the answer that carried was that the two are different tools: this is
arithmetic on one line, forecast-free, works in December at 03:00, and lives on the tab somebody
reaching for a fast charge is already looking at. If it ever grows blocks, or a forecast, or pacing,
it has become the targeted mode and should be deleted rather than maintained.

So `FastChargePlanner` is deliberately trivial: `remaining ÷ power`, subtracted from the departure. No
surplus, no house load, no battery, no blocks.

**Two things in it are not trivial, and both are about the power it divides by.**

*It must be the car's, not the installation's.* An 11 kW wallbox in front of a car with a 7.4 kW
on-board charger is a plan an hour short of the time it needs — and this is the mode with no slack by
construction, because arriving *just* in time is the whole point. So the plan uses the observed draw
once the car has drawn anything, and says (`PowerObserved`) which of the two figures it used, because
presenting an estimate as a measurement is how somebody ends up trusting the first schedule.

*And it must be remembered across the pauses.* While a deferred charge waits, the car draws nothing.
A power read fresh each cycle would fall back to the installation's maximum every poll and forget,
continuously, that this car only does 7.4 kW. That is a start time an hour late, arrived at by a
component that looks correct in isolation.

**Anything uncertain resolves to charging, never to waiting.** A zero or NaN power returns *no plan*
rather than a nominal figure: dividing by something near zero defers the charge to the end of time,
which produces no error, no charge, and a flat car at 07:00. The failure directions here are not
symmetric and the code says so.

**The start time is left in the past when there is not enough time**, rather than clamped forward. A
plan clamped to now reads as punctual; a start time an hour ago is true and is what the shortfall is
computed from.

---

## 2026-08-26 — The fast mode's hold arms on charging, not on mode entry (issue #122)

#119 armed the discharge hold when `FastNoBattery` was selected. That was right when selecting the
mode and charging were the same instant. With a departure they are hours apart, and arming at entry
would lock the pack out of serving the house from 22:00 to 04:02 — six hours of the evening carried by
the grid, nothing charging, and no line in the log connecting the two.

So the arm moved to the first cycle that actually charges. Three properties had to survive the move:

- **Still armed by default.** Keeping the pack out of the fastest charge the site can deliver is the
  mode's entire reason for existing; the owner never has to remember to.
- **Still armed *through* the switch**, for the reason #119's record sets out at length: the HA switch
  publishes what is armed, not what was asked for, so a hold armed beside the selector leaves the
  owner's OFF as a `Set(false)` no-op that raises no event.
- **Idempotent.** It now runs on every cycle rather than once, so it fires only on the transition —
  otherwise it would re-arm, every poll, a hold the owner had deliberately switched off mid-charge,
  and #119's central promise would be quietly undone by #122.

The release did not move: it is still keyed on the mode no longer being `FastNoBattery`, which covers
every ending without enumerating any of them.

---

## 2026-08-25 — A fast charge takes an amount, and the amount is a stopping condition (issue #119)

`FastNoBattery` charged until the car said stop. *"I leave in an hour and I need 20 kWh"* could only be
expressed as `Targeted`, which needs a departure it does not have, builds a forecast plan it does not
want, and deliberately places its grid block **as late as it can** — the exact opposite of what
somebody pressing *fast* is asking for.

So the mode takes an amount: nothing (Full, the default and the old behaviour), an amount of energy, or
a battery target converted to energy once at activation. Three things were decided along the way.

**The amount is a stopping condition, not a plan.** No planner call, no forecast dependency, no
solar/grid split, no shortfall arithmetic, no pacing. The setpoint is at the maximum from the first
cycle to the last, and the amount decides only when to stop. `FastChargeLimit` is therefore a separate
record from `TargetedChargeRequest` rather than a reuse of it: everything that makes that type what it
is — `DepartBy`, `Priority`, `TailEnergyWh`, `RestSocPercent` — would be null here forever, and a
shared type is an invitation to make this mode plan.

**The SOC → kWh conversion happens once, at activation, and is not re-derived.** The rule
`TargetedChargeRequest.TargetSocPercent` already argues at length, applied here without a word of
change: a parked car's cloud SOC arrives when it feels like it, and a limit already half delivered must
not move at 02:00 because the car finally phoned home. `VehicleTargetEnergy` is reused unchanged, and
`FastChargeLimitFactory` is the one door all three surfaces compose through — the web tab, the HTTP API
and the Home Assistant button must not be able to disagree about what is valid.

**The limit is checked before the idle dwell.** A car that stops drawing at the moment it reaches the
number would otherwise be reported as having hit *its own* limit. Once the mode reads `Off` the two are
indistinguishable, and only one of them is true.

---

## 2026-08-25 — The fast mode's hold is armed through the switch, not beside it (issue #119)

The mode armed the discharge hold by returning `true` from `AutoHold`, which the poll loop OR-ed over
the owner's switch:

```csharp
var hold = _batteryHold.Hold || AutoHold(...);
```

The OR's comment says what it defends — *"a hold the owner asked for is never released by a mode"* —
and it is right about that direction. It says nothing about the other one, and in that direction the
mode's `true` is a **floor**: flipping the switch off during a fast charge moved the switch in Home
Assistant, logged nothing, and left the hold armed. A control that appears to work.

**The trap underneath it is that the HA switch does not publish the owner's request.** It publishes
`BatteryHoldActive` — what is actually armed — because a failed write should show as the switch
springing back to `OFF`. So during a fast charge the switch reads `ON` while `IBatteryHoldSelector.Hold`
is still `false`. The owner turns it off, the command path calls `Set(false, …)`, and `Set` is a no-op
that raises no event when the value is unchanged. **The gesture evaporates before anything can act on
it.** Any fix that waits on `Changed` without addressing the level mismatch reviews as correct and does
nothing on the hardware.

So the mode now arms **through** the selector on mode entry, and `AutoHold` returns false for it. The
switch's level matches what is on screen, the owner's OFF is a real transition, and for the length of
the charge the switch is the single input.

**The release is keyed on the mode, not on the ending.** There are at least six ways a fast charge
stops — Off from the web UI, from Home Assistant, from the API, the car's own limit, the amount, an
unplug — and every one of them ends with this mode no longer selected. `ReleaseFastHoldIfEnded` runs
once per cycle on that single condition, which is the arrangement `Targeted`'s hold already uses.
Enumerating endings is how the seventh one gets missed, and the missed one leaves an armed hold on an
inverter with nothing charging.

One consequence is deliberate and documented rather than papered over: **a hold the owner had switched
on before the charge is off when it ends.** Restoring a remembered prior value is bookkeeping a restart
loses anyway, and it fails in the worse direction — the pack locked out of serving the house with
nothing charging.

One order matters and is easy to lose in a refactor: `AutoHold` is evaluated **before** the switch is
read, not inlined into the `||`. Short-circuiting on a switch that is on would skip the release that
runs inside it.

---

## 2026-08-25 — The system id names the topics; the unique id stays where it is (issue #111)

Two installations could not share a broker. Every topic was `solax/solax_controller/…` with both
segments hard-defaulted, so the second controller to connect overwrote the first, entity for entity.
The fix is obvious — namespace the topics by the system's id — and it is one line. What took the
thought is what *not* to rename at the same time.

**Home Assistant keys an MQTT entity to its `unique_id`, and history follows the entity id.** A
changed `unique_id` is a new entity: Home Assistant creates `sensor.…_2`, because the old entity id is
still taken, and every graph on the dashboard starts again. Nothing announces it. So:

- **`{BaseTopic}/{Pv:Id}/…` for every topic.** Free to change: the discovery configs are republished
  on the topics they always used, pointing at the new state topics, and Home Assistant re-subscribes.
- **The device page is named after `Pv:Name`.** Also free: an entity id is assigned when the entity is
  first created and is not recomputed when the device is renamed.
- **`unique_id` stays `{HomeAssistant:DeviceId}_{objectId}`, and `DeviceId` does not follow `Pv:Id`.**
  Empty means "take `Pv:Id`", which is right for a system being set up today; `deploy/docker-compose.yml`
  pins `solax_controller`, which is what every deployment that already exists created its entities
  under.

The device's `identifiers` stays the unique-id root too, rather than following the system id. Moving
an entity between devices is safe in itself, but keeping the device identity and the entity identity
on the same value means there is one thing to reason about instead of two, and the issue's own rule —
*the `unique_id` is the thing that must not change casually* — stays legible in the code.

**A retained discovery config outlives the process that published it**, so a rename that is otherwise
correct still leaves yesterday's device on the broker, to be re-created, permanently unavailable, at
the next restart. `HomeAssistant:RetireDeviceIds` blanks those configs; `RetireTopicPrefixes` clears
the retained *state* under a prefix no longer published on. Neither changes what the controller does —
they change what someone reading `mosquitto_sub -t '#' -v` sees, which is the difference between a
broker that can be understood and one that cannot.

**`Pv:Id` is required only when the integration is on.** It fills a topic segment, so a system that
publishes has to have one; a controller-only deployment publishes nothing and collides with nothing.
Demanding it there would be a rule for its own sake.

---

## 2026-08-25 — The installation is described once, and the providers read it (issue #111)

Where the array was lived in `Weather:Latitude`. What it was made of lived in `Solax:Inverter` and
`Solax:EvCharger` — an address each, under a vendor's name, with no model number and a shape that
could express exactly one charger because a single object cannot express two. What the array *is* —
capacity, tilt, the direction it faces — lived nowhere at all: it existed only as a rooftop record
inside Solcast's account, reachable through a resource id.

Each of those is defensible on its own. Together they mean the controller cannot answer "which
installation is this, and what is it talking to?" without someone reading three configuration
sections and one web console.

**One `Pv` section owns the installation**: identity, address, coordinates, azimuth, tilt, capacity,
loss factor, install date, the inverter and a list of chargers. It lives in `Gleanvolt.Core`, because
the weather client, the composition root, the API and the web UI all need it, and Core is the one
assembly all of them may reference. It is resolved once at startup into a `PvSystemInfo` that
everything downstream reads, so "which key won?" is a question asked in exactly one place.

**A provider's handle for the roof stays with that provider.** `Solcast:ResourceId` did not move, and
neither did `Weather:ApiKey`. The line is: the `Pv` section says what the array *is*; a provider
section says how to reach *that provider* about it. A second forecast source added later gets its own
section and its own handle, and reads the same geometry.

**Where a device *is* moved; how often we ask it did not.** `Solax:PollIntervalSeconds` became
`Controller:PollIntervalSeconds` and the vendor-named section went away entirely. The inverter has no
opinion about its poll cadence — that is a controller setting, and it was the only thing keeping a
section named after a manufacturer alive after the devices left it. This finishes what *the product is
Gleanvolt; the vendor is still SolaX* (2026-08-16) started: a vendor's name is correct on a register
map and on a model string, and wrong as the name of the section that configures the whole plant.

**The move happened in two releases, and the second one refuses the first one's keys.** Phase 1 was
additive: the new section existed and the older keys still won wherever they were set, so a deployment
upgraded with an untouched `.env` and behaved identically, with one warning per key to say what to
change. Phase 2 removed them — and a retired key that is still set is now a **startup failure naming
its replacement**, not a silent ignore.

That last choice is the one worth recording. Ignoring a key someone has set is the most expensive kind
of quiet: the controller starts, polls, charges, and is simply pointed at a default address while the
operator's file names another one. Nothing in the logs says so, because from the process's point of
view nothing went wrong. A refused startup costs one restart and a message. We take the restart.

**Configuration is validated at startup, all of it at once.** A latitude without a longitude, a tilt
outside 0–90, an unparsable install date, two chargers, two chargers sharing an id: each is reported
with its key, together, in one failure. Fixing configuration one restart per mistake is a miserable
way to spend an evening — and a site that is *quietly* wrong forecasts plausibly, which is the failure
mode this whole record exists to close.

---

## 2026-08-23 — The API says what it is before it asks who you are (issue #103)

The API shipped with every route behind the key, the OpenAPI document included, and `/api/v1/` not
mapped at all. The first thing that happened is the thing that always happens: somebody opened the
base URL in a browser and got an **empty 404**, while every real endpoint answered 401, because no
browser sends an `Authorization` header. A working API was indistinguishable from a broken one.

**`GET /api/v1/` is now an index, and it needs no key.** It reports the product, the version, the
running build, where the document is, how to authenticate, and every operation this build serves —
read from the routing table rather than a list kept by hand, because a list that has to be maintained
goes stale, and this one would go stale in the place a newcomer looks first.

**The document is no longer behind the key either.** The original reasoning — no point handing the
shape of a control surface to a caller who cannot use it — did not survive contact with what the
document is *for*: a client is generated from it, and requiring a key to read it means it cannot be
opened in a browser or handed to a generator without one. The disclosure avoided was slight next to
that cost. The 401 already announces that the API exists, and on the same host and the same port the
web UI is open on the LAN by default with every control on it, so keeping the document secret while
the buttons are public was protecting the map and not the territory.

**What stays behind the key is everything that reads telemetry or writes anything** — which is where
the disclosure and all of the risk actually are. The index deliberately carries no site data: names of
operations, and nothing about this house.

A disabled API still maps nothing at all, index included: 404 rather than an index that announces a
control surface nobody switched on.

---

## 2026-08-23 — A third surface, and the OpenAPI document is what it delivers (issue #103)

Everything the controller knows was reachable by a human — the web UI renders it, Home Assistant
publishes it — and by nothing else. The reason to change that is specific: an **MCP server**, so an
LLM can answer questions about the installation and act on it. That server needs something to talk to,
and what it needs is HTTP with a machine-readable contract, because its tool surface is *generated*
from that contract rather than written against a moving target.

**`Gleanvolt.Api` is a third first-class surface**, referencing `Gleanvolt.Core` and nothing else, on
exactly the terms `Gleanvolt.Web` already sits on: it reads `ChargeControlStatusHolder`, drives the
Core seams, and owns no decision logic. `Gleanvolt.Hosting` composes it. All three surfaces are
independent — any, all, or none may run.

### One socket, because this is one appliance

The API shares the UI's port rather than binding its own, and `Web:Port` is now the HTTP port for
both. The "nothing is listening" fallback (`NoListenServer`) moved from "the UI is off" to "no surface
wants a socket", which is what lets the API run with the UI switched off — a controller-only Pi that
is driven entirely by a program.

### Off by default, and a key is mandatory when on

The UI defaults to open on the LAN, and that is right: a browser with a person in front of it, and a
fresh install has to produce something usable with no configuration. The API takes the opposite
default on both counts — `Api:Enabled` is false, and enabling it with no key is a **startup failure**
rather than an open control API. Two of its endpoints write to hardware, and the project's rule for
anything that writes is that an operator switches it on knowingly.

**Keys are stored as the secret, not a hash**, unlike `Web:PasswordHash`. The distinction is what the
credential is: a password is chosen by a human and may be reused elsewhere, so the stored form must
not be usable if the file leaks; an API key is generated, single-purpose and high-entropy, and a slow
KDF on every request buys nothing against an attacker who can already reach the port. It is supplied
out-of-band exactly like the broker password and the Solcast key. The key's *name* is not a
credential — it is the action's source in the log and in the recorded session, which is the whole
reason the map is `name → secret` rather than a list.

**An endpoint filter rather than an authentication scheme.** A scheme would make the API depend on the
UI being present, since the UI is what registers authentication and authorization at all, and it would
share `DefaultPolicy` with the cookie — whose "no password configured means no login" rule is exactly
the rule this must not follow.

### Composing a targeted request moved into Core

The web form's `TryCompose` — the SOC → kWh conversion, the just-in-time split, the horizon check, the
"the car is already there" refusal — became `TargetedChargeRequestFactory` in `Gleanvolt.Core`. Two
doors onto the same promise cannot be allowed to disagree about what is valid or about where a
conversion happens, and it is pure logic, so it belongs beside the planner it feeds rather than in a
Razor component. The tab now translates its form into the factory's terms and does nothing else.

### The document is the deliverable, and its shape is pinned by a test

For a human client the OpenAPI file is documentation. For a generated MCP tool surface it is the
entire interface: the descriptions are what a model reads before choosing a tool, so a thin document
produces a badly-behaved agent. Hence DTOs owned by the API rather than Core records serialised
straight out, units in the field names, ISO-8601 with offsets, closed camel-cased string enums, and
XML comments carried into the schema.

That last one needed a build fix. `GenerateDocumentationFile` was being set in
`Directory.Build.targets`, which MSBuild imports *after* the SDK targets that turn it into a
`DocumentationFile` — so it was set after the only thing that reads it had already looked, and **no
project in this repository was producing XML documentation at all**. `Gleanvolt.Api` sets the property
in its own body, where the SDK still sees it. The repo-wide consequence (packages shipping without
their documentation) is left alone here: fixing it globally surfaces about forty pre-existing
unresolvable `cref` warnings, which is a separate change.

The contract is pinned by a **projection**, not by the document's bytes:
`tests/Gleanvolt.Api.Tests/OpenApiContract.json` records every operation id, parameter, response code
and schema property with its type and nullability. A deliberate change is a reviewable diff; an
accidental one fails. Byte-for-byte would have broken on an SDK patch bump — CI floats `10.0.x` — and
a check that cries wolf is a check that gets regenerated without being read.

### What it deliberately cannot do

Stopping the service (a deliberate physical act with a deploy-stack consequence — it stays stopped),
raw register writes (a way to brick an inverter over the network), and TLS, users, per-key scopes and
rate limiting (a LAN appliance with a shared secret, as the UI already is). A failed hardware write is
reported as 200 with `succeeded: false` rather than an HTTP error: the call was understood and the
controller is in exactly the state it was in before, which is not a protocol failure.

---

## 2026-08-23 — A full battery arrives just before departure, and the car's own choices are decisive (issue #101)

`Targeted` optimised one thing: grid spend. It answered "when does the car reach the target?" by
accident — whenever the sun and the pace happened to land it, which on a sunny day with an 07:00
departure is mid-afternoon, followed by fifteen hours sitting at 100%. Right for a partial charge,
wrong for a full one.

**A request now carries a priority.** `Cheapest` is the default and is the existing behaviour
unchanged; `JustInTime` holds the last stretch back so the car finishes shortly before departure.

### Only the tail is held, and the split is made in watt-hours

Delaying the whole charge would forfeit a sunny day to protect the top of the pack and then buy the
lot from the grid at 04:00. So the request carries a `TailEnergyWh` — the energy above a rest state of
charge — and everything below it is delivered exactly as `Cheapest` delivers it.

The split is computed **once, at activation**, alongside the SOC → kWh conversion in
`VehicleTargetEnergy` and for the identical reason: a cloud SOC arriving at 02:00 must not move a
promise that is already half delivered. Past that point nothing reasons about state of charge. The
planner has spent four phases keeping percentages out of its arithmetic and this does not smuggle them
back in.

### The planner runs the same paced pass twice

No new maths and no fifth `TargetedChargeStrategy`. `PaceOverWindow` runs over `[now, release]` for
the free part and `[release, deadline]` for the tail, and the two are merged. `Within` prorates a slice
that straddles the release — energies scale, powers do not, so `AvailableWatts` survives the cut and
the pass does not know it is looking at a sub-window.

`release = deadline − tail ÷ P_max − ReleaseSlack`.

### What we deliberately did not build

A first draft of the issue proposed a `TailPowerFactor` to model the taper, then an apparatus for doing
better: reading `settings.target_soc` off the EU Data Act channel to gate impossible targets, and
deriving an empirical charge curve from the `active`/`actual`/`VehicleSocPercent` samples the session
store has recorded since #32. All of it was dropped, on the owner's call, and the reasoning is worth
keeping:

- **The car's limit is not ours to predict.** If it is set to stop at 80%, it stops at 80% — and
  `TargetedChargingController` already reports that through `CompletionDwell`: *"car stopped drawing for
  12 min at 12.4 kWh of 15.0 kWh — its own limit, short of the target."* That sentence is the honest
  answer. Nothing is improved by having guessed it in advance.
- **A gate on an advisory feed fails the wrong way.** The vehicle source expires after ~15 hours and
  needs a human with an email OTP. A gate built on it would refuse valid charges whenever it lapsed,
  which is worse than the failure it prevents.
- **The loop already self-corrects.** The plan is rebuilt every poll from measured delivery, so a slow
  tail raises its own pace until it saturates at maximum current, and `ShortfallWh` reports the gap
  before departure. `ReleaseSlack` is a plain margin, not a model.

Both are recorded as deferred on #101, with the trigger that would justify them: recorded sessions
showing the tail routinely missing its release for reasons the pace cannot recover from.

### The hold refuses the sun, and both surfaces say so

This is the one place in the mode that turns real surplus down. Once the free part is delivered,
`plan.IsHoldingAt(now)` is true and the controller pauses — taking a bright afternoon would put the car
at its target by teatime, which is exactly what the priority exists to prevent. It costs money, so
*Preview* runs the planner **both ways** and names the difference in kilowatt-hours before the button
that commits it. Preview only: two plans per poll to report a counterfactual is not worth the cycles on
a Pi.

A charger sitting visibly idle for hours is the most convincing impersonation of a fault this
controller can produce, so the controller's reason, the plan narrative and the README all say *"idle on
purpose"* in as many words.

### The deadline outranks the priority

The hold is abandoned — silently, back to an ordinary paced charge — when the release has already
passed, when there is nothing above the rest point, or when holding would leave the free part more than
the shortened window can deliver. Worth noting that with zero slack that last case can never fire: the
free window loses exactly the time the tail gains. It is `ReleaseSlack` that costs room, which is why
the test demonstrating it has to set one.

### Offered only when it can be honoured

The rest point is a state of charge, so it needs the car's SOC *and* `Vehicle:BatteryCapacityKWh` — the
same rule the **Battery target (%)** basis follows. Without both the web control does not appear, and a
Home Assistant activation logs a warning and charges with nothing held rather than pretending.

---

## 2026-08-22 — The car answers what it can, and the plan is quoted before it is promised

Issue #99. `Targeted` asked for kilowatt-hours because the planner's contract is kilowatt-hours (#80),
and the reason still holds: a cloud SOC is routinely hours stale, and a promise built on it is a
promise built on a guess. But the owner standing at the charger at 22:00 thinks *"it's on 42%, I want
80% by seven"*, and the car is plugged in and already telling us the 42%.

**Decision — energy stays the contract; state of charge becomes a way of *asking*.** Everything
downstream of the request reads `RequiredEnergyWh` and nothing else. `VehicleTargetEnergy` converts a
percentage to watt-hours at the charger — `(target − now) / 100 × usable capacity ÷ charge
efficiency` — and the result is what is recorded.

**Decision — the conversion happens once, at activation, and is never re-derived.** A parked car
reports when it feels like it. A SOC that jumps six points at 02:00 because the car finally phoned home
would otherwise move a promise that is already half delivered — quietly, overnight, with nobody
watching. The request keeps the target and the SOC it was measured from, but only so it can be *read
back* as "42% → 80%".

**Decision — no configured pack size, no SOC basis.** `Vehicle:BatteryCapacityKWh` has no default.
Guessing a capacity would make every such target quietly wrong; refusing to offer the control makes the
gap visible, and costs nothing else on the install.

**Decision — a stale reading is flagged, not withdrawn.** Stale means "the feed may be dead", not "the
number is wrong": a parked car's SOC does not drift. Withdrawing the basis would only push the owner
into doing the same arithmetic in their head from the very same figure.

> **Superseded on 2026-09-09** by
> [A stale car must not silently become a target](#2026-09-09--a-stale-car-must-not-silently-become-a-target-issue-179).
> The reasoning held while two feeds wrote to one holder and the newest won; with one feed reporting at
> a median 5 h 10 m old, there is no second opinion left, and a percentage target now refuses to
> convert from a reading past `Vehicle:MaxAge`.

**Decision — range is display only, and is not recorded on the session.** Nothing here could compute
it and nothing here should plan on it, but it is the figure that actually answers "is 80% enough for
the trip?" while a target is being set. A session that has finished is not asked that question, so it
gains no column.

### The plan is shown before the charger moves

**Decision — Preview and Start are two presses, and the quote is a separate seam from the promise.**
`ITargetedChargePreview` runs the same planner on the same telemetry with delivery at zero, and writes
to nothing — no request, no mode, no device — so it can be pressed as often as the owner likes,
including while a target is already running. `ITargetedChargeSelector` remains the only way to promise
anything.

The case it earns its keep on is the one that cannot be fixed afterwards: *"even flat out you get 24 of
the 31 kWh you asked for; the departure that covers it is 05:40"* is worth knowing before the charger
starts, not after.

**Decision — the preview and the running plan render through one component.** What you confirm has to
be what you then watch. A preview that summarised and a running plan that detailed would leave the
owner comparing two descriptions instead of one plan against reality.

**Decision — any edit drops the preview.** Otherwise a button that says start sits under a plan
describing figures that have since changed. The Start button does not exist until a plan has been
built, and stops existing the moment the form moves under it.

**Decision — "nothing to plan from" is a sentence, not a locked button.** Before the first poll there
is no SOC, no house load and no instant to anchor to, and a plan built on zeroes would look like an
answer. The preview says so and still offers Start: a service that has only just come up can be given
a target, and the plan appears on the first poll.

---

## 2026-08-22 — The web UI splits along "reports" and "decides"

Issue #98. The UI had grown one page per feature as the features landed: telemetry and controls on
`/`, the forecast plan on `/forecast`, the targeted mode on `/targeted`. Every page was defensible on
the day it was written and the set was not: the numbers a control shapes were a nav item away from the
control, and two of the five nav items were modes — as if `Solar` and `FastNoBattery` simply had no
opinions worth a page.

**Decision — one axis, not five: a page that reports and a page that decides.** `/` answers "what is
happening", `/charging-plan` answers "what should happen". Every control lives on the second, every
figure that is not part of a plan on the first. A page that does both is what produced the split in
the first place.

### The dashboard groups by the question being asked

**Decision — Energy, Vehicle, Charging session, in that order.** Fourteen equal tiles made the reader
do the grouping, every time. The order is the order the questions arrive: the house is true whatever
is plugged in, the car is next, and the session is last because it is the only one that may not exist.

**Decision — the session section renders only while there is a session**, and its absence is a
sentence naming the mode and the charger's state plus a link to start one — not a grid of dashes,
which is eight tiles saying nothing eight times.

**Decision — "is there a session" is not "is the mode `Off`".** A car drawing power under no mode at
all — somebody put the charger into `Fast` at the wallbox — is precisely the case that must not be
hidden behind "nothing is charging".

### The modes get tabs, not pages

**Decision — a tab per mode, under one page.** Tabs are the shape of the underlying model: exactly one
mode drives the charger, and the modes are alternatives to each other. Four nav items would have said
they were four independent things you might do at once.

**Decision — the tab is in the URL** (`/charging-plan/forecasted`), so a bookmark, a refresh and the
back button all behave. State in a field would have made "the forecast plan" unlinkable, which it was
not before this change.

**Decision — `/charging-plan` with no tab opens on the running mode, and only on the way in.**
Resolving it on every render would let a mode that ends itself — `FastNoBattery` and `Targeted` both
do — pull the tab out from under whoever is reading it.

**Decision — `Off` has no tab.** It is not a strategy with terms of its own; it is the button that
ends whichever one is running, and it belongs with the state line it changes.

### What is common stays above the tabs

**Decision — the battery discharge hold sits in the header, not in a tab.** It is not a property of
any one strategy: `FastNoBattery` arms it for its whole run, `Targeted` arms it while the plan is
importing, and the owner may want it under `Solar` for reasons no mode knows about. Putting it in a
tab would have implied it belonged to that mode; repeating it in all four would have made four
switches out of one setting.

**Decision — the tabs do not hold `IChargeActions` themselves.** The page passes `Start` and `Stop`
down as delegates and reports every outcome — the "started from the Web UI at 13:42" note, and any
charger that refuses the use-mode write — beside the mode line those outcomes moved. Four tabs each
with their own error paragraph would have been four places for the same message, and the message is
about the mode, not about the tab.

**Decision — `Minimum battery SOC` appears on two tabs.** Both planners work to it and both show it as
a plan figure; reading a floor you cannot move from where you are reading it is the exact split this
page was built to end. It is one runtime seam (`IForecastRuntimeSettings`), so the two cannot
disagree — which is what makes the duplication safe rather than a second source of truth.

---

## 2026-08-22 — The weather goes on the session, twice, in columns

Issue #96, and the other half of [the day-forecast curve](#2026-08-22--a-session-carries-the-whole-day-it-happened-on). That record gave a session what the sun was *expected* to do. This one gives it what the sky actually did — without which a session that under-delivered against a confident forecast has no explanation attached to it at all, and cloud, a cold morning and snow on the panels are indistinguishable afterwards.

### The endpoint chose itself

The issue proposed OpenWeatherMap's One Call API. Against a real key it answers:

```
401 — Please note that using One Call 3.0 requires a separate subscription to the One Call by Call plan.
```

`data/2.5/weather` on the same key answers `200` with **every figure this feature records**: `main.temp`, `main.pressure`, `main.humidity`, `clouds.all`, `visibility`, `weather[0].main`, `weather[0].description`, `sys.sunrise`, `sys.sunset` and `dt`. One Call's extra horizons are forecast data, and a session is recorded against what the sky *did*.

**Decision — the free current-weather endpoint, and no abstraction over providers.** One provider, one client. A second one can be abstracted over when there is a second one.

### Two readings, and no series between them

**Decision — one fetch when the session opens, one when it closes.** A six-hour session can finish in entirely different weather from the one it started in, and a single reading cannot say so; the *pair* can. It is the same shape the header already has for SOC, and it costs two API calls per session — a handful a day, inside any free plan.

Not a per-sample series, deliberately. Weather moves in tens of minutes and is decoration on a record rather than an input to a decision; a reading every thirty seconds would be a hundredfold the storage and the quota to say the same thing. Not a background refresh worker either: that would spend calls on the hours when nothing is recording, which is most of them.

**Decision — the fetch lives in `SessionRecordingWorker`, not in `ChargingSessionTracker`.** The tracker is a pure strategy with no I/O, exactly as it has no forecast service and no vehicle feed. The worker attaches the reading on its way to the store.

**Decision — a weather call may never hurt a session.** `IWeatherService.GetCurrentAsync` returns null for every provider-side failure — bad key, rate limit, timeout, outage — and never throws. It bounds its own wait (5 s by default) because the closing call sits between a session ending and its totals being written, and no weather figure is worth delaying that. On the shutdown path a null `WeatherAtEnd` is the correct outcome rather than something to wait for.

### Columns, not a document

**Decision — eighteen columns rather than one JSON blob**, which is the opposite of what the day-forecast curve does one record above. The difference is how each is read. A forecast curve is written once and read whole; cloud cover and temperature are the *axes* the analysis groups by, and "solar share against cloud cover" or "delivered energy by temperature band" should be SQL rather than a parse per row.

**Decision — sunrise and sunset are stored once, not per reading.** They belong to the day, not to the moment, and would be identical in both fetches. A session crossing midnight carries the starting day's pair — the rule `StartedAt` and `DayForecast` already follow. They are worth storing at all because they are the denominator: they make an 8 kWh December session comparable with an 8 kWh June one, and they say whether a session ran out of sun or merely out of surplus.

### Off unless configured, and null when off

Coordinates are `double?`, not `double`. Defaulted to 0 they would be a real place in the Atlantic, and an unconfigured site would silently record the weather in the Gulf of Guinea rather than recording none. With no key or no coordinates the service makes no HTTP call at all, and every weather column stays `NULL` — which must stay distinguishable from a genuine reading of 0 °C under a clear sky. Schema v4 and `schemaVersion` 4, additive; older rows keep `NULL`, which is the truth for them.

---

## 2026-08-22 — A session carries the whole day it happened on

### The problem

A recorded session could be read against what the forecast expected *while it ran* — every sample
carries `ForecastPowerWatts`, and the header carries `ForecastRemainingAtStartWh`. Neither answers the
question that actually comes up: **was this a good session, or merely a good day?** 4 kWh from the roof
means one thing on a day forecast at 6 kWh and something else entirely on a day forecast at 30, and
nothing stored could tell the two apart after the fact.

The obvious fix — "snapshot today's forecast onto the session" — does not work, because of what a
forecast provider actually returns.

### Solcast only ever forecasts forward

`rooftop_sites/{id}/forecasts` returns the periods still to come and nothing behind them. So the
cached forecast is *self-erasing*: at 07:00 it holds the whole day, and by 16:00 it can no longer say
what the morning was predicted to bring. A session opening at noon and snapshotting "today" would
capture half a day, and the half it dropped is exactly the half already spent.

**Decision — the controller retains what the provider forgets.** `SolarForecastHistory` (Core, pure,
lock-guarded because the refresh worker writes it and the poll loop reads it) keeps every period any
refresh has ever carried, keyed by period end, for 7 days. Each refresh upserts: future periods are
replaced by the newer estimate, elapsed ones simply stay. What survives for a given period is
therefore the **last prediction made about it before it happened** — the closest to a nowcast the
provider ever gave, and the fairest thing to judge the roof against.

**Decision — this is a new method, not a change to `GetForecastForToday`.** `GetDayForecast(DateOnly)`
sits beside it on `ISolarForecastService`. Retained history in the existing method would have quietly
changed what "today's forecast" means for the day planner, the accuracy tracker and the day summary —
all of which mean *remaining* when they say today. A separate method makes the analysis surface
explicitly not a control surface: nothing in charge control reads it.

**Decision — one JSON column on the session header, not a periods table.** `sessions.day_forecast_json`
(schema v3, `schemaVersion` 3, additive; older rows stay `NULL`). The curve is written once, read
whole, and has to *travel with the session* when the document is published to object storage — none of
which a join gives us. About 10 kB per session, against a 365-day retention: irrelevant next to the
samples.

**Decision — written at open, rewritten at close.** The day fills in behind us as it passes, so the
version available when a session closes covers hours the version available when it opened could not.
A closed session is still immutable; this is one more field the closing write sets, like the totals.

### What it does not do

**A day the controller wasn't running for all of is short by that much.** The history is in memory, so
a restart at 14:00 loses that morning permanently — nothing re-fetches the past, and doing so would
mean a second Solcast endpoint and a second call against the daily quota. The curve is `null` rather
than empty when nothing is held, because an empty curve sums to zero and would read as a day the sun
never came up. The [energy history](DATA.md#energy-history-the-energymonitor-section) store still
holds forecast-versus-actual per quarter hour for those days, which is the fallback.

---

## 2026-08-22 — Rate, not timing, decides the solar share

Supersedes the placement half of [2026-08-21](#2026-08-21--targeted-charging-imports-under-the-sun-not-after-it).
That record moved the grid block onto the sunniest hours. This one deletes the block.

### What the site showed

A 13 kWh target, a day peaking at 8.5 kW, and the session summary:

```
Session ended after 01:27: 13.02kWh delivered — 3.59 solar / 9.09 grid / 0.34 battery
```

Nine of thirteen kilowatt-hours bought, on a sunny day, by a mode whose entire purpose is not to do
that. Placement was not the problem. **Rate** was: inside a grid block the controller commanded a flat
16 A, so the car drew 10.7 kW while the roof gave 3–5 kW, finished in 87 minutes, and stopped — missing
the whole afternoon. No placement can fix that, because the charger can only use the sun that shines
*while it runs*.

### The pace

```
pace = (energy still needed − sun forecast to reach the car) ÷ time left to the deadline
charge at  live surplus + pace,  clamped to 6–16 A, recomputed every poll
```

Sum, not maximum: the pace is by construction what the sun will *not* cover, so the two are additive.
Taking the greater lets a sunny window swallow the grid's share and arrive short — a bug the tests
caught before the hardware did.

Blocks disappear entirely, which is a simplification rather than a cost: there is nothing left to
place, and the sunniest-first pass from the previous record goes with it.

### Two look-aheads, not one

The subtle part, and the one that took two attempts.

*Unaided* counts only half-hours whose surplus clears the charger's ~4.14 kW floor — sun that can run
the car by itself. It answers **"need we buy anything at all?"** and must be strict: counting sub-floor
sun here defers the start on strength that never arrives alone, and finishes short.

*Assisted* counts every watt of surplus. It answers **"once the charger is running, how much does the
roof cover?"** and must be generous: a 3.2 kW half-hour genuinely supplies 3.2 kW to a charger held at
its floor.

Using the strict figure for both was a real defect, caught by simulating the owner's own scenario —
activate at 02:00 for 15 kWh by 17:00. On a 4.2 kW day carrying **17.5 kWh** of forecast surplus
against a 15 kWh target, it scored the day at ~4 kWh of usable sun and planned to buy 11 kWh, starting
at 02:00 in the dark, on a day the roof could have covered outright. With both figures it waits for
daylight and buys roughly 3 kWh.

### What follows from it

- **Sub-floor sun is harvested, not skipped.** Once the sun cannot finish alone, any slice with surplus
  runs right through at the floor: the roof supplies what it has, and only the difference is bought.
  Harvesting a 3.2 kW half-hour costs 0.9 kW of grid; buying the same energy after dark costs 4.14 kW.
- **A sub-floor pace is never deferred.** It is energy the sun will not cover, so waiting for the pace
  to climb past the floor merely crams the remainder into the last minutes of the window, where a
  dropout has no room to recover. It self-regulates: delivering ahead drives the pace to zero and the
  car returns to living on surplus.
- **The hold arms on what is actually imported.** Below the SOC floor the surplus belongs to the pack,
  so it must not be netted off the commanded power — doing so reported zero import, left the hold
  released, and had the pack quietly funding the pace.

### The cost we accept for rate over timing

Pacing spends the slack: a charger dropout late in the window has less room than the old finish-early
behaviour. The safety margin is the only buffer, and it is worth revisiting if a real session ever
runs close.

---

## 2026-08-21 — Targeted charging imports under the sun, not after it

Supersedes the placement half of [2026-08-20](#2026-08-20--the-grid-block-goes-as-late-as-it-can-and-the-home-battery-still-comes-first).
The battery-priority half of that record stands unchanged.

### What was wrong with "as late as it can go"

The old record argued the block should end at the deadline, because every poll before it is another
chance for the sun to shrink it before a watt is bought. The optionality is real. What the argument
missed is what late placement *costs*, and it turns out to be the same optionality, spent the other
way round.

Two cases, both reported from the site:

**A poor forecast day with the departure this evening.** The plan concludes the sun cannot cover the
target, so it books the grid block against the last hours before the deadline and the charger sits
idle straight through the middle of the day. Meanwhile the roof is producing — just not enough per
half-hour to clear the charger's 6 A minimum, which is exactly the condition that made the plan fall
back on the grid in the first place. That surplus is exported for nothing, and the same energy is
bought back at dusk. Placement *at* the peak turns it into an offset instead: the charger runs at
maximum, the array supplies what it can at that instant, and only the difference is metered.

**Any day at all, given a P10 forecast.** Planning on P10 means the plan is deliberately wrong in one
direction — the day usually beats it. Late placement can only collect that upside by *cancelling*
the block, which needs the surplus to have been chargeable on its own. Placement under the sun
collects it as a smaller meter reading, whether or not any half-hour ever cleared the minimum.

### And when there is no sun in the window, start at once

The 21:00 → 07:00 case the old record led with is the one where late placement looked most obviously
right, and it is the one where it does the least. There is no sun between 21:00 and 07:00. Deferring
the import until 05:00 does not expose it to a single additional watt of surplus; it buys precisely
the same kilowatt-hours eight hours later. What deferral does buy, at that point, is risk: a charger
that drops its connection, a car that limits itself to 3 kW, a departure moved forward to 05:30 — all
of them now land with no slack at all. So a window with no forecast surplus in it, and a window with
no usable forecast at all, both start immediately.

### The implementation is one ordering

`AddGridBlocks` no longer walks the slices backwards from the deadline. It walks them by leftover
forecast surplus, highest first, breaking ties earliest-first, and anchors each block at its slice's
start. Both behaviours above fall out of that single comparison: a window with sun in it fills the
sunny slices first, and a window without any ties at zero everywhere and is therefore filled from the
front. Nothing else about the plan changes — the block is still sized by the same power-prorated
arithmetic, still rebuilt every poll from the measured delivery, and still never committed to.

`GridStart` is now the earliest of the grid blocks rather than the single start of one contiguous
block, and the blocks may be scattered across the window instead of ending at the deadline. Nothing
consumed it as "the last thing that happens" — the controller asks `IsInGridBlock(now)`, and the
discharge hold follows the same predicate — so the arming window moves with the block and stays
scoped to the importing part of the plan.

### The cost we accept for importing under the sun

An import placed at noon is bought eight hours earlier than one placed at 05:00, and a day that goes
on to beat its forecast *after* noon cannot un-buy it. That is a real loss and it is smaller than the
one it replaces: the block is still resized every poll, so only the part actually drawn before the
sun arrives is lost, and against it we now collect sub-minimum surplus and forecast upside on every
day rather than only on the days generous enough to cancel the block outright.

### The live half: sun is never refused, and the grid may bridge to the floor

The placement rule above is a *forecast*-side fix, and it only reaches the surplus the forecast
predicted. Two live cases were still throwing sun away, and the mode's own contract — deliver the
energy, prefer the sun, the grid is allowed — says both should be taken.

**Unplanned sun.** The controller only charged from surplus inside a block the planner had drawn. A
half-hour the forecast said nothing about, or underestimated, found the car idle. The plan schedules
*imports*; it has no business refusing sunshine, so the solar-block gate is gone. The car now takes
live surplus whenever there is any, and the only thing that holds it back is the plan's SOC floor —
which is the pack's priority talking, and is meant to.

**Sub-floor surplus.** A 3.5 kW surplus cannot charge at all against a 4.14 kW floor, so the
controller paused and the energy was exported. The **grid bridge** runs the charger at 6 A and buys
the ~640 W difference instead. This reverses "there is no battery loan in this mode" only in its
source, not in its principle: the pack is still untouched, and the argument for the grid is that a
`SolarPlusGrid` plan has *already committed* to buying this energy — the only open question was when.
Bridging pays `floor − surplus` now against the whole floor later, and shrinks the planned block watt
for watt. It is refused where that argument fails: on a `Solar` plan (nothing committed), below the
SOC floor, and under `MinBridgeSurplusWatts` (the sun is not really contributing). Sized to the floor
and never past it — a bridge, not a booster.

The bridge's one sharp edge is the discharge hold. It arms on `IsInGridBlock`, and a bridge is not
inside a block. Left there, the controller commands 6 A against a surplus that cannot carry it and
the *pack* silently funds the gap — a battery loan by accident, which is the one thing this mode
promises never to do. So the decision now carries `GridBridgeWatts` out to the poll loop and the hold
arms on it too. (On an installation with no `BATTERY_HOLD_*` configured the hold is a log warning
rather than a write, and this drains the pack — that is pre-existing, and it is now one more reason
to configure it.)

---

## 2026-08-21 — Charging is an action, and the action owns the charger's use-mode

This reverses a promise the project made in as many words, in four places (`IEvChargerControl`,
`EvChargerControl`, `ChargingControlCoordinator`, and three separate README claims): **the controller
writes only the charge-current setpoint, never the use-mode, never a start/stop command.**

### Why that was right

It was right for what the controller was: a *modulator*. The owner made the decision — car plugged in,
charger set to Fast — and the controller's whole job was to move the current under a session somebody
else had started. In that shape, writing the use-mode would have been the controller taking a decision
that was not its to take, over hardware whose register map is transcribed from a third-party
integration rather than from a SolaX document. The narrow write surface was the safety argument, and
"the owner keeps the charger in Fast" was the price of it.

### Why it is wrong now

Because the mode stopped being a *setting* and became a *thing you press*. A select is a statement of
intent that waits for the world to agree with it: picked while the charger sits in Green it does
nothing at all, and says so only through a `Control state` sensor reading `Idle` — five words down a
dashboard, and the single most common "it isn't working" report this project produced. A button is a
promise that something happens. It cannot keep that promise without the use-mode.

Two surfaces already had the better shape and proved it: `Activate target` and `/targeted`'s `Cancel`
are presses, and nobody has ever had to explain either of them.

### What the reversal is careful about

- **`Fast` is written once, by the action, and nothing re-asserts it.** All four controllers keep
  their `if (use-mode != Fast) → Idle` precondition. A charger changed at the wallbox mid-session
  leaves the controller idle exactly as it does today. The owner has the last word on their own
  hardware; the controller does not fight them for it, poll after poll.
- **`Off` writes `Stop` and does not touch the current setpoint.** `Stop` is what stops the car;
  re-writing the setpoint would be a second write to say the same thing.
- **Shutdown is unchanged.** `PauseOnShutdownAsync` still pauses the current and does **not** write
  `Stop`: a container restart for a deploy is not the owner saying "stop".
- **The self-off paths run the same action.** `FastNoBattery` and `Targeted` finishing now stop the
  charger too — otherwise a mode that switches itself off would leave the charger in Fast at the pause
  current, which is a different end state from the button and one a car can start drawing from again.
- **There is still no enable flag, and nothing is written until a button is pressed.** That was
  already the property `ChargeControl:Enabled`'s removal bought; it is now more literally true.

### The one asymmetry, and why

A failed use-mode write on **start** leaves the mode alone: nothing happened, and the surface says so.
A failed write on **stop** still returns the mode to `Off`, and *also* reports the failure. Releasing
control is the half of the button that cannot depend on the hardware answering — a controller left
driving a charger it cannot reach would go on commanding currents at a wallbox whose owner has just
said stop, which is the worse of the two failures by a distance.

---

## 2026-08-20 — The grid block goes as late as it can, and the home battery still comes first

Issue #80 adds a fifth charge mode: an amount of energy, a departure time, and "use as little grid as
you can". Two decisions in it are worth recording, because both look wrong at first glance.

### The grid block is placed as late as it possibly can be

The obvious arrangement is the opposite: a car plugged in at 21:00 for an 07:00 departure could start
importing immediately and be done by 23:00, and everyone sleeps easier. The plan does the reverse —
it computes the import it still needs and places that block **ending at the deadline**, so nothing is
imported until the last possible moment.

The reason is that **the plan is rebuilt every poll and never committed to**. Between 21:00 and 05:00
there are thousands of chances for the forecast to improve, for the car to have taken more than
expected, or for a sunny morning to appear inside the window. Every one of them shrinks the block —
often to nothing — *before a single watt of it is bought*. Scheduling the import early converts all
of that optionality into a purchase. Late placement costs nothing in exchange: the deadline is met
either way, because the block is sized to meet it.

The cost is that a failure late in the window has less time to recover. That is exactly what the
comparison against `P_max × (departure − now)` is for: the moment the remaining need exceeds what the
charger could physically deliver in the time left, the plan says so — with the shortfall and the
departure that would have covered it — instead of quietly falling short.

It also means the block must be found by a **backward pass**, not by `deficit / P_max`. Where the
block reaches back over a sunny slice the grid only has to supply `P_max` minus what the sun is
already giving, so the start is prorated inside that slice by power rather than by time. The naive
division understates the block and misses the deadline on exactly the days the mode exists for.

### The home battery keeps its priority, and the grid pays for the gap

The car has a deadline here and the pack does not, which is an argument for letting the car take the
pack's surplus and refilling it tomorrow. It is rejected, for two reasons.

The first is that the two deadlines are not comparable. The car's is a promise the owner made and can
change — moving the departure by an hour is a keystroke. The pack's evening 100% is what carries the
house through the night, and its cost when missed is paid by the house at the evening tariff, not by
the person who set the target.

The second is that the alternative is not free energy, only a **more expensive route to the same
kilowatt-hours**. Energy taken from the pack and repaid tomorrow pays a round-trip loss and a cycle on
both packs; the grid block pays the tariff and nothing else. Taking the pack's share would not reduce
the import, only move it to the evening — which is why there is no battery loan in this mode, and why
the discharge hold arms while the grid block runs. The pack is not a cheaper source here. It is the
same source, borrowed at a loss.

The hold is scoped to the importing part of the plan rather than to the whole mode, unlike
`FastNoBattery`. Outside the grid block the car is running on surplus the pack has already been
offered and declined, and holding the pack there would push the house onto the grid for nothing.

## 2026-08-16 — The product is Gleanvolt; the vendor is still SolaX

**Context.** "SolaX Local Controller" put someone else's trademark in the project's name, its
repository URL and the image everyone pulls. That is tolerable for a hobby project and not tolerable
for anything sold, and it also mislabels the roadmap: the control logic is vendor-agnostic, and the
intention is to support other inverter makes.

**Decision — rename the product, not the vendor.** The split is the useful part of this change:

| Renamed (product identity) | Kept (vendor identity) |
|---|---|
| Assemblies and namespaces `Solax.*` → `Gleanvolt.*` | The `Solax:` configuration section and `SolaxOptions` |
| `AddSolaxController()` → `AddGleanvolt()`, `UseSolaxController()` → `UseGleanvolt()` | `SOLAX_*` variables in `.env` |
| `SolaxPollingService` → `PollingService` | `Gleanvolt.Infrastructure/RegisterMaps/*` |
| The solution, the image, the repository, the UI title, the HA display name | `InverterRegister`, `InverterControlRegister`, `EvChargerRegister` |
| Container names and `/opt/solax` → `/opt/gleanvolt` | Every mention of SolaX hardware in prose |

`Solax:Inverter:Host` configures a **SolaX inverter**, and when a second make is supported it will
get its own section beside it rather than inheriting this one. Renaming it to `Gleanvolt:` would have
been a breaking change to every deployment that also made the eventual multi-vendor layout worse.

**Decision — Home Assistant keeps its identity.** `DeviceId` stays `solax_controller` and `BaseTopic`
stays `solax`; only `DeviceName` becomes "Gleanvolt". Those two strings are the primary key of every
entity Home Assistant has created: changing them renames every entity, orphans all recorded history,
and breaks every dashboard and automation built on them — for a cosmetic gain, since the display name
is the only part a user sees. The retained discovery topics would also need clearing from the broker
or the old device would linger as a ghost. This is a change worth making once, at a major version,
with a migration path — not as a side effect of a rename.

**Decision — the repository was renamed in place, not recreated.** GitHub redirects the old URL
permanently (verified: 301), so every existing clone, link and bookmark keeps working, and the issues
and pull requests that carry most of this project's design rationale stay attached. Deleting the old
repository would have broken all of that permanently while revoking nothing. `publish-image.yml`
derives the image from `${{ github.repository }}`, so the image name followed the rename by itself.

**The historical logs were left alone.** `DECISIONS.md` and `IMPLEMENTATION_LOG.md` are append-only
and describe the tree as it was at the time; rewriting them to say "Gleanvolt" would make them
describe a repository that never existed. The old repository URLs in them still resolve through
GitHub's redirect.

## 2026-08-16 — Noncommercial from here on, and the terms ship inside the artifact

**Context.** The intent is that the controller stays free for the people it was written for — someone
running it on their own house — while commercial use, an installer deploying it for clients or a
vendor bundling it with hardware, is licensed separately. MIT grants commercial use expressly, so the
intent and the licence disagreed.

**Decision — PolyForm Noncommercial 1.0.0, from this version onward.** Chosen over writing our own
terms because the hard part is defining "commercial", and PolyForm's wording is drafted and tested;
over BSL/FSL because a change date is a promise this project has no reason to make yet; and over
AGPL-plus-exception because AGPL barely inconveniences a company running a controller on its own LAN,
so it would not produce the conversation it exists to produce.

**The change is not retroactive, and the repository says so.** Every version published under MIT
stays MIT — `LICENSE-MIT` is kept in the tree and referenced from `LICENSE` and the README. A licence
change cannot withdraw a permission already granted, and pretending otherwise in the README would be
both wrong and a bad look. The practical consequence is that someone can fork the last MIT commit;
that is the accepted cost, and it is small for a project whose value is register maps verified against
real hardware.

**Decision — the terms live inside the artifact, not only beside it.** Three places, because each one
can be lost independently:

| Where | Why |
|---|---|
| `/app/LICENSE` and `/app/LICENSE-MIT` in both images | A registry label is stripped by any re-tag or re-push; a file in the image is not. `.dockerignore` no longer excludes them. |
| `org.opencontainers.image.licenses` label | The machine-readable form, for `docker inspect` and scanners. Set in the Dockerfile so both images carry it — the Windows image, built with plain `docker build`, previously had no OCI labels at all. |
| The licence text inside the NuGet packages | The packages already carry `PackageLicenseFile` rather than an SPDX expression, so they pick this up with no change. See below. |

`publish-image.yml` passes the same value to `metadata-action`'s `labels:` input. Left to itself,
that action fills the field from GitHub's licence detection, which does not recognise PolyForm and
would leave the image unlabelled — or still claiming MIT — while `build-push-action`'s `--label`
silently overrode the Dockerfile.

**Consequence — the packages needed no change, and could not have used an expression anyway.** They
already declare `PackageLicenseFile`, so they ship whatever `LICENSE` says. That turns out to have
been the only option open to them: NuGet accepts SPDX expressions only for licences approved by the
OSI or the FSF, and `PolyForm-Noncommercial-1.0.0` is a real SPDX identifier approved by neither, so
`PackageLicenseExpression` would have been rejected outright. The file form is what every
commercially licensed package on nuget.org uses, and it has the same virtue as the image copy: the
terms are inside the artifact.

**What this costs.** The project is no longer OSI open source. That most likely rules out a HACS or
Home Assistant add-on listing, changes what the GitHub repo signals to a passing developer, and makes
the libraries a trial rather than a funnel. Accepted deliberately: the alternative was a stated policy
with nothing behind it.

**What it does not buy.** Nothing here detects anything. A container on someone's LAN reports home
never, and there is no key to check. These terms are a basis for invoicing an organisation that cares
about compliance; they are not a control, and should not be mistaken for one.

## 2026-08-16 — The composition root is a library; the executable is only a host

**Context.** `Program.cs` had grown to 399 lines, and the only way to run the controller was to run
`Solax.Worker`. That was an accident rather than a choice: of the 24 files in the project, exactly two
— `Program.cs` and `DotEnv.cs` — were specific to *that* executable. The polling service, the
coordinator, the selectors, the Home Assistant worker, the session recorder, the forecasting types
and all seven options classes were host-agnostic library code that happened to live inside an
`Microsoft.NET.Sdk.Web` project, and therefore could not be referenced, packaged or composed
anywhere else. The DI wiring could not be exercised at all except by booting the process.

**Decision — the wiring moves to `Solax.Hosting`, and the executable keeps only what makes it an
executable.** `AddSolaxController()` holds every registration; `Solax.Worker` keeps the `.env` load,
the Serilog configuration, the `hash-password` tool and the exit code, and lands at ~95 lines. The
layer order becomes `Solax.Worker` → `Solax.Hosting` → `Solax.Infrastructure` → `Solax.Core`.

`Solax.Worker` now references `Solax.Hosting` **and nothing else**. That is the enforcement, not the
comment: host code cannot reach `Solax.Core` or `Solax.Infrastructure` directly any more, so the
composition root cannot quietly grow a second half back inside the entry point.

**Decision — the primary shape is `IServiceCollection`, not `WebApplicationBuilder`.** A host that is
not built on `WebApplicationBuilder` — a console host, a desktop shell — should still be able to run
the controller, so the registrations take an `IServiceCollection` and an `IConfiguration`. Two
consequences:

- The UI's port is set with `services.Configure<KestrelServerOptions>(...)` rather than
  `builder.WebHost.ConfigureKestrel(...)`. These are the same registration; only the second needs a
  builder.
- `UseStaticWebAssets()` is the one thing that genuinely cannot be expressed as a registration, so it
  is the only content of the `WebApplicationBuilder` overload. Without it, an unpublished build
  serves `blazor.web.js` as an empty 200 and the UI renders once and then dies — see the 2026-08-13
  record.

**Decision — the implicit usings are declared in the `.csproj`.** The moved code was written against
the Web SDK's implicit usings, which a plain class library does not supply. They are re-declared as
`<Using Include="..." />` items rather than added as 22 files' worth of `using` directives, so that
the move stays a move and the diff stays reviewable.

**Decision — the four libraries are packages; the executable is not.** `IsPackable` defaults to
`false` in `Directory.Build.props` and each library opts in, so a project (a test project especially)
cannot start publishing itself by existing. The ids `Solax.Core`, `Solax.Infrastructure`, `Solax.Web`
and `Solax.Hosting` were all unregistered on nuget.org when checked on 2026-08-16, so the package ids
match the assembly names. The version is the same tag-derived number the image already uses, which is
what makes a package, an image and a commit one release rather than three.

**Consequence — `BuildInfo` reads `Solax.Hosting`'s attributes now, not `Solax.Worker`'s.** It reads
its own assembly, and it moved. The reported string is unchanged because `Directory.Build.props`
stamps every project in the repo with the same version and commit; a consumer that packages
`Solax.Hosting` separately would see that assembly's version, which is the right answer for them.

## 2026-08-16 — The service can be stopped from its own surfaces, and the exit code is what keeps it stopped

**Context.** The only way to take the controller down was to kill it — no control surface offered a
stop, so it meant an ssh session and, in practice, `docker rm -f` or a pulled plug. That skips the
host's shutdown, and the expensive part of skipping it is not the data: SQLite is crash-safe in WAL
mode and the Serilog file sink is unbuffered, so a killed process loses almost nothing on disk. It is
the hardware. `SolaxPollingService.StopAsync` exists precisely to drop the charger's setpoint to the
pause current on the way out; kill the process and nothing revokes it, so **the car keeps drawing at
whatever current we last wrote**. The open charging session is also left to be recovered as
interrupted rather than closed as `ServiceStopped`.

**Decision — a stop is a control like any other, driven through one Core seam.** `IServiceShutdown`
(`RequestStop(string source)`) joins `IChargeControlModeSelector` and friends: the web UI's Health
page and a Home Assistant `button` entity both drive it, neither owns any logic, and `HostShutdown` in
the worker turns it into `IHostApplicationLifetime.StopApplication()`. The existing `StopAsync`
implementations then do what they were always written to do. Nothing new had to be added to the
shutdown path — only a way to trigger it that isn't a shell.

**Decision — the process's exit code distinguishes "stopped" from "terminated", and the deploy stack
reads it.** `restart: unless-stopped` cannot express what an operator means by "stop": it restarts on
any exit, so a Stop button would be a Restart button with extra steps. `restart: on-failure` can
express it, but only because the worker now sets its exit code deliberately:

| How the run ended | Exit code | Docker's response |
|---|---|---|
| `RequestStop` from the UI or Home Assistant | `0` | stays down |
| SIGTERM — reboot, daemon restart, `docker compose restart` | `143` | comes back |
| Crash, OOM kill, power cut | non-zero | comes back |

Without the 143 the two are indistinguishable — .NET exits 0 for a SIGTERM as well — and a Pi that
rebooted would come up with no controller running and nothing anywhere saying why. That case is not
hypothetical on this deployment: the box hard-stops on its own, and automatic recovery from it is a
property we are not willing to trade for a Stop button. Verified against Docker 29.7.1: a container
exiting 0 under `on-failure` stays exited, one exiting 143 is restarted, and a `docker compose stop`
stays stopped regardless of the code.

**Decision — the shutdown pause has a deadline, and the grace period has headroom.** Docker's default
10-second grace would SIGKILL the container part-way through the one thing a graceful stop exists to
do. Measuring a real stop showed why the number has to be generous: it took **19 seconds** with
nothing charging, because a Modbus read already in flight when the stop arrives cannot observe the
cancellation until it times out, and an EV charger that has gone quiet costs 5 seconds per unanswered
exchange. `stop_grace_period` is therefore 60s.

That alone would not be enough, because the failure it guards against is the one that matters most:
had a session been active, `PauseOnShutdownAsync` would then have done its own read-then-write against
that same silent charger, and a shutdown that spends its whole budget waiting gets killed *during the
pause write*, with a car still drawing. So the pause is bounded independently
(`ChargingControlCoordinator.DefaultShutdownPauseTimeout`, 10s): a charger that answers needs well
under a second, and one that doesn't is not going to start. Giving up on a stated deadline and saying
so in the log leaves the operator a fact to act on; waiting forever leaves them a SIGKILL.

**Decision — a run that ends properly says so, on its last line.** Until now a graceful stop left the
log simply ending after the last poll, which is indistinguishable from the process dying mid-cycle.
The closing line names which of the two cases it was, who asked for it, and the exit code the restart
policy will read — so the *absence* of the line is now itself the diagnosis. This matters more here
than it would elsewhere: the Pi's journal is RAM-only and the box hard-stops on its own, so the
controller's log file is the only account of a run that survives the reboot. The line is written from
`ApplicationStopped` rather than after `Run()` returns, because by then the service provider — and
with it Serilog and its file sink — has been disposed and the write would be swallowed in silence.

**Consequences accepted.** Stopping from the UI or Home Assistant is one-way from those surfaces: the
service *is* both of them, so starting it again needs `docker compose start solax-controller` on the
Pi. That is documented next to the stop rather than designed around. A standby mode — the process
staying up, idle, with the UI serving a Start button — would avoid it, and is the obvious next step if
the round trip through ssh becomes annoying; it was considered here and rejected as more machinery
than the problem currently justifies. Also, with no `Web:PasswordHash` configured the stop control is
as open as the rest of the UI, which is called out in the README rather than special-cased: a control
surface that anyone on the LAN can drive is already the documented default.

---

## 2026-08-15 — The web UI's default port moves from 8080 to 8090

**Context.** 8080 is the most contended port on a general-purpose Linux box. The reference Pi turned
out to have Kodi installed, whose HTTP remote-control interface defaults to 8080 as well; a Pi that
also ran a proxy, a dev server, or any of the many appliances that assume 8080 would collide the same
way. The failure is unpleasant to diagnose because it depends on boot ordering: whichever process
binds first wins, and the loser reports only that the port was unavailable.

**Decision — the default is 8090, in one place, and everything else follows it.** `WebOptions.Port`
is the single source of truth; `appsettings.json` ships the same number, `docker-compose.yml`
defaults `WEB_PORT` to it for both the published port and `Web__Port`, and both Dockerfiles' `EXPOSE`
lines document it. 8090 is not special beyond being far less contended — the point is that the
out-of-the-box experience should not require choosing a port, and 8080 could no longer deliver that.

**This changes the URL of an existing deployment.** A Pi that never set `WEB_PORT` moves from
`:8080` to `:8090` on the next deploy, because the default it was relying on changed underneath it.
Anyone who wants the old URL sets `WEB_PORT=8080` in `.env` explicitly, which is exactly the knob
that already existed for moving the port; nothing else needs to change. Note that `WEB_PORT` moves
the host *and* container port together, so the container's internal port changes too — nothing binds
8080 anywhere afterwards unless it is asked to.

---

## 2026-08-13 — Home Assistant and the broker become compose profiles, and the controller stops depending on either

**Context.** Issue #51, the last phase of #44. The web UI (phases 0–5) made Home Assistant optional
in principle — the controller can be fully driven from its own dashboard — but `docker-compose.yml`
still started all three containers unconditionally, and `MQTT_USERNAME`/`MQTT_PASSWORD` were
required with no default. A Pi that only wanted the controller and its UI still paid for, and had to
configure, a broker and a copy of Home Assistant it never used.

**Decision — `mosquitto` and `homeassistant` carry compose `profiles:`; `solax-controller` does
not.** A service outside the active profile set simply isn't created, which is what makes
`docker compose up -d` with no active profiles start the controller alone. `COMPOSE_PROFILES` is
docker compose's own environment variable, and it can come from `.env` beside the compose file — but
see the next decision for why that isn't where this repo sets it.

**Decision — which profiles are active is chosen by which deploy script runs, not by `.env`.**
`deploy/deploy.sh` (full stack) and `deploy/deploy-controller-only.sh` (controller alone) each set
`COMPOSE_PROFILES` explicitly for their own `docker compose pull`/`up`/`ps` invocations, overriding
whatever the value already sitting in `.env` on the Pi happens to be. The first design put
`COMPOSE_PROFILES=mosquitto,homeassistant` in `.env.example` instead and left both containers to a
single `deploy.sh`; rejected once written down, because it made the deployed stack a function of a
line in a file that nothing forces to match reality — run `deploy.sh` once with the full-stack line
in `.env`, delete the line without redeploying, and the containers happily keep running against a
`.env` that now claims they shouldn't exist. Two scripts make the choice a command someone actually
runs, not a value that can go stale next to it.

**Decision — soft dependencies, not hard ones.** `solax-controller`'s (and `homeassistant`'s)
`depends_on: mosquitto` gained `required: false`. Without it, compose refuses to start a service that
depends on one whose profile isn't active at all — the opposite of "optional". The controller's own
tolerance for an unreachable broker (`HomeAssistantMqttWorker` already retries and logs) was already
there; this only stops compose itself from getting in the way before that code ever runs.

**Decision — `HomeAssistant:Enabled` gets its own switch, separate from whether the broker
container exists.** `HOMEASSISTANT_ENABLED` (default `false`) drives it, distinct from
`COMPOSE_PROFILES`. Tying the app setting directly to "is the `mosquitto` profile active" was
rejected: compose has no way to expose "which profiles are active" as a value inside another
service's environment, so the two would have needed to agree by convention regardless — making them
two explicit settings is more honest than one setting pretending to control both.

**Decision — the UI's port is published from a second compose file, not a `ports:` entry in the
base one.** `Web:Enabled=false` was built (phase 0) to guarantee no listening socket **inside** the
container, verified with `ss -ltnp`. An unconditional `ports:` mapping would have reintroduced
exactly that hole one layer up: Docker's port-publish proxy binds the **host** port regardless of
whether anything inside is listening, which is a real, checkable difference from "no socket at all"
that the original guarantee was written to rule out. `docker-compose.web.yml` carries the mapping
instead, merged in only via `.env`'s `COMPOSE_FILE=docker-compose.yml:docker-compose.web.yml` — a
second file over a conditional line, because compose has no syntax for "this one attribute, only if
this variable is truthy" within a single service block.

**Consequences.**

- **A pre-existing deployment must add `HOMEASSISTANT_ENABLED=true` to `.env` to keep publishing MQTT
  discovery after upgrading to this release** — it was already running `deploy.sh`, so the containers
  themselves need nothing (`deploy.sh` still means the full stack, unconditionally), but
  `HomeAssistant:Enabled` was previously hardcoded `true` in `docker-compose.yml` and is now this new,
  off-by-default environment variable. Flagged prominently in `.env.example` and `deploy/README.md`,
  the same way the `TZ` and timezone-fail-fast changes were before it.
- **`MQTT_USERNAME`/`MQTT_PASSWORD` are no longer hard-required** (`${VAR:?message}` became
  `${VAR:-}`) — a controller-only `.env` no longer needs credentials for a broker it never starts.
  Home Assistant's own MQTT integration setup is unaffected; nothing there reads these two.
- **The broker-password-file check moved into `deploy.sh` unconditionally, and out of
  `deploy-controller-only.sh` entirely** — each script only checks for what it might actually need,
  rather than one script grepping `.env` to guess. The Home Assistant config seed step stays
  unconditional on both — it only touches files on disk, costs nothing when unused, and means
  switching from `deploy-controller-only.sh` to `deploy.sh` later needs no extra step.
- **The reference footprint drops from 848 MB to roughly 200–250 MB of the Pi 3 B+'s 905** with
  Home Assistant and the broker off — the number [issue #44](https://github.com/mpospisil/solax-controller/issues/44)
  projected at the start of this work, now the documented, deployable default for anyone who wants
  it. See `deploy/README.md`'s "Running without Home Assistant" for the full table.
- **Both Dockerfiles already published from `dotnet/aspnet`, not `dotnet/runtime`**, and already
  reasoned about "Web:Enabled=false must mean no socket" — both landed with the UI itself in an
  earlier phase (see the record below). This phase only adds `EXPOSE 8080` (documentation; it opens
  nothing by itself) and extends that same reasoning from the container's network namespace to the
  Docker host's.

---

## 2026-08-13 — The web UI is a Blazor library the worker hosts, and the host is a web server only when asked

**Context.** Home Assistant is the only control surface, and on the reference Pi 3 B+ it is also the
binding constraint: HA alone accounts for 600 MB of the 848 MB the stack reserves out of 905 MB. A
self-hosted UI (issue #44) lets the controller run useful on that hardware. It is explicitly *not* a
replacement for the MQTT integration — both surfaces stay first-class, and all four combinations of
the two must run.

**Decision — a second adapter over the existing seam, not a second architecture.** The UI consumes
exactly what the MQTT worker consumes: `ChargeControlStatusHolder` for state, and the Core selector
interfaces for commands. No control logic moved, and nothing in `Solax.Core` changed semantically.
The one refactor is that the holder moved from `Solax.Worker` to `Solax.Core`, because a second
consumer in a second assembly cannot depend on the host. It is a plain object with an event, so
Core's "no framework dependencies" rule is untouched.

**Blazor with interactive server rendering, in a Razor Class Library (`src/Solax.Web`) that
`Solax.Worker` hosts.** Three choices, each with an alternative that was rejected:

- **Server-side, not WebAssembly.** The components run beside the services they read, so a page
  subscribes to `ChargeControlStatusHolder.Updated` directly and each completed poll pushes down the
  circuit. WebAssembly would need a REST API this project needs for nothing else, plus a first-load
  download onto a LAN appliance. With one or two browsers, the circuit's overhead is noise.
- **Interactive, not static SSR.** A dashboard that shows a live system has to update itself; a
  page that only tells the truth at F5 is worse than no page.
- **A library the worker hosts, not an executable of its own.** One process, one container, one
  entry point. Making `Solax.Web` the executable would churn both Dockerfiles, the CI publish
  matrix and the test projects for no benefit.

**Consequences accepted.**

- **The runtime image is now `dotnet/aspnet`, not `dotnet/runtime`** — roughly 25 MB more image on
  every platform, including for people who never switch the UI on. Unavoidable: the framework
  reference is a property of the build, not of the configuration, and the process will not start
  without the framework it was compiled against.
- **Disabled has to mean no socket, and that took code.** Kestrel binds its default address when no
  endpoint is configured, so an ASP.NET host with nothing mapped would still open a port the operator
  never asked for. With `Web:Enabled` false the host registers `NoListenServer` in Kestrel's place,
  which starts nothing and accepts nothing; the process is then indistinguishable from the headless
  worker it was before. Verified with `ss -ltnp`: no listening socket in the process at all.
- **The host project contains no `.razor` file, and the SDK infers Blazor support from exactly
  that.** Without `RequiresAspNetWebAssets=true` in `Solax.Worker.csproj`, `_framework/blazor.web.js`
  is never published: pages prerender correctly, no circuit is ever opened, and the only evidence is
  a 404 in the browser's console. It cost an hour to find, and it is the sort of thing that would
  otherwise be rediscovered on the Pi.
- **Static assets must be asked for explicitly** (`builder.WebHost.UseStaticWebAssets()`). Outside
  the Development environment, assets that live in build output rather than a `wwwroot` folder are
  served as an empty HTTP 200 — the page renders and silently never updates. Free in a published
  app, where the manifest it reads is absent.
- **`Solax.Web` takes a `FrameworkReference` on `Microsoft.AspNetCore.App`** rather than the
  `Microsoft.AspNetCore.Components.Web` package the RCL template offers. These components only ever
  run server-side, so WebAssembly compatibility buys nothing and a duplicated assembly costs.
- **The UI ships off by default** (`Web:Enabled: false`), like the Home Assistant integration.
  Authentication is a later phase of #44, and an unauthenticated control surface must not appear on
  a LAN because somebody upgraded.

---

## 2026-08-12 — The Pi boots from an SD card because it cannot boot from the disk it runs on

**Context.** The deploy host's USB SSD — an OCZ Vector 180 — began returning unrecoverable read
errors. The failure was not subtle once located, but it presented as three unrelated symptoms over
half an hour: `dpkg` refusing to read its own status file, a cached `.deb` failing to decompress, and
Docker aborting a Home Assistant image layer with `failed to register layer: corrupt stream`. Each
looked like a software fault. All three were `critical medium error` on new sectors each time. The
drive was replaced with a Crucial P1 1 TB NVMe in a Realtek RTL9210 USB enclosure.

**Hardware contradicted the plan: the Pi 3 will not boot that enclosure.** The image was correct —
right `bcm2710-rpi-3-b-plus.dtb`, right `kernel8.img`, `cmdline.txt` naming a PARTUUID that existed,
partition type `0xc`. It still would not boot. The Pi 3 boot ROM speaks only USB Bulk-Only Transport
and allows roughly two seconds for enumeration; an NVMe behind a USB bridge does not answer in time.
The previous SATA SSD did, which is why USB boot had always worked before and its failure now looked
like a configuration mistake rather than a hardware limit.

**Decision — split the boot.** `/boot/firmware` is a 512 MB FAT32 partition on an SD card; `/` is the
M.2. The boot ROM reads the SD, which it has always been able to do, and `cmdline.txt` hands root
straight to the NVMe, which the Linux USB stack drives without complaint. The alternatives were worse:
burning `program_usb_timeout=1` is a permanent OTP write that might not have helped, and going back
to an SD-rooted Pi puts every Docker layer and the session database on the component most likely to
fail.

**Consequences accepted.**

- The boot device is now a single SD card with no redundancy. It holds 76 MB of firmware and kernel
  and is written only by kernel updates, so the wear profile that kills SD-rooted Pis does not apply
  — but losing it means the machine does not start, however healthy the NVMe is.
- `/etc/fstab` must point `/boot/firmware` at the **SD's** PARTUUID. The M.2 keeps its own orphaned
  boot partition from the original image, and pointing at that one is silent: updates land somewhere
  never booted, and the failure surfaces weeks later at an upgrade. A first-boot resize also rewrites
  every PARTUUID on the M.2 — the firstboot script repairs `cmdline.txt` and the root line itself,
  and never the `/boot/firmware` line.
- Anyone editing `cmdline.txt` per the cgroup step is editing the SD card. That is correct, and it is
  not obvious.

**Not established:** whether the RTL9210 would boot with a longer ROM timeout or on a powered hub.
Neither was tried, because the split boot removed the reason to care. Power draw remains the open
risk — an NVMe in a bus-powered enclosure can brown out a Pi 3 under load.

**Trixie made the swap step obsolete at the same time.** Raspberry Pi OS 13 does not ship
`dphys-swapfile`, so the documented commands fail outright. The image configures zram instead —
zstd-compressed swap in RAM at priority 100, with writeback to `/var/swap` on disk — which is better
than the swapfile it replaces for this workload. The deploy guide now verifies swap rather than
creating it, and offers a low-priority disk swapfile only as an optional overflow tier, and only
because root is no longer on an SD card.

---

## 2026-08-10 — The git tag is the version; the build carries it, and says so

**Context.** Nothing running could say what it was. The image tag knew, but the process did not, so a
log file or a `docker logs` dump was untraceable to a build — and with three platforms now behind one
manifest list, "which one is on the Pi" had become a fair question with no answer from inside.

> **Partly superseded on 2026-09-02** by
> [the record above](#2026-09-02--the-product-line-is-in-the-repository-the-build-number-is-not-issue-145):
> the placeholder is gone and the repository now holds the major and minor, because a tag name is
> still typed by a human. The version-and-commit half of this record is unchanged.

**Decision — one source of truth, and it is the git tag.** `Directory.Build.props` carries
`0.0.0-dev`, a deliberate placeholder. CI passes `-p:Version=<tag without the leading v>` when
building from a `v*` tag, so the number compiled into the binary and the number the image is tagged
with come from the same place and cannot drift. Storing a real version in the repo and bumping it by
hand was the alternative; it adds a commit per release whose only job is to agree with a tag.

**Decision — the commit travels with the version.** `-p:SourceRevisionId=<sha>` makes the SDK emit
`AssemblyInformationalVersion` as `1.0.0+<sha>`, which `BuildInfo` splits back apart. A version alone
is not enough: several builds share `0.0.0-dev`, and during a release the same version may be built
more than once.

**Consequences.**

- A build that did not come from a tag reports `0.0.0-dev` rather than claiming a number it does not
  have. Unstamped and un-versioned is the honest state for a local build, and it is visible at a
  glance in a log.
- The version is logged as the first line at startup and published as Home Assistant's `sw_version`.
  The latter is device metadata, so it adds no entity and no row to the README's entity table.
- The image tag string (`main`, `release-1.3`) and the assembly version are now computed separately
  in the workflow. They have different legal alphabets — no assembly version can be called `main` —
  and conflating them was the trap worth avoiding here.

---

## 2026-08-10 — One image name, three platforms, and a timezone that no longer comes from the OS

**Context.** The image was built for `linux/arm64` alone, because the Pi was the only target. Wanting
to run the controller on an x64 box and on a Windows host turns one build into three, and raises the
question the single-platform world never had to answer: what is any of them *called*.

**Decision — one package, one manifest list.** All three platforms publish under
`ghcr.io/mpospisil/solax-controller`. `:1.0.0` is a manifest list, so the same string pulls the arm64
image on the Pi, the amd64 image on a server and the Nano Server image on Windows, with no per-host
knowledge anywhere. Separate packages per platform were the alternative; they would have meant three
things to keep in version step and would have thrown away the platform selection Docker does for
free. Single-platform tags (`:1.0.0-linux-arm64`) still exist alongside, for pinning and for
debugging "which one did it actually pull".

**Decision — Windows means Nano Server ltsc2022, built in its own job.** A Dockerfile builds for one
OS and a Windows runtime stage needs a Windows daemon, so `Dockerfile.windows` is a second file built
on a `windows-2022` runner rather than a `--platform` on the existing one. ltsc2022 over ltsc2025
because an ltsc2022 container runs on both Server 2022 and Server 2025 hosts, while ltsc2025 demands
a 2025 host — the newer base buys nothing here and costs reach. Nano Server over Server Core for
~300 MB against ~2 GB, accepting that Nano Server ships no ICU.

**Decision — the local timezone is configuration, not an ambient property of the host.** This is what
the Windows image forced. The controller's day boundary, the daily loan reset and the zone id stamped
on every recorded session all came from `TimeZoneInfo.Local`, which on Linux is set by the container's
`TZ`. **.NET on Windows ignores `TZ` entirely.** A Windows container would therefore have run in UTC
whatever `docker-compose.yml` said, and silently filed evening sessions under the following day —
visible only as inexplicably bad charging decisions days later. `Controller:TimeZone` now names the
zone, resolved through a `ZonedTimeProvider` that overrides `LocalTimeZone` on the `TimeProvider` the
services already inject, so there is exactly one answer to "what day is it here".

**Consequences.**

- An unresolvable zone id is fatal at startup. Falling back to UTC is the failure mode the setting
  exists to prevent, so it must not be the failure mode of the setting itself.
- Empty stays the default and keeps today's behaviour. Linux deployments are unaffected; `TZ` in
  `deploy/docker-compose.yml` still does the job.
- On Nano Server the value must be a **Windows** zone id (`Central Europe Standard Time`), not IANA.
  Mapping IANA to Windows is an ICU feature and Nano Server has no ICU. The worker logs a warning at
  startup when it is running on Windows with the zone unset.
- `SolaxPollingService` reached for `TimeZoneInfo.Local` directly; it takes a `TimeProvider` now, like
  everything else that needed the zone.
- The publish workflow grew from one job to four (version, linux × 2 arches, windows, manifest). The
  manifest job is what keeps `:latest` pointing at the previous release until every platform of the
  new one exists.

---

## 2026-08-09 — Charging sessions are stored in SQLite, and published as immutable documents

**Context.** Everything the controller knew was live: a log line that scrolls past and a Home Assistant
entity overwritten on the next poll. Nothing survived a restart, so the question the forecast-driven
mode exists to answer — did the plan hold, and where did the car's energy actually come from? — had no
data behind it. Issue #32.

**Decision — SQLite (`Microsoft.Data.Sqlite`) as the local store.** The questions worth asking of this
data are queries ("sessions in July", "solar share by mode"), which rules out flat JSONL; and it runs
on a Raspberry Pi 3 B already giving 600 MB to Home Assistant, which rules out a second server process.
One file is also one artefact to back up. WAL journalling with `synchronous=NORMAL`, batched commits,
and a sample cadence coarser than the poll interval, because the binding constraint on that device is
SD-card write amplification rather than size.

`SQLitePCLRaw.bundle_e_sqlite3` is pinned to 2.1.12 as a direct reference: the version
`Microsoft.Data.Sqlite` 10.0.10 pulls in transitively (2.1.11) carries GHSA-2m69-gcr7-jv3q.

**Decision — the published document is not the table schema.** A closed session is immutable, so it can
be rendered as one self-contained `ChargingSessionDocument` (header + samples + events) carrying an
explicit `schemaVersion`. Local tables will churn as features are added; that document must not,
because it is what a future upload writes to object storage and what a web app reads. Ids are
locally-generated UUIDv7 — globally unique without a server, and time-ordered so they sort as object
keys.

**Decision — per-source energy is an attribution, not a measurement.** No meter says which electron
went where. `ChargingSourceAttribution` fixes the rule (surplus PV first, then the battery, then the
grid as residual) and guarantees the three shares sum to the measured draw. The measured battery share
stays separate from the loan the forecast mode *commanded*.

**Consequences.**

- The store is on by default, unlike every other feature that needed a flag. Those flags exist because
  those features write to hardware; this one only observes.
- Recording is a subscriber to `ChargeControlStatusHolder.Updated`, like the HA worker — the poll loop
  gains no dependency on a disk, and a store failure cannot stall a Modbus cycle.
- `ChargeControlStatus` gained one field, `SessionCompleted`. By the time a status is published the
  loop has already returned the mode to `Off`, so without it "the car finished" and "somebody switched
  it off" are indistinguishable to any later reader.
- Every sample carries the running totals, which is what lets a session interrupted by a power cut be
  closed at its last sample rather than discarded.
- The container needs a `data/` bind mount, chowned to the image's uid — the same trap the logs
  directory hit. That change belongs to the deploy branch (#26), which is not yet merged.

---

## 2026-08-09 — Entity names stay short; the explanation lives in the README

**Context.** Supersedes the record below, which put each entity's explanation into its friendly name
so that HA's hover text would say something. In use that was worse than the problem: every dashboard
row read as a truncated sentence, the entity list became hard to scan, and a name that is really a
paragraph is confusing rather than informative.

**Decision.** Entities keep their original short names — `Grid power`, `Charging now`, `Required SOC
floor` — and the `description` attribute is dropped with them. What each entity means, including the
sign conventions and the traps, is documented once in the README, under
*Home Assistant (MQTT) → What each entity means*.

**Consequences.**

- Hovering an entity in HA still tells a reader nothing beyond its name. Accepted: a short label that
  scans is worth more on a dashboard than a tooltip, and the explanation is one link away.
- One place to keep current. A new entity is documented by adding a row to that table; nothing in the
  discovery payload duplicates it, so the two cannot drift.
- The tests that enforced a `Label — meaning` name and a description attribute are gone, since there
  is nothing in the payload left to enforce.
- Names returned to what earlier installs already published, so `entity_id`s, dashboards and
  automations are unaffected either way — `entity_id` is fixed at first discovery and does not follow
  renames.

---

## 2026-08-08 — The entity name carries its explanation, because in HA the name is the tooltip

> **Superseded on 2026-08-09** by the record above: the long names were confusing in practice, and the
> explanations moved to the README. The finding about HA having no description or tooltip field still
> holds.

**Context.** The Home Assistant entities carried names and nothing else, so a reader looking at
`Grid power` or `Required SOC floor` had no way to learn what the number means or which direction its
sign runs without opening this repository.

**What was found.** Home Assistant has no description or tooltip field for an entity. The hover text
is the friendly name — the frontend sets it so a truncated name can still be read in full — and MQTT
discovery has no `description` key. Adding one has been requested and not implemented.

**Decision.** The name carries the explanation, because the name is the tooltip. Every entity is
named `Label — what it means`, e.g. `Grid power — positive while importing from the grid, negative
while exporting`. HA truncates the label in a card and shows the whole sentence on hover, which is the
only tooltip mechanism it has.

The detail that will not fit on one line is published as an entity **attribute**: `json_attributes_topic`
points at the state topic every entity already subscribes to, and `json_attributes_template` is a
*constant* JSON document carrying a `description` key. It renders identically on every state message
and shows up under Attributes in the more-info dialog.

**Consequences.**

- The template is authored as text but must render valid JSON, so it is built with `JsonSerializer`
  (escaping anything in the prose that would break it). Descriptions must not contain Jinja
  delimiters; a test enforces that, along with every entity having both halves — a name in
  `Label — meaning` form, and a description that isn't merely the name repeated.
- Dashboard labels are long and truncate. That is the point: a short name would leave the hover text
  saying nothing, which is the problem this record exists to solve.
- Entity ids on a **fresh** install derive from the new names and will be long. Existing installs are
  unaffected — `entity_id` is fixed at first discovery and does not follow later name changes, so
  dashboards and automations survive a rename.
- Attributes only appear once a state message has been received, and are cleared while the entity is
  unavailable. The state topic is retained and republished every `StatusInterval`, so this is only
  visible when the controller is not running at all.

---

## 2026-08-08 — A mode may end itself, and "the car is finished" is decided on power

**Context.** Issue #28, the `FastNoBattery` mode. It creates the most expensive state this controller
can ask for — maximum current, grid import, the home battery locked out of the house — for a goal that
completes: the car reaches its own charge limit. Leaving that armed until somebody looks at Home
Assistant is the obvious failure mode, so the mode has to be able to end itself.

**Decision 1: a controller can say "this is over".** `ChargingControlDecision` gains
`SessionComplete`, carried up through `ChargeControlCycleResult`, and the poll loop answers by writing
the pause current and calling `IChargeControlModeSelector.Set(Off, …)`. The mode change is applied
*before* the battery hold is reconciled in the same cycle, so the inverter release goes out on the
same poll rather than the next one.

This is the first time control flows from a strategy back into the mode selector. The alternative —
a scheduler or timer outside the strategies — would have needed its own copy of "is the car still
drawing", which is exactly what the strategy already sees. The selector's existing contract does the
rest: `Set` logs and raises `Changed`, and the HA worker republishes the retained select state from
`_mode.Mode` on its next status tick, so the mode flipping under the owner needs no new plumbing.

**Decision 2: completion is a power judgement, corroborated by status.** The X1/X3-HAC's end-of-charge
status is firmware-specific and **has not been observed here yet** — the mode ships before a full
session has been logged through it. So the rule is built on the reading that cannot be misinterpreted:

- idle = draw at or below `CompletionPowerThresholdWatts` (200 W), *or* status `SuspendedEv` /
  `Finishing`, which is the car declaring itself done even while trickling for conditioning;
- finished = idle continuously for `CompletionDwell` (2 min);
- and only once the car has drawn power at least once this session, which is what separates "finished"
  from "hasn't started".

`ChargePaused` and `SuspendedEvse` are excluded on purpose: those are the *charger's* state, and our
own pause write produces them. Including them would let the controller read its own pause back as a
finished charge.

**Consequences.**

- The 200 W threshold sits in a wide gap — a charger's standby draw is tens of watts, its 6 A floor is
  1.4 kW single-phase and 4.1 kW on three — so no realistic reading is ambiguous.
- A car that pauses mid-session for longer than the dwell (thermal management, a utility signal) will
  be read as finished and the mode will end. Acceptable: ending returns control to the owner rather
  than doing anything to the car, and the owner reselects the mode.
- **Still to verify on hardware:** what the charger actually reports as the car finishes. Log a full
  completed session and, if the observed transitions contradict the rule above, amend it here.

---

## 2026-08-02 — The Pi runs containers it did not build, and holds no state inside them

**Context.** Issue #26: move the service off a developer laptop onto a Raspberry Pi 3 B (Raspberry
Pi OS Lite 64-bit) so it runs unattended. Three containers — the controller, Home Assistant, and an
MQTT broker. The board has **1 GB of RAM, an SD card, and an arm64 CPU**, and all three constraints
shaped the design.

**Decision 1 — CI builds the image; the Pi only pulls.** A `dotnet restore` + `publish` on a 1 GB
Pi 3 B takes tens of minutes and can be OOM-killed. GitHub Actions builds `linux/arm64` and pushes to
GHCR; the Pi runs `docker compose pull`. `sha-<short>` tags make a rollback a one-line command.

**Decision 2 — cross-compile, don't emulate.** The obvious way to build arm64 on an amd64 runner is
QEMU, which works and is roughly ten times slower. Instead the SDK stage is pinned to the *builder's*
architecture (`FROM --platform=$BUILDPLATFORM`) and targets the other one via `dotnet publish -a
$TARGETARCH`, so the compiler runs natively and only the output is arm64. The runtime stage was then
written with **no `RUN` instruction at all** — the logs directory is created in the build stage and
`COPY --chown` sets ownership — so nothing arm64 ever executes at build time and the workflow needs
no QEMU setup step. Measured: 75 s for a cold cross-build, of which the publish itself is 3.5 s.

**Decision 3 — the Debian runtime image, not chiseled.** Chiseled is ~80 MB smaller, but it omits
tzdata and a shell. Log timestamps and `SolarForecast.ForDate` are timezone-sensitive, and this is a
headless box where the diagnostic path is `docker exec`. The disk saving is not worth either.

**Decision 4 — no state inside any container.** Every container must be destroyable with
`docker rm -f` and recreated with no loss; that is what makes upgrade and rollback routine rather
than risky. All state is on **bind mounts under `/opt/solax`** — chosen over named volumes because
the data is then visible to ordinary shell tools over SSH, without `docker volume inspect`
indirection. The consequence accepted: bind mounts carry host uids, so the deploy documents chowning
`logs/` to 1654 (the .NET image's non-root user) and `mosquitto/` to 1883.

**Decision 5 — the production broker authenticates.** The dev stack's `allow_anonymous true` is not
carried over. These topics include the charge-mode select and the battery-hold switch, so anonymous
access is control of the inverter and charger. The broker also publishes **no host port** — only the
compose network reaches it. No application change was needed: `HomeAssistantOptions` already had
optional `Username`/`Password`, previously unused.

**Consequences.**

- **1 GB is the binding constraint, and Home Assistant is the risk.** Per-service `mem_limit`s
  (600/200/48 MB) leave ~170 MB for the OS. They only take effect if cgroup memory accounting is
  enabled in `cmdline.txt`, which Raspberry Pi OS ships **off** — an easy silent failure, so it is
  step 3 of the setup. If HA cannot be made to fit, the fallback is moving it to another host; the
  three services are independent precisely so that stays a compose edit.
- **SD-card wear is the long-term failure mode.** Container logs are size-capped, the broker logs to
  stdout rather than its own file, and the seeded HA `recorder` config uses `purge_keep_days: 3` with
  `commit_interval: 30`.
- **Serilog's `SelfLog` is now enabled** (`Program.cs`), the one `src/` change the deployment forced.
  Verified: with a logs bind mount the non-root user cannot write, the file sink fails and the
  process carries on — console logging normal, container healthy, `docker diff` empty, and the log
  files silently never created. That is the exact failure a bind mount invites (Docker auto-creates a
  missing mount source as root), so it must not be silent. `deploy.sh` also creates the directory and
  hands it to uid 1654 when it is missing or wrongly owned, fixing it before the stack starts rather
  than a month later.
- **The controller is stateless, which costs one Solcast call per restart** — the forecast cache is
  in-memory. Normal operation is unaffected, but a crash-restart loop burns the free-tier daily quota,
  so restart counts are worth watching. Persisting the forecast is a possible follow-up.
- **Deployment writes nothing to hardware.** Charge control boots in mode `Off` and takes control
  only when Home Assistant selects a mode; `BatteryHold` stays disabled and dry-run. The compose file
  passes those settings explicitly so the safety posture is visible rather than implied.
- **The session store (#32) gets the `data/` bind mount its own record asked for.** `SessionStore:Path`
  resolves against the content root, so `data/sessions.db` lands in `/app/data` and is mounted from
  `/opt/solax/data`. Two consequences specific to SQLite: the *directory* must be writable by uid 1654
  because the `-wal` and `-shm` files live beside the database, and a backup stops the controller
  first, since WAL makes a hot copy unlikely to tear rather than unable to. `deploy.sh` prepares `data/`
  as it does `logs/` — without a mount the app happily writes into the
  container and the history dies with it, which is the one loss here that cannot be undone by
  re-polling.

---

## 2026-07-29 — A failed Modbus exchange invalidates the connection

**Context.** Issue #24: after roughly fifteen minutes of normal operation the service began failing
every single poll with `Response was not of expected transaction ID. Expected 2426, received 2424`,
and never recovered — 45 further minutes produced zero successful polls. Earlier logs show the same
failure in smaller doses going back a week.

**What was found.** A Modbus TCP response that arrives after its request has given up stays in the
socket's receive buffer. The next request reads *that* reply, and every request after it is
permanently one or more responses behind. NModbus retries a mismatch by re-sending, which heals a
one-off glitch — but not this, because every subsequent response is offset too, so the retries are
exhausted and the read throws.

The connection is not the problem. Throughout all of it the TCP socket is open and healthy, so
`ModbusTcpClient.IsConnected` returns true and the callers' `if (!IsConnected) ConnectAsync()` guard
never fires. The poll loop dutifully catches the exception, logs it, and retries on the same poisoned
stream, forever. Only restarting the process cleared it.

**Decision.** Any failed exchange invalidates the connection: the master and the `TcpClient` are
disposed and nulled, so the next call reconnects with a fresh stream and a fresh transaction counter.
This is done in an exception filter, so the original NModbus exception still reaches the caller and
the logs unchanged.

Three supporting changes:

- **Connect on demand.** Operations no longer throw "not connected"; they connect if needed. The
  callers' explicit guards still work but are no longer load-bearing.
- **One request at a time,** via a `SemaphoreSlim`. Requests are sequential today, but a reconnect can
  now happen mid-call, and two requests sharing a stream is another route to the same desync.
- **A minimum gap between requests** (`DeviceConfig.MinRequestInterval`). The SolaX protocol documents
  a second between instructions — a constraint noted in `InverterRegisterMap`'s own comment and then
  honoured nowhere. The poll loop issues about five requests per five-second cycle, four of them to
  the charger, which is where the failure was observed.

**Why 250 ms and not the documented second.** A full second across four charger requests would consume
most of a five-second poll. Recovery no longer depends on the spacing, so this value only affects how
often the device is pushed into a state that needs recovering; it is per-device configuration, and
raising it to `00:00:01` is the first thing to try if desyncs persist on other hardware.

**Consequences.**

- A transient glitch now costs one request instead of the process. The poll loop's existing
  catch-log-retry becomes sufficient rather than futile.
- Reconnection is invisible to callers, so a burst of failures shows up as a few warnings rather than
  an outage — worth remembering when reading logs: absence of errors no longer proves the link was
  never disturbed.
- Testing this needed a real socket. `FakeModbusTcpServer` speaks just enough MBAP to answer reads and
  writes and, on demand, to answer them with the wrong transaction id. Verified as a genuine
  regression test: with the invalidation disabled, three of the nine tests fail.

---

## 2026-07-27 — The forecast plans by power band, not by daily energy; the car absorbs any shortfall

**Context.** Issue #22 adds a third charge mode, `Forecasted`, driven by the Solcast forecast, with
one hard requirement: the home battery must be at 100 % by evening, while the car takes as much solar
as it can and neither pack is degraded unnecessarily.

**Decision 1 — plan in power bands, not in kilowatt-hours.** The obvious formulation,
`EvBudget = forecast − house − battery`, is wrong on this hardware: it treats energy as fungible when
the two consumers cannot accept the same power. The EV charger's floor is 6 A, which on three phases
(and the X1/X3-HAC has no phase switching) is **~4.2 kW**; the home battery accepts anything down to a
few hundred watts. So the day is split into *shoulder* production (below the floor — battery only) and
*plateau* production (at or above it — the only time the car can charge), and the battery's need is
booked against the shoulders first. Only what the shoulders cannot cover is claimed from the plateau.
A budget expressed purely in energy would happily promise the car 3 kWh on a day whose surplus never
once clears 4.2 kW.

**Decision 2 — book the battery backwards from the deadline.** The booking walks the remaining
forecast from `FullByTime` backwards, reserving the latest production first. That is what "100 % by
evening, not by lunchtime" means, and it hands the car the *earliest* feasible plateau — when it is
most likely to be plugged in, and when a forecast error still has the rest of the day to correct
itself. Recomputed every poll, so a collapsing afternoon simply grows the reservation next cycle.

**Decision 3 — the SOC floor counts all remaining surplus, not the booking.** An earlier draft derived
the floor from the energy booked for the battery. That is degenerate: the booking is sized to the need
*at the current SOC*, so the floor came out equal to the current SOC — "you may never discharge". The
floor answers a different question ("how far may SOC fall and still recover by the deadline?"), and a
deeper discharge simply grows a need the battery outranks the car to satisfy. It therefore counts
every remaining watt of surplus, clamped by `MinBatterySocFloorPercent`.

**Decision 4 — plan on p10, and measure the forecast against reality.** Planning a guarantee against
the median means missing it about half the time, so the plan uses Solcast's `pv_estimate10`
(`pv_estimate` was the only band parsed before). On top of that a realised bias (`actual ÷ forecast`
for elapsed daylight) scales the remaining forecast, clamped asymmetrically to `[0.5, 1.2]`:
under-production must be able to throttle the car, but a sunny morning must not be able to
over-commit the afternoon. A sustained breach of `[0.6, 1.4]` abandons the plan for the day. The
forecast refresh drops from 12 h to 3 h, skipped overnight — a 12-hour-old forecast cannot steer a
deadline, and a fresh one at 02:00 cannot change any decision.

**Decision 5 — the loan bridges a surplus; it never funds a session.** The battery may lend the
difference between a real surplus and the 6 A floor, repaid later from sun that would otherwise be
exported. It is refused below `MinBridgeSurplusWatts` (2 kW), on any shortfall day, once
`MaxDailyLoanKWh` is spent, and near the floor. Lending 4.2 kW into no sun would be a battery-to-car
transfer: a round trip and a cycle on both packs, buying nothing. Enforcement is not left to the
arithmetic — at the floor the #20 discharge hold is armed automatically, so the grid covers an
estimate error rather than the pack.

> **Partly superseded on 2026-09-23** by
> [the record above](#2026-09-23--the-loan-is-measured-against-what-the-pack-cannot-absorb-not-against-a-constant):
> the loan is still a bridge and still never funds a session, but three of the four refusals have moved.
> The shortfall veto is gone (the floor gate already stops that day, harder), the daily cap counts
> outstanding rather than cumulative lending, and `MinBridgeSurplusWatts` applies only while the pack has
> room for the surplus — on a day it cannot absorb, `SpillBridgeSurplusWatts` does. The floor, and the
> hold armed at it, are unchanged.

**Decision 6 — on a shortfall the car gives way, and we report rather than act.** Priority is fixed:
house → battery to 100 % → EV. Chosen deliberately over the alternatives (grid top-up to a daily
minimum; letting the battery finish below 100 %) because the owner's requirement is the evening 100 %,
and because grid-charging an EV is a decision worth making deliberately rather than automatically.
**No code path initiates grid charging.** What the controller owes the owner instead is early warning:
`Day outlook`, `Projected shortfall` and `EV energy expected today` are published as soon as the day
can be judged, so the decision — drive less, charge elsewhere, plug in on a night tariff — stays with
a person.

> **Partly superseded on 2026-09-23** by
> [the record above](#2026-09-23--forecasted-stops-asking-how-much-the-car-wants-a-request-is-what-targeted-is-for):
> the priority order and "no code path initiates grid charging" are unchanged, but the early warning
> is no longer phrased as a verdict against a daily EV target. `Day outlook` and `EV energy expected
> today` are gone; the charge window, the EV energy budget and a `Projected shortfall` that now
> measures only the house plus a full battery are what is published.

Consequences, deliberately accepted:

- **Two new stateful pieces in the worker** (`DayPlanProvider`, and the session/loan integrators in
  `ChargingControlCoordinator`). Nothing is persisted, so a restart loses today's accumulated
  energies and the bias resets to 1.0 — consistent with the rest of the service, and self-correcting
  within a few forecast periods.
- **The house baseline is a single rolling mean, not a per-hour profile.** A learned profile that
  resets on every deploy would be worse than an honest average.
- **The dwell timers can briefly import.** Holding a session at 6 A through a surplus dip for up to
  `MinRunTime` may pull from the grid; the alternative is contactor cycling and vehicle wake cycles on
  every passing cloud.
- **`Forecasted` degrades to `Solar`, never to something more permissive.** Missing forecast, stale
  forecast and broken trust all take the same path.

---

## 2026-07-26 — Battery discharge hold uses computed Power Control, not a device "No Discharge" mode

**Context.** Issue #20 asks for a switch that stops the home battery discharging, so an EV charges
from PV and grid but never from the battery, while the battery is still free to charge from PV
surplus. The issue proposed writing `power_control = Enabled No Discharge` to the Modbus Power
Control block at holding register `0x7C`, treating it as a fire-and-forget command: one write to arm
it for 8 hours, one write to release it, and nothing in between.

**What we found.** Desk verification against the upstream
[`plugin_solax.py`](https://github.com/wills106/homeassistant-solax-modbus/blob/main/custom_components/solax_modbus/plugin_solax.py)
map — the source the issue itself cites — contradicts that design in three places.

1. **`Enabled No Discharge` is not a device-level mode.** The `remotecontrol_power_control` entity is
   declared `WRITE_DATA_LOCAL`, meaning its option values (`11`, `12`, `110`, `120`, `130`) never
   reach the inverter — they are identifiers for client-side strategies. The device enum is only
   `0 = Disabled` and `1 = Enabled Power Control` (upstream lists `2 = Quantity Control` and
   `3 = SOC Target Control`, both commented out). Mode 8/9 at `0xA0` tells the same story: its
   `85: "Enabled No Discharge"` also resolves to a real device value of `8`.

2. **`active_power` is the mechanism, not an ignored field.**
   `autorepeat_function_remotecontrol_recompute` translates `Enabled No Discharge` into
   `power_control = Enabled Power Control` with `active_power = -min(house_load, pv_power)`. Because
   that target is derived from live house load and PV, it must be recomputed and rewritten
   continuously. A single 8-hour arming cannot express it.

3. **The block cannot be read back.** Holding register `0x7C` is overloaded: upstream *writes* the
   power-control command there but *reads* it as the inverter's ARM firmware version
   (`async_read_holding_registers(address=0x7B, count=2)`). No register exposes the active
   remote-control state — upstream tracks it with client-side timers only.

**Decision.** Implement the hold the way the hardware actually supports it: write
`power_control = Enabled Power Control` with `active_power = -min(house load, PV)`, recomputed each
poll from telemetry, and reissued when the target moves past a threshold or the armed command nears
expiry. This preserves both halves of the requirement — the battery is never asked to serve load
(the inverter is only ever told to push out power it is already generating), and PV beyond the house
load has nowhere to go but the battery, so surplus charging still works.

Consequences, deliberately accepted:

- **The "at most one write per 8 hours" acceptance criterion is dropped.** The write rate is instead
  bounded by `BatteryHold:TargetChangeThresholdWatts` (default 100 W) and the renewal interval. The
  command is not EEPROM-backed — upstream states these may be issued as often as desired — so this
  costs Modbus traffic, not hardware wear.
- **`Duration` is 60 s, not 8 hours.** With per-poll reconciliation a short duration is a *better*
  failsafe: if the service stops, the inverter resumes normal operation within a minute instead of
  within eight hours. Renewal happens at half the duration so a slow poll never leaves a gap. The
  8-hour figure survives only as the hardware ceiling (`u16`, 28,800 s) enforced in the encoder.
- **The Home Assistant switch reports our own armed state, not a device read-back.** The acceptance
  criteria around reading the hold back, surviving a restart by reading device state, and correcting
  a manual change made in the SolaX app are not implementable — and the last is moot anyway, since
  this is a command rather than a stored setting the app could show or alter.
- **Upstream's SOC ≥ 98 % branch is not implemented.** There, the target becomes
  `-pv_power - 150`, deliberately trickle-discharging the battery to keep SOC near 98 % and stop
  older inverters curtailing PV. That contradicts this issue's "battery power is never negative"
  requirement, so it is left out pending observation of whether PV curtailment actually occurs on
  this hardware.

**Why not the alternatives.** Unchanged from the issue, and reinforced by the above:

| Approach | Verdict |
|---|---|
| Computed Power Control (`0x7C`, mode 1) | **Chosen.** The only route that both blocks discharge and preserves PV → battery charging. Not EEPROM-backed. |
| Raise discharge cut-off / min SOC | Rejected. Modifies a stored parameter on a ~100,000-cycle EEPROM, 1 % granular, and drifts as SOC moves. |
| Battery Discharge Max Current = 0 | Rejected. Same EEPROM problem; also fights the inverter's own limits. |
| Manual Mode → "Stop charge and discharge" | Rejected. Freezes the battery in *both* directions, so PV surplus exports instead of charging the battery. Remains the manual fallback if the Modbus route fails verification. |

### Verified on hardware, 2026-07-27

First live write to the inverter. Conditions: dusk, PV ~360 W, SOC 87 %, no EV charging, house load
~1.5–2.9 kW.

**The mechanism works.** Arming the hold moved the house from battery to grid within one poll:

| | Battery | Grid | Solar |
|---|---|---|---|
| Before the write | **−2846 W** (discharging) | 0 W | 366 W |
| After the write | **−56 W** | **+1601 W** (importing) | 370 W |

Confirmed by this run:

- **`power_control = 1` with a computed `active_power` is accepted** and takes effect immediately —
  no Modbus exception, no rejected block. The encoded payload
  `[1,1,65170,65535,0,0,60,0,0,0,0,0,0]` at `0x7C` is correct as written.
- **Renewal at half the duration works.** Renewals were issued at ~33 s and ~72 s with the hold
  remaining continuously effective; no lapse or gap was observed between them.
- **PV was not curtailed.** Solar held steady at 358–370 W across the whole run, before, during and
  after arming. Weak evidence at 360 W in the evening — this needs repeating under strong midday sun
  before the curtailment risk can be closed.

**A working hold still leaves a residual 50–65 W trickle out of the battery.** This is inverter
standby draw, not load being served — it persisted regardless of house load swinging between 143 W
and 2877 W. Two consequences:

- Issue #20's acceptance criterion "`BatteryPowerWatts` is never negative" is **not literally
  achievable** on this hardware. The achievable guarantee is that the battery stops serving house
  load, which is what the feature is actually for.
- The "hold armed but battery discharging" warning originally triggered on any negative value, so it
  fired every single poll and drowned out the signal it existed to give. It now uses a 150 W deadband.

**Still to observe:** behaviour under strong PV (does the battery still charge from surplus while
held, and is PV curtailed at full output), behaviour with the EV actually charging, and what the
undocumented `timeout` field does relative to `duration`.

`BatteryHold:Enabled` remains off by default and `DryRun` still defaults to `true`, since none of the
above has been observed on any other firmware.
