# Charging modes: plain wording and a picture for each — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A generated model-day chart for each of the five charging modes, shown in the manual (en/cs, light/dark) and
the repo's mode pages, plus a plain-wording pass over the manual's mode pages and a consolidation of `docs/MODE_*.md`.

**Architecture:** A dependency-free Node generator in `docs/manual/scripts/mode-charts/` simulates one model day per
mode (pure functions, tested with `node --test`) and renders SVGs from the result; its `--check` mode runs in the
manual's `build`, so CI catches stale charts. Pages embed the committed SVGs the way #579 does.

**Tech Stack:** Node 24 (ES modules, `node:test`), Astro Starlight 0.42 (MDX), GitHub Markdown.

**Spec:** `docs/superpowers/specs/2026-12-22-charging-mode-pictures-design.md`

## Global Constraints

- No new npm dependency.
- Mode keys everywhere (file names, code): `solar`, `forecasted`, `solar-grid`, `fast`, `targeted` (the manual's page slugs).
- Model day: 15-minute steps; sunny day surplus peak **6.5 kW** at 13:00, sun ~05:30–20:30; hazy day peak **~3 kW**;
  house **0.4 kW** with a small evening rise; home battery **9 kWh usable**, **40 %** at 05:00; charge efficiency 0.95;
  car minimum **4.1 kW**, maximum **11 kW**.
- Rules copied from the product: Solar starts at **95 %**, stops below **90 %**; Forecasted battery full by **19:00**;
  Solar + grid minimum surplus **2000 W**; Targeted safety margin **15 min**.
- Captions and alt text say "a typical sunny day" (or "a hazy day"), never promise amounts.
- Czech: mode names stay English (`Solar`, `Forecasted`, `Solar + grid`, `Fast (no battery)`, `Targeted`);
  **import / export** untranslated; use the manual's existing terms (*domácí baterie*, *přebytek*).
- Every PR is based on `origin/main`; one PR for the whole plan.

## Review Focus

1. **Czech text longer than English** overflowing the caption or legend → captions wrap at 70 characters; pinned in
   Task 2 (`captions fit in two lines`).
2. **Stale charts after someone edits the model** → `--check` in `npm run build` fails listing the stale files; pinned
   in Task 2 (`check mode reports stale file`).
3. **Non-deterministic output** (float formatting) making `--check` flap → numbers written with fixed decimals; pinned
   in Task 2 (`render is deterministic`).
4. **Inbound links to removed headings** (`MODE_FORECASTED.md#until-full`, `#the-battery-loan`,
   `MODE_TARGETED.md#setting-a-target`, `CHARGE_CONTROL.md#after-a-restart`, `#how-every-mode-waits-and-ends`, from
   README, WEB_UI, HTTP_API, WRITING_A_PLUGIN, the plugin skills) → the anchor check in Task 5, Step 4.
5. **Dark theme illegible** on GitHub's and Starlight's dark backgrounds → headless-Chrome render of both themes,
   shown to the maintainer, in Task 2, Step 7.

---

### Task 1: The model day and the five mode simulations

**Files:**
- Create: `docs/manual/scripts/mode-charts/model.mjs`
- Test: `docs/manual/scripts/mode-charts/model.test.mjs`

**Interfaces:**
- Produces:
  - `modelDay(kind: 'sunny' | 'hazy', from = '05:00', to = '21:00', nextDay = false) -> Step[]`, where
    `Step = { t: number /* minutes from 00:00 of day 1, may exceed 1440 */, pv: number, house: number }` (kW, 15-min steps).
  - `simulate(mode: ModeKey) -> { span: [from: number, to: number], markers: Marker[], rows: Row[] }` where
    `Row = { t, pv, house, battery, carSun, carGrid, export, soc }` (kW; `battery` = charge from the sun; `soc` %),
    `Marker = { t: number, key: 'full-by' | 'plugged-in' | 'departure' }`, `ModeKey` as in Global Constraints.
  - `bookBattery(steps: Step[], socStart: number, deadlineT: number) -> number[]` (kW reserved for the battery per
    step), shared by Forecasted and Targeted.

- [ ] **Step 0: Branch and commit the spec**

```bash
git fetch origin && git switch -c docs/charging-mode-pictures origin/main
git add docs/superpowers/specs/2026-12-22-charging-mode-pictures-design.md docs/superpowers/plans/2026-12-22-charging-mode-pictures.md
git commit -m "Design and plan: a picture for each charging mode"
```
(Both files are untracked in the working tree, so they come along to the new branch.)

- [ ] **Step 1: Write the failing tests** in `model.test.mjs` (`node:test`, `node:assert/strict`), one `test()` each:
  - `energy balance` — for every mode and row: when `pv >= house`,
    `Math.abs(pv - (house + battery + carSun + export)) < 1e-9`; when `pv < house`, `battery`, `carSun` and `export`
    are 0 (the field `house` still holds the house's use); always `carGrid >= 0` and `0 <= soc <= 100`.
  - `solar waits for a full battery` — every row with `carSun > 0` comes after the first row with `soc >= 95`; no
    `carSun` in `(0, 4.1)`; `carGrid` is 0 in every row.
  - `forecasted fills the battery by 19:00` — `soc` at `t = 19*60` is `>= 99.5`; `carSun > 0` at 13:00; `carSun` is 0
    before 09:00; `carGrid` is 0 everywhere; total `carSun` energy is greater than Solar's.
  - `solar-grid on a hazy day` — max `pv - house` `<= 3.1`; in every row with `carSun + carGrid > 0`, that sum is
    `>= 4.1` and `pv - house >= 2`; some row has `carGrid > 0`; no car after the last row with `pv - house >= 2`.
  - `fast at full power` — span is `[16*60, 20*60]`; markers `plugged-in` at 16:30 and `departure` at 18:30; between
    them `carSun + carGrid === 11` and `soc` is constant; outside them the car is 0.
  - `targeted delivers 22 kWh by 06:45` — span `[8*60, 32*60]`; markers `plugged-in` at 12:00 and `departure` at 07:00
    (t = 31*60); the sum of `(carSun + carGrid) * 0.25` up to 06:45 is `22 ± 0.05`; `carGrid > 0` only in rows with
    `pv === 0`; the last row with `carGrid > 0` ends at 06:45; `carSun > 0` in some row between 12:00 and 17:00.

- [ ] **Step 2: Run** `cd docs/manual && node --test scripts/mode-charts/` — expected: FAIL (module not found).

- [ ] **Step 3: Implement `model.mjs`.** Bell-shaped PV (e.g. a raised cosine) scaled so surplus peaks at the Global
  Constraints values. The rules the tests don't fully fix:
  - **Battery** takes sun up to a 5 kW charge rate until 100 %; `soc += kW × 0.25 h × 0.95 / 9 kWh × 100`. With no sun
    it serves the house (`soc` falls by `house × 0.25 / 9 × 100`) except while held (Fast's charge, Targeted's grid
    block), when the house comes from the grid and `soc` stays put. Discharge to the house is not drawn.
  - **Solar:** latch on at `soc >= 95`, off below 90; car takes the surplus if `>= 4.1` (cap 11), battery the rest,
    export what's left.
  - **Forecasted:** surplus below 4.1 goes to the battery; `bookBattery` then reserves the remaining need backwards
    from 19:00, latest steps first; the car gets what's left of a step if `>= 4.1`, otherwise battery/export. No loan
    (not drawn).
  - **Solar + grid:** when `pv - house >= 2`, car = `max(surplus, 4.1)` capped at 11, `carGrid = car - surplus`;
    otherwise battery/export.
  - **Fast:** before 16:30 the battery takes the sun; 16:30–18:30 car at 11 (`carSun = min(surplus, 11)`), hold on.
  - **Targeted:** from 12:00 the car gets the sun left after `bookBattery` (deadline 19:00) when `>= 4.1`; the
    remainder of 22 kWh is bought at 11 kW in the last steps before 06:45 (hold on).
  - All modes simulate from 05:00 on day 1 and crop to their span.

- [ ] **Step 4: Run** `node --test scripts/mode-charts/` — expected: all PASS.

- [ ] **Step 5: Commit** — `git add docs/manual/scripts/mode-charts/ && git commit -m "Mode charts: the model day and the five modes"`

---

### Task 2: The renderer, the strings and the generator

**Files:**
- Create: `docs/manual/scripts/mode-charts/strings.mjs`, `render.mjs`, `docs/manual/scripts/mode-charts.mjs` (CLI)
- Test: `docs/manual/scripts/mode-charts/render.test.mjs`
- Modify: `docs/manual/package.json` (scripts)
- Create (generated): `docs/manual/src/assets/diagrams/mode-<mode>{,-dark}.{en,cs}.svg` (20),
  `docs/images/mode-<mode>{,-dark}.svg` (10)

**Interfaces:**
- Consumes: `simulate(mode)` from Task 1.
- Produces:
  - `strings[lang][key]` in `strings.mjs`, `lang: 'en' | 'cs'`.
  - `render(result, { mode: ModeKey, lang: 'en' | 'cs', theme: 'light' | 'dark' }) -> string` (one SVG document).
  - `outputs() -> { path: string, svg: string }[]` exported from `mode-charts.mjs`; run directly it writes them, with
    `--check` it writes nothing and exits 1 printing each stale or missing path.
  - Later tasks rely on the file names above and on the caption strings (they open each manual page).

- [ ] **Step 1: Write the failing tests** in `render.test.mjs`:
  - `has title and desc` — for each mode × lang, the SVG contains `<title>` and `<desc>` with non-empty text.
  - `caption is shown` — the SVG contains each line of `strings[lang].caption[mode]` as it was wrapped.
  - `captions fit in two lines` — `wrap(caption, 70)` returns at most 2 lines for every mode × lang.
  - `render is deterministic` — `render(simulate(m), o) === render(simulate(m), o)`, and no number in the SVG has more
    than 2 decimals (`/\d\.\d{3,}/` does not match).
  - `dark differs from light` — the two themes' SVGs differ, and neither contains the other's background colour.
  - `check mode reports stale file` — with a temp copy whose one SVG was edited, `node scripts/mode-charts.mjs --check`
    (run on a target root passed by `--root <dir>`) exits 1 and prints that path.

- [ ] **Step 2: Run** `node --test scripts/mode-charts/` — expected: the new tests FAIL.

- [ ] **Step 3: Write `strings.mjs`.** Captions are fixed copy:

| mode | en | cs |
|---|---|---|
| solar | Solar: the home battery first, then the car gets what's left. | Solar: nejdřív domácí baterie, auto dostane, co zbude. |
| forecasted | Forecasted: the car gets the strong midday sun, and the battery is still full by evening. | Forecasted: auto dostane silné polední slunce a baterie je večer přesto plná. |
| solar-grid | Solar + grid: even a weak sun charges the car, with a little from the grid. | Solar + grid: i slabé slunce nabíjí auto, trochu přidá síť. |
| fast | Fast (no battery): full power now, from the sun and the grid; the home battery stays out of it. | Fast (no battery): plný výkon hned, ze slunce a ze sítě; domácí baterie zůstane stranou. |
| targeted | Targeted: 22 kWh by 07:00, from the sun first and the grid only for the rest. | Targeted: 22 kWh do 7:00, nejdřív ze slunce, ze sítě jen zbytek. |

  Legend and markers — en: House, Home battery, Car from the sun, Car from the grid, Export, Home battery level,
  "Battery full by 19:00", Plugged in, Departure, "A typical sunny day" / "A hazy day"; cs: Dům, Domácí baterie,
  Auto ze slunce, Auto ze sítě, Export, Stav domácí baterie, "Baterie plná do 19:00", Zapojeno, Odjezd,
  "Typický slunečný den" / "Zamžený den". `desc` per mode × lang: one or two sentences saying what the chart shows.

- [ ] **Step 4: Implement `render.mjs` and `mode-charts.mjs`.** Stacked areas bottom-up: house (drawn as `min(house, pv)`:
  only the sun's share), home battery, car from the sun, car from the grid, export; the PV curve as an outline. Car hues: one hue, sun lighter, grid darker. A
  0–100 % home-battery-level strip above the chart. Y axis 0–7 kW for solar/forecasted/solar-grid, 0–12 kW for
  fast/targeted. Markers as dashed verticals with labels. Real `<text>`, the #579 font stack, a background rect per
  theme. Coordinates with `toFixed(1)`.

- [ ] **Step 5: Wire scripts** in `package.json`: `"charts": "node scripts/mode-charts.mjs"`,
  `"charts:check": "node --test scripts/mode-charts/ && node scripts/mode-charts.mjs --check"`, and prefix `build`
  with `npm run charts:check && `.

- [ ] **Step 6: Generate and verify** — `npm run charts && npm run charts:check` — expected: 30 files written, then
  the tests pass and the check exits 0.

- [ ] **Step 7: Show the maintainer** — render all 30 with headless Chrome (memory: headless-chrome-for-ui-previews)
  into the scratchpad as PNGs, on a white page and on GitHub's dark background `#0d1117` and Starlight's dark
  background; show them and wait for a yes or changes before Task 3. Changes go back into Steps 3–6.

- [ ] **Step 8: Commit** — `git add docs/manual/scripts docs/manual/package.json docs/manual/src/assets/diagrams/mode-* docs/images/mode-* && git commit -m "Mode charts: renderer, strings and the generated pictures"`

---

### Task 3: The English manual pages — pictures and wording

**Files:** Modify `docs/manual/src/content/docs/en/using/modes/{choosing,solar,forecasted,solar-grid,fast,targeted}.mdx`

**Interfaces:** Consumes the SVG paths and captions of Task 2.

- [ ] **Step 1: Embed.** On each mode page: the caption sentence as the opening bold line, then the chart, exactly
  as `devices/how-it-connects.mdx` does (two `import`s, two `<a><img></a>` with `dark:sl-hidden` / `light:sl-hidden`),
  alt text = the SVG's `desc`. Then **When to choose it**.
- [ ] **Step 2: Choosing page.** The five charts in a grid under **Side by side** (CSS grid via a `<div>` with inline
  style, two columns, one on narrow screens), each linking to its page.
- [ ] **Step 3: Wording.** Apply the spec's rules: ≤ ~25 words a sentence; *surplus*, *home battery level*, *4.1 kW*,
  *battery discharge hold* explained or linked to the glossary on first use; no "SOC" except a field's on-screen
  name. Rewrite the four spots the spec names (Targeted "Sun above that rate…", Forecasted "lend", Fast's low-tariff
  sentence, the Solar + grid table rows).
- [ ] **Step 4: Verify** — `cd docs/manual && npm run build` — expected: build, charts check, link check and skills
  check pass. Then `grep -nE "SOC" src/content/docs/en/using/modes/*.mdx` shows only on-screen field names.
- [ ] **Step 5: Commit** — `git commit -am "Manual: a picture on each mode page, and plainer wording (en)"`

---

### Task 4: The Czech manual pages

**Files:** Modify `docs/manual/src/content/docs/cs/using/modes/{choosing,solar,forecasted,solar-grid,fast,targeted}.mdx`

- [ ] **Step 1:** Mirror Task 3's structure and changes with the `.cs.svg` files and Czech alt text (the cs `desc`),
  written as Czech per Global Constraints.
- [ ] **Step 2: Verify** — `npm run build` passes; `diff <(grep -c '^##' src/content/docs/en/using/modes/*.mdx) <(grep -c '^##' src/content/docs/cs/using/modes/*.mdx | sed 's#/cs/#/en/#')` is empty (same headings count per page).
- [ ] **Step 3: Commit** — `git commit -am "Manual: the mode pictures and wording in Czech"`

---

### Task 5: Solar's own page, and CHARGE_CONTROL.md keeps only the shared rules

**Files:**
- Create: `docs/MODE_SOLAR.md`
- Modify: `docs/CHARGE_CONTROL.md`, `README.md` (mode table line for Solar, doc list line 198)

- [ ] **Step 1: Create `MODE_SOLAR.md`** in the shape of the other mode pages: the "Using Gleanvolt?" banner linking
  the manual's Solar page; the `<picture>` of `images/mode-solar{,-dark}.svg` with the caption as alt; then the
  battery gate moved from CHARGE_CONTROL's "The 6 A floor, and pausing" (95 % / 90 %, the stall rule and its log
  line) and its keys (`BatteryFullSocPercent`, `BatteryReleaseSocPercent`, `BatteryStallDwell`, `BatteryStallWatts`).
- [ ] **Step 2: Trim `CHARGE_CONTROL.md`**: remove the moved paragraph and keys (link `MODE_SOLAR.md` instead); drop
  history (`#192`, `#421`, `#441`, "as it always has", "low tariff only" in the kept-settings list → "price limit");
  keep every other rule and the headings `#how-every-mode-waits-and-ends`, `#after-a-restart`,
  `#when-the-charger-is-unavailable`.
- [ ] **Step 3: README** — Solar row links `docs/MODE_SOLAR.md`; the doc-list line adds `Solar`.
- [ ] **Step 4: Anchor check** — for every `MODE_*.md#x` / `CHARGE_CONTROL.md#x` link in `README.md`, `docs/*.md`
  and `skills/**/*.md`, the target file has a heading whose GitHub slug is `x`:
  ```bash
  grep -rhoE '(MODE_[A-Z_]+|CHARGE_CONTROL)\.md#[a-z0-9-]+' README.md docs/*.md skills | sort -u |
  while IFS='#' read f a; do grep -qiE "^#+ " docs/$f && node -e "const s=require('fs').readFileSync('docs/$f','utf8').split('\n').filter(l=>/^#+ /.test(l)).map(l=>l.replace(/^#+ /,'').toLowerCase().replace(/[^a-z0-9 -]/g,'').replace(/ /g,'-'));process.exit(s.includes('$a')?0:1)" || echo "BROKEN $f#$a"; done
  ```
  Expected: no `BROKEN` lines (rerun after Task 6).
- [ ] **Step 5: Commit** — `git add docs/MODE_SOLAR.md && git commit -am "Docs: Solar gets its own page; charge control keeps the shared rules"`

---

### Task 6: Consolidate the four mode pages

**Files:** Modify `docs/MODE_FORECASTED.md`, `docs/MODE_SOLAR_GRID.md`, `docs/MODE_FAST_NO_BATTERY.md`,
`docs/MODE_TARGETED.md`, `docs/DECISIONS.md`, `docs/WEB_UI.md`

- [ ] **Step 1: Picture** at the top of each, under the banner: `<picture>` with `prefers-color-scheme`, as in the
  README, `images/mode-<mode>{,-dark}.svg`, alt = the caption.
- [ ] **Step 2: Remove history and repeats**, per the spec: PR numbers used as history (`#382`, `#558`, `#561`,
  `#192`), "once / what was **Low tariff only**" (keep one line: the old `lowTariffOnly` / `LowTariffOnly` keys are
  still accepted and mean a limit at the low tariff's price), "as before", and rules that `CHARGE_CONTROL.md`
  already states (waiting/stand-down, completion, restart) → a link to its section.
- [ ] **Step 3: Shorten the essays** — Forecasted's "The shoulders belong to the battery…", Targeted's 6 A-floor
  bridge argument and "Sub-minimum sun is still worth having", Fast's "Why you would want this: the pack": keep the
  rule and at most one sentence of reason. Before cutting, search `docs/DECISIONS.md` for each; append a record for
  any reason not recorded there (what, decided, consequences).
- [ ] **Step 4: Keep-list check** — every config key, default, log line, warning, API path and HA entity name in the
  old page is still in the new one or in `CHARGE_CONTROL.md`:
  ```bash
  for f in MODE_FORECASTED MODE_SOLAR_GRID MODE_FAST_NO_BATTERY MODE_TARGETED CHARGE_CONTROL; do
    git show origin/main:docs/$f.md | grep -oE '`[A-Za-z:_/.]+`' | sort -u > /tmp/claude-1000/s/233653660757/scratchpad/$f.old
    cat docs/$f.md docs/CHARGE_CONTROL.md docs/MODE_SOLAR.md | grep -oE '`[A-Za-z:_/.]+`' | sort -u > /tmp/claude-1000/s/233653660757/scratchpad/$f.new
    comm -23 /tmp/claude-1000/s/233653660757/scratchpad/$f.old /tmp/claude-1000/s/233653660757/scratchpad/$f.new | sed "s/^/$f lost: /"
  done
  ```
  Expected: only names that were history (e.g. `Low tariff only` labels) — justify each remaining line in the log entry.
- [ ] **Step 5: Stale names** — `docs/WEB_UI.md` Targeted row: **Low tariff only** → **Price limit**. Then
  `grep -rn "Low tariff only" docs/*.md README.md` shows only the one compatibility line per page and the log/decisions history.
- [ ] **Step 6: History grep** — `grep -nE "#[0-9]{3}|as before|what was \*\*|once \*\*" docs/MODE_*.md docs/CHARGE_CONTROL.md` — expected: nothing (an issue link a reader needs, e.g. a known bug, may stay; note it).
- [ ] **Step 7:** Rerun Task 5's anchor check — expected: no `BROKEN`.
- [ ] **Step 8: Commit** — `git commit -am "Docs: the mode pages state the current rules once, with a picture each"`

---

### Task 7: Log, final checks, pull request

**Files:** Modify `docs/IMPLEMENTATION_LOG.md` (new entry at the top), `docs/DECISIONS.md` (one record)

- [ ] **Step 1: DECISIONS.md** — record: mode pictures are generated from a model day by
  `docs/manual/scripts/mode-charts.mjs` (not drawn, not real data); `npm run build` fails on stale charts; Solar has
  its own reference page.
- [ ] **Step 2: IMPLEMENTATION_LOG.md** — entry with the generator design, the model-day figures, the consolidation
  rules, anything the keep-list check flagged, and the files changed.
- [ ] **Step 3: Final checks** — `cd docs/manual && npm ci && npm run build` passes; the anchor check passes; view
  `docs/MODE_SOLAR.md` and one other mode page rendered on GitHub after pushing (light and dark).
- [ ] **Step 4: Commit and PR** — check no PR exists for the branch (`gh pr list --head docs/charging-mode-pictures`),
  push, `gh pr create -t "Docs: a picture for each charging mode, plainer wording, consolidated mode pages" -b "<body from the log entry, ending with the attribution line>"`. Verify with `gh pr view`.
