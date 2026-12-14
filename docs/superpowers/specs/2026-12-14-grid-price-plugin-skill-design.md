# A skill for writing a grid price plugin, tried on Spain's PVPC

Agreed in conversation, 2026-12-14. Tracked in #572, milestone Release v1.6.0.

## Why

Gleanvolt prices grid import and export through a **grid price plugin**, and there is one: Spotovky, for the Czech
spot market. Every other country needs someone to write one. The aim is a published agent skill that lets a Gleanvolt
owner, or a contributor who has never opened .NET, get their agent to write a grid price plugin for their own market
and hand it in as a pull request on `mpospisil/gleanvolt-feeds`.

The first real use is **Spain's PVPC** (Precio Voluntario para el Pequeño Consumidor), the regulated hourly tariff.
Spain is the largest rooftop solar market in southern Europe. Solar output picks up there from March, and the plugin
should be released by then, so Gleanvolt has something to offer Spanish owners when the season starts. The PVPC plugin
is the skill's trial, and it is also a deliverable in its own right: the second grid price plugin, and the first one
written by the skill.

What Gleanvolt offers a Spanish PVPC owner: the car takes the midday sun, which PVPC export pays almost nothing for
(0.00–0.05 €/kWh), instead of grid power bought back later at around 0.10 €/kWh or more. Grid charging waits for a
price limit. Export switches off in hours whose export price is below the owner's minimum (by default, negative hours).

## Goals

- A skill, `gleanvolt-grid-price-plugin`, that takes an agent from "Gleanvolt has no prices for my market" to an open
  pull request on `mpospisil/gleanvolt-feeds`, with the prices checked against the market's official publication.
- A PVPC plugin (`pvpc`) built by following that skill, in a pull request on gleanvolt-feeds that stays unmerged until
  the maintainer decides, aiming to release before March 2027.
- The skill fixed wherever the PVPC trial shows it failed or was unclear.

## Non-goals

- **No change to Gleanvolt's code or to the plugin SDK.** PVPC fits the grid price kind as it is (see "The PVPC
  plugin"). The only Gleanvolt change is documentation.
- **Translation.** The plugin's page is in English and Czech, as every feeds plugin is. Spanish comes with a separate,
  later project that translates Gleanvolt's UI, manual and plugins all together.
- **Spanish free-market contracts.** Indexed contracts (spot plus a fee, with tolls by P1/P2/P3 period) are left for a
  later version. Fixed-price contracts need no plugin: Gleanvolt's tariff settings already have fixed import and export
  prices.
- **A tariff plugin for 2.0TD** that would publish the low/high windows with Spanish national holidays. Charging decisions
  come from the price limit, which reads PVPC's own prices, so the tariff windows only affect display (see "Known
  limitations").
- **Cheap grid charging** (charging at full current while the import price is under a limit) is a separate Gleanvolt
  feature, issue #571.
- **Tariff, weather and solar forecast feeds.** The skill covers the grid price kind only. Sister skills for the other
  feed kinds can be written later from what this one teaches.
- **The contributor's own repository or own releases.** The skill ends with a pull request; the maintainer reviews and
  releases.

## Anti-goals: what would make this a failure even if it works

- **A price the plugin made up.** An estimate, an interpolation, a price carried over from yesterday, or a fee guessed
  for the owner. A slot the source has not published is sent with no price. Gleanvolt then treats it as unknown: grid
  charging waits, and export is off.
- **An export price with the wrong sign, or a negative hour turned into zero.** Gleanvolt's export control acts on that
  sign. The plugin sends the official export price as published.
- **Distribution counted twice, or not at all.** Each plugin says in its README exactly what its import final price
  contains and what the owner sets as distribution in Gleanvolt.
- **A skill that only works for an agent that already knows these repos.** That is why the skill is written first,
  then followed by a fresh session (approach A).
- **An owner's API token pasted into the conversation.** The owner types the token into the plugin's own page.

## Constraints

- **The skill follows the house style** in [`skills/README.md`](../../../skills/README.md):
  - one folder, with `SKILL.md` at its root (at most 500 lines, linted by `docs/manual/scripts/check-skills.mjs`);
    plain Markdown pages in `references/` are allowed;
  - no scripts and no hidden files;
  - `metadata.version` `1.0.0` and `metadata.gleanvolt-min` `"1.5"`;
  - release-independent: it looks up the current SDK version when it runs;
  - published to Agensi by hand, once the PVPC trial has produced a plugin.
- **The agent never types or asks for a password, an API key or a token**, never pipes a downloaded script into a
  shell, and says what it will run before any `sudo`. These rules come from the existing skills.
