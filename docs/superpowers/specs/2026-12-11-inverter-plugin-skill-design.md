# A skill for writing an inverter plugin, tried on a GoodWe GW10K-ET

Agreed in conversation, 2026-12-11.

## Why

Gleanvolt supports two inverter families: SolaX (verified) and Huawei SUN2000, which was written from Huawei's documents
and has never run on one. Every other inverter needs its owner to write a plugin, and most owners aren't developers.
The goal is a published agent skill that lets a **Gleanvolt owner who has never opened .NET** get their agent to write
an inverter plugin for their own device, prove it on that device, and hand it in as a pull request. Advanced users
use the same skill: each step says what it achieves and links to the package docs, so they can move faster, but they
make the same checks.

The first real use is a **GoodWe GW10K-ET** that belongs to a friend of the maintainer. The maintainer lends the
friend a spare Raspberry Pi with Gleanvolt and the new plugin on it; the friend returns it with logs. The GoodWe plugin
is the skill's trial, and it is also a deliverable in its own right: the third plugin in gleanvolt-inverters, and the
first one written by the skill.

## Goals

- A skill, `gleanvolt-inverter-plugin`, that takes an agent from "my inverter isn't supported" to an open pull request
  on `mpospisil/gleanvolt-inverters`, with the owner's device proving the readings and the battery hold.
- A GoodWe ET plugin (`goodwe-inverter`) built by following that skill, verified on the friend's GW10K-ET, released
  like the other two.
- The skill fixed wherever the GoodWe trial shows it failed or was unclear.

## Non-goals

- Chargers, cars, price and weather feeds. Inverters only; a sister skill for chargers may come later, written from
  what this one teaches.
- The owner's own repository or own releases. The skill ends with a pull request; the maintainer reviews and releases.
- A plugin only for local use. The owner runs it locally while testing, but the skill doesn't stop there.
- New transports in the SDK. If a device can't be reached over Modbus TCP, the skill stops and says so (see GoodWe).

## Anti-goals: what would make this a failure even if it works

- **An agent that writes to a stranger's inverter before the readings are proven.** The skill's order is fixed, and
  the first real write of each kind (battery hold, export) needs the owner's explicit yes while they watch.
- **A hold that doesn't end when Gleanvolt goes away.** This is the rule from `Gleanvolt.Inverters.Hosting`. For a
  device whose hold is a lasting setting, the skill must lead to Huawei's pattern: keep the original value before the
  write, put it back on release, on stop, after 2 minutes of quiet, and after a crash.
- **"Verified" written on something that was only built from documents.** The README says what was run on hardware and
  what wasn't, as Huawei's does.
- **A skill that only works for an agent that already knows these repos.** That's why the skill is written first and
  then tested by a fresh session (approach A).

## Constraints

