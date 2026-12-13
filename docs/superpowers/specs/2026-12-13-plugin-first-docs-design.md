# Plugin-first documentation — design

Agreed in conversation on 2026-12-13.

## Intent

Gleanvolt's documentation still reads as a SolaX controller that grew a few other brands. Since 1.5 every inverter,
charger, car and data source connects through a plugin, and that is the main benefit: **anybody can connect their
own device.** The documentation should say so first, in simple, understandable text, and lead each reader to the
right page.

## Readers, in order

1. **Builders.** "Anybody" means someone who can write a simple .NET application, or someone who uses Claude Code
   (or a similar agent) with our skills (`gleanvolt-inverter-plugin` today; charger and car skills will follow).
   Their path: is there a plugin for my device? If not, write one with a skill or the SDK, prove it on the real device,
   and **hand it in as a pull request to our plugin repo for that kind**. Publishing it in their own repository is
   welcome too, second, and we list it.
2. **Owners with supported hardware.** Their path: find the device, open its setup page, start its plugin.

## Goals

- The first paragraph of the README, the manual's Welcome page and the wiki's Home say: Gleanvolt plans the charge;
  devices connect through plugins; anybody can add one.
- One manual page leads from a kind of device to the repository that lists its plugins.
- One manual page, **Add your own device**, is the builder's entry: an AI door and a .NET door, ending in "hand it in".
- Each plugin repository's README is the list of plugins for its kind, with plugins by other authors and a "your
  device isn't here?" section.
- Each device's setup is written **once**, in its plugin folder's README.

## Non-goals

- No change to the web UI, the API, the plugins' code or the SDK.
- No new skills (charger/car skills come separately; the pages are written so they slot in as a row).
- No rewrite of `docs/PROVIDERS.md`; it stays the contract reference, reached from the builder page.
- No generated catalogue from `plugins.json` — hand-kept tables.

## Anti-goals

- SolaX reading as "the real" support and the rest as extras (e.g. "Verified" defined only as the SolaX reference
  install, SolaX first in every list for no reason).
- A builder page that is a wall of developer detail; it is an entry page, plain text, links out for depth.
- Listing a plugin that is not on its repository's `main` and released (GoodWe stays out until it is).
- Any mention of commercial plans.

## Approaches considered

- **A. Everything in the manual** (catalogue + per-brand pages + builder guide). One versioned, translated place,
  but a new plugin appears only after a Gleanvolt release, and a contributor needs a second PR in two languages.
- **B. The wiki as hub.** Updates instantly, but unreviewed, untranslated, and the story splits across manual and wiki.
- **C. The manual explains, the plugin repos list.** *(chosen)* The manual carries two stable pages and the builder
  page; each plugin repo's README lists its plugins and links each folder README as the one setup page. A contributor's
  PR adds the plugin and its row together; nothing waits for a Gleanvolt release. Cost: device lists are English
  only, and an owner clicks once more.

## The design

### Gleanvolt repository

**Manual** (en + cs, `docs/manual/src/content/docs/<lang>/`). A new sidebar group **Devices and plugins**, placed
right after Welcome and before Installation:

1. `devices/how-it-connects` — *How Gleanvolt connects to your devices.* Gleanvolt plans; a plugin per device does
   the talking. What kinds exist (inverter, charger, car, grid prices, weather, tariff, solar forecast). A plugin is
   released on its own, so a device fix doesn't wait for Gleanvolt. Short; the mechanics stay in
   `setting-up/plugins`.
2. `devices/find-your-device` — *Find your device.* One table, a row per kind: what the plugin does, the repository
   that lists them, how many exist today (no brand names in this table, so it never goes stale). Below it: "Not
   listed? → Add your own device."
3. `devices/add-your-own` — *Add your own device.* Who it is for (a .NET developer, or anyone with an AI agent).
   - **With an AI agent:** install the skill (link `skills/README.md`), say "write a Gleanvolt plugin for my
     inverter"; what the agent will ask of you (the device, its address, the manufacturer's app readings, a yes
     before the first write). Today: inverters; other kinds by hand until their skills come.
   - **In .NET:** the SDK on nuget.org (MIT), the Hosting README for the kind, a plugin to copy (the nearest one in
     the repo, or `sample` / `solar-sample` / `tariff-sample`), and `docs/PROVIDERS.md` for the contract.
   - **Hand it in:** open a pull request on the plugin repo for its kind; the maintainer reviews and releases it
     (image, .deb, zip). **Or keep it in your own repository** under any licence, and open an issue on the plugin
     repo to have it listed.
   - Safety in one paragraph: dry run first, compare with the manufacturer's app, watch the first real writes.

