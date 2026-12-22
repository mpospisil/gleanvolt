# Plugin guide Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `docs/PROVIDERS.md` rewritten as **Writing a plugin**: plain English for non-native readers, a start path,
correct lists, no history, deploy details moved out, and a developer picture at the top.

**Architecture:** A rewrite of one Markdown page in place, checked by three scratchpad scripts (facts kept, anchors
kept, readability), plus one hand-written SVG pair shown with `<picture>`. Lands in the open PR #579.

**Tech Stack:** Markdown, SVG, Python 3 scripts in the scratchpad, `google-chrome --headless=new`, `gh`.

**Spec:** `docs/superpowers/specs/2026-12-17-plugin-guide-design.md`

## Global Constraints

- Branch `docs/overview-picture` (PR #579). Check `gh pr view 579 --json state` is `OPEN` before every push.
- Plain English: one fact per sentence, sentences under ~30 words, each term explained on first use, "plugin"
  throughout ("provider" only inside code names such as `Gleanvolt.Providers.Client`, `GET /api/v1/providers`).
  "Pairing request" for the knock. No issue numbers, no "before/after #NNN", no "removed in", no "replaced".
- Describes main. Contract table from code: tariff 1.4, solar-forecast 1.3, vehicle 1.3, weather 1.0, charger 1.1,
  grid-price 1.0, inverter 1.0.
- Seven kinds: tariff, grid-price, solar-forecast, vehicle, weather, charger, inverter.
- Plugins listed: public on a repo's main branch. Released: chargers solax, huawei, goe, shelly (1.5.0); inverters
  solax-inverter, huawei-inverter (1.0.1); cars volkswagen, skoda, vwgroup; feeds openweather, spotovky, pvpc.
  Not released yet (say so): alfen (gleanvolt-chargers), tesla and tesla-wallconnector (gleanvolt-tesla, a repository
  of its own). Samples: gleanvolt-cars/sample, gleanvolt-feeds/solar-sample, gleanvolt-feeds/tariff-sample. Not
  GoodWe.
- Skills: gleanvolt-inverter-plugin, gleanvolt-charger-plugin, gleanvolt-grid-price-plugin.
- Headings kept exactly (inbound anchors, some from other repos): `## Pairing`, `## Shipped plugins`,
  `## The tariff kind`, `## The grid price kind`, `## The solar forecast kind`, `## The vehicle kind`,
  `## The weather kind`, `## The charger kind`, `## The inverter kind`. `## The provider's own page` becomes
  `## The plugin's own page`; update `docs/VEHICLE.md:129` and the in-page links.

## Review Focus

1. A rule lost in plain-language rewriting (a limit, a refusal code, a field, a time-out): the fact check catches
   identifiers, not numbers, so the reviewer compares numbers (seconds, sizes, counts) section by section.
2. A sentence made simpler but wrong (e.g. "always" where the old text said "for the charger only").
3. An inbound link to a heading that changed, in this repo or the four plugin repos.
4. Deploy details cut from the guide but not landed in `deploy/README.md`.
5. The picture: legible at 880 px, dark mode complete.

---

### Task 1: The checks, run red against the current page

**Files:**
- Create (scratchpad, not committed): `tools/facts.py`, `tools/anchors.py`, `tools/readability.py`
- Create (scratchpad): `PROVIDERS.old.md` = `git show HEAD:docs/PROVIDERS.md`

- [ ] **Step 1: `facts.py OLD NEW ALLOW`.** Every backticked token in OLD (`` `…` ``, first 60 chars) must appear
  in NEW, or in `deploy/README.md`, or be listed in ALLOW (a text file, one token per line, each with `# why`).
  Prints the missing; exit 1 if any.
- [ ] **Step 2: `anchors.py`.** For each `PROVIDERS.md#anchor` in this repo (excluding `node_modules`,
  `docs/superpowers`, `IMPLEMENTATION_LOG.md`, `DECISIONS.md`) and in `~/git/gleanvolt-{cars,chargers,feeds,inverters,tesla}`,
  the GitHub slug of some heading in `docs/PROVIDERS.md` must equal it; also in-page `](#…)` links. Exit 1 on a miss.
- [ ] **Step 3: `readability.py FILE`.** Outside code blocks and tables: count `#\d{3}` issue references (must be 0),
  the words "provider"/"providers" outside backticks (report), sentences over 30 words (report the count and list).
  Exit 1 on any issue reference.
- [ ] **Step 4: Run all three on the current page.** Expected: facts passes trivially (OLD = NEW), anchors passes,
  readability FAILS with 38 issue references and lists the long sentences. Record the long-sentence count.

### Task 2: Rewrite the page

**Files:**
- Modify: `docs/PROVIDERS.md` (whole page)
- Modify: `deploy/README.md` → its `## Shipped plugins` section
- Modify: `docs/VEHICLE.md:129` (own-page anchor)

- [ ] **Step 1: Verify the facts that changed** against code before writing them: the kinds and hubs
  (`src/Gleanvolt.Web` hub mapping), how each kind is turned on, the shipped-sample token remark
  (gleanvolt-feeds samples' `Program.cs`), the hosting packages and their builders (`Feeds.Hosting` has
  `CreateWeatherBuilder`, `CreateSolarForecastBuilder`, `CreateTariffBuilder`, `CreateGridPriceBuilder`).
  Ledger each disagreement found.
- [ ] **Step 2: Write the page** in the spec's outline (1 What a plugin is, with a `<picture>` placeholder for
  `docs/images/how-a-plugin-works*.svg`; 2 Start here: table kind → package → copy → skill, then the four steps;
  3 Writing one in .NET; 4 Testing without Gleanvolt; 5 The token + Pairing; 6 The session; 7 The plugin's own
  page; 8 Shipped plugins: one paragraph, the plugin list per repo, a link to deploy; 9 Contract versions; 10 the
  kinds; 11 The protocol, for a client in another language; 12 How Gleanvolt handles it inside).
