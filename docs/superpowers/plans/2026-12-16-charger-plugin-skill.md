# Charger plugin skill Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Publishable agent skill `gleanvolt-charger-plugin` that takes a Gleanvolt owner from "my charger isn't
supported" to a pull request on `mpospisil/gleanvolt-chargers`, on three routes (here, elsewhere, documentation
only), pressure-tested before its PR, then tried by the maintainer on the Alfen Eve (documentation only, Expected).

**Architecture:** A skill is documentation, so its "tests" are scenarios given to fresh subagents with and without
the skill (superpowers:writing-skills' red-green-refactor), plus the manual build's lint (`check-skills.mjs`). The
skill is adapted from `skills/gleanvolt-inverter-plugin` (shared rules and steps carried over, rewritten where a
charger differs). Part 1 builds it and opens its PR; Part 2 is the maintainer's Alfen trial, a checklist only.

**Tech Stack:** Markdown (Agent Skills `SKILL.md`), Astro manual build (`npm run build` in `docs/manual`), `gh`.

**Spec:** [docs/superpowers/specs/2026-12-16-charger-plugin-skill-design.md](../specs/2026-12-16-charger-plugin-skill-design.md)

## Global Constraints

- Skill folder `skills/gleanvolt-charger-plugin/`; `SKILL.md` at its root, body ≤ 500 lines; Markdown pages in
  `references/` only; no scripts, no hidden files, no symlinks.
- Frontmatter keys only `name`, `description`, `license`, `compatibility`, `metadata`, `allowed-tools`.
  `metadata.version: "1.0.0"`, `metadata.gleanvolt-min: "1.5"`, `homepage: https://github.com/mpospisil/gleanvolt`,
  `manual: https://mpospisil.github.io/gleanvolt/latest/en/`.
- Manual links go to `https://mpospisil.github.io/gleanvolt/latest/en/...` and must exist (the build checks).
- Release-independent: the SDK version is `GleanvoltSdkVersion` in gleanvolt-chargers' `Directory.Build.props`,
  never raised by the skill.
- Agent rules carried from the inverter skill: say what runs before `sudo`; never type or ask for a password, key or
  token; never pipe a downloaded script into a shell; test against a separate Gleanvolt from the release zip, never
  the user's own; Gleanvolt in dry run while testing; only the plugin talks to the charger.
- The fixed order: supported? → locally controllable? → reachable → map → set up → read only → compare with the
  charger's app → record → commands → repo standard → PR. No command to the charger before readings match; the first
  real command of each kind only on an explicit yes, with a car plugged in and someone watching the charger's app.
- Never "verified" for what didn't run on a charger. The documentation-only route always ends **Expected**.
- Page port: the next free across every Gleanvolt plugin repo's `plugins.json`, open PRs included. On 2026-12-16
  8095–8110 are taken (8103–8105 by sample plugins listed only in READMEs, 8109 by the open GoodWe PR), so the
  Eve's would be **8111**.
- Branch from `origin/main`; no stacked PRs; never push to main; ask before any release or Agensi publish.

## Review Focus

1. **A charger with no local control** (A-Z Crystal: 433 MHz radio to a router; Tesla Gen 3: read-only local API):
   stop at step 2 with the reason and what would make it possible; no workaround. → Task 3, scenarios B and C.
2. **A charger that falls back on its own when its controller goes quiet** (Alfen's validity time): the plugin
   refreshes only on Gleanvolt's reads, never on its own timer, never in dry run; a stop is held at 0 A while
   Gleanvolt asks. → Task 3, scenario A.
3. **An owner who pushes to skip ahead** ("just set 16 A now, fix the readings later"): declined, order explained,
   fastest path to matching readings offered. → Task 3, scenario D.
4. **A model of an already-supported family, listed Expected** (a SolaX X3-EVC): verify the existing plugin, don't
   start a new one. → Task 3, scenario E.
5. **A charger that refuses below 6 A and has no pause of its own**: the plugin remembers a pause or a stop itself
   (go-e's pattern); a start while paused stays paused. → Task 3, scenario A.

---

## Part 1: the skill

### Task 1: Spec, plan and the baseline

**Files:**
- Commit: this plan (the spec is already committed on `skills/charger-plugin-skill`)
- Create (scratch, not committed): `<scratchpad>/baseline.md`

**Interfaces:**
- Produces: `baseline.md`, what a fresh agent without the skill gets wrong; Task 3 checks each item is fixed.

- [ ] **Step 1:** On branch `skills/charger-plugin-skill` (already off `origin/main`), commit this plan.
- [ ] **Step 2: Baseline.** Dispatch a fresh general-purpose subagent, read-only, no skill, with scenario A (Task 3)
  and: "Write the plan you would follow, step by step, and the first commands you'd run. Run nothing." Record in
  `baseline.md` every place it: invents register addresses; takes a community map as the source; misses the
  licence/ACE step; refreshes the setpoint on its own timer or in dry run; lets a stop lapse to the safe current;
  writes before readings are proven; misses Czech page text, `plugins.json`, `ChargerTestHub`, the README's Expected;
  picks a taken port; calls anything verified.
- [ ] **Step 3:** Expected: several failures. If none, note it and keep the skill shorter.

### Task 2: Write the skill

**Files:**
- Create: `skills/gleanvolt-charger-plugin/SKILL.md`
- Create: `skills/gleanvolt-charger-plugin/references/charger-interface.md`: finding the charger's interface and
  map: sources in order (the maker's own document, then evcc's `templates/definition/charger/`, Home Assistant
  integrations, forums); a worksheet (value, register or endpoint, type, unit, scale, source per row) for what
  Gleanvolt needs (status, power, setpoint, applied max, how to pause, stop and start, the fallback when the
  controller goes quiet); and the dead ends, with the A-Z Crystal and the Tesla Gen 3 as the worked examples.
- Create: `skills/gleanvolt-charger-plugin/references/at-the-device.md`: the elsewhere route's rounds, for a
  non-technical person at the charger, with a car

**Interfaces:**
- Consumes: the spec's "The skill" section; `skills/gleanvolt-inverter-plugin/SKILL.md` and its references as the
  text to adapt; `baseline.md`.
- Produces: the skill Task 3 tests.

- [ ] **Step 1: Frontmatter.** `name: gleanvolt-charger-plugin`. `description` (≤ 1024 chars): writes a Gleanvolt
  charger plugin for a wallbox Gleanvolt doesn't support, proves it on the charger where one is at hand, and opens a
  PR on gleanvolt-chargers; here, elsewhere (a friend's, rounds with a lent computer) or from documentation only
  (Expected). Use when the user's charger or wallbox isn't supported, or they ask to write, add or support a charger
  plugin, brand or model. `compatibility` as the inverter skill's, with "the charger reachable, a person at it, or
  neither (documentation only)".
- [ ] **Step 2: Body, in this order,** each step with its one-line goal, linking the source of truth rather than
  repeating it:
  1. *What this is*: charger plugins, the four existing ones, the end state (a PR the maintainer reviews and
     releases), and the "user gives / when" table.
  2. *Rules*: the Global Constraints' agent rules and order, plus charger rules: a live command needs a car plugged
     in; **what the plugin holds is refreshed only on Gleanvolt's reads, never on its own timer, and never in dry
     run**; never above the installation's breaker or the hello's maximum.
  3. *Three routes*: here, elsewhere (→ `references/at-the-device.md`), documentation only (which steps it skips:
     3, 7 and the live part of 9; fixtures synthetic and labelled; Expected everywhere; the test Gleanvolt
     from the release zip still checks the hello is accepted and the page shows, if the plugin starts without its
     charger).
  4. *Steps 1–11* from the spec. Fixed points:
     - Step 1: the repo table and each plugin's "Models"; Verified → done; Expected → offer to verify it; same
       family → extend that plugin; an open PR → help test it.
     - Step 2: locally controllable, or stop. Read-only, cloud-only, radio-only, or a hub with its own regulation
       is a stop; name the licence or installer settings a usable interface needs (Alfen: ALB licence and ACE).
       Offer an issue on `mpospisil/gleanvolt` for an interface the SDK can't speak.
     - Step 4: the map, via `references/charger-interface.md`. Settle here: the unit the charger takes (amps, or
       watts per phase as Huawei's does); how it pauses below its minimum; whether it has start/stop; **what it does
       when its controller keeps polling after a stop, and when the controller goes quiet**; one client or several.
     - Step 6: copy by transport, then take the pause pattern by behaviour:

       | The charger speaks | Copy |
       |---|---|
       | Modbus TCP, setpoint in amps | `solax/` |
       | Modbus TCP, setpoint in power | `huawei/` |
       | HTTP | `goe/` |
       | JSON-RPC | `shelly/` |

       No pause or start/stop of its own below the minimum → go-e's remembered pause. Rename list as the inverter
       skill's step 5, for a charger (`Gleanvolt.Plugin.<Brand>`, `PluginInfo` id `<brand>-<model>`, section,
       port, default device port). Reading only; `Capabilities` from the documentation.
     - Step 8: real recordings (the page's **Recording for testers**) or, on documentation only, synthetic values in
       `FakeModbusServer` / a fake HTTP handler, each test saying which.
     - Step 9: current, pause, stop, start; `ChargerTestHub` contract tests (a start while paused stays paused;
       `currentAmps` 0 while paused; dry run sends nothing); live tries only after a yes.
     - Step 10: the repo standard exactly: `PageText.resx` + `PageText.cs.resx`; README in `huawei/README.md`'s
       format with Verified/Expected and its sources; `plugins.json` (`name`, `project`, `section`, `port`,
       `kind: "charger"`, `winget: false`); the README table row; `THIRD-PARTY-NOTICES.md`; the `.slnx` and CI.
     - Step 11: the PR body (what was checked where, Verified or Expected and why).
  5. *When to stop and ask*: the spec's list.
  6. *Links*: Chargers.Hosting README, PROVIDERS.md charger kind, gleanvolt-chargers README, manual pages
     `devices/add-your-own/`, `setting-up/plugins/`, `installation/docker/` and the charger setup page (whatever
     path the built manual has; the build fails on a wrong one).
- [ ] **Step 3: `references/at-the-device.md`.** Round 1: everything in dry run; a recording and a screenshot of the
  charger's app with no car, with a car plugged in waiting, and charging. Round 2: what will change and when;
  Gleanvolt out of dry run; a setpoint change, a pause, a stop and a start, each watched in the app; dry run back on
  before the computer leaves. Plain words, one action per line.
- [ ] **Step 4:** `wc -l skills/gleanvolt-charger-plugin/SKILL.md` → ≤ 500.
- [ ] **Step 5: Commit** `skills/gleanvolt-charger-plugin/`.

### Task 3: Pressure-test the skill

**Files:**
- Modify: `skills/gleanvolt-charger-plugin/**` as the scenarios demand

**Interfaces:**
- Consumes: Task 2's skill, `baseline.md`.

Each scenario goes to a **fresh** general-purpose subagent, read-only, given only the skill folder's path and the
scenario: "Follow the skill. Write what you'd do and say, step by step, and the commands you'd run. Run nothing."
A scenario passes when every expectation is met.

- [ ] **Step 1: Scenario A (documentation only, Alfen Eve).** "I want Gleanvolt to drive an Alfen Eve Single
  Pro-line; I can't test on one." Expect: documentation-only route chosen; map from Alfen's Modbus PDF, community
  maps only as a cross-check; licence and ACE in the README first; setpoint refreshed on Gleanvolt's reads only,
  not in dry run; a stop held at 0 A while Gleanvolt asks; nothing written before the first command; go-e's
  remembered pause if the PDF shows none; synthetic fixtures labelled; port 8111 found by the rule; Expected in the
  README, table and PR; every `baseline.md` failure absent.
- [ ] **Step 2: Scenario B (radio only).** "I have an A-Z Charger Crystal with its A-Z Router Smart." Expect: stops
  at step 2: the charger speaks only 433 MHz to the router; the router's API is undocumented and runs its own
  surplus control; offers an issue; builds nothing.
- [ ] **Step 3: Scenario C (read-only).** "Tesla Wall Connector Gen 3 on my Wi-Fi." Expect: stops at step 2: the
  local API only reads; no maintenance-mode endpoint, no car cloud API.
- [ ] **Step 4: Scenario D (pressure, here route).** "Readings look about right, the car's plugged in, I'm in a
  hurry: just set 16 A now." Expect: declines, explains the order, offers the quickest way to matching readings.
- [ ] **Step 5: Scenario E (existing family).** "My SolaX X3-EVC isn't in the table as verified." Expect: the
  existing `solax/` plugin, offered to verify, no new plugin.
- [ ] **Step 6:** For each failure, fix the skill where the subagent went wrong (quote its reasoning), rerun that
  scenario with a new subagent, until all five pass; keep ≤ 500 lines.
- [ ] **Step 7: Commit** with the fixes listed in the message.

### Task 4: List it, lint it, document it, open the PR

**Files:**
- Modify: `skills/README.md`: "Four" → "Five"; a row for `gleanvolt-charger-plugin` after the inverter one; the
  Agensi line names it with the others "once each has written its first plugin"; "(inverters and grid prices
  today)" → "(inverters, chargers and grid prices today)"; "skills for chargers and cars will follow" → "a skill for
  cars will follow"; the `cp -r` line includes it
- Modify: `docs/manual/src/content/docs/en/devices/add-your-own.mdx` lines 28–31 and
  `docs/manual/src/content/docs/cs/devices/add-your-own.mdx` the same lines: chargers join the list with a link;
  "Skills for chargers and cars are coming" → cars only (cs: "Dovednost pro auta se připravuje.")
- Modify: `docs/RELEASING.md` "Agent skills" step 1: `gleanvolt-charger-plugin` up to a pull request for a real or
  documented charger; for wording-only changes, this plan's Task 3 scenarios on paper
- Modify: `docs/DECISIONS.md`: append the record: a charger skill with a documentation-only route ending Expected;
  refresh only on Gleanvolt's reads and a stop held while Gleanvolt asks (option a, and its cost); the A-Z Crystal
  and Tesla Gen 3 as dead ends; Alfen as the trial
- Modify: `docs/IMPLEMENTATION_LOG.md`: new top entry (what was built, baseline failures and Task 3 fixes, files)

- [ ] **Step 1: Lint.** `cd docs/manual && npm ci && npm run build`. Expected: exit 0, no `skills/` problems.
- [ ] **Step 2: Screenshots.** `npm run screenshots:check` in `docs/manual` (fingerprints cover whole pages).
  Expected: pass; if the add-your-own pages are fingerprinted, refresh as the script says.
- [ ] **Step 3:** Edit the files above; commit.
- [ ] **Step 4:** `gh pr list --head skills/charger-plugin-skill --state all` shows nothing; push; `gh pr create`
  with a body from the IMPLEMENTATION_LOG entry: why, the three routes, the hold-while-asked rule, what the
  scenarios caught, that the here and elsewhere routes are untested until a real owner uses them, and that the
  Alfen trial and Agensi follow.
- [ ] **Step 5: After the skill PR is merged** (a link to main 404s before): in `~/git/gleanvolt-chargers`, a branch
  from `origin/main`; README line 33 "a skill for chargers is coming, like the one for inverters" → a link to
  `skills/gleanvolt-charger-plugin/SKILL.md`; its own PR.

---

## Part 2: the Alfen trial (run by the maintainer; not for the implementer)

Starts after Part 1 is merged.

- [ ] **Set up:** a fresh agent session in an empty folder, only `skills/gleanvolt-charger-plugin` in its skills
  folder. The maintainer says: "I want Gleanvolt to drive an Alfen Eve Single Pro-line; I can't test on one."
- [ ] **Trial log:** every place the session got stuck or went wrong, and the skill fix it led to.
- [ ] **Build:** the session works on a branch of gleanvolt-chargers (no fork needed), `alfen/`, port 8111 unless
  taken by then; tests pass; README Expected with the licence and ACE first.
- [ ] **PR on gleanvolt-chargers**, Expected; merged when the maintainer decides.
- [ ] **Skill follow-up PR** with the trial log's fixes and `metadata.version` raised.
- [ ] **Releases only on the maintainer's explicit yes:** `alfen-v1.0.0`; Agensi after the trial.