- **The skill follows the house style for skills** in [`skills/README.md`](../../../skills/README.md): one folder,
  everything in `SKILL.md` (at most 500 lines body; linted by `docs/manual/scripts/check-skills.mjs`), no scripts, no
  hidden files. It has `metadata.version` (starting at `1.0.0`) and `metadata.gleanvolt-min: "1.5"`. It doesn't depend
  on a release: it looks up the current SDK version when it runs, and versions appear only in examples. It's published
  to Agensi by hand ([RELEASING.md](../../RELEASING.md#agent-skills)).
- **The agent never types a password, a key or a recovery key**, never pipes a downloaded script into a shell, and
  says what it will run before any `sudo`. These rules come from the existing skills.
- **The plugin uses only packages from nuget.org**: `Gleanvolt.Inverters.Hosting` and, for tests,
  `Gleanvolt.Providers.Testing`. Its folder stands alone, like `solax-inverter/` and `huawei-inverter/`.
- **The repo's standards for a plugin:** English and Czech page text (`PageText.resx` + `PageText.cs.resx`),
  conformance tests replaying recordings, a fixtures README saying which recordings are real and which are synthetic,
  a plugin README in the format of `huawei-inverter/README.md`, an entry in `plugins.json` with the next free page
  port (taken by any plugin across all Gleanvolt plugin repos), and a row in the repo README's table.
- **Gleanvolt 1.5 isn't released yet.** Until it is, the owner runs Gleanvolt's `:main` image (built from main by
  `publish-image.yml`). The skill is published to Agensi only once 1.5 is released, since it needs 1.5. *(My call.)*
- **The SDK version is pinned for the whole repo** (`GleanvoltSdkVersion` in `Directory.Build.props`). A new plugin
  uses the pinned version, and the skill doesn't raise it; if the plugin needs something newer, that's a question for
  the maintainer in the pull request. *(My call.)*
- **Both writes can be made on purpose.** The battery hold by hand: **Charging plan → Battery discharge hold**, with
  or without a car, shown with `BatteryHold__Enabled=true` and writing with `BatteryHold__DryRun=false`. Export
  control: the Grid export tab's minimum price set above or below the current price, or the REST API's on/off.
  *(Corrected 2026-12-11 after the final review: this said no hold could be asked for, and the maintainer's choice
  to ship GoodWe's hold as expected was made on that premise.)*
- **Charger-style single-client trouble doesn't apply by default,** but the skill must warn: some devices serve one
  Modbus client, so anything else reading it (a home automation system, a second tool) has to be stopped while testing.

## Approaches

- **A. Skill first; then a fresh agent session builds GoodWe by following it** *(chosen)*. The maintainer plays the
  owner. Every point where the fresh session gets stuck or goes wrong becomes a fix to the skill. This is the only
  honest test of "an owner who never opened .NET", and it matches how the install and setup skills are tested. The
  cost is time: the trial runs in rounds, with the Pi lent to the friend and returned.
- **B. GoodWe by hand, then the skill written from it.** GoodWe would be finished fastest. But the skill would never be
  followed by an agent without inside knowledge, so its gaps would surface on a stranger's inverter.
- **C. Both together.** Faster than A, grounded in real work, but with B's blind spot.

## The skill

### Where it lives

`skills/gleanvolt-inverter-plugin/SKILL.md` in the Gleanvolt repository, beside `gleanvolt-install` and
`gleanvolt-setup`. It shares their lint, their listing in `skills/README.md` and their Agensi account. *(My call: one
place for every published skill. The skill links into gleanvolt-inverters and the package README for the details.)*

### What triggers it

An owner asking their agent to support an inverter Gleanvolt doesn't support, write an inverter plugin, or add a
specific brand or model.

### Two routes: the device is here, or the device is elsewhere

- **Here:** the owner's agent runs on a computer on the same network as the inverter. Steps 6 and 8 are live: the
  agent reads, the owner looks at the manufacturer's app, and they compare on the spot.
- **Elsewhere:** someone builds a plugin for an inverter they can't reach, for example a friend's. They ship a Pi
  (or a list of steps) with Gleanvolt and the plugin. The person at the device saves snapshots and takes screenshots
  of the manufacturer's app at the same moments, and sends them back with the logs. Steps 6 and 8 become rounds:
  build, lend, get the results back, fix, and repeat. The skill spells out exactly what the person at the device does
  each round, written for someone who isn't technical.

The steps are the same for both routes; steps 6 to 8 say how each one is done on each route.

### The steps, in a fixed order

1. **Is it already supported, or nearly?** Check gleanvolt-inverters' table and the open pull requests. If the owner's
   inverter is in a family that already exists (a model of a supported family that isn't listed), extend that plugin
   instead of starting a new one.
2. **Can Gleanvolt reach it?** Find out how the device talks on the LAN. The package supports **Modbus TCP**. If the
   device offers only something else (GoodWe's older UDP 8899, a cloud API, RS485 without a gateway), stop: say what
   would be needed (a Modbus TCP gateway, a newer dongle, or a change to the SDK) and offer to open an issue on
   Gleanvolt. Don't build around it inside a plugin.
3. **Find the register map.** First the manufacturer's own Modbus document, then the open-source drivers that read the
   same device (evcc, Home Assistant integrations), named as sources. For every register used: address, type, scale,
   sign, and where it came from. The plugin's `THIRD-PARTY-NOTICES.md` credits what was used.
4. **Set up the machine.** Install the .NET SDK and git (with the user's permission and the same sudo rules as the
   install skill), fork and clone gleanvolt-inverters, check that the existing plugins' tests pass. This proves the
   environment before anything new is written.
5. **Start from the closest plugin.** Copy `solax-inverter/` for a device whose hold ends on its own, `huawei-inverter/`
   for one whose hold is a lasting setting. Rename throughout. Write the driver for **reading only** first; `Features`
   says no hold and no export control for now.
6. **Read the real device, in dry run.** The owner runs Gleanvolt in dry run with the new plugin (from source,
   `dotnet run`, on the machine that reaches the inverter), accepts it in Settings → Plugins, and gives the address
   on the plugin's page. The agent compares the readings with **the manufacturer's own app**, which the owner looks at:
   solar, grid import/export with the right sign, battery charging/discharging with the right sign, state of charge.
   Any mismatch is fixed before going on.
7. **Record it.** Save register snapshots in at least two states: night, importing; and day, battery charging and
   exporting (single-phase and three-phase if the family has both). These become the fixtures. Serial numbers are
   removed, as in Huawei's fixtures. Conformance tests replay them.
8. **The writes, only when step 6 passed:** the battery hold and export control, whichever the device has. Write
   each and test it against `FakeModbusServer`: dry run writes nothing; for the hold, the 2-minute quiet release,
   stop, and crash recovery when it's a lasting setting; for export, the same contract as SolaX's export control
   (the original limit kept, put back when the owner unticks **Enable export control**, which sends a release). Then, for each write the owner's site can
   actually trigger, one real run on the owner's explicit yes while they watch the manufacturer's app, and the
   agent confirms what was written and that the original came back. Export can be triggered with the Grid export
   tab's minimum price; the hold with Charging plan's Battery discharge hold checkbox. A write not tried on the
   device (no export price, or the owner declines) ships with its tests passing and is marked **expected** in the README and the
   repo's table, as Huawei's is. A feature the device doesn't have is `false` in `Features`.
9. **Make it the repo's standard.** The page text in English and Czech, the README in Huawei's format, a fixtures
   README, `plugins.json`, the table row. Each claim in the README is either verified on this device, or marked
   expected.
10. **Open the pull request** on `mpospisil/gleanvolt-inverters` from the owner's fork. The description says the
    model, firmware, dongle, what was verified, which recordings are real, and the sources for the register map. The
    agent doesn't release anything; the maintainer does.

### What the owner does, and what the agent never does

The owner supplies the model, the address, a look at the manufacturer's app at each check, and the yes before each
first write. The agent never writes to the device before step 8, never asks for passwords or keys, and never leaves a
hold running at the end of a session. On the "elsewhere" route, writes stay in dry run on the first round; a later
round goes live only after the person at the device has been told what will switch and when.

## GoodWe GW10K-ET, the trial

Known before the trial (from evcc's documentation, the Home Assistant integration and owner reports; not yet confirmed
on the friend's device):

- **Connection:** GoodWe's newer WiFi/LAN Kit-20 dongles answer Modbus TCP on port 502, unit id 247 (evcc's
  setting). Older dongles answer only UDP 8899, which the package doesn't support; the skill's step 2 would stop
  there. Modbus TCP sometimes has to be turned on in the dongle's settings. **The work assumes Modbus TCP on
  502** (agreed 2026-12-11) while the maintainer checks the friend's dongle. If it turns out to answer only UDP
  8899, the skill is unaffected (its step 2 already stops there), but the GoodWe plugin waits for a newer dongle or
  an SDK change.
- **Battery hold:** the ET's discharge limit and work mode are stored settings, so the hold uses Huawei's pattern
  (keep the original, write it back). The registers come from GoodWe's *Third-Party EMS Protocol (Modbus)* document;
  not confirmed yet. Owner reports say a mode change sometimes needs repeating.
- **Export control:** the ET's export limit is a stored setting too; the plugin follows SolaX's export contract
  (keep the original, write it back when export control is switched off).
- **Plugin:** `goodwe-inverter`, project `Gleanvolt.Plugin.GoodweInverter`, models GoodWe ET (and EH/BH/BT where the
  register map is shared; listed as expected until someone runs one).

**The friend's site:** a GW10K-ET, **no EV charger**, and **Spotovky** for spot export prices. No charge will ever ask
for a battery hold there, but the hold can be switched by hand, and export control can run and be switched on
purpose. The reference for every
reading is **SEMS**, GoodWe's monitoring portal and app, which the friend has.

**What gets verified, and what doesn't:**

| Part | At the friend's site | In 1.0.0 |
|---|---|---|
| Readings (solar, grid, battery, SOC) | Snapshots + SEMS screenshots, compared | Verified |
| Export control | Switched by hand while watching SEMS, then price control | Verified |
| Battery hold | Possible by hand (Charging plan → Battery discharge hold), but not tried at the friend's | Included, tests passing, marked **expected** (the maintainer's decision, confirmed knowing it could be tried) |

**The rounds (the "elsewhere" route):**

1. **First lending: readings only.** The Pi runs Gleanvolt `:main` and the plugin, with the battery hold in dry run,
   and export control enabled **in dry run** with Spotovky prices; the logs show when it *would* switch. The friend
   saves a register snapshot on the plugin's page at night and at a sunny midday, each with a SEMS screenshot taken
   at the same moment. The Pi comes back with the logs, the snapshots and the screenshots.
2. **Fix offline.** The snapshots become the fixtures; the readings are corrected until they match SEMS.
3. **Second lending: export live.** The friend is told what will switch and when. With SEMS open, they move the
   minimum export price above the current price (export goes off) and back below it (export comes back), then may
   leave price control running. Before the Pi leaves the friend's site, export control is switched off (which writes the original limit back), and
   SEMS shows that the original limit is back.

**How the trial tests the skill:** the maintainer uses a fresh agent session on his own machine, with only the skill
installed, and plays the person building for a friend. A note of every place the session got stuck or did something
wrong, and the change it led to in the skill, goes into the skill's pull request. The trial tests the "elsewhere"
route; the "here" route stays untested until a real owner uses it, and the skill's pull request says so. The trial's
pull request comes from a branch on gleanvolt-inverters, since the maintainer can't fork his own repo, so the fork
path is checked by reading, not by running. *(My call.)*

## Order of the work

1. The skill, as a pull request on Gleanvolt (skills folder, `skills/README.md` row, lint passing). Not published to
   Agensi yet.
2. Ask the friend which dongle they have; settle the connection.
3. The trial: a fresh session follows the skill and builds `goodwe-inverter` from GoodWe's documentation, then the
   two lendings above, ending in a pull request on gleanvolt-inverters. The skill is fixed as it goes.
4. The maintainer reviews and merges both. The GoodWe plugin is released, and the skill published to Agensi (after
   1.5 is released), only on his explicit yes.

## Left to the builder

- The skill's wording, and how much of the package README it repeats rather than links to.
- Which GoodWe registers, scales and signs, from GoodWe's document and checked on the device.
- Whether the GoodWe driver needs anything the SolaX and Huawei drivers don't (e.g. repeating a mode write).
- The GoodWe page port: the next free one across every plugin repo's `plugins.json`.
