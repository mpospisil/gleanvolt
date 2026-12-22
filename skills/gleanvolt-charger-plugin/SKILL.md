---
name: gleanvolt-charger-plugin
description: Write a Gleanvolt charger plugin for an EV charger (wallbox) Gleanvolt doesn't support yet, and hand it in as a pull request to gleanvolt-chargers. Takes a user who has never used .NET from checking that the charger can be controlled on the local network at all, through its register map or API, reading in dry run and comparing with the charger's app, to the current setpoint, pause, stop and start, tested and marked verified or expected. Works with the charger on the user's network, elsewhere (a friend's) through rounds with a lent computer, or from the manufacturer's documentation only, with no charger at hand. Use when the user's charger or wallbox isn't supported by Gleanvolt, or is listed only as expected and they want it verified, or they ask to write, add or support a charger plugin, a wallbox brand or a model for Gleanvolt.
compatibility: Needs a shell on a computer with internet access to github.com, nuget.org and ghcr.io, and a GitHub account. The charger reachable over the network, a person at it, or neither (documentation only). Installs the .NET SDK and git if missing.
metadata:
  version: "1.0.0"
  gleanvolt-min: "1.5"
  homepage: https://github.com/mpospisil/gleanvolt
  manual: https://mpospisil.github.io/gleanvolt/latest/en/
---

# Write a charger plugin for Gleanvolt

