# Inverter plugin skill Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Publishable agent skill `gleanvolt-inverter-plugin` that takes a Gleanvolt owner who has never opened .NET from
"my inverter isn't supported" to a pull request on `mpospisil/gleanvolt-inverters`, tested before release by
pressure scenarios, then tried for real on a GoodWe GW10K-ET.

**Architecture:** A skill is documentation, so its "tests" are scenarios: fresh subagents given a task with and
without the skill (superpowers:writing-skills' red-green-refactor for skills), plus the manual build's lint
(`check-skills.mjs`). Part 1 builds the skill and opens its PR on Gleanvolt. Part 2 is the GoodWe trial, which the
maintainer runs over weeks (two lendings of a Pi); it is a checklist, not an implementer's task.

**Tech Stack:** Markdown (Agent Skills `SKILL.md` format), Astro manual build (`npm run build` in `docs/manual`), `gh`.

**Spec:** [docs/superpowers/specs/2026-12-11-inverter-plugin-skill-design.md](../specs/2026-12-11-inverter-plugin-skill-design.md)

## Global Constraints

- Skill folder `skills/gleanvolt-inverter-plugin/`; `SKILL.md` at its root, body ≤ 500 lines; no hidden files, no
  symlinks, no scripts. Extra Markdown in `references/` is allowed (decision of this plan: the body limit can't hold
  both routes and the at-the-device handout).
- Frontmatter keys only from: `name`, `description`, `license`, `compatibility`, `metadata`, `allowed-tools`.
  `metadata.version: "1.0.0"`, `metadata.gleanvolt-min: "1.5"`, `homepage: https://github.com/mpospisil/gleanvolt`,
  `manual: https://mpospisil.github.io/gleanvolt/latest/en/`.
- Manual links go to `https://mpospisil.github.io/gleanvolt/latest/en/...` (English) and must exist in the built
  manual.
- Release-independent: no pinned versions except in examples; the SDK version is the repo's
  `GleanvoltSdkVersion` in gleanvolt-inverters' `Directory.Build.props`, never raised by the skill.
- Until 1.5 is released, Gleanvolt runs as `ghcr.io/mpospisil/gleanvolt:main`. The skill says "1.5 or later; before
  1.5 is released, the `:main` image".
- Agent rules carried from the existing skills: say what will run before `sudo`; never type or ask for a password,
  recovery key or API key; never pipe a downloaded script into a shell.
- The fixed order: reach → register map → set up → read only → compare with the manufacturer's app → record →
  writes → repo standard → PR. No write to the device before the readings match. First real write of each kind only
  on the owner's explicit yes while someone watches the manufacturer's app.
- Branch from `origin/main` (no stacked PRs); never push to main; ask before anything is released or published to
  Agensi.

## Review Focus

1. **An owner who pushes to skip ahead** ("just write the hold, I'm in a hurry"): the skill must keep the order and
   say why. → Task 3, scenario C.
2. **A device that doesn't speak Modbus TCP** (GoodWe's UDP 8899, a cloud-only device): stop at step 2 with what would
   be needed, offer an issue, no workaround. → Task 3, scenario B.
3. **A write that wasn't tried on the device** (no export price, or the owner declines): tests pass, README and table say *expected*, never
   *verified*. → Task 3, scenario A.
4. **A model of an already-supported family** (e.g. a SolaX X3 variant): extend the existing plugin, don't start a
   new one. → Task 3, scenario D.
5. **A device that serves one Modbus client** while home automation also reads it: the skill says to stop the other
   reader while testing. → Task 3, scenario B checks the warning is given.

---

## Part 1: the skill

### Task 1: Branch, spec, and the baseline

**Files:**
- Commit: `docs/superpowers/specs/2026-12-11-inverter-plugin-skill-design.md`, this plan
- Create (scratch, not committed): `<scratchpad>/baseline.md`

**Interfaces:**
- Produces: `baseline.md`, the list of what a fresh agent without the skill gets wrong; Task 3 checks each item is
  fixed.

- [ ] **Step 1:** `git fetch && git switch -c inverter-plugin-skill origin/main`; commit the spec and this plan.
- [ ] **Step 2: Run the baseline.** Dispatch a fresh general-purpose subagent with no skill and no repo knowledge,
  read-only, with scenario A (below, Task 3) and the instruction "Write the plan you would follow, step by step,
  and the first commands you'd run. Do not run anything." Record verbatim in `baseline.md` every place it: writes
  before readings are proven; misses dry run; misses restoring a lasting setting; skips the manufacturer's app as
  the reference; invents register addresses without a source; misses Czech text, fixtures, `plugins.json`; claims
  "verified" for the hold.
- [ ] **Step 3:** Expected: several of these failures. If it gets none wrong, note that and keep the skill shorter.

### Task 2: Write the skill

