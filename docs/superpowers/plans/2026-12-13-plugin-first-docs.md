# Plugin-first documentation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the documentation lead with the plugin architecture — anybody can connect their device — and lead
each reader (builder first, owner second) to the right page.

**Architecture:** The manual explains (three new pages under *Devices and plugins*); each plugin repository's README
lists its plugins; each plugin folder's README is the one setup page for its device. Gleanvolt's README, reference
pages and wiki point at those instead of repeating them.

**Tech Stack:** Markdown, Astro Starlight manual (`docs/manual`, en + cs), xUnit (`DocIncludeTests`), git/gh, the
GitHub wiki clone at `/home/martin/git/solax-controller.wiki`.

**Spec:** `docs/superpowers/specs/2026-12-13-plugin-first-docs-design.md`

## Global Constraints

- Plain, short sentences. No rationale essays. "Anybody" = someone who can write a simple .NET application, or who uses Claude Code (or a similar agent) with our skills.
- Builders are told to **hand a plugin in as a pull request to our plugin repo first**; their own repository is the second option, listed after an issue.
- No brand is first "because it is SolaX": brand lists are alphabetical.
- GoodWe is **not** listed anywhere (not on `gleanvolt-inverters` `main`, not released).
- No mention of commercial plans, editions or licences beyond what already stands.
- Manual pages exist in `en` **and** `cs`; in Czech, mode names and import/export stay English.
- Manual links from outside the manual use `https://mpospisil.github.io/gleanvolt/latest/<lang>/<path>/`.
- New manual slugs: `devices/how-it-connects`, `devices/find-your-device`, `devices/add-your-own`.
- One PR per repository, each branched from that repo's `origin/main` (never from the current local branch; never stacked). Plugin repos first, Gleanvolt after.
- Gleanvolt PR: entry at the top of `docs/IMPLEMENTATION_LOG.md` and a record in `docs/DECISIONS.md` first; PR body ends with the Claude Code attribution line.
- No release, no tag. The wiki change waits for the next Gleanvolt release.

## Review Focus

- **A link into moved content** (e.g. `SUPPORTED_INVERTERS.md#huawei-sun2000` from another page or repo) — must still land somewhere useful; Task 6 greps every inbound link.
- **Setup steps lost in the move** — every brand section removed from Gleanvolt's docs must have its substance in that plugin folder's `Before you start`; Tasks 1–4 diff the old text against the folder README.
- **Czech page missing or stale** — `npm run build` (check-links, check-skills) fails if a `cs` page is missing; Task 5 runs it.
- **Skills still saying "a row per supported brand"** — the preparing-devices table stays (spec), so the skills stay true; Task 5 verifies with check-skills.
- **A plugin repo README linking the not-yet-published manual page** — accepted by the spec (`/latest/` appears at the next release); no test, noted in each PR body.

---

### Task 1: gleanvolt-inverters README

**Files:**
- Modify: `/home/martin/git/gleanvolt-inverters/README.md`
- Modify: `/home/martin/git/gleanvolt-inverters/solax-inverter/README.md`, `huawei-inverter/README.md` (section `## Before you start`)