Gleanvolt is a self-hosted controller that charges an electric car from solar panels. It talks to no charger
itself: a **charger plugin**, a small separate program for one charger family, reads the charger whenever Gleanvolt
asks (every few seconds) and carries out its commands: **set the current**, and **allow or stop charging**. The
plugins live in [gleanvolt-chargers](https://github.com/mpospisil/gleanvolt-chargers), one folder each: `solax/`,
`huawei/`, `goe/` and `shelly/` today.

You write a plugin for the user's charger, prove it on that charger where there is one, and open a **pull
request** on `mpospisil/gleanvolt-chargers`. The maintainer reviews it and releases it; you release nothing. The
user is probably not a developer: you do the technical work, and they give you what only they can.

| The user gives | When |
|---|---|
| The charger's make, exact model, firmware, and whether they (or a friend) have one | Step 1 |
| Anything only they or their installer can switch on (a setting, a licence) | Step 2 |
| Its IP address, and that it's fixed in the router | Step 3 |
| What the **charger's app** shows (screenshots or numbers), at the moments you name | Steps 7 and 9 |
| An explicit **yes** before each first real command, with a car plugged in and the app open | Step 9 |

Sources of truth, which this skill links to and doesn't replace: the
[Gleanvolt.Chargers.Hosting README](https://github.com/mpospisil/gleanvolt/blob/main/src/Gleanvolt.Chargers.Hosting/README.md)
(the package a plugin is built on), [the charger kind](https://github.com/mpospisil/gleanvolt/blob/main/docs/WRITING_A_PLUGIN.md#the-charger-kind)
(the contract: statuses, pause, stop and start, limits), and the four plugins already there. If they disagree with
this skill, follow them and tell the user the skill is out of date.

Each step starts with its goal in one line. An experienced user can skim the rest, but **the order and the checks
are the same for everybody**: they protect someone's car, charger and fuse box.

## Rules

- **The order is fixed.** Supported already? → controllable locally? → reachable → the map → set up → read only →
  compare with the charger's app → record → commands → the repo's standard → pull request. **Nothing is sent to the
  charger until the readings match the app** (step 7). If the user asks to skip ahead ("just set 16 A, we'll fix
  the readings later"), say no: a command built on a wrong status or a wrong unit can stop a car that should charge,
  or charge one that should wait, without anyone noticing. Offer the quickest way to readings that match, and remind them that
  meanwhile the car charges as it always did, from the charger's own app or button: the plugin in dry run changes
  nothing. Step 7's states can be done in separate sittings.
- **The first real command of each kind needs the user's explicit yes**, given with a car plugged in and someone
  watching the charger's app. A "yes" earlier in the conversation doesn't cover a later command. On the elsewhere
  route the charger isn't the user's: its owner agrees before the round, and watches.
- **What the plugin holds is refreshed only while Gleanvolt asks.** Some chargers fall back on their own when their
  controller goes quiet (a "validity time" and a "safe current"). Refresh the plugin's setpoint, pause or stop on
  Gleanvolt's reads, never from a timer of the plugin's own, so that Gleanvolt going away lets the charger fall
  back. **In dry run nothing is written**, the refresh included: inject `GleanvoltSession` and write only when
  `session.Welcome is { DryRun: false }`, which also writes nothing before the first welcome (`alfen/`'s
  `RefreshAsync` does this).
- **Never above the installation's limit.** Gleanvolt never sends more than the hello's `maxCurrentAmps`; the plugin
  never writes more than the charger or its breaker setting allows either.
- **Never call something verified that didn't run on a charger.** Documentation only always ends **expected**.
- **Don't invent registers or fields.** Every address, type, unit and scale has a source you can name (step 4), and
  the manufacturer's document beats a community map.
- **Only the plugin talks to the charger.** Many chargers serve one client, and two controllers fight: while
  testing, anything else that controls or reads it (Home Assistant, evcc, an energy manager, a load balancer) is
  switched off first. Don't open your own connection alongside the plugin. A plain check that a port answers is
  fine.
- **Say what you will run before you run it,** especially `sudo`. If `sudo` asks for a password you can't type, give
  the user the commands to run in a terminal of their own, and wait. **Never type or ask for a password, recovery
  key or API key**, and never pipe a downloaded script into a shell.
- **Here, test against a separate test Gleanvolt, never the user's own** (step 7), in **charge control dry run**
  until step 9 says otherwise. An unpaired plugin may knock on the user's real Gleanvolt too: accept it only on the
  test one, and **Reject** it on the real one.

## Three routes

Ask which applies, unless the user has already said.

- **Here:** this computer is on the charger's network, and the user can plug a car in and look at the charger's app
  while you work. Steps 7–9 are live.
- **Elsewhere:** the charger is somewhere you can't reach, typically a friend's. The user lends a computer (a
  Raspberry Pi is typical) with Gleanvolt and the plugin on it, and the person at the charger does a few simple
  things and sends the results back. Steps 7 and 9 become **rounds**: build, lend, get the results back, fix,
  repeat. What the person at the charger does is in [references/at-the-device.md](references/at-the-device.md),
  written for someone who isn't technical: give them that page's round, filled in. Each round needs the car at home
  for a while.
- **Documentation only:** nobody here has the charger. You build from the manufacturer's document: steps 1, 2, 4,
  5, 6, 8 (test data from the document, labelled **synthetic**), the tested half of 9, 10 and 11. Step 3, step 7
  and the live half of step 9 are skipped, and the plugin, its README, the repo's table and the pull request say
  **expected**. If the plugin can start without its charger, still run it once against a test Gleanvolt (step 7's
  setup, without the inverter: the hello and the page need no cycle) to check its hello is accepted and its page
  shows.

## 1. Is it supported already, or nearly?

*Goal: don't write a plugin that exists.*

Ask for the make, the exact model and the firmware if they know it. Then read the
[gleanvolt-chargers README](https://github.com/mpospisil/gleanvolt-chargers#readme) table, each plugin's README
"Models" section, and the open pull requests (`gh pr list -R mpospisil/gleanvolt-chargers`).

- **Listed as verified:** it's supported. Point them to the manual's
  [Charger](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/charger/) page; this skill is done.
- **Listed as expected:** it should work, but nobody has run it on one. If they have one, offer to verify it: steps
  5 and 7–9 on the existing plugin (9 only if they want the commands tried), then the plugin's README and the repo's
  table say verified for that model, and a pull request (branch `<plugin>-verify-<model>`, commits `<plugin>: …`)
  adds the recordings as test data. Nothing else in step 10 applies. If their real Gleanvolt already runs this
  plugin, stop that plugin for the test: the charger may serve one client, and the page ports would collide.
- **The family is there but not this model:** extend that plugin, in its folder. Steps 2–11 apply to the change.
- **Someone has an open pull request for it:** tell the user; helping test that one is faster.
- **Otherwise:** a new plugin. Go on.

## 2. Can Gleanvolt control it, on the local network?

*Goal: an interface on the local network that both reads the charger and sets its current, or pauses and starts
it.*

Find out from the manufacturer's documents and what other open-source projects use for this model. Fill in the
first part of [references/charger-interface.md](references/charger-interface.md): its table says which kinds are
usable, and which plugin each starts from.

**Stop here** if it's cloud-only, read-only locally, OCPP-only, radio to a hub, or a hub that runs its own surplus
regulation that can't be switched off. That page has two real examples (a charger that only speaks radio to its
router, and one whose local API only reads). The examples are dated: check quickly that nothing has changed (a
documented local API in newer firmware) before you stop on one. Tell the user what would make it possible (a newer
model or firmware, a gateway, an OCPP plugin for Gleanvolt). Search for an existing issue
(`gh issue list -R mpospisil/gleanvolt --search "<brand>" --state all`); if there's none, offer to open one that
says what the charger speaks, with links. Don't build a workaround on an undocumented endpoint, and don't offer one
through Home Assistant either: that isn't a plugin. Controlling the **car's** charging current through the car's
own API is a different kind of plugin (gleanvolt-cars), not this skill.

Note anything that must be switched on before the interface answers: a setting in the app, a licence, an
installer's tool. Ask the user whether they can do it; it goes first in the plugin's README either way.

## 3. Can Gleanvolt reach it?

*Goal: the charger answers on the network.* (Here; elsewhere it's checked in round 1; documentation only, skip.)

The address is fixed in the router, and the port answers (`nc -zv <address> <port>`, or PowerShell's
`Test-NetConnection <address> -Port <port>`). These check TCP only: for a UDP protocol, send the protocol's own
read-only identify or status request once, before the plugin runs. If it doesn't answer, check step 2's switch-on
list before anything else.

## 4. The map

*Goal: every value the plugin reads or writes, with its source, and how the charger takes commands.*

Fill in the rest of [references/charger-interface.md](references/charger-interface.md): what Gleanvolt needs, one
row per register or field, and the commands table. Settle these here, because they decide the design:

- **The status map** to OCPP's statuses. `suspendedEv` and `finishing` tell Gleanvolt the car is done: never use
  them for a car that waits, or that Gleanvolt or the charger holds (that's `preparing` or `suspendedEvse`).
- **The applied maximum:** report it as `maxCurrentAmps` only if it's the charger's own limit (its breaker or
  installer setting). If it follows the plugin's setpoint (Alfen's does), leave it out: Gleanvolt would take it as a
  ceiling and never raise the current.
- **The setpoint's unit:** amps, or power per phase (convert at the welcome's `nominalVoltage`, as `huawei/` does).
- **Below the minimum:** does the charger pause at 0 A, refuse, or clamp? If it can't pause, the plugin pauses with
  the charger's own stop and **remembers it**, so the next setpoint of 6 A or more resumes (`goe/` does this).
- **Stop and start:** a register or field, or none, in which case a stop is a held pause the plugin remembers.
- **When its controller keeps polling after a stop, and when its controller goes quiet:** Gleanvolt reads the
  charger on every poll (every 5 s by default), whether a mode runs or not, but only on polls where the inverter reads too: no inverter
  reading, no cycle, no charger read. A charger that falls back on its own (a
  validity time) needs the plugin's state rewritten on each of those reads; one that keeps the last setpoint for ever
  needs nothing more. The plugin doesn't change the charger's own fallback settings (they're the owner's or the
  installer's); the README says what the owner gets in each case, what to set as the fallback, and a validity time
  well above the poll interval.
- **What varies by installation** (the maximum current, the phases): if the documentation can't fix it, it's a
  setting on the plugin's page that `Capabilities` reads, as `solax/` does for its phases.
- **One client or several**, and whether its phases are switchable (the plugin doesn't switch them; Gleanvolt has no
  such command yet).

If a source is missing for something Gleanvolt needs, say so and stop that part. **Documentation only:** where the
manufacturer's document is silent or contradicts itself (a word order, an address offset, what 0 A does) and there's
no charger to decide, don't stop: take the reading the community sources agree on, test it, and list it in the pull
request as a decision for the maintainer. An owner-side step (a licence, an installer setting) goes into the README.

## 5. Set up this computer

*Goal: a machine that builds and tests the existing plugins, before you write anything new.*

1. **git**, and the **GitHub CLI** (`gh`) signed in to the user's account (`gh auth login`, which they complete in
   their browser).
2. The **.NET SDK** whose major version matches the plugins' `TargetFramework` (`Directory.Build.props`: `net10.0`
   is .NET 10), installed as Microsoft's [install page](https://learn.microsoft.com/dotnet/core/install/) says for
   this OS. Say what you'll run before any `sudo`.
3. **Fork and clone:** `gh repo fork mpospisil/gleanvolt-chargers --clone`, then a branch named for the plugin
   (`git switch -c alfen`). The maintainer, or someone with write access, uses a branch of the repo instead.
4. **Elsewhere route:** Docker with `buildx` on this computer, and Gleanvolt on the lent computer as the manual's
   [Docker](https://mpospisil.github.io/gleanvolt/latest/en/installation/docker/) page says.
5. **Prove the machine works:** `dotnet test` on each plugin's `.slnx` (CI runs
   `dotnet test <name>/Gleanvolt.Plugin.<Project>.slnx -c Release`). Every test passes before you write anything.

The SDK's version is pinned for the whole repo (`GleanvoltSdkVersion` in `Directory.Build.props`). Use it as it is;
if the plugin needs something newer, ask in the pull request.

## 6. Start from the closest plugin, reading only

*Goal: a plugin that connects, reads, and writes nothing.*

Copy the folder that talks to the charger the same way (step 2's table):

| The charger speaks | Copy |
|---|---|
| Modbus TCP, setpoint in amps | `solax/` |
| Modbus TCP, setpoint in amps, falls back on its own when its controller goes quiet | `alfen/` |
| Modbus TCP, setpoint in power | `huawei/` |
| HTTP | `goe/` |
| JSON-RPC | `shelly/` |

If it has no pause or no start/stop of its own, take `goe/`'s remembered pause into your copy in step 9.

Rename everything: the folder (`<brand>`), the `.slnx`, the projects and namespaces (`Gleanvolt.Plugin.<Brand>` and
`.Tests`), the classes, and the `PluginInfo` in `Program.cs`: provider id (`<brand>-<model>`, e.g. `alfen-eve`),
name, configuration section (`<Brand>`), the page port (step 10), the charger's default port. Remove what's the
other brand's: its driver, its map and its page texts' content. Adapt the page's **Search**: it scans the network
for the port and recognises the family by reading its model (step 4).

Write `Capabilities` from the documentation: minimum and maximum current, phases, `pauseCurrentAmps`. Write
`ReadAsync` for **reading only**: status, power, the applied maximum. `SetCurrentAsync` and
`SetChargingAllowedAsync` throw for now. Unit tests run against `FakeModbusServer` (or a fake `HttpMessageHandler`,
as `goe/` does) with the values from your map, and through `PluginHarness`, whose `ConnectAsync` returns a
`ChargerTestHub` that checks the contract. `dotnet test` passes.

## 7. Read the real charger and compare with its app

*Goal: readings that match the app, in every state that matters.* (Here and elsewhere.)

**Here: a test Gleanvolt from the release zip.** Download the zip for this computer from the latest release
(`gh release view -R mpospisil/gleanvolt`): `gleanvolt-<version>-linux-x64.zip`, `linux-arm64` or `win-x64`. Unzip
it into a new folder, say `gleanvolt-test`, and start it there on port **8190**, in the user's time zone, **in
charge control dry run**, with no Solcast key. It runs in a loop because Gleanvolt's **Restart** button exits with
code 75:

```sh
# Linux, in gleanvolt-test/linux-x64
while :; do ./Gleanvolt.Worker --Web:Port=8190 --Controller:TimeZone=Europe/Prague --ChargeControl:DryRun=true; [ $? -eq 75 ] || break; done
```

```powershell
# Windows, in gleanvolt-test\win-x64
do { .\Gleanvolt.Worker.exe --Web:Port=8190 --Controller:TimeZone=Europe/Prague --ChargeControl:DryRun=true } while ($LASTEXITCODE -eq 75)
```

In a terminal of its own. On macOS, or if the user prefers Docker:
`docker run -d --name gleanvolt-test --restart unless-stopped -p 8190:8090 -e TZ=Europe/Prague -e ChargeControl__DryRun=true -v gleanvolt-test:/app/data ghcr.io/mpospisil/gleanvolt:<version>`.
The user opens **`http://localhost:8190`**, sets a password, **finishes the wizard** (skipping the devices) and lets
it restart. Until that restart Gleanvolt is in **setup mode**, and once the password is set it redirects a plugin's
pairing to `/wizard` ([gleanvolt#576](https://github.com/mpospisil/gleanvolt/issues/576)): an **Accept** then never
reaches the plugin. Set
**Maximum current (A)** and **Phases** on **Settings → Car** within what the charger supplies, **Save**, and
**Restart** under **Settings → System** (the car's details are read at start), or its hello is refused with the
setting named (the manual's
[Charger refused](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/charger-refused/) page).

**The test Gleanvolt needs an inverter reading**, or it never reads the charger and starts no mode: no inverter
reading, no cycle. Borrow the owner's own inverter plugin for the test. Many inverters serve one Modbus client, so
first stop it where it runs for their real Gleanvolt, the way it was started (`docker stop <container>`, or
`sudo systemctl stop gleanvolt-plugin-<name>`; say what you'll run). Their real Gleanvolt is blind to the inverter
until it's back, so pick a time with no charge planned. Download the same plugin's release zip into a folder of its
own (its README says where), and run it with `--Gleanvolt:Endpoint=http://localhost:8190`; accept it on the test
Gleanvolt and give it the inverter's address. After the test, stop it and start the real one again (step 11). No
inverter plugin for their inverter: stop and ask (a simulated inverter is planned,
[gleanvolt-inverters#4](https://github.com/mpospisil/gleanvolt-inverters/issues/4)).

**Start the plugin only after the wizard, the car and the restart**, once the test Gleanvolt is out of setup mode:
`curl -s -o /dev/null -w "%{http_code}\n" -X POST -H 'Content-Type: application/json' -d '{}' http://localhost:8190/providers/pairing`
answers **400**; a **302** means it's still in setup mode. Then the plugin runs from source
(`dotnet run --project <brand>/src/Gleanvolt.Plugin.<Brand> -- --Gleanvolt:Endpoint=http://localhost:8190`), is
accepted under **Settings → Plugins** (check its pairing code against the plugin's log), and given the charger's
address on its own page (the manual's
[Plugins](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/plugins/) page).

- **The page opens from Gleanvolt:** **Open** beside the Charger row under **Settings → Plugins**. Opened directly
  at `localhost:<page port>`, it only says "Open this page from Gleanvolt", and before pairing it shows the pairing
  code alone.
- **Accepted, and nothing connects:** the plugin's log says "accepted the provider <id>" when it worked. If it says
  "Lost Gleanvolt … looking again" or "Found no Gleanvolt to pair with yet" instead, check the `curl` above: a 302
  is setup mode, so finish the wizard and restart, and accept the new request it then makes. Once paired, the
  plugin keeps its token, and restarting either side doesn't ask again.

**Elsewhere:** the plugin as an image for the lent computer,
`docker build --platform linux/arm64 -f docker/Dockerfile --build-arg PLUGIN=<Project> --build-arg PORT=<page port> -t gleanvolt-plugin-<brand> .`
(`linux/amd64` for a PC), moved with `docker save gleanvolt-plugin-<brand> | ssh <user>@<pi> docker load`, run as
the other plugins' READMEs say. `CHARGE_CONTROL_DRY_RUN=true` in the compose install's `.env` (the compose file
maps it to `ChargeControl__DryRun`; a `ChargeControl__DryRun` line in `.env` is ignored), then check the plugin's
page says dry run before the computer leaves. Round 1 of the handout.

Compare three states, each against the app **at the same moment**:

| State | What must match |
|---|---|
| No car | `available`, 0 W |
| Car plugged in, not charging (the car's timer, or paused in the app) | `preparing` or `suspendedEvse`, never `suspendedEv` unless the car is full; 0 W |
| Car charging | `charging`; power as the app, within a few percent; the applied maximum as the app's |

A wrong status, a factor of 10 or 1000, power per phase taken as the total, or a value that never moves is a bug in
the map. Fix it, then compare **all three** again. Ask for the app's actual numbers and the exact state it names, not "about right" or
"it shows something".

**Don't go on to step 9 until all three match.**

## 8. Record it

*Goal: the charger's own answers as test data.*

Here and elsewhere: on the plugin's page, **Recording for testers → Start recording**, in each of step 7's states,
then **Download**. Turn what the charger answered into the values your `FakeModbusServer` (or fake handler) serves,
one test per state, asserting what the app showed. **Remove the serial number**, keep the model.

Documentation only: the same tests, with values from the manufacturer's document (its examples, where it has them),
each test saying **synthetic** and the section it comes from.

## 9. The commands: current, pause, stop and start

*Goal: each command, tested, and tried on the charger where there is one.*

Only after step 7 passed (or, documentation only, after step 8). In code and tests first:

- **The setpoint** in the charger's unit, never above the charger's maximum.
- **Below the minimum is a pause**: the session stays open, and the reading says `currentAmps` 0 and
  `chargingAllowed` true (the contract). The next setpoint at or above the minimum resumes, the setpoint first.
- **Stop and start** (`SetChargingAllowedAsync`) never touch the setpoint, and **a start while paused stays
  paused**.
- **The refresh** (step 4): if the charger falls back on its own, `ReadAsync` rewrites the plugin's last commanded
  state; nothing is written **before Gleanvolt's first command** after the plugin starts, and **nothing in dry run**.
- Tests for each, against the fake, and through `PluginHarness`: the setpoint written, a pause and its resume, a
  start while paused, a stop held across reads, nothing written before the first command. `PluginHarness` has no
  dry-run switch yet: for the dry-run test, start the hub yourself with
  `ChargerTestHub.StartAsync(new ChargerTestHubOptions { DryRun = true, Limits = … })` and connect the plugin the way
  `PluginHarness.ConnectAsync` does (read its source in `Gleanvolt.Providers.Testing`).

Then **on the charger** (here and elsewhere), with the user's explicit yes, a car plugged in and the app open:
restart the test Gleanvolt without `--ChargeControl:DryRun=true` (round 2 on the elsewhere route). On **Charging
plan**, tab **Fast (no battery)**, press **Charge at maximum**: the car charges at **Maximum current (A)**. A lower
current: lower **Maximum current (A)** on **Settings → Car**, **Save**, **Restart** under **Settings → System**;
the mode resumes at the new limit. The **Off** button in the page's top box: the car stops, and stays stopped for
two minutes. **Charge at maximum** again: it charges again. Check each in the app. Then **Off**, and dry run back
on.

A command the user can't try, or doesn't want to (no car at home, documentation only), ships with its tests passing
and is marked **expected** in the plugin's README and the repo's table.

## 10. Bring it up to the repo's standard

*Goal: a folder the maintainer can merge as it is.*

- **Page text in English and Czech:** `Resources/PageText.resx` and `PageText.cs.resx`, every string in both. Write
  plain Czech and say in the pull request that it needs checking, unless the user can help.
- **The plugin's README**, in `huawei/README.md`'s format: what it is, **verified** or **expected** at the top with
  the reason, before you start (anything step 2 found must be switched on goes first), run it, set it up, what it
  does to the charger (step 4's fallback and stop behaviour in plain words), settings, and the map's sources. If the
  plugin holds a stop while Gleanvolt runs (step 4's refresh), "What it does" says so in one plain sentence: **Off**
  in Gleanvolt keeps the car stopped, plugging in doesn't start a charge by itself, and the owner picks a mode or
  stops Gleanvolt to charge. The manual says Off hands the charger back, so without that sentence owners will
  report it as a bug.
- **`plugins.json`:** `{ "name": "<brand>", "project": "<Brand>", "section": "<Brand>", "port": <port>,
  "kind": "charger", "winget": false }`. The page port is one **no Gleanvolt plugin uses**, in any repo, since they
  can run on one machine; take the next above the highest in use. In `gleanvolt-chargers`, `gleanvolt-inverters`,
  `gleanvolt-cars` and `gleanvolt-feeds`, read `plugins.json`
  (`gh api repos/mpospisil/<repo>/contents/plugins.json -H "Accept: application/vnd.github.raw"`), the README's
  table of ports (sample plugins are there and not in `plugins.json`), and the open pull requests
  (`gh pr list -R mpospisil/<repo>`, then `gh pr diff <n> -R mpospisil/<repo>`). Gleanvolt itself uses 8090, the
  test Gleanvolt 8190.
- **`Gleanvolt.Chargers.slnx`**, the repo's whole-solution file: the plugin's two projects, like the others.
- **The repo README's two tables:** **The plugins** (verified or expected) and **Images and pages** (over what, the
  image, the page port).
- **`THIRD-PARTY-NOTICES.md`:** the map's sources.
- **`.github/workflows/ci.yml`:** a line in both matrices (`test`: name, project; `image`: name, project, section,
  port), like the others. Without them CI stays green without ever building the plugin.
- `dotnet test` passes for the plugin, and for the others you touched.

## 11. Open the pull request

*Goal: a pull request the maintainer can judge without asking.*

Commit (messages start with the plugin's name, `alfen: …`), push, and `gh pr create -R mpospisil/gleanvolt-chargers`.
The description says:

- the make, model and firmware, and the route (here, elsewhere, documentation only);
- what's **verified** on that charger, and what's **expected**, and why;
- which test data is real and which synthetic;
- the map's sources, and where they disagreed;
- the fallback and stop behaviour, and what it costs the owner (what **Off** does with this charger);
- anything the maintainer must decide (a newer SDK, a value you weren't sure of).

Then tell the user it's in review, and that the maintainer releases it. Before you finish, here: the mode is **Off**,
dry run as the user wants it, nothing else is left switched off that they switched off for the test. **Give the
charger back:** Off and Gleanvolt's shutdown both stop the charger, and on some chargers a stop outlasts the
plugin. Once the test Gleanvolt and the plugin are stopped, check in the charger's app that it's back as the owner
had it (allowed to charge, its own current), and set it back there if not. **Give the inverter back:** stop the
borrowed inverter plugin, start the owner's real one again, and check their real Gleanvolt's Overview shows the
inverter's readings. If the user agrees, stop the test Gleanvolt and delete its folder (with Docker, `docker rm -f gleanvolt-test` and
`docker volume rm gleanvolt-test`), and check no request from the plugin waits on their real Gleanvolt's
**Settings → Plugins**.

## When to stop and ask

- No local control (step 2), or only through an undocumented endpoint.
- A licence or installer step the owner can't do.
- The manufacturer's document and a community map disagree on an address, a unit or a scale, and there's no charger
  to decide.
- The charger can't pause without ending the session.
- Something the contract can't express (the charger needs phases switched, or takes only power with no way to
  convert).
- The readings still don't match the app after two rounds of fixes.
- The user asks to send a command before the readings match.
- The plugin needs a newer SDK than the repo pins.
