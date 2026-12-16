# A skill for writing a charger plugin, tried on the Alfen Eve

Agreed in conversation, 2026-12-16.

## Why

Since 1.4 every EV charger is behind a **charger plugin**, and gleanvolt-chargers has four: SolaX (verified), go-e,
Huawei and Shelly (expected). Every other wallbox needs someone to write one. The inverter and grid price skills
already let an owner's agent write a plugin and hand it in as a pull request; the gleanvolt-chargers README and
`skills/README.md` both promise that "a skill for chargers is coming". This is that skill.

Its first use is the **Alfen Eve** (Eve Single Pro-line, Eve Double Pro-line; the "Eve" family below). Alfen is
common in the Netherlands, Belgium and Germany, documents a Modbus TCP interface, and maps cleanly onto Gleanvolt's
charger commands. Nobody here has one, so the trial runs **documentation only** and the plugin ships **Expected**,
like go-e, Huawei and Shelly.

Two candidates were looked at and dropped on 2026-12-16:

- **A-Z Charger Crystal** (aztraders.cz): its only link is proprietary 433 MHz radio to the bundled A-Z Router Smart.
  The router has an undocumented local REST API (two community Home Assistant integrations use it) that sets charging
  *power* per phase, and it runs its own surplus control that would fight Gleanvolt.
- **Tesla Wall Connector Gen 3**: its documented local API only reads. Control needs an undocumented endpoint in a
  maintenance mode, or the car's cloud API; firmware updates over Wi-Fi can break either.

## Goals

- A skill, `gleanvolt-charger-plugin`, that takes an agent from "Gleanvolt doesn't support my charger" to an open pull
  request on `mpospisil/gleanvolt-chargers`.
- The skill has **three routes**: the charger is **here** (live), **elsewhere** (rounds with a lent computer), and
  **documentation only** (no charger at all, ends Expected). The first two follow the inverter skill; the third is new.
- An Alfen Eve plugin (`alfen`), built by a fresh agent session following that skill on the documentation-only route,
  in a pull request on gleanvolt-chargers, marked **Expected**.
- The skill fixed wherever the Alfen trial shows it failed or was unclear, in a later gleanvolt pull request.

## Non-goals

- **No change to Gleanvolt's code or to the charger SDK.** The Eve fits the charger kind as it is.
- **Phase switching.** The Eve can switch between 1 and 3 phases (register 1215 in community maps), but the
  contract's `canSwitchPhases` is informational and Gleanvolt sends no switch command. The plugin leaves the phase
  setting as the installer configured it.
- **Alfen's other families** (NG9xx public chargers, Eve Mini) and the Eve Double's second socket beyond what the
  register map makes trivial. *(My call: socket 1 by default; a socket setting only if the map shows it costs nothing.)*
- **Turning Modbus on for the owner.** Enabling it needs Alfen's paid Active Load Balancing licence and the ACE
  Service Installer; the README says so, it doesn't walk through it.
- **A generic OCPP plugin.** Considered as a way to cover many wallboxes at once; a separate, larger project.
- **Releasing.** `alfen-v1.0.0` waits for the maintainer's explicit yes, like every release.
- **Sister skills for cars.** Later, from what this one teaches.

## Anti-goals: what would make this a failure even if it works

- **A charger left charging when Gleanvolt is gone.** The Eve has a validity timer: without a fresh setpoint it falls
  back to its "safe current". The plugin must refresh the setpoint **only while Gleanvolt is asking** (on its reads),
  never from a free-running timer of its own, so that Gleanvolt going away lets the timer run out.
- **A write in dry run.** Gleanvolt sends no command in dry run; the plugin's own setpoint refresh must not write
  either.
- **A register made up.** Every address, type, unit and scale comes from Alfen's Modbus documentation, cited by
  section in the plugin's README; a community map is a cross-check, never the source.
- **An Expected plugin that reads as Verified.** The README, the repo table and the PR all say Expected, and the
  fixtures are labelled synthetic.
- **A skill that only works for an agent who already knows these repos.** That is why a fresh session builds the
  plugin (approach A).
- **A charger skill that is the inverter skill with words swapped.** Chargers differ: a car is part of every live
  test, commands are current and start/stop rather than a hold, and many chargers aren't Modbus (go-e is HTTP).

## Constraints

- **House style for skills** ([`skills/README.md`](../../../skills/README.md)): one folder, `SKILL.md` at most 500
  lines (linted by `docs/manual/scripts/check-skills.mjs`), Markdown pages in `references/`, no scripts or hidden
  files, `metadata.version` `1.0.0`, `metadata.gleanvolt-min` `"1.5"`, release-independent (looks up the current SDK
  version when it runs). Published to Agensi by hand after the trial.
