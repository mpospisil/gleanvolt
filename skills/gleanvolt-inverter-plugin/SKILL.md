---
name: gleanvolt-inverter-plugin
description: Write a Gleanvolt inverter plugin for a solar inverter Gleanvolt doesn't support yet, prove it on the real device, and hand it in as a pull request to gleanvolt-inverters. Takes a user who has never used .NET from finding the inverter's Modbus registers, through reading in dry run and comparing with the manufacturer's app, to the battery hold and export control, tested and marked verified or expected. Works with the inverter on the user's own network, or somewhere else (a friend's) through rounds with a lent computer. Use when the user's inverter isn't supported by Gleanvolt, or they ask to write, add or support an inverter plugin, an inverter brand or a model for Gleanvolt.
compatibility: Needs a shell on a computer with internet access to github.com, nuget.org and ghcr.io, a GitHub account, and either the inverter reachable over the network or a person at it. Installs the .NET SDK and git if missing.
metadata:
  version: "1.1.0"
  gleanvolt-min: "1.5"
  homepage: https://github.com/mpospisil/gleanvolt
  manual: https://mpospisil.github.io/gleanvolt/latest/en/
---

# Write an inverter plugin for Gleanvolt

Gleanvolt is a self-hosted controller that charges an electric car from solar panels. Since 1.5 it talks to no
inverter itself: an **inverter plugin**, a small separate program for one inverter family, reads the inverter on
every poll (every 5 s) and carries out Gleanvolt's two commands, **hold the home battery** and **switch grid export**.
The plugins live in [gleanvolt-inverters](https://github.com/mpospisil/gleanvolt-inverters), one folder each.

You write a plugin for the user's inverter, prove it on that inverter, and open a **pull request** on
`mpospisil/gleanvolt-inverters`. The maintainer reviews it and releases it (an image, a `.deb`, a zip); you release
nothing. The user is probably not a developer: you do the technical work, and they give you what only they can.

| The user gives | When |
|---|---|
| The inverter's make, model, firmware and network module (dongle, data logger) | Step 1 |
| Its IP address, and that it's fixed in the router | Step 2 |
| What the **manufacturer's app** shows (screenshots or numbers), at the moments you name | Steps 6–8 |
| An explicit **yes** before each first real write, while someone watches that app | Step 8 |

Sources of truth, which this skill links to and doesn't replace:
the [Gleanvolt.Inverters.Hosting README](https://github.com/mpospisil/gleanvolt/blob/main/src/Gleanvolt.Inverters.Hosting/README.md)
(the package a plugin is built on, and its rules),
[the inverter kind](https://github.com/mpospisil/gleanvolt/blob/main/docs/WRITING_A_PLUGIN.md#the-inverter-kind) (the
contract), and the two plugins already there, `solax-inverter` and `huawei-inverter`. If they disagree with this
skill, follow them and tell the user that the skill is out of date.

Each step starts with its goal in one line. An experienced user can skim the rest, but **the order and the checks
are the same for everybody**: they protect someone's inverter and battery.

## Rules

- **The order is fixed.** Reach the device → find the registers → set up → read only → compare with the
  manufacturer's app → record → writes → the repo's standard → pull request. **Nothing is written to the inverter
  until the readings match the app** (step 6). If the user asks to skip ahead ("just turn the hold on, we'll fix the
  numbers later"), say no, explain that a hold built on wrong readings can drain or block their battery without
  anyone noticing, and offer the quickest way to readings that match.
- **The first real write of each kind (battery hold, export) needs the user's explicit yes**, given while someone
  watches the manufacturer's app. A "yes" earlier in the conversation doesn't cover a later write. On the
  elsewhere route the inverter isn't the user's: its owner agrees before the round (the handout says what will
  switch), and makes the switch themselves, watching their app.
- **What the plugin holds must end on its own if Gleanvolt goes away**, and a command in **dry run writes nothing**.
  These are the package's rules; step 8 says how.
- **Never call something verified that didn't run on the device.** A write the user's site can't trigger ships with
  its tests passing and is marked **expected** (step 8).
- **Don't invent registers.** Every address, type, scale and sign has a source you can name (step 3).
- **Only the plugin talks to the inverter.** Many inverters and their dongles serve one Modbus client: while
  testing, anything else reading it (Home Assistant, evcc, a monitoring script) is stopped first. Don't open your
  own Modbus connection alongside the plugin. A plain check that a port answers is fine.
- **Say what you will run before you run it,** especially `sudo`. If `sudo` asks for a password you can't type,
  give the user the complete commands to run in a terminal of their own, and wait. **Never type or ask for a
  password, recovery key or API key**, and never pipe a downloaded script into a shell.
- **Here, test against a separate test Gleanvolt, never the user's own.** Step 6 starts one from the release zip on
  this computer. Nothing from a half-built plugin lands in the user's history or settings, and the battery hold's
  settings can be set on its command line. An unpaired plugin may still knock on the user's real Gleanvolt while the
  test one doesn't answer (`--Gleanvolt:Endpoint` is only where it looks first): start the plugin once the test
  Gleanvolt answers, accept it only there after checking the code, and **Reject** any request from it on the real one.
- **Gleanvolt runs in dry run while you test.** Battery hold and export control each have their own dry run; both
  stay on until step 8 says otherwise.

## Two routes: the inverter is here, or elsewhere

Ask which applies, unless the user has already said.

- **Here:** this computer is on the same network as the inverter, and the user can look at the manufacturer's app
  while you work. Steps 6–8 are live: you read, they look, you compare on the spot.
- **Elsewhere:** the inverter is somewhere you can't reach, typically a friend's. The user lends a computer (a
  Raspberry Pi is typical) with Gleanvolt and the plugin on it, and the person at the inverter does a few simple
  things and sends the results back. Steps 6–8 become **rounds**: build, lend, get the results back, fix, repeat.
  What the person at the inverter does each round is in
  [references/at-the-device.md](references/at-the-device.md), written for someone who isn't technical: give them
  that page's round, filled in. The user and the lender are often the same person. **Mind the season:** each round
  needs a sunny midday with the battery charging and the house exporting. In winter that can take weeks, so lend
  the computer until it has happened, not for a fixed number of days.

## 1. Is it supported already, or nearly?

*Goal: don't write a plugin that exists.*

Ask for the make, the exact model, the firmware if they know it, and the network module (the dongle or data logger,
and its model). Then read the [gleanvolt-inverters README](https://github.com/mpospisil/gleanvolt-inverters#readme)
table, each plugin's README "Models" section, and the open pull requests
(`gh pr list -R mpospisil/gleanvolt-inverters`).

- **The model is listed as verified:** it's supported. Point them to the manual's
  [Inverter](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/inverter/) page; this skill is done.
- **The model is listed as expected:** it should work, but nobody has run it on one. Set it up the same way, then
  offer to verify it: steps 6 and 7 on the existing plugin (compare with the app, two snapshots), and a pull
  request that adds the snapshots as fixtures and marks the model verified in the plugin's README. Writes (step 8)
  only if the user wants to and the site can trigger them.
- **The family is there but not this model** (another SolaX X3, another SUN2000): extend that plugin, in its folder,
  instead of starting a new one. Steps 3–10 still apply, to the change.
- **Someone has an open pull request for it:** tell the user; helping test that one is faster.
- **Otherwise:** a new plugin. Go on.

## 2. Can Gleanvolt reach it?

*Goal: the inverter answers **Modbus TCP**, the only way a plugin talks to an inverter today.*

Find out from the manufacturer's documentation, the network module's manual, and what other open-source projects
use for this model (step 3's sources). Usually it's port 502, and the unit id is in the same documents. Modbus TCP
often has to be switched on in the module's settings or the vendor's app.

Then check it, here: the address is fixed in the router, and port 502 answers (for example
`nc -zv <address> 502`, or PowerShell's `Test-NetConnection <address> -Port 502`). Elsewhere: it's checked in
round 1.

Network modules differ even within one brand, so check the exact one: for example, owners report GoodWe's
WiFi/LAN Kit-20 answering Modbus TCP on 502 with unit id 247, while GoodWe's older WiFi-only dongles answer only
UDP 8899. On the elsewhere route you can't test the port before round 1, so settle it from the documents and ask the person at
the inverter, before the computer leaves, for the network module's exact model and whether Modbus TCP is switched on
(a photo of its label or its settings page is enough). A wrong guess costs a whole round.

**Stop here if it doesn't speak Modbus TCP**: only something else on the network (GoodWe's older dongles answer
only UDP port 8899, Modbus frames over UDP, which the package doesn't speak), only a cloud API, or only RS485 with
no gateway. Tell the user what would make it possible:

- a newer network module that speaks Modbus TCP, if the vendor has one;
- an RS485-to-Modbus-TCP gateway wired to the inverter's RS485 port, if that port isn't already taken by its
  smart meter or battery (check the installation manual);
- a change to Gleanvolt's plugin package for another way of connecting. Offer to open an issue on
  `mpospisil/gleanvolt` that says what the device speaks, with links.

Don't build a workaround inside the plugin.

## 3. Find the register map

*Goal: every value the plugin reads or writes, with its source.*

Look, in this order: the **manufacturer's own Modbus document** for the model (often called "Modbus protocol",
"interface definition" or "third-party EMS protocol"); then open-source projects that read the same model, such as
[evcc](https://github.com/evcc-io/evcc) (its `templates/definition/meter/` files) and Home Assistant integrations;
then forum reports. Fill in the worksheet in [references/register-map.md](references/register-map.md). It lists what
Gleanvolt needs and how to record each register.

Two things decide the design, so settle them here:

- **The signs.** Gleanvolt wants grid power **positive when importing**, battery power **positive when charging**.
  Write down what the device's own sign is. It's often the other way round, and documents get it wrong; step 6
  checks it on the device.
- **How the battery hold and export switch work.** Is the hold a **timed command** the inverter ends by itself
  (SolaX's remote control), or a **lasting setting** like a maximum discharge power or a work mode (Huawei)? Is export
  switched by a lasting export limit? This picks the starting point in step 5.

If there's no source for something Gleanvolt needs, say so and stop that part: a plugin without a battery hold or
export control is still useful (`Features` says what it has).

## 4. Set up this computer

*Goal: a machine that builds and tests the existing plugins, before you write anything new.*

1. **git**, and the **GitHub CLI** (`gh`) signed in to the user's account (`gh auth login`, which they complete in
   their browser).
2. The **.NET SDK** whose major version matches the plugins' `TargetFramework` (in the repo's
   `Directory.Build.props`: `net10.0` is .NET 10). Install it the way Microsoft's
   [install page](https://learn.microsoft.com/dotnet/core/install/) says for this OS: on Debian, Ubuntu or Raspberry
   Pi OS, Microsoft's package or `dotnet-install`; on Windows, `winget install Microsoft.DotNet.SDK.10`; on macOS, the
   installer. Say what you'll run before any `sudo`.
3. **Fork and clone**: `gh repo fork mpospisil/gleanvolt-inverters --clone`, then a branch named for the plugin,
   for example `git switch -c goodwe-inverter`.
4. **Elsewhere route:** Docker on this computer (with `buildx`, standard in current Docker), to build the plugin's
   image for the lent computer; and Gleanvolt on the lent computer, installed as the manual's
   [Docker](https://mpospisil.github.io/gleanvolt/latest/en/installation/docker/) page or the `gleanvolt-install`
   skill says.
5. **Prove the machine works:** `dotnet test Gleanvolt.Inverters.slnx` from the repo root. Every test passes. If not,
   fix the setup now: nothing you write later can be judged on a machine where the existing tests fail.

The SDK packages' version is pinned for the whole repo (`GleanvoltSdkVersion` in `Directory.Build.props`). Use it
as it is. If the plugin needs something newer, ask in the pull request.

## 5. Start from the closest plugin, reading only

*Goal: a plugin that connects, reads, and writes nothing.*

Copy the folder whose battery hold works like your inverter's (step 3):

| Your inverter's battery hold | Copy |
|---|---|
| A timed command the inverter ends by itself | `solax-inverter/` |
| A lasting setting the plugin must write back | `huawei-inverter/` |

Export control, if the inverter has it, comes from `solax-inverter/` either way (Huawei's has none): take its export
part into your copy in step 8.

Rename everything: the folder (`<brand>-inverter`), the `.slnx`, the projects and namespaces
(`Gleanvolt.Plugin.<Brand>Inverter`, and `.Tests`), the classes, and the `PluginInfo` in `Program.cs`: provider id
(`<brand>-inverter`), name, configuration section (`<Brand>Inverter`), the page port (step 9), and the inverter's
default port. Remove what's the other brand's: its driver, register map, fixtures and its page texts' content.
Adapt the search (`SolaxSearch`, `HuaweiSearch`) behind the page's **Find the inverter** section and its **Search**
button: it scans the network for
the port and recognises your family by reading the model register (step 3) at the default unit id. If the sources
disagree on the unit id, the search tries each of them, and the page lets the owner type it.

Write the driver for **reading only**: solar power, grid power, battery power and state of charge, and the output
per phase if the inverter has it, with the signs Gleanvolt wants. `Features` says no battery hold and no export
control for now. Keep the register snapshot (`IRegisterSnapshotSource`): steps 6–7 depend on it. Unit tests run
against `FakeModbusServer` with the values from your register map. `dotnet test` passes.

## 6. Read the real inverter and compare with the manufacturer's app

*Goal: readings that match the app, in every state that matters.*

**Here: a test Gleanvolt from the release zip.** It needs nothing installed and keeps everything in its own folder.
Download the zip for this computer from the latest release (`gh release view -R mpospisil/gleanvolt`):
`gleanvolt-<version>-linux-x64.zip`, `linux-arm64` or `win-x64`. Unzip it into a new folder, say `gleanvolt-test`,
and start it there on port **8190**, in the user's time zone, with no Solcast key. It runs in a loop because
Gleanvolt's **Restart** button restarts it by exiting with code 75:

```sh
# Linux, in gleanvolt-test/linux-x64
while :; do ./Gleanvolt.Worker --Web:Port=8190 --Controller:TimeZone=Europe/Prague; [ $? -eq 75 ] || break; done
```

```powershell
# Windows, in gleanvolt-test\win-x64
do { .\Gleanvolt.Worker.exe --Web:Port=8190 --Controller:TimeZone=Europe/Prague } while ($LASTEXITCODE -eq 75)
```

Run it in a terminal of its own and leave it open. **macOS** has no zip: there, or if the user already uses Docker,
run the image instead, with a restart policy so the Restart button works:
`docker run -d --name gleanvolt-test --restart unless-stopped -p 8190:8090 -e TZ=Europe/Prague -v gleanvolt-test:/app/data ghcr.io/mpospisil/gleanvolt:<version>`.
The user opens **`http://localhost:8190`** (not `gleanvolt.local`, which may be their real one), sets a password,
skips the devices and lets it restart. **Battery hold and export control stay in dry run.**

The plugin runs from source, once the test Gleanvolt answers
(`dotnet run --project <brand>-inverter/src/Gleanvolt.Plugin.<Brand>Inverter -- --Gleanvolt:Endpoint=http://localhost:8190`).

**Elsewhere:** the lent computer runs Gleanvolt **1.5 or later**, installed as the manual's
[Docker](https://mpospisil.github.io/gleanvolt/latest/en/installation/docker/) page or the `gleanvolt-install`
skill says, and the plugin as an image built for it:

```sh
docker build --platform linux/arm64 -f docker/Dockerfile \
  --build-arg PLUGIN=<Brand>Inverter --build-arg PORT=<page port> -t gleanvolt-plugin-<brand>-inverter .
```

(`linux/amd64` for a PC). It needs Docker's `buildx`, standard in current Docker; the Dockerfile cross-compiles,
so a PC builds the Pi's image at full speed. Move it with
`docker save gleanvolt-plugin-<brand>-inverter | ssh <user>@<pi> docker load`, and run it like the other plugins'
README says (`--network host`, a volume for `/data`). An export price for step 8 goes on too: a grid price plugin,
or fixed export prices on the tariff (the manual's
[Prices](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/export-price/) page). Fixed export prices are
also the quickest way to give the test Gleanvolt one.

The plugin is accepted in Gleanvolt under **Settings → Plugins**, and given the inverter's address on its own page
(the [Plugins](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/plugins/) page of the manual).

Compare at least two states, each against the app **at the same moment**:

| State | What must match |
|---|---|
| Night, battery idle or discharging, house importing | No solar; grid **positive**; battery about 0 or **negative** |
| Sunny midday, battery charging, exporting | Solar as the app; battery **positive**; grid **negative** |

and the state of charge in both. If the inverter has export control, also compare **Inverter's export limit now**
on Gleanvolt's **Grid export** page with the export limit setting in the app: Gleanvolt takes the limit the plugin
reads as the owner's **Maximum export power** and writes it back later, so a wrong scale here (×10, % instead of W)
would later write a limit above the owner's. A difference of a few percent is timing; a wrong sign, a factor of 10, or a value
that never moves is a bug in the map. Fix it, then compare **both** states again: a fix for one can break the other.
Ask for the app's actual numbers, with their signs or arrows, not "about right". Here: you read the plugin's page
and Gleanvolt's Overview, the user reads the app. Elsewhere: round 1 brings back logs, snapshots and screenshots.

**Don't go on to step 8 until both states match.**

## 7. Record it

*Goal: the device's own registers as test fixtures.*

On the plugin's page, **Register snapshot → Download a snapshot** saves what the plugin reads, in both states of
step 6. (**Recording for testers** records 15 minutes of every exchange, for a problem that comes and goes.) Put
them in `tests/.../Fixtures/`, named for the state (`<brand>-night-importing.json`,
`<brand>-battery-charging.json`). **Remove the serial number** whole, as the Huawei fixtures do, and keep the model.
Write the fixtures' `README.md` like `huawei-inverter`'s: a table of each file's state and what it proves, and which
are **real** and which synthetic.

Conformance tests replay them with `ReplayModbusClient` and assert what the user saw in the app: grid positive at
night, battery positive while charging, and so on.

## 8. The writes: battery hold and export control

*Goal: each write the inverter has, tested, and tried on the device where the site allows.*

Only after step 6 passed. For each write, first in code and tests:

- **Dry run writes nothing.** A test asserts no register was written for a dry-run command.
- **The battery hold must end if Gleanvolt goes away.** A timed command: just don't renew it. A lasting setting
  (Huawei's pattern, `HuaweiBatteryHold`): keep the original value in `DeviceStateStore` **before** the write (no
  write if it can't be kept); write it back on release, in `StopAsync`, in `GleanvoltWentQuietAsync` (2 minutes
  without Gleanvolt), and after a crash at the next start; never keep the hold's own value as the original.
- **If the limit has its own on/off switch** (step 3's worksheet), the plugin switches it on to write 0, and on
  `Release` puts both the value and the switch back as they were. With the switch off, the plugin reports no limit
  (`ReadWatts` and `RegisterWatts` null in `InverterExportResult`), so Gleanvolt doesn't take an undefined value as the owner's maximum.
- **Export off** follows SolaX's export control (`SetExportAsync`, targets `On`, `Off`, `Release`, `Maximum`): a
  lasting limit at 0, a note in the data directory that the zero is the plugin's own (so a restarted plugin still
  reports `HoldsExportOff`), and the maximum written back on `Release`, which Gleanvolt sends when the owner unticks
  **Enable export control**. "The maximum" is Gleanvolt's **Maximum export power**, which it takes over from the
  non-zero limit the plugin reads (step 6 checked that reading): the owner's own limit, which may be a grid
  operator's requirement. Never write a bigger one. Going quiet leaves export as it is.
- Tests against `FakeModbusServer` for each of these, plus `InverterPluginHarness` for the plugin as a whole.

Then **on the device, for each write the site can actually trigger**, with the user's explicit yes and someone
watching the app:

- **Export:** on Gleanvolt's [Grid export](https://mpospisil.github.io/gleanvolt/latest/en/using/grid-export/)
  page, with **Enable export control** ticked, untick **Dry run**. Set the **Minimum export price** above the
  current price: export goes off. Set it below: export comes back. Check each in the app, on a sunny day while the
  house exports, and with a price for the current hour. At the end, untick **Enable export control** and check in
  the app that the original limit is back. Needs an export price
  ([Export price](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/export-price/)).
- **Battery hold:** Gleanvolt's **Charging plan** page has a **Battery discharge hold** checkbox that holds the
  battery by hand, with or without a car (see
  [Battery hold](https://mpospisil.github.io/gleanvolt/latest/en/using/battery-hold/)). It shows only with
  `BatteryHold__Enabled=true`, and writes only with `BatteryHold__DryRun=false`. On the test Gleanvolt, stop it
  (Ctrl+C in its terminal) and start it again with `--BatteryHold:Enabled=true --BatteryHold:DryRun=false` added to
  its command; on a lent computer, they go in the compose install's `.env`, then restart Gleanvolt. At night, with the battery carrying the house,
  tick it: the app shows the battery stop discharging. Untick it: discharging resumes, and the setting the hold
  wrote is back to its original in the app. Then start the test Gleanvolt again without those two settings (on a
  lent computer, put `BatteryHold__DryRun` back as the user wants it).

**A write the site can't trigger, or the owner doesn't want tried** (export control with no export price, or
an owner who declines) ships with all its tests passing and is marked
**expected, not verified on hardware** in the plugin's README and the repo's table, as Huawei's is. A feature the
inverter doesn't have is `false` in `Features` and isn't written.

## 9. Bring it up to the repo's standard

*Goal: a folder the maintainer can merge as it is.*

- **Page text in English and Czech:** `Resources/PageText.resx` and `PageText.cs.resx`, every string in both. Ask the
  user for help with the Czech, or write plain Czech and say in the pull request that it needs checking.
- **The plugin's README**, in `huawei-inverter/README.md`'s format: models, before you start, run it, set it up,
  what it does to the inverter, settings. A line at the top says what's **verified** on which model and firmware,
  and what's **expected**.
- **The fixtures' README** (step 7).
- **`plugins.json`:** `{ "name": "<brand>-inverter", "project": "<Brand>Inverter", "section": "<Brand>Inverter",
  "port": <port>, "kind": "inverter", "winget": false }`. The page port is the next free one across **every**
  Gleanvolt plugin repo, since they can run on one machine: read `plugins.json` in `mpospisil/gleanvolt-inverters`,
  `gleanvolt-chargers`, `gleanvolt-cars` and `gleanvolt-feeds`
  (`gh api repos/mpospisil/<repo>/contents/plugins.json -H "Accept: application/vnd.github.raw"`).
- **The repo README's table:** a row for the plugin.
- **`THIRD-PARTY-NOTICES.md`:** the register map's sources, as for SolaX's.
- **`Gleanvolt.Inverters.slnx`** gets the plugin's two projects, and **`.github/workflows/ci.yml`** a line in both
  matrices (`test` and `image`), like the others. Without them CI stays green without ever building the plugin.
- `dotnet test Gleanvolt.Inverters.slnx` passes, the whole repo.

## 10. Open the pull request

*Goal: a pull request the maintainer can judge without asking.*

Commit (messages start with the plugin's name, `goodwe-inverter: …`, as the repo's history does), push to the
user's fork, and `gh pr create -R mpospisil/gleanvolt-inverters`. The description says:

- the make, model, firmware and network module it ran on, and the route (here or elsewhere);
- what's **verified** on that device, and what's **expected**;
- which fixtures are real;
- the register map's sources;
- anything the maintainer must decide (a newer SDK, a register you weren't sure of).

Then tell the user it's in review, and that the maintainer releases it: until then they can keep running the
plugin they built. Before you finish, check that nothing is left held: export on, at the inverter's original limit, the
battery hold released, and on **Grid export**, **Enable export control** and **Dry run** as the user wants them.
Then, if the user agrees, stop the test Gleanvolt (**Stop service** in it, or Ctrl+C in its terminal) and delete its
folder (with Docker, `docker rm -f gleanvolt-test` and `docker volume rm gleanvolt-test`), and check that no request
from the plugin waits on their real Gleanvolt's **Settings → Plugins**.

## When to stop and ask

- The inverter doesn't speak Modbus TCP (step 2).
- No source for a register Gleanvolt needs, and the user has no document (step 3).
- The readings still don't match the app after two rounds of fixes: show the user what differs and ask.
- Something else is connected to the inverter and the user doesn't want to stop it.
- The plugin needs a newer SDK than the repo pins.
- The user asks to write to the inverter before the readings match.