Changes to existing manual pages:
- `index` (Welcome): the opening says Gleanvolt plans and plugins connect; **What you need** says "an inverter and a
  charger that have a plugin — see Find your device", no brand list; **Where to start** gains "Is my device
  supported?" before installing.
- `installation/preparing-devices`: keeps the general part (network, fixed address, turn on the device's local
  interface) and the **one-line-per-brand table** of what to turn on, in alphabetical order, each row linking its
  plugin folder README; the long brand sections (SolaX, Huawei steps, …) move to those READMEs, after checking what
  is missing there. *Builder's call:* the table stays because the `gleanvolt-setup` and `gleanvolt-install` skills
  send users to it ("a row per supported brand") and owners want the quick check before installing.
- `setting-up/inverter`, `setting-up/charger`, `setting-up/car`: "Which plugin" becomes a link to Find your device
  plus one line; the rest (start, accept, lose, move from built-in) stays.
- `setting-up/plugins`: the "Where to get plugins" table stays; add a link to Add your own device.
- `glossary`: add **Plugin** if absent.

**README.md:**
- The opening paragraph rewritten around plugins (same length).
- New section **Add your own device** (3–5 lines, link to the manual page), right after *What it does*.
- *Supported hardware* renamed **Devices with a plugin today**, placed after Get started; the two include tables are
  replaced by a short list per kind linking each plugin repository. Drop the includes; update
  `tests/Gleanvolt.Hosting.Tests/DocIncludeTests.cs` (`Pages`) and `scripts/sync-doc-includes.sh` to match.
- The "Verified"/"Expected" sentence stays, worded per plugin, not per SolaX.

**docs/ reference pages:** `SUPPORTED_INVERTERS.md`, `SUPPORTED_CHARGERS.md`, `SUPPORTED_PV_SYSTEMS.md`,
`HUAWEI_SETUP.md`, `CHARGER_SETUP.md` shrink to a short pointer to the plugin repos (and the manual pages), after
moving any content not already in a plugin folder README there. `SUPPORTED_EVS.md` keeps Part 1 (charging any
Type 2 car); Part 2 points to gleanvolt-cars. Fix every link to them (`CHARGE_CONTROL`, `TROUBLESHOOTING`,
`BATTERY_HOLD`, `CONFIGURATION`; README documentation table).

**skills/README.md:** a line that builder skills write plugins and hand them in, pointing to Add your own device.

### Plugin repositories (gleanvolt-inverters, -chargers, -cars, -feeds)

Each README gets, at its top, before release and layout details:
1. One plain paragraph: what a plugin of this kind does for Gleanvolt.
2. **The plugins** table (exists; keep), each row linking its folder README — the one setup page for that device.
3. **Plugins by other authors** — an empty table with "open an issue to be listed".
4. **Your device isn't here?** — 3 lines: write one (link the manual's Add your own device, and the skill when the
   kind has one), open a PR here.

Release, layout and SDK sections move below. Each folder README is checked to hold the setup that leaves the
Gleanvolt docs (enable Modbus/HTTP, installer accounts, caveats).

### Wiki (solax-controller.wiki, pushed to gleanvolt.wiki)

- `Home.md`: the plugin message first; rows for "Is my device supported?" and "Add your own device".
- New `Add-Your-Own-Device.md`: a short pointer page to the manual page and the plugin repos (no content of its own).
- `_Sidebar.md`, `Get-Started.md`: the same two links.

## Constraints

- Manual pages in en **and** cs; mode names and import/export stay English in Czech.
- `screenshots:check` before the PR (no UI changes, so it should pass unchanged).
- CI runs `DocIncludeTests`; keep it green after removing the README includes.
- `IMPLEMENTATION_LOG.md` entry before the PR; base every PR on `main`; no stacked PRs.
- Plain text: short sentences, no rationale essays.

## Delivery

One PR per repository, each based on its `main`: Gleanvolt (README, manual, docs, skills README), and one each for
the four plugin repos. Order: plugin repos first (so the folder READMEs hold the moved setup before the Gleanvolt docs
shrink), then Gleanvolt.

The manual publishes `main` to `/next/` and a release to `/latest/`; the README, the wiki and the skills link
`/latest/`. *Builder's call:* the README and the plugin repo READMEs may link the new pages at `/latest/` (they appear
there with the next release, and the README itself is read from `main` alongside); the **wiki change waits for that
release**, then is pushed. No release is cut for this.

## Left to the builder

- Exact wording and the Czech translation.
- Sidebar label translations.
- Whether a moved brand section needs merging with existing folder-README text.