- [ ] **Step 3: Move the deploy details** (images, compose profiles, ports, `*_PLUGIN_TAG`, `GLEANVOLT_PLUGINS`,
  `plugins/<name>`, uid 1654, release zips, `OPENWEATHER_BROWSER_URL`) into `deploy/README.md`'s Shipped plugins
  section where they are not already there.
- [ ] **Step 4: Run the three checks.** Expected: facts exit 0 (ALLOW holds only issue-history tokens, each with a
  reason); anchors exit 0; readability exit 0, the "provider" count only in code names, long sentences far below
  Task 1's count (list any left and justify each in the ledger).
- [ ] **Step 5: Commit** `docs/PROVIDERS.md deploy/README.md docs/VEHICLE.md`, "Plugin guide: PROVIDERS.md in plain
  English for plugin writers; deploy details to deploy/README".

### Task 3: README and the picture

**Files:**
- Create: `docs/images/how-a-plugin-works.svg`, `docs/images/how-a-plugin-works-dark.svg`
- Modify: `README.md` → `## Add your own device`

- [ ] **Step 1: Draw the light SVG** per the spec's picture section, same conventions and palette as
  `docs/images/gleanvolt-and-your-devices.svg` (classes, fonts, 13 px minimum, white background rect).
- [ ] **Step 2: Parse and render at 880 px**, read the PNG, fix until readable. Then **show the maintainer and
  wait for approval.**
- [ ] **Step 3: Dark copy** with the same palette mapping as `gleanvolt-and-your-devices-dark.svg`; render on
  `#0d1117`, read it.
- [ ] **Step 4: README.** Skills: inverter, charger and grid price exist (no "coming"); link
  `docs/PROVIDERS.md` as the plugin writer's guide next to the manual link.
- [ ] **Step 5: Commit** the two SVGs, `docs/PROVIDERS.md` (placeholder filled), `README.md`.

### Task 4: Log, push, update PR #579

- [ ] **Step 1:** `docs/IMPLEMENTATION_LOG.md`: extend today's picture entry or add one above it: what changed in
  the guide, what moved, the list rule, files.
- [ ] **Step 2:** Re-run the three checks and `MANUAL_BASE=/gleanvolt/next/ npm run build` in `docs/manual`.
  Expected: all exit 0.
- [ ] **Step 3:** Check PR #579 is open, push, `gh pr edit 579` with a new title ("Docs: pictures of Gleanvolt and
  its plugins; the plugin guide in plain English") and a body covering both parts.