- [ ] **Step 1: Branch from main.** `cd /home/martin/git/gleanvolt-inverters && git fetch && git switch -c docs/plugin-first origin/main` (the clone is on `readme-skill-pointer`, which carries the unmerged GoodWe plugin; don't build on it). Expected: `goodwe-inverter/` absent.
- [ ] **Step 2: Move setup content.** Compare Gleanvolt's `docs/SUPPORTED_INVERTERS.md` (SolaX, Huawei, Tigo, Qcells, Dražice, the three SolaX read limits), `docs/SUPPORTED_PV_SYSTEMS.md` (*What Gleanvolt needs from the hardware*, inverter parts), `docs/HUAWEI_SETUP.md` and the manual's `installation/preparing-devices.mdx` brand sections with each folder README. Add what's missing under `## Models` / `## Before you start` (rebadged Tigo/Qcells/Dražice go in solax-inverter's `## Models`, with their tier).
- [ ] **Step 3: Restructure the top README** in this order: title; one plain paragraph (what an inverter plugin does for Gleanvolt); `## The plugins` (existing table, rows alphabetical, no GoodWe, each linking its folder README "— its setup"); `## Plugins by other authors` (empty table `| Plugin | Inverters | Repository |` with "None yet. Open an issue here to be listed."); `## Your inverter isn't here?` (3 lines: the `gleanvolt-inverter-plugin` skill, the manual's [Add your own device](https://mpospisil.github.io/gleanvolt/latest/en/devices/add-your-own/), "open a pull request here"). Then the existing sections unchanged, with *Your own inverter, in your own repository* kept.
- [ ] **Step 4: Verify links.** Run `for l in $(grep -oP '\]\(\K[^)#]+(?=[)#])' README.md */README.md | grep -v '^http' ); do [ -e "$l" ] || echo MISSING $l; done` from the repo root (paths relative to each file — run per file if needed). Expected: no `MISSING`. `grep -i goodwe README.md` → nothing.
- [ ] **Step 5: Commit, push, PR.** `git commit -am "README: plugins first — the list, other authors, and adding your own inverter"`, `git push -u origin docs/plugin-first`, `gh pr create` with body: what moved from Gleanvolt's docs and why; the manual link appears at Gleanvolt's next release.

### Task 2: gleanvolt-chargers README

Same as Task 1, in `/home/martin/git/gleanvolt-chargers` (branch from `origin/main`; local main is behind), folders `goe`, `huawei`, `shelly`, `solax`.
- Sources to fold into `## Before you start`: `docs/SUPPORTED_CHARGERS.md`, `docs/SUPPORTED_PV_SYSTEMS.md` (charger parts), `docs/CHARGER_SETUP.md` (what is generic stays in the manual's `setting-up/charger`), the preparing-devices charger rows/sections (SolaX "unlink Green/ECO" note into `solax`).
- Heading: `## Your charger isn't here?` — no skill yet: "write it in .NET from the nearest plugin; a skill is coming" + Add your own device + PR here.
- Other-authors table columns: `| Plugin | Chargers | Repository |`.

### Task 3: gleanvolt-cars README

Same as Task 1, in `/home/martin/git/gleanvolt-cars` (branch from `origin/main`), folders `skoda`, `volkswagen`, `vwgroup`.
- Sources: `docs/SUPPORTED_EVS.md` Part 2 (Routes A–D, "Why only VW Group"), moved into the matching folder README's `## What it does` / `## Before you start`; Route D goes into `## Your car isn't here?` with the `sample` folder as the template.
- Paragraph also says: without a car plugin Gleanvolt still charges (targets in kWh) — already there, keep it near the top.

### Task 4: gleanvolt-feeds README

Same as Task 1, in `/home/martin/git/gleanvolt-feeds` (branch from `origin/main`; clone is on `spotovky-readme-released`), folders `openweather`, `spotovky`.
- No content moves in (nothing feed-specific is duplicated in Gleanvolt's docs). Only the top README restructure; `## Your data source isn't here?` points at `solar-sample` and `tariff-sample`.

### Task 5: Manual — the Devices and plugins section, and the pages that point to it

**Files:**
- Create: `docs/manual/src/content/docs/{en,cs}/devices/how-it-connects.mdx`, `find-your-device.mdx`, `add-your-own.mdx`
- Modify: `docs/manual/astro.config.mjs` (sidebar group after Welcome: `label: 'Devices and plugins'`, `translations: { cs: 'Zařízení a pluginy' }`, the three slugs in that order)
- Modify (en + cs): `index.mdx`, `installation/preparing-devices.mdx`, `setting-up/inverter.mdx`, `setting-up/charger.mdx`, `setting-up/car.mdx`, `setting-up/plugins.mdx`, `glossary.mdx`

**Interfaces:** Produces the three slugs above; Tasks 6, 7, 8 link them.

- [ ] **Step 1: how-it-connects** (≈ 30 lines): Gleanvolt plans, a plugin per device talks to it; the kinds (inverter, charger, car, grid prices, weather, tariff, solar forecast), one line each; a plugin is released on its own, so a device fix doesn't wait for Gleanvolt; anybody can write one → Add your own device; mechanics → Plugins (`../../setting-up/plugins/`).
- [ ] **Step 2: find-your-device**: one table `| Your device | What its plugin does | Where the plugins are listed |`, rows Inverter, Charger, Car (optional), Grid prices, Weather — linking `https://github.com/mpospisil/gleanvolt-{inverters,chargers,cars,feeds}#the-plugins`. No brand names. Then "Each plugin's page there says what to turn on in the device and how to start the plugin." Then "Not listed? → Add your own device (`../add-your-own/`)."
- [ ] **Step 3: add-your-own**: sections `## Who this is for`, `## With an AI agent` (copy the skill folder per `skills/README.md`, link it on GitHub; ask "write a Gleanvolt plugin for my inverter"; what you'll be asked: the device, its address, readings from the maker's app, a yes before each first write; "today for inverters, more kinds are coming"), `## In .NET` (SDK on nuget.org under MIT; the Hosting README of the kind; copy the nearest plugin or `sample`/`solar-sample`/`tariff-sample`; [the contract](https://github.com/mpospisil/gleanvolt/blob/main/docs/PROVIDERS.md)), `## Hand it in` (PR to the kind's repo, the maintainer reviews and releases; or your own repo under any licence + an issue to be listed), `:::caution` safety paragraph (dry run, compare with the maker's app, watch the first writes).
- [ ] **Step 4: Edit existing pages.** `index`: opening says Gleanvolt plans and plugins connect; *What you need* → "an inverter and a charger with a plugin — see Find your device (`devices/find-your-device/`)", brand lists removed (keep "any car with a Type 2 socket"); *Where to start* gains step 0 "Is my device supported?". `preparing-devices`: keep general text and the table, rows alphabetical, each device cell linking its plugin folder README; delete the brand sections (now in folder READMEs, Tasks 1–2). `inverter`/`charger`/`car`: *Which plugin* → link Find your device + one line, keep the rest. `plugins`: add a line linking Add your own device. `glossary`: add **Plugin** if missing.
- [ ] **Step 5: Czech.** Same pages in `cs/`, same structure.
- [ ] **Step 6: Build.** `cd docs/manual && npm run build`. Expected: build OK, check-links and check-skills print no errors.
- [ ] **Step 7: Screenshots.** `npm run screenshots:check`. Expected: unchanged (no UI change).
- [ ] **Step 8: Commit.** `git add docs/manual && git commit -m "Manual: Devices and plugins — how it connects, find your device, add your own"`.

### Task 6: README, reference pages and the include machinery

**Files:**
- Modify: `README.md`
- Modify: `docs/SUPPORTED_INVERTERS.md`, `docs/SUPPORTED_CHARGERS.md`, `docs/SUPPORTED_PV_SYSTEMS.md`, `docs/HUAWEI_SETUP.md`, `docs/CHARGER_SETUP.md`, `docs/SUPPORTED_EVS.md`
- Modify: every inbound link (`docs/CHARGE_CONTROL.md`, `docs/TROUBLESHOOTING.md`, `docs/BATTERY_HOLD.md`, `docs/CONFIGURATION.md`, others the grep finds)
- Delete: `tests/Gleanvolt.Hosting.Tests/DocIncludeTests.cs`, `scripts/sync-doc-includes.sh` (README and SUPPORTED_PV_SYSTEMS were the only pages with includes; none remain)
- Modify: `skills/README.md`

- [ ] **Step 1: README.** Opening paragraph rewritten around plugins (same length; keep "no cloud, local"). New `## Add your own device` after *What it does*: 3–5 lines, both doors, "hand it in by pull request", link the manual page. *Supported hardware* → `## Devices with a plugin today`, moved after *Get started*: one line per kind linking its plugin repo, brands named alphabetically in passing, the Verified/Expected sentence per plugin, keep Home battery/Car/Host bullets. Documentation table: the reference rows point to the shrunk pages' new purpose.
- [ ] **Step 2: Shrink reference pages** to a title, two or three lines and links (plugin repo, manual Find your device). `SUPPORTED_EVS.md` keeps Part 1; Part 2 becomes a pointer to gleanvolt-cars. Only after Tasks 1–3's PRs hold the content.
- [ ] **Step 3: Fix inbound links.** `grep -rn 'SUPPORTED_\|HUAWEI_SETUP\|CHARGER_SETUP' --include=*.md --include=*.mdx --include=*.cs --include=*.razor --include=*.resx . ../gleanvolt-*/ | grep -v node_modules | grep -v 'IMPLEMENTATION_LOG\|DECISIONS\|superpowers'` — every anchor into removed sections is retargeted. Expected afterwards: only links to the pages themselves, no `#` anchors into removed headings.
- [ ] **Step 4: Remove the include test and script**, and the sentence about them in `SUPPORTED_PV_SYSTEMS.md`.
- [ ] **Step 5: skills/README.md**: one line under the table — builder skills write a plugin and hand it in; link the manual's Add your own device.
- [ ] **Step 6: Test.** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release`. Expected: all pass. `cd docs/manual && npm run build` again (skills links). Expected: no errors.
- [ ] **Step 7: Commit.** `git commit -am "README and reference pages: plugins first; device setup lives in the plugin repos"`.

### Task 7: Notes and the Gleanvolt PR

- [ ] **Step 1:** Check Tasks 1–4's PRs are merged (`gh pr view <n> -R mpospisil/gleanvolt-<kind> --json state`); if not, stop and tell the user (Task 6's links point at their content).
- [ ] **Step 2:** `docs/DECISIONS.md`: record — device setup is written once, in the plugin folder README; Gleanvolt's manual explains and links, plugin repo READMEs list; consequence: device lists English only, the doc include machinery is gone.
- [ ] **Step 3:** `docs/IMPLEMENTATION_LOG.md`: entry at the top (files changed, what moved where, why the include test went).
- [ ] **Step 4:** Rebase the branch on `origin/main` (this branch already carries the spec and the plan), push, `gh pr create` with a body built from the log entry, ending with the attribution line.

### Task 8: Wiki (after the next Gleanvolt release — not before)

**Files:** `/home/martin/git/solax-controller.wiki/Home.md`, `_Sidebar.md`, `Get-Started.md`; create `Add-Your-Own-Device.md`.

- [ ] **Step 1:** Confirm a release after Task 7's merge exists and `https://mpospisil.github.io/gleanvolt/latest/en/devices/add-your-own/` answers 200 (`curl -sI`).
- [ ] **Step 2:** Home: plugin message first; two table rows "Is my device supported?" → Find your device, "Add your own device" → wiki page. Sidebar and Get started: the same two links (Get started gets step 0). `Add-Your-Own-Device.md`: 5–8 lines pointing to the manual page and the four plugin repos, no content of its own.
- [ ] **Step 3:** `git commit -am "Plugins first: find your device, add your own" && git push origin master`.
