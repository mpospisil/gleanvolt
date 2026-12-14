# Grid price plugin skill, tried on Spain's PVPC: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Publish the `gleanvolt-grid-price-plugin` agent skill, with the documentation it relies on, and then run
the trial in which a fresh session builds the PVPC plugin from it.

**Architecture:** Documentation only in this repository: a new skill folder under `skills/`, the "whole energy price,
distribution 0" pattern added to the provider contract docs and the manual, and the skill listed where people find
skills. The PVPC plugin isn't built in this plan. The fresh trial session builds it in gleanvolt-feeds by following
the skill. This plan prepares that trial and takes in its findings.

**Tech Stack:** Markdown (the skill, `docs/`), Astro Starlight MDX (the manual, English and Czech), the manual's
`check-skills.mjs` lint, `gh`.

**Spec:** [docs/superpowers/specs/2026-12-14-grid-price-plugin-skill-design.md](../specs/2026-12-14-grid-price-plugin-skill-design.md)
Tracking issue: #572, milestone Release v1.6.0.

## Global Constraints

- No change to Gleanvolt's code or to the plugin SDK. Every task here is documentation or the trial setup.
- Skill house style ([skills/README.md](../../../skills/README.md)): one folder, `SKILL.md` at its root with a body of
  at most 500 lines, plain Markdown in `references/`, no scripts, no hidden files, no symlinks.
- Frontmatter: `name: gleanvolt-grid-price-plugin`, `metadata.version: "1.0.0"`, `metadata.gleanvolt-min: "1.5"`,
  `metadata.homepage`, `metadata.manual`, as in `gleanvolt-inverter-plugin`.
- Manual links in the skill go to `https://mpospisil.github.io/gleanvolt/latest/en/...`, and each must exist in the
  built manual. `check-skills.mjs` checks this.
- The agent never types or asks for a password, API key or token. It never pipes a downloaded script into a shell. It
  says what it will run before any `sudo`.
- Every manual change goes into both `en/` and `cs/`. In Czech, import and export stay "import" and "export".
- Base the PR on `main`; no stacked PRs. Before pushing, check the PR's state: a merged PR's branch would be recreated
  by a push.
- The PVPC plugin's PR on gleanvolt-feeds stays open and unmerged. No release, tag or image without the maintainer's
  explicit yes.
- A local Gleanvolt started for the trial gets no Solcast key.

## Review Focus

These five things would trip a contributor following the skill. No test covers them, so `SKILL.md` must say each one
in words. Task 3 checks each with a `grep`:

1. **The contributor's own Gleanvolt already has a grid price provider** (for example Spotovky on the Pi). A second
   one is turned away, and the currency may not match. The skill says to test against a separate, local Gleanvolt in
   the market's currency and time zone, never against the production one.
2. **Prices published per MWh.** A factor of 1000 is the most likely bug. The skill names it in step 6.
3. **Clock-change days.** These are 23- and 25-hour days, and Spain's 2.0TD periods are in local time. The skill
   requires fixtures for them in step 7.
4. **An export price known only after the fact.** The skill stops and asks, and doesn't invent an estimate.
5. **Distribution counted twice.** The skill makes the plugin's README state the import pattern and the owner's
   distribution setting (0 for the whole-price pattern).

---

### Task 1: Confirm that ESIOS publishes 1739 ahead of time

The design's one open risk. Nothing else starts until this is settled.