- **The plugin uses only packages from nuget.org.** It references `Gleanvolt.Feeds.Hosting`, at the SDK version pinned
  in the repo's `Directory.Build.props`. Its tests use xUnit, bUnit, `Microsoft.Extensions.TimeProvider.Testing`, and
  `GridPriceDataRules.Check` from `Gleanvolt.Providers.Testing`. Its folder stands alone, like `spotovky/`.
- **The grid price contract** ([PROVIDERS.md, the grid price kind](../../PROVIDERS.md#the-grid-price-kind)):
  - prices in the welcome's currency, times in UTC;
  - slots of 5–60 minutes, in order, with gaps allowed;
  - no slot ends more than 7 days ahead, and none starts more than 7 days back;
  - one grid price provider at a time;
  - a slot that has already ended is never rewritten.
- **The repo's standards for a feeds plugin:**
  - page text in `PageText.resx` and `PageText.cs.resx`;
  - a README in Spotovky's format;
  - an entry in `plugins.json` with the next free page port across every Gleanvolt plugin repo, open pull requests
    included;
  - a row in the repo README's table;
  - credit in `THIRD-PARTY-NOTICES.md`;
  - the plugin's projects in `Gleanvolt.Feeds.slnx` and in CI's matrices.
- **Releasing needs the maintainer's explicit yes** (NuGet, winget and GHCR are permanent). A merged pull request is no
  cue to release.
- **A trial against a local Gleanvolt** must not use the maintainer's Solcast key. Every local Gleanvolt start with that
  key spends one of the Pi's ~10 daily calls. *(My call.)*

## Approaches

- **A. Skill first; then a fresh agent session builds the PVPC plugin by following it** *(chosen)*. The maintainer
  plays a Spanish PVPC owner. Every point where the fresh session gets stuck or goes wrong becomes a fix to the skill.
  It's the only honest test of the skill, and the inverter skill was planned the same way. There's enough time before
  March.
- **B. PVPC by hand, then the skill written from it.** The fastest way to a plugin, but the skill would only describe
  what was done, and its gaps would show on a stranger's market.
- **C. Both, and a second country tests the skill** (Portugal: OMIE spot plus a fee, the Spotovky pattern). The most
  thorough, but twice the work, and Portugal isn't the goal.

## The skill

### Where it lives

`skills/gleanvolt-grid-price-plugin/` in the Gleanvolt repository, beside `gleanvolt-inverter-plugin`. It shares their
lint, their listing in `skills/README.md` and the manual's
[Add your own device](https://mpospisil.github.io/gleanvolt/latest/en/devices/add-your-own/) page.

### What triggers it

Someone asking their agent to add grid prices, spot prices, a dynamic tariff or an export price for a country or
supplier Gleanvolt doesn't cover, or to write a grid price plugin.

### Two questions every plugin answers first

These decide the design, so the skill settles them before any code (step 2):

1. **What does the import final price contain?** Two patterns, and the README of each plugin says which one it uses:
   - **Before distribution** (Spotovky): spot plus the supplier's fee. The owner enters the distribution charge (low/high)
     in Gleanvolt's tariff settings, and Gleanvolt adds it.
   - **The whole energy price** (PVPC): where the market publishes the price with network tolls and charges already in
     it, the plugin sends that price, and the owner sets distribution to **0** for both low and high.
   Taxes (VAT, electricity tax) are left out in both patterns, as Spotovky does.
2. **What is the owner really paid for export, and can it be negative?** The skill has the agent find the rule in the
   official source (a regulation, the supplier's terms), and record any monthly cap or netting that the per-slot price
   can't show. Those go in the README as known limitations.

### The steps, in a fixed order

Each step starts with its goal in one line, as in the inverter skill.

1. **Is it covered already, or nearly?** Check gleanvolt-feeds' table and open pull requests. If an existing plugin
   covers the same market with different terms, extend it instead of starting a new one.
2. **Understand the owner's contract.** Answer the two questions above from official sources, plus how the import price
   splits into energy, tolls, charges and taxes. The owner's latest bill is the check: one hour on the bill, worked
   through with the formula.
3. **Find the price source.** Look for the official publisher first (the market operator or the regulator), then
   aggregators. Fill in the worksheet in `references/price-source.md`:
   - the URL, and whether it needs a token or key (and how the owner gets one);
   - the terms of use and the attribution required;
   - the slot length, the time zone of its days, and the units and currency;
   - zones or regions;
   - when tomorrow's prices are published, and whether the export price is published ahead or only after the fact;
   - how far back it serves history;
   - its rate limits.
   If the export price is published only after the fact, stop and ask the maintainer: Gleanvolt can't control export
   with no price ahead.
4. **Set up this computer.** git, `gh` signed in, the .NET SDK matching the repo's `TargetFramework`. Fork and clone
   gleanvolt-feeds (or a branch, for the maintainer). `dotnet test Gleanvolt.Feeds.slnx` passes before anything new is
   written.
5. **Start from Spotovky.** Copy `spotovky/` and rename it throughout (folder, `.slnx`, projects, namespaces,
   `PluginInfo`, configuration section, page port). Replace the client, the day model and the terms. Keep the parts
   every grid price plugin needs:
   - reading each day at most every N minutes, and never re-reading a complete past day;
   - polling around the publication time;
   - a status for each failure (`unreachable`, `rate-limited`, `service-changed`, `not-set-up`);
   - publishing again when the owner changes a setting.
   The client's tests run against **recorded real responses** from the source, saved as fixtures with their date.
6. **Check against the official publication.**
   - Run the plugin from source against a local Gleanvolt set to the market's currency and time zone, with no Solcast
     key. The skill says how to start one in Docker. Accept the plugin under Settings → Plugins.
   - Compare at least six slots of today and tomorrow, import and export, with the official page the source publishes
     for people (for PVPC, REE's or ESIOS's public price pages). Use the same slots in `GET /api/v1/grid-prices` and on
     the plugin's page.
   - Then put export control in **dry run**, with the minimum above and below the current export price, and check on
     the Grid export page that the decision follows.
   - Prices must match to the published precision; a factor of 1000 (MWh against kWh) or a shifted hour is a bug.
7. **Record the hard days.** Add fixtures for the days that break plugins:
   - a clock change (a 23-hour and a 25-hour day);
   - a day with negative prices;
   - a day whose tomorrow isn't published yet;
   - an error answer.
   Use real responses where the source serves that history, synthetic ones otherwise. The fixtures' README says which
   are real.
8. **Bring it up to the repo's standard.**
   - Page text in English and Czech.
   - The README in Spotovky's format, with the formulas, the import pattern (before distribution, or the whole price
     with distribution 0), the owner's Gleanvolt settings, and the known limitations.
   - `plugins.json` with the next free port.
   - The repo README's table, `THIRD-PARTY-NOTICES.md`, `Gleanvolt.Feeds.slnx`, CI's matrices.
   - `dotnet test Gleanvolt.Feeds.slnx` passes.
9. **Open the pull request** on `mpospisil/gleanvolt-feeds`. The description says:
   - the market and the source;
   - what was compared with the official publication, and on which days;
   - which fixtures are real;
   - the import pattern;
   - the known limitations;
   - anything the maintainer must decide.

### When to stop and ask

- The source's terms don't allow reuse, or it needs a paid account.
- The export price is known only after the fact.
- The prices still don't match the official publication after two rounds of fixes.
- The market's price doesn't fit either import pattern.
- The plugin needs a newer SDK than the repo pins, or a change to the grid price contract.

## The PVPC plugin, the trial

### What was found before the trial (2026-12-14)

- **REE's open API** (`apidatos.ree.es`, REData, no token) serves the PVPC price for each hour and the day-ahead spot
  price for each 15 minutes, in EUR/MWh. Checked with
  `mercados/precios-mercados-tiempo-real` for 2026-12-14.
- **ESIOS archive 70** (no token) breaks the PVPC price into its parts, tolls and charges (`TEUPCB`) included. It
  confirms that PVPC is the whole energy price.
- **The export price for self-consumption under simplified compensation** is ESIOS indicator **1739**. It needs an
  ESIOS token; the open archives checked don't carry it. The token is free: the owner asks REE for it by email
  (`consultasios@ree.es`).
- **1739 can be negative for an hour** (about −0.001 €/kWh has been seen). Under simplified compensation the monthly
  bill never goes below zero, and export compensation never exceeds the month's energy cost.
- **PVPC has five zones**: Península, Canarias, Baleares, Ceuta and Melilla. The Canary Islands are an hour behind
  Madrid.
- **2.0TD periods:**
  - P3 (valle): 00:00–08:00 on weekdays, and all day at weekends and on national holidays;
  - P1 and P2: the rest of the day.
  Only national holidays with a fixed date count (CNMC Circular 3/2020).

### The plugin

- **Name `pvpc`**, project `Gleanvolt.Plugin.Pvpc`, configuration section `Pvpc`, display name "PVPC (Spain)", page
  port **8110** (8109 is taken by the GoodWe plugin in gleanvolt-inverters PR #1).
- **Settings on its page:**
  - the **zone**, Península by default;
  - the **ESIOS token**, optional, typed by the owner on the page and kept like OpenWeather's API key.
- **Import:** the zone's PVPC price, from REData, without taxes. `finalPerKwh` is the whole energy price (tolls and
  charges included); `spotPerKwh` is the day-ahead market price.
- **Export:** indicator 1739 from ESIOS as `finalPerKwh`, sign kept, when a token is set; `spotPerKwh` is the day-ahead
  market price. Without a token, every slot's export is `null`, the page explains how to get one, and Gleanvolt keeps
  export off.
- **Slots:** 15 minutes, matching the spot price. Each carries its hour's PVPC and 1739 and its own quarter's spot
  price, if REData's spot is reliably 15-minute; otherwise hourly. *(My call.)*
- **Days:** yesterday, today and tomorrow in the zone's time zone. It polls from when REE publishes tomorrow
  (about 20:15 Madrid time) until tomorrow is complete.
- **Currency:** EUR only. Gleanvolt in any other currency gets `not-set-up`.
- **The owner's Gleanvolt settings,** in the README:
  - currency EUR, and the time zone of their zone;
  - import pricing **Spot** with distribution **0** low and high;
  - a tariff table for 2.0TD: P3 low on weekdays 00:00–08:00 and all weekend;
  - export pricing **Spot**;
  - Grid export with a minimum of 0;
  - a price limit for the charging modes.

### Known limitations (in the plugin's README)

- **The monthly cap.** Export compensation stops counting once it reaches the month's energy cost. The plugin can't see
  that, so each hour's export price is what an hour earns until the cap.
- **National holidays.** A weekly tariff table shows a holiday as a weekday. Prices and the price limit are right,
  because PVPC already prices holidays as P3. Only the low/high label on the Overview is wrong on those days.
- **P1 and P2 both show as "high".** The prices in each slot are exact.

### The Gleanvolt documentation change

[PROVIDERS.md, the grid price kind](../../PROVIDERS.md#the-grid-price-kind) says import final is "before
distribution… never the HDO times or the distribution charge". It gains the second pattern: where the market publishes
the price with network charges in it, the plugin sends that price and says in its README that the owner sets
distribution to 0. A record in `docs/DECISIONS.md` notes the pattern. The manual's grid prices page, and the matching
section of CONFIGURATION.md, say the same.

### The trial

1. **The skill, on a branch of gleanvolt,** with the PROVIDERS.md change, its row in `skills/README.md`, and a pointer
   from the manual's Add your own device page (English and Czech).
2. **A fresh Claude Code session in an empty folder**, with only this skill unpacked into `.claude/skills`. The
   maintainer plays a Spanish PVPC owner: "Gleanvolt has no prices for Spain; I'm on PVPC." The session works on a
   branch of gleanvolt-feeds (the maintainer doesn't need a fork) and runs a local Gleanvolt in Docker, in EUR and
   `Europe/Madrid`, with no Solcast key.
3. **The ESIOS token:** the maintainer asks REE for one before the trial. Without it, the trial checks import only and
   export as `null`, and the export part waits for the token.
4. **Gaps** the session hits go into a trial log, and become fixes to the skill in the same gleanvolt pull request.
5. **The pull request on gleanvolt-feeds stays open and is not merged into main**, as with the GoodWe plugin
   (gleanvolt-inverters PR #1). Merging, and the release (`pvpc-v1.0.0`), each wait for the maintainer's yes. The
   aim is still a release before March 2027.

## What's left to the builder

- REData's exact endpoint and parameters for a zone's PVPC (`geo_id`), and ESIOS's for 1739 (header name, date range,
  zone).
- **When 1739 is published:** ahead with PVPC, or later. If only after the fact, the export part goes back to the
  maintainer before it's built (the skill's stop rule).
- Whether REData's 15-minute spot price is the official day-ahead price for every quarter (it changed to 15-minute in
  October 2025), which decides 15-minute or hourly slots.
- That REData's PVPC price is without VAT and electricity tax (archive 70's parts suggest so), checked against an
  owner's bill.
- REE's terms of reuse and the attribution `THIRD-PARTY-NOTICES.md` needs.
- The fixed-date national holidays, confirmed against CNMC Circular 3/2020, for the README's tariff table advice.
- The skill's exact wording, its worksheet, and how it tells a contributor to start a local Gleanvolt in Docker.