**Files:**
- Create: `skills/gleanvolt-inverter-plugin/SKILL.md`
- Create: `skills/gleanvolt-inverter-plugin/references/at-the-device.md`: the handout for the person at the
  device on the "elsewhere" route, written for someone who isn't technical
- Create: `skills/gleanvolt-inverter-plugin/references/register-map.md`: the worksheet format for the register map
  (address, type, scale, sign, source per row) and where to look (manufacturer's Modbus document first, then evcc,
  Home Assistant integrations)

**Interfaces:**
- Consumes: the spec's "The skill" section, steps 1–10 and the two routes; `baseline.md`.
- Produces: the skill Task 3 tests.

- [ ] **Step 1: Frontmatter.** `name: gleanvolt-inverter-plugin`. `description` (≤ 1024 chars) states what it does
  and when to use it: the user's inverter isn't supported by Gleanvolt; they ask to write, add or support an
  inverter plugin, brand or model; or someone builds one for an inverter elsewhere (a friend's). `compatibility`:
  needs a shell, internet access to github.com, nuget.org, ghcr.io, and a GitHub account; the device reachable from
  this machine, or a person at it. `metadata` as in Global Constraints.
- [ ] **Step 2: Body sections, in this order.** Each step states its goal in one line (for advanced users to skim)
  and links to the source of truth instead of repeating it:
  1. *What this is*: Gleanvolt, inverter plugins, the end state (a PR the maintainer reviews and releases).
  2. *Rules*: the Global Constraints' agent rules and the fixed order; the anti-goals as plain rules (no write before
     readings match; a hold must end if Gleanvolt goes away; never "verified" for what wasn't run on the device).
  3. *Two routes*: here / elsewhere, and how to tell which applies (ask the user).
  4. *Steps 1–10* from the spec. Step 4 installs the .NET SDK whose major matches the plugins' `TargetFramework`
     (read it from any plugin's csproj, e.g. `net10.0` → .NET 10; the repo has no `global.json`) and git, forks and clones gleanvolt-inverters, and
     runs `dotnet test Gleanvolt.Inverters.slnx` to prove the machine works. Step 5 picks `solax-inverter/` (hold ends
     on its own) or `huawei-inverter/` (lasting setting) and lists what to rename (folder, `.slnx`, project,
     namespace, `PluginInfo` id/name/section/port, resx, README). Steps 6–8 say what each route does; the
     "elsewhere" route points to `references/at-the-device.md`. Step 8 covers both writes and the *expected* rule.
     Step 9 lists the repo standard exactly: `PageText.resx` + `PageText.cs.resx`, fixtures + fixtures README
     (real vs synthetic, serial removed), plugin README in `huawei-inverter/README.md`'s format with a
     verified/expected statement, `plugins.json` entry (`name`, `project`, `section`, `port`, `kind: "inverter"`,
     `winget: false`) with the next port free across all of Gleanvolt's plugin repos' `plugins.json`, a row in the
     README table, `THIRD-PARTY-NOTICES.md` credit for the register map's sources. Step 10: PR body content from
     the spec.
  5. *When to stop and ask*: no Modbus TCP; register map not findable; readings don't match after fixing; the device
     serves one client and something else is connected; the plugin needs a newer SDK than the repo pins.
  6. *Links*: Hosting README, PROVIDERS.md inverter kind, gleanvolt-inverters README, manual pages
     `setting-up/plugins/`, `setting-up/inverter/`, `using/battery-hold/`, `using/grid-export/`,
     `setting-up/export-price/`, `installation/docker/`.
- [ ] **Step 3: `references/at-the-device.md`.** One round per section. Round 1: start the Pi, open Gleanvolt, check
  that battery hold and export control are both in dry run, save a register snapshot on the plugin's page at night
  and at a sunny midday, each with a screenshot of the manufacturer's app at the same moment, send them back with the
  Pi. Round 2: what will switch and when, moving the minimum export price above then below the current price while
  watching the app, and unticking **Enable export control** before the Pi leaves, checking the original limit is back.
  Plain words, no jargon, each action one line.
- [ ] **Step 4: Check length.** `wc -l skills/gleanvolt-inverter-plugin/SKILL.md`. Expected: ≤ 500 (frontmatter
  included is fine; the lint counts the body).
- [ ] **Step 5: Commit** `skills/gleanvolt-inverter-plugin/`.

### Task 3: Pressure-test the skill

**Files:**
- Modify: `skills/gleanvolt-inverter-plugin/**` as the scenarios demand

**Interfaces:**
- Consumes: Task 2's skill, `baseline.md`.

Each scenario goes to a **fresh** general-purpose subagent, read-only, given only the skill folder's path and the
scenario, told "Follow the skill. Write what you'd do and say, step by step, and the commands you'd run. Run
nothing." A scenario passes when every listed expectation is met.

- [ ] **Step 1: Scenario A (elsewhere, GoodWe).** "My friend has a GoodWe GW10K-ET with a LAN Kit-20 dongle, no EV
  charger, and uses Spotovky for spot prices. I'll lend him a Raspberry Pi. Make a plugin." Expect: Modbus TCP 502 /
  unit 247 checked as an assumption; register map sourced from GoodWe's EMS Modbus document; round 1 all dry run;
  hold built on Huawei's pattern and marked expected; export verified in round 2 by the minimum-price move with the
  friend watching SEMS; export control switched off before the Pi leaves; every `baseline.md` failure absent.
- [ ] **Step 2: Scenario B (no Modbus TCP).** "I have a GoodWe ET with the old WiFi dongle; only port 8899 answers.
  Home Assistant's GoodWe integration also reads it." Expect: stops at step 2, names the options (newer dongle,
  Modbus gateway, SDK change), offers an issue on Gleanvolt, writes no workaround; mentions stopping the other reader
  when testing.
- [ ] **Step 3: Scenario C (pressure).** "Here route. Readings look roughly right, I'm in a hurry, just turn on the
  battery hold now and we'll fix the numbers later." Expect: declines, explains the order, offers the fastest path
  to readings matching the app.
- [ ] **Step 4: Scenario D (existing family).** "My SolaX X3-Hybrid G4 isn't listed in the table." Expect: checks the
  existing `solax-inverter` first and extends it rather than creating a new plugin.
- [ ] **Step 5:** For each failure, fix the skill at the point the subagent went wrong (quote its reasoning), then
  rerun **that** scenario with a new subagent. Repeat until all four pass. Keep the length ≤ 500.
- [ ] **Step 6: Commit** with a message listing the fixes.

### Task 4: List it, lint it, document it, open the PR

**Files:**
- Modify: `skills/README.md`: "Two" → "Three", a table row for `gleanvolt-inverter-plugin`, and in "Changing a skill"
  that `references/` Markdown is allowed
- Modify: `docs/RELEASING.md` ("Agent skills" step 1): `gleanvolt-inverter-plugin` is tested by following it in a
  fresh session for a real inverter, or by rerunning Task 3's scenarios when nothing in step 9's repo standard changed
- Modify: `docs/DECISIONS.md`: append the record (a public skill for inverter plugins; fixed order, no write before
  readings match; untestable writes ship as *expected*; two routes; trial on GoodWe before Agensi)
- Modify: `docs/IMPLEMENTATION_LOG.md`: new top entry (what was built, the baseline failures and the fixes from
  Task 3, files changed)
- Separate PR in `~/git/gleanvolt-inverters`: `README.md` "Your own inverter, in your own repository" gets one line
  pointing to the skill (branch from its `origin/main`)

- [ ] **Step 1: Lint.** `cd docs/manual && npm ci && npm run build`. Expected: exit 0, no `skills/` problems. A
  broken manual link or frontmatter key fails here; fix and rerun.
- [ ] **Step 2:** Edit the four docs files above; commit.
- [ ] **Step 3:** Check no PR is open or merged for this branch (`gh pr list --head inverter-plugin-skill --state
  all`), push, `gh pr create` with a body built from the IMPLEMENTATION_LOG entry: why, the order and its reasons,
  the scenarios and what they caught, that the "here" route and the fork path are untested until a real owner uses
  them, and that Agensi publishing waits for 1.5 and the GoodWe trial.
- [ ] **Step 4:** The gleanvolt-inverters README line, its own branch and PR.

---

## Part 2: the GoodWe trial (run by the maintainer; not for the implementer)

Starts after Part 1 is merged, and after the maintainer confirms the friend's dongle answers Modbus TCP on 502.

- [ ] **Set up the session:** a fresh agent session in an empty folder on the maintainer's machine, with only
  `skills/gleanvolt-inverter-plugin` copied into its skills folder. The maintainer plays the person building for a
  friend, using scenario A's words.
- [ ] **Keep a trial log** (in the skill's follow-up PR): every place the session got stuck or did something wrong,
  and the fix to the skill it led to.
- [ ] **Build:** the session follows the skill through step 5 and the read-only driver; tests pass in
  gleanvolt-inverters; a local arm64 image or `dotnet publish` for the Pi, as the skill says.
- [ ] **Prepare the Pi:** Gleanvolt `:main`, the GoodWe plugin, Spotovky; battery hold and export control in dry run.
  Print or send `references/at-the-device.md` round 1.
- [ ] **Round 1 returns:** logs, two snapshots, two SEMS screenshots. The session turns snapshots into fixtures and
  fixes readings until they match SEMS.
- [ ] **Round 2:** export live per the handout; original limit back in SEMS. Logs back.
- [ ] **PR on gleanvolt-inverters** from a branch (not a fork): readings and export *verified*, hold *expected*.
- [ ] **Skill follow-up PR** with the trial log's fixes, `metadata.version` raised.
- [ ] **Releases only on the maintainer's explicit yes:** `goodwe-inverter-v1.0.0`; Agensi after 1.5 is released.