**Files:** none (the outcome goes into a comment on #572).

- [ ] **Step 1: Look for tomorrow's 1739 in public sources.** After 20:30 Madrid time, check whether public pages that
  show indicator 1739 already list tomorrow's hours, for example pvpc.info's indicator page, selectra.es's
  "precio excedentes PVPC" page, and ESIOS's own public chart for indicator 1739. Also read the methodology note on the
  indicator: does it include deviation costs that are known only after delivery?
  Expected: either tomorrow's 24 hours appear on the evening before, or the sources show the price appears only later.
- [ ] **Step 2: Record the outcome on #572.**
  ```bash
  gh issue comment 572 -b "1739 publication: <ahead, at about HH:MM Madrid | only after the fact>. Sources: <links>."
  ```
- [ ] **Step 3: If it's only after the fact, stop.** Tell the maintainer: the export side of the PVPC plugin needs a
  new decision before Task 6. Tasks 2–5 (the skill and the docs) can still go ahead.

### Task 2: The "whole energy price, distribution 0" pattern in the docs

**Files:**
- Modify: `docs/PROVIDERS.md`, the grid price kind, the bullet "Import final is before distribution" (around line 634)
- Modify: `docs/CONFIGURATION.md`, the "Import — Fixed … Spot" bullet (around line 301)
- Modify: `docs/manual/src/content/docs/en/setting-up/export-price.mdx`, the "Import price" section, and its `cs/` twin
- Modify: `docs/DECISIONS.md`, a new entry at the top

- [ ] **Step 1: PROVIDERS.md.** Keep the bullet's first pattern. Add the second pattern: where the market publishes the
  price with the network tolls and charges already in it (Spain's PVPC), the plugin sends that whole energy price as
  import final, still without taxes, and says in its README that the owner sets distribution to 0 for both low and
  high. Every plugin's README states which pattern it uses.
- [ ] **Step 2: CONFIGURATION.md.** Add one sentence to the Spot import bullet: a plugin whose price already includes
  distribution says so on its page, and its distribution is entered as 0.
- [ ] **Step 3: Manual, English.** After "Gleanvolt adds them to the plugin's price.", add:
  "Some plugins send a price that already includes them; Spain's PVPC is one. The plugin's page says so: then enter 0
  in both boxes."
- [ ] **Step 4: Manual, Czech.** The same sentence in `cs/setting-up/export-price.mdx`, in plain Czech.
- [ ] **Step 5: DECISIONS.md entry**, dated 2026-12-14, titled
  "Grid price plugins may send the whole energy price, with distribution set to 0". It has three parts:
  - **Found:** PVPC is published with tolls and charges in it (ESIOS archive 70, `TEUPCB`), and 2.0TD has three
    periods, while Gleanvolt's tariff has two.
  - **Decided:** the second pattern from Step 1, with no code change. Distribution 0 is valid
    (`TariffRules.CheckPrices` rejects only negative prices).
  - **Consequences:** the plugin's README carries the owner's setting; the low/high windows only label the display.
- [ ] **Step 6: Build the manual.** Run `cd docs/manual && npm run build`. Expected: the build passes, with
  `check-links` and `check-skills` reporting no problems.
- [ ] **Step 7: Run the screenshot check.** Run `cd docs/manual && npm run screenshots:check`. Expected: no stale
  screenshots. If the Prices page's fingerprint changed, regenerate it with `npm run screenshots` and commit the image.
- [ ] **Step 8: Commit.**
  ```bash
  git add docs/PROVIDERS.md docs/CONFIGURATION.md docs/DECISIONS.md docs/manual/src/content/docs/en/setting-up/export-price.mdx docs/manual/src/content/docs/cs/setting-up/export-price.mdx
  git commit -m "Docs: a grid price plugin may send the whole energy price, with distribution 0 (#572)"
  ```

### Task 3: The skill

**Files:**
- Create: `skills/gleanvolt-grid-price-plugin/SKILL.md`
- Create: `skills/gleanvolt-grid-price-plugin/references/price-source.md`

**Interfaces:**
- Consumes: the manual's `setting-up/export-price/` page (Task 2), linked as
  `https://mpospisil.github.io/gleanvolt/latest/en/setting-up/export-price/`; `setting-up/plugins/`;
  `using/grid-export/`; `devices/add-your-own/`; `installation/docker/`.
- Produces: the folder that Task 4 lists and that Task 6 copies into the trial.

- [ ] **Step 1: Write the worksheet `references/price-source.md`.** It has one table to fill in, with a "source / how
  checked" column for each row:
  - the publisher and its URL;
  - whether it needs a token or key, and how the owner gets one;
  - its terms of reuse and the attribution it requires;
  - its slot length;
  - the time zone of its days;
  - its units and currency (per MWh or per kWh);
  - its zones or regions;
  - when tomorrow's import price is published;
  - when the export price is published (ahead, or only after the fact);
  - whether the price includes taxes;
  - whether the price includes distribution, tolls or charges (this decides the import pattern);
  - whether the export price can be negative, and any monthly cap or netting;
  - its rate limits;
  - how far back it serves history.

  Below the table, a filled-in row for Spotovky as the example.
- [ ] **Step 2: Write `SKILL.md`.** Mirror `skills/gleanvolt-inverter-plugin/SKILL.md`: the same frontmatter shape,
  the intro, a "The user gives | When" table, the Rules, the numbered steps each starting with "*Goal:*", and "When to
  stop and ask". The steps are the design's nine, in its order:
  1. Is it covered already, or nearly?
  2. Understand the owner's contract.
  3. Find the price source.
  4. Set up this computer.
  5. Start from Spotovky.
  6. Check against the official publication.
  7. Record the hard days.
  8. Bring it up to the repo's standard.
  9. Open the pull request.

  Each step carries the content the design gives it. The `description` frontmatter names the triggers: grid prices,
  spot prices, a dynamic tariff, an export price, a country or supplier Gleanvolt doesn't cover. It says the skill ends
  in a PR on `mpospisil/gleanvolt-feeds`.

  The Rules must include:
  - no invented price: an unpublished slot is sent with no price;
  - the export price's sign is kept;
  - the token is typed on the plugin's page, never into the chat;
  - testing is against a separate local Gleanvolt, never the owner's running one (Review Focus 1);
  - the order is fixed.

  Step 6 gives the Docker command for that local Gleanvolt:
  - the `ghcr.io/mpospisil/gleanvolt` image, `releases/latest` tag looked up when the skill runs;
  - its own port and volume;
  - `Tariff__Currency` set to the market's currency, and the site time zone set to the market's zone;
  - no Solcast key.

  Look up the exact setting names in `docs/CONFIGURATION.md`.
- [ ] **Step 3: Lint it.** Run `cd docs/manual && npm run build`. Expected: `check-skills` passes for all four skills,
  with a body of 500 lines or fewer and every manual link resolving.
- [ ] **Step 4: Check the Review Focus wording.** Run:
  ```bash
  cd skills/gleanvolt-grid-price-plugin
  grep -n -i "separate\|local Gleanvolt" SKILL.md      # Review Focus 1
  grep -n -i "MWh" SKILL.md                            # Review Focus 2
  grep -n -i "clock\|23-hour\|25-hour" SKILL.md        # Review Focus 3
  grep -n -i "after the fact" SKILL.md                 # Review Focus 4
  grep -n -i "distribution to 0\|distribution 0" SKILL.md   # Review Focus 5
  ```
  Expected: each `grep` finds at least one line, and that line says the rule, not just the word.
- [ ] **Step 5: Commit.**
  ```bash
  git add skills/gleanvolt-grid-price-plugin
  git commit -m "Skill: gleanvolt-grid-price-plugin (#572)"
  ```

### Task 4: List the skill where people find skills

**Files:**
- Modify: `skills/README.md`: "Three" becomes "Four" in the intro; a table row; the `cp -r` line; the line on
  plugin skills ("inverters today")
- Modify: `docs/manual/src/content/docs/en/devices/add-your-own.mdx` (lines 28–30) and its `cs/` twin (the matching
  paragraph)

- [ ] **Step 1: skills/README.md.** Add a row for `gleanvolt-grid-price-plugin`: it writes a grid price plugin for a
  market Gleanvolt has no prices for, checks the prices against the official publication, and opens a pull request on
  gleanvolt-feeds. Also add it to the `cp -r` example, and update the sentence about which plugin skills exist
  (inverters and grid prices).
- [ ] **Step 2: Manual, English.** In add-your-own.mdx: "Today there are skills for **inverters**
  (`gleanvolt-inverter-plugin`, as now) and **grid prices**
  ([gleanvolt-grid-price-plugin](https://github.com/mpospisil/gleanvolt/blob/main/skills/gleanvolt-grid-price-plugin/SKILL.md))."
  Keep the sentence about chargers and cars.
- [ ] **Step 3: Manual, Czech.** The same in `cs/devices/add-your-own.mdx`, for example "dovednosti pro **střídače** (…)
  a **ceny z sítě** (…)".
- [ ] **Step 4: Build and run the screenshot check.** Run `cd docs/manual && npm run build && npm run screenshots:check`.
  Expected: both pass. If a fingerprint changed, regenerate it and commit it.
- [ ] **Step 5: Commit.**
  ```bash
  git add skills/README.md docs/manual/src/content/docs/en/devices/add-your-own.mdx docs/manual/src/content/docs/cs/devices/add-your-own.mdx
  git commit -m "Skills README and manual: list gleanvolt-grid-price-plugin (#572)"
  ```

### Task 5: Implementation log and the pull request

**Files:**
- Modify: `docs/IMPLEMENTATION_LOG.md` (a new entry at the top)

- [ ] **Step 1: Write the log entry.** Dated 2026-12-14, titled "The grid price plugin skill, and the whole-price
  pattern". It covers:
  - why: Spain's PVPC, a release before spring, and the skill's trial;
  - what was found: REData has no token; the ESIOS token is needed for 1739; 1739 can be negative; there are five PVPC
    zones; and the outcome of Task 1;
  - the docs pattern;
  - the files changed.
- [ ] **Step 2: Commit and check the branch.**
  ```bash
  git add docs/IMPLEMENTATION_LOG.md && git commit -m "Implementation log: the grid price plugin skill (#572)"
  gh pr list --head docs/grid-price-plugin-skill-design --state all
  ```
  Expected: no PR, or only an open one. If a merged one is listed, rebase onto `origin/main` under a new branch name.
- [ ] **Step 3: Push and open the PR against `main`.** The body is written from the log entry. It explains:
  - the two import patterns, and why PVPC needs no code change;
  - the skill's steps and its stop rules;
  - that the PVPC plugin comes from the trial, in gleanvolt-feeds, unmerged.

  It ends "Part of #572" (not "Closes": the trial is still to come), followed by the Claude Code attribution line.
  ```bash
  git push -u origin docs/grid-price-plugin-skill-design
  gh pr create --base main -t "Skill: write a grid price plugin; the whole-price pattern in the docs" -b "<body>"
  ```
  Expected: CI is green. The maintainer merges.

### Task 6: Set up the trial

Starts after the PR from Task 5 is merged, and after Task 1 cleared the export side (or the maintainer decided it).

**Files:**
- Create: `~/pvpc-skill-trial/` (outside the repo), with `.claude/skills/gleanvolt-grid-price-plugin/` and `trial-log.md`

- [ ] **Step 1: Unpack the skill from main.**
  ```bash
  mkdir -p ~/pvpc-skill-trial/.claude/skills && cd ~/pvpc-skill-trial
  curl -fsSL https://github.com/mpospisil/gleanvolt/archive/refs/heads/main.tar.gz \
    | tar -xz --strip-components=2 -C .claude/skills gleanvolt-main/skills/gleanvolt-grid-price-plugin
  ls .claude/skills/gleanvolt-grid-price-plugin
  ```
  Expected: `SKILL.md` and `references/` are there. No CLAUDE.md or project memory is in this folder.
- [ ] **Step 2: Write `trial-log.md`.** Give it three headings: "Where the session got stuck", "What it did wrong",
  "What it asked that the skill should have said". Each entry gives the skill step and a short quote.
- [ ] **Step 3: Brief the maintainer.**
  - Get an ESIOS token from `consultasios@ree.es`. Without it, the trial checks import only.
  - Start `claude` in `~/pvpc-skill-trial` and say: "Gleanvolt has no prices for Spain; I'm on PVPC, Península."
  - Play the owner. Type the token only on the plugin's page.
  - The session works on a branch of gleanvolt-feeds, not a fork, and must not touch the Pi.

### Task 7: Fix the skill from the trial

**Files:**
- Modify: `skills/gleanvolt-grid-price-plugin/SKILL.md` and `references/price-source.md`
- Modify: `docs/IMPLEMENTATION_LOG.md`

- [ ] **Step 1: One fix per trial-log entry.** For each entry, change the step it names so that a fresh session
  wouldn't hit it again. Raise `metadata.version` to `1.0.1` (or `1.1.0` if a step was added).
- [ ] **Step 2: Lint.** Run `cd docs/manual && npm run build`. Expected: `check-skills` passes.
- [ ] **Step 3: Log, branch from `origin/main`, and open the PR.** The PR body lists each trial finding and its fix,
  and links the PVPC plugin's PR on gleanvolt-feeds. Then comment on #572 with the state:
  - the skill is fixed;
  - the plugin PR stays open and unmerged;
  - the release waits for the maintainer's yes.