- **The existing skills' safety rules carry over:** never type or ask for a password, key or token; never pipe a
  downloaded script into a shell; say what you'll run before any `sudo`; test against a separate Gleanvolt from the
  release zip, never the user's own; the first real write of each kind needs an explicit yes given while someone
  watches the charger's app.
- **The charger contract** ([PROVIDERS.md, the charger kind](../../PROVIDERS.md#the-charger-kind)) and the
  [Gleanvolt.Chargers.Hosting README](../../../src/Gleanvolt.Chargers.Hosting/README.md): `Capabilities`,
  `ReadAsync`, `SetCurrentAsync`, `SetChargingAllowedAsync`; a reading within 5 s; OCPP 1.6 statuses, with
  `suspendedEv`/`finishing` meaning the car is done; `currentAmps` is 0 while the plugin holds a pause; below the
  minimum is a pause that keeps the session open; a start while paused stays paused.
- **Many chargers serve one Modbus client** (the SolaX does). Testing stops anything else reading the charger;
  the repo's `OneClientTests` pattern applies where the documentation says so.
- **The repo's standard for a charger plugin:** a folder that stands alone like `huawei/`; page text in
  `PageText.resx` and `PageText.cs.resx`; a README in the existing plugins' format; tests including the contract
  check with `ChargerTestHub` from `Gleanvolt.Providers.Testing`; an entry in `plugins.json` with the next free page
  port across every Gleanvolt plugin repo, open PRs included (8111 on 2026-12-16: 8101 is a car plugin's, 8103–8105 sample plugins', 8109 the open GoodWe PR's); a row in the repo README's table;
  `THIRD-PARTY-NOTICES.md`; the solution file and CI matrices; the SDK version from `Directory.Build.props` (1.5.0).
- **No stacked PRs;** each PR is based on its repo's main.

## Approaches

- **A. Skill first; then a fresh agent session builds the Alfen plugin by following it** *(chosen)*. Gaps the fresh
  session hits become fixes to the skill. It's the only honest test of the skill, and it is how the GoodWe and PVPC
  trials were run.
- **B. Alfen by hand, then the skill written from it.** Fastest to a plugin, but the skill would describe what was
  done and ship untested, despite the README already promising it.
- **C. Both in one session, the skill written alongside.** Looks efficient, but the skill would lean on what this
  session already knows; in practice it is B.

## The skill

### Where it lives

`skills/gleanvolt-charger-plugin/` in gleanvolt, next to the inverter and grid price skills. `SKILL.md` plus
`references/`, likely:

- `references/charger-interface.md`: finding and reading the charger's interface, whatever it is (Modbus registers,
  a local HTTP API, a UDP protocol), and how to tell a usable one from a read-only or cloud-only one. Draws on the
  A-Z and Tesla findings above as the two classic dead ends.
- `references/at-the-device.md`: the person at the charger's rounds on the elsewhere route, written for someone who
  isn't technical, adapted to a car (plugged in, charging, paused, unplugged).

### What triggers it

The user's charger isn't supported by Gleanvolt, or they ask to write, add or support a charger plugin, a wallbox
brand or model.

### Three routes

- **Here:** live reads compared on the spot with the charger's app; writes with a car plugged in.
- **Elsewhere:** rounds with a lent computer, as in the inverter skill.
- **Documentation only:** no charger. The skill goes through finding the interface, setup, the plugin built from the
  documentation, synthetic fixtures labelled as such, the contract tests, and the repo's standard. It skips the live
  read, the comparison and the writes, and the plugin, README and PR say **Expected**. The test Gleanvolt from the
  release zip is still used to check the hello is accepted and the plugin's page shows, if the plugin can start
  without its charger.

### The steps, in a fixed order

1. **Is it supported already, or nearly?** The repo's table; a sibling model of a supported plugin.
2. **Can Gleanvolt control it, locally?** Find the interface; stop here if it is read-only, cloud-only or radio-only,
   and say why (the A-Z and Tesla cases). Note licences or installer settings needed to turn it on.
3. **Can Gleanvolt reach it?** (Here and elsewhere only.) IP fixed in the router, the port answers.
4. **The map:** registers or endpoints, each with a source named; units and scales; how the charger takes a current,
   a pause and a stop; what it does when its controller goes quiet.
5. **Set up this computer.**
6. **Start from the closest plugin, reading only.** Modbus: SolaX or Huawei; HTTP: go-e.
7. **Read the real charger and compare with its app** in the states that matter: no car, car plugged in idle,
   charging. (Here and elsewhere.)
8. **Record it** as test fixtures, real or synthetic, labelled.
9. **The commands:** current, pause, stop and start, each tried with a car plugged in after an explicit yes
   (here and elsewhere), or tested only and marked Expected (documentation only). The rule on holding things only
   while Gleanvolt asks, and on dry run, is stated here.
10. **The repo's standard.**
11. **The pull request**, its body saying Verified or Expected and why.

### When to stop and ask

No local control; a licence or installer step the owner can't do; documentation and community maps that disagree on
an address or a scale; a charger that can't pause without ending the session; anything the contract can't express.

## The Alfen plugin, the trial

### What was found before the trial (2026-12-16)

- Modbus TCP on port 502, documented by Alfen ("Implementation of Modbus TCP/IP Slave", alfen.com/media/1047/download).
  Off by default; needs the paid Active Load Balancing licence and the ACE Service Installer, with the load balancing
  data source set to the energy management system.
- From community maps, to be confirmed against Alfen's PDF: socket registers on a socket's slave ID; Mode 3 state
  around 1201; actual applied max current 1206; validity time 1208; Modbus max current 1210 (float32, written);
  safe current 1212; phases 1215. Validity time defaults to 60 s; the safe current applies when it runs out.

### The plugin

- `alfen/` in gleanvolt-chargers; provider id `alfen-eve` *(my call)*; next free page port.
- **Capabilities** from the documentation (6 A minimum, the installation's maximum, 1 or 3 phases as configured).
- **ReadAsync:** status mapped from the Mode 3 state to OCPP statuses; power from the meter's real power sum;
  `currentAmps` as Gleanvolt last set it (0 while paused); `maxCurrentAmps` from the applied max.
- **SetCurrentAsync:** writes the Modbus max current. Below the minimum is a pause; how the Eve pauses (0 A, or
  otherwise) comes from Alfen's PDF.
- **SetChargingAllowedAsync:** if the Eve has no start/stop over Modbus, a stop holds 0 A and a start restores the
  setpoint, unless a pause is held.
- **The validity timer** *(decided 2026-12-16, option a)*: each read Gleanvolt asks for also rewrites the last
  commanded state (not in dry run), so it stays in force while Gleanvolt runs and falls back to the safe current
  when Gleanvolt or the plugin is gone.
  - **A stop or a pause holds 0 A for as long as Gleanvolt keeps asking.** The plugin can't tell Gleanvolt's Off
    from a stop during a Targeted wait, so every stop is held. Off really stops the car, and the reading stays
    `suspendedEvse`. The accepted cost: while Gleanvolt runs, plugging in doesn't start a charge by itself; the
    owner picks Fast in Gleanvolt, or stops Gleanvolt.
  - **Before Gleanvolt's first command after the plugin starts, the plugin writes nothing**, so the safe current
    applies until Gleanvolt decides (a Gleanvolt restart resumes its mode within a poll or two).
  - The README tells the owner to set the safe current to what they want while Gleanvolt is down, and says plainly
    that a stop is held while Gleanvolt runs.
  - This differs from the SolaX, where Off writes a stop once and leaves the wallbox to the owner. The skill's step 9
    asks every charger plugin the same question: what does the charger do after a stop when its controller keeps
    polling, and after its controller goes quiet?
- **README:** Expected, the licence and ACE requirement first, the settings Gleanvolt needs, the safe current advice.

### The trial

1. **The skill**, in its own gleanvolt pull request, with its row in `skills/README.md` and the "a charger skill is
   coming" notes replaced by links: `skills/README.md`, the manual's add-your-own page
   (`docs/manual/src/content/docs/{en,cs}/devices/add-your-own.mdx`), and the gleanvolt-chargers README (a small
   pull request there). The building session's work ends here.
2. **The maintainer runs the trial**: a fresh Claude Code session in an empty folder, with only this skill in
   `.claude/skills`, playing an Alfen Eve owner who has no charger at hand ("I want Gleanvolt to drive an Alfen Eve;
   I can't test on one"). The session works on a branch of gleanvolt-chargers.
3. **Gaps** go into a trial log and become fixes to the skill in a separate, later gleanvolt pull request, as #574
   followed #573.
4. **The gleanvolt-chargers pull request** is reviewed and merged when the maintainer decides; `alfen-v1.0.0` waits
   for an explicit yes.

## What's left to the builder

- Alfen's register map, read from the PDF: every address, type, scale and slave ID the plugin uses, and how a pause
  and a stop work.
- Whether the Eve serves one Modbus client or several.
- Whether the plugin can start, and show its page, without a reachable charger (decides whether the documentation-only
  route uses the test Gleanvolt).
- The skill's exact wording and step boundaries, and how much of the inverter skill's text is shared or rewritten.
- `DECISIONS.md` and `IMPLEMENTATION_LOG.md` entries as CLAUDE.md requires.
