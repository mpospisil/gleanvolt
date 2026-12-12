---
name: gleanvolt-install
description: Install, update or reinstall Gleanvolt, the solar EV-charging controller, and the plugins for the user's inverter, charger, car and weather, on a Raspberry Pi, a Debian or Ubuntu computer, a Docker host, a NAS or Windows, and check that its web UI answers on port 8090. Use when the user asks to install, set up, update, upgrade or reinstall Gleanvolt or a Gleanvolt plugin, or to find out why a fresh Gleanvolt install doesn't open.
compatibility: Runs shell commands on the machine Gleanvolt goes on (bash on Linux, PowerShell on Windows), or over ssh to it. Needs internet access to github.com, api.github.com and ghcr.io.
metadata:
  version: "1.5.1"
  gleanvolt-min: "1.5"
  homepage: https://github.com/mpospisil/gleanvolt
  manual: https://mpospisil.github.io/gleanvolt/latest/en/
---

# Install Gleanvolt

Gleanvolt is a self-hosted controller that charges an electric car from the user's solar panels. It
has a web UI on port **8090** and talks to no device itself: since Gleanvolt 1.5 it reads the inverter
through an **inverter plugin**, and since 1.4 drives the charger through a **charger plugin**, each a
small separate program. Without the inverter's, Gleanvolt reads nothing; without the charger's, nothing
charges. The car and the weather are optional plugins too.

You install Gleanvolt and the plugins, and check that the web UI answers. The user does the rest in the
browser: set a password, run the setup wizard, accept each plugin and give the inverter's and the charger's
plugins their devices' IP addresses. For that part, use the `gleanvolt-setup` skill if it is installed. Otherwise
follow the manual's install page for the chosen path. Each page goes all the way to the first charge.

The user manual is the source of truth. Each step below links to its page. If the manual and this
skill disagree, follow the manual and tell the user that the skill is out of date.
Czech manual: replace `/en/` with `/cs/` in any link.

## Rules

- **Say what you will run before you run it,** especially anything with `sudo`. If `sudo` asks for a
  password you can't type, give the user the exact commands, complete with any `cd`, to run in a
  terminal of their own, and wait. Don't suggest your own shell passthrough (such as a `!` prefix):
  sudo has no terminal there to ask the password in. Gather the sudo commands into one hand-off where
  you can.
- **Never type a password, recovery key or API key**, and never put one in a command. The user enters
  them in the browser.
- **Don't pipe a downloaded script into a shell.** The manual's one-line installers do exactly that.
  The Linux steps below do the same work one step at a time: download the package, verify its
  checksum and install it with apt.
- **Don't use `docker kill`.** Keep Gleanvolt's restart policy `on-failure`, never `always` or
  `unless-stopped`. See the Docker step.
- **One inverter plugin, one charger plugin, at most one car plugin.** A second plugin of the same kind replaces the first,
  and the new one has to be accepted and set up again.
- **An update restarts Gleanvolt.** The car pauses for as long as that takes. Then the mode that was
  running carries on by itself. If the car is charging, tell the user before you update.

## 1. Find out where it goes, and which plugins

Ask the user, unless it is already clear:

1. **Which computer should run Gleanvolt?** It must stay on day and night, on the same home network as
   the inverter and the charger. If it is not the machine you are running on, ask whether you can reach
   it over ssh (`ssh user@host`). If you can't, give the user the commands and read back what they
   paste.
2. **Is this a new install, or an update of an existing one?** An update is step 7.
3. **Which inverter, which charger and which car?** Each needs its plugin's name:

   | Inverter | Plugin |
   |---|---|
   | SolaX X1/X3 hybrid (Gen4 and later) | `solax-inverter` |
   | Huawei SUN2000 with a battery | `huawei-inverter` |

   | Charger | Plugin |
   |---|---|
   | SolaX X1/X3-HAC, X1/X3-EVC | `solax` |
   | Huawei SCharger-7KS-S0, SCharger-22KT-S0 | `huawei` |
   | go-e Charger (hardware V3 or later) | `goe` |
   | Shelly TopAC Portable EV Charger | `shelly` |

   | Car (optional) | Plugin |
   |---|---|
   | A Volkswagen ID., with the user's VW ID | `volkswagen` |
   | A Škoda, with an API key from the MySkoda app | `skoda` |
   | Audi, SEAT, Cupra or another VW Group car, via the EU Data Act portal (2 to 4 hours behind) | `vwgroup` |

   The car plugin is optional: without one, Gleanvolt charges the same, and a charge is asked for in kWh
   instead of in percent.

   Another inverter or charger has no plugin yet: tell the user, and that Gleanvolt can't read the
   inverter, or charge, without one. The
   manual's [Plugins](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/plugins/) page has the
   current list. Also ask whether they want `openweather`, which records the weather with each charge,
   and, in Czechia, `spotovky`, which brings the spot market's import and export prices.

Then pick the path. This follows
[Which computer should I use?](https://mpospisil.github.io/gleanvolt/latest/en/installation/choosing/):

| The host | Path |
|---|---|
| Raspberry Pi (3B or newer, 64-bit OS), Debian 12+, Ubuntu 22.04+, OpenMediaVault 7 | **A. Linux package** (recommended) |
| A Linux server that already runs Docker with the compose plugin, and the user wants containers | **B. Docker** |
| Synology, QNAP, Unraid, TrueNAS SCALE | **C. NAS** |
| Windows 10 or 11 that is never switched off | **D. Windows** |

If the user has nothing yet, recommend a Raspberry Pi 4 or 5 with Raspberry Pi OS (64-bit). On Windows,
tell them before installing that Gleanvolt and each plugin run in terminal windows and stop when the
windows close, they sign out, or Windows restarts for an update.

## 2. Check the prerequisites

Run the checks for the chosen path and report what you find before installing anything.

**Linux (A, B):**

```bash
uname -m                                   # x86_64 or aarch64. armv7l/armv6l means a 32-bit OS: stop.
getconf LONG_BIT                           # must be 64
. /etc/os-release && echo "$PRETTY_NAME"
[ -d /run/systemd/system ] && echo systemd || echo "no systemd"
ss -ltn 'sport = :8090'                    # only the header line means the port is free
timedatectl show -p Timezone --value       # the host's time zone
dpkg-query -W 'gleanvolt*' 2>/dev/null || echo "gleanvolt not installed"
```

- **32-bit Raspberry Pi OS** (`armv7l`, `LONG_BIT` 32): Gleanvolt won't run. The user has to reflash
  the card with **Raspberry Pi OS (64-bit)** using Raspberry Pi Imager. Stop here.
- **Port 8090 in use:** find out what has it (`sudo ss -ltnp 'sport = :8090'`). It may be an earlier
  Gleanvolt, so treat that as an update. Otherwise ask the user before going further. The Docker and NAS
  paths can use another port (`WEB_PORT`). The Linux package can't be moved without editing its
  settings, so ask the user to free the port.
- **Time zone `Etc/UTC` or `UTC`** on a home machine is usually a forgotten setting. Ask for theirs, e.g.
  `Europe/Prague`. On path A, offer to set it on the host:
  `sudo timedatectl set-timezone Europe/Prague`. On path B it goes into `.env` as `TZ`.
- **Path A needs apt and systemd.** Without systemd (inside a container, WSL without systemd), use
  path B.
- **Gleanvolt already in Docker on this host** (`docker ps -a --filter name=gleanvolt`): don't install
  the Linux package next to it. A plugin in Docker and the same kind of plugin as a package would fight
  over the device. Ask which one the user wants to keep.

**Docker (B) also:**

```bash
docker version --format '{{.Server.Version}} {{.Server.Arch}}'   # amd64 or arm64
docker compose version                                            # the compose plugin must answer
docker ps -a --filter name=gleanvolt                              # existing containers
ls /opt/gleanvolt 2>/dev/null                                     # an existing install
```

If `docker` needs `sudo` on this host, prefix the Docker commands below with it.

**Windows (D), in PowerShell:**

```powershell
[Environment]::Is64BitOperatingSystem                          # must be True
winget --version
Get-NetTCPConnection -LocalPort 8090 -State Listen -ErrorAction SilentlyContinue   # nothing = free
```

## 3. Before installing: the devices

Ask whether **Modbus TCP is on** in the inverter, and in the charger where it needs it (go-e:
**Local HTTP API v2**). It is off from the factory on most models. Without it the
plugins can't reach the inverter or the charger. Installing can go ahead either way.
If the user doesn't know, point them to
[Preparing your inverter and charger](https://mpospisil.github.io/gleanvolt/latest/en/installation/preparing-devices/),
or let the `gleanvolt-setup` skill walk through it after the install. Ask for the devices' IP addresses
if they know them: [Finding your devices](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/finding-devices/).

## 4. Install

### A. Linux package (Raspberry Pi, Debian, Ubuntu)

Manual: [Linux and Raspberry Pi](https://mpospisil.github.io/gleanvolt/latest/en/installation/linux/).

**Gleanvolt.** The manual's one-line installer downloads the `.deb` for the machine's architecture,
checks it against the release's `SHA256SUMS`, and installs it with apt. Do the same steps one at a time,
so each one can be seen:

```bash
arch=$(dpkg --print-architecture)          # amd64 or arm64; armhf is a 32-bit OS: stop
base=https://github.com/mpospisil/gleanvolt/releases/latest/download
work=$(mktemp -d) && chmod 0755 "$work" && cd "$work"

curl -fsSLO "$base/SHA256SUMS"
pkg=$(grep -oE "gleanvolt_[^ *]+_${arch}\.deb" SHA256SUMS)
echo "$pkg"                                # exactly one name, e.g. gleanvolt_1.5.0_arm64.deb

curl -fsSLO "$base/$pkg"
grep -E "[ *]${pkg}\$" SHA256SUMS | sha256sum -c -    # must print "<name>: OK"

sudo apt-get update
sudo DEBIAN_FRONTEND=noninteractive apt-get install -y --allow-downgrades \
  -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold "./$pkg"
```

- If `sha256sum -c` doesn't print `OK`, **stop and install nothing.** Delete the folder and try again
  later.
- To install a specific release instead of the latest, set
  `base=https://github.com/mpospisil/gleanvolt/releases/download/v1.5.0` (with the `v`).
- Download into the `mktemp -d` folder above, not into a private scratch or temp folder of your own.
  apt reads the `.deb` as its unprivileged `_apt` user, so the folder must be world-readable (`0755`).
  Otherwise apt prints a "performed unsandboxed as root" warning.
- `--force-confold` keeps an edited `/etc/gleanvolt/gleanvolt.env` on an upgrade.

**Each plugin** (the inverter's, the charger's, and the car's, `openweather` and `spotovky` if wanted). The manual's command is
`curl … gleanvolt-plugin-release/releases/latest/download/install.sh | sudo sh -s <name>`. It finds the
plugin's newest release, then installs its `.deb` the same way. By hand, with the plugin's repository:

| Plugins | Repository |
|---|---|
| `solax-inverter`, `huawei-inverter` | `mpospisil/gleanvolt-inverters` |
| `solax`, `huawei`, `goe`, `shelly` | `mpospisil/gleanvolt-chargers` |
| `volkswagen`, `skoda`, `vwgroup` | `mpospisil/gleanvolt-cars` |
| `openweather`, `spotovky` | `mpospisil/gleanvolt-feeds` |

```bash
name=solax; repo=mpospisil/gleanvolt-chargers        # the plugin and its repository
arch=$(dpkg --print-architecture)

# The plugin's newest releases, newest first. Take the first one that says "prerelease": false.
curl -fsSL "https://api.github.com/repos/$repo/releases?per_page=100" \
  | grep -oE '"(tag_name|prerelease)": *("[^"]*"|true|false)' | paste - - | grep "\"$name-v[0-9]" | head -3

tag=solax-v1.5.0                                     # the tag you took
work=$(mktemp -d) && chmod 0755 "$work" && cd "$work"
base=https://github.com/$repo/releases/download/$tag
pkg=gleanvolt-plugin-${name}_${tag#"$name-v"}_${arch}.deb

curl -fsSLO "$base/SHA256SUMS"
curl -fsSLO "$base/$pkg"
grep -E "[ *]${pkg}\$" SHA256SUMS | sha256sum -c -    # must print "<name>: OK"

sudo DEBIAN_FRONTEND=noninteractive apt-get install -y --allow-downgrades \
  -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold "./$pkg"
```

- The same rule as above: no `OK`, install nothing. A repository holds several plugins, so a release
  of another plugin can be newer: only the `<name>-v…` tags count.
- Each plugin listens on its own port: `shelly` 8097, `solax` 8098, `huawei` 8099, `goe` 8100,
  `volkswagen` 8095, `skoda` 8101, `vwgroup` 8102, `openweather` 8096, `spotovky` 8106,
  `solax-inverter` 8107, `huawei-inverter` 8108. Check it is free first, as for
  8090 in step 2.
- A second inverter (or charger, or car) plugin replaces the first through apt. Say so before installing it.
- A plugin's settings are in `/etc/gleanvolt-plugin-<name>/plugin.env`. Nothing there needs editing
  for a plugin on the same machine as Gleanvolt.

The packages install systemd services that start at boot and restart after a crash. Check them:

```bash
systemctl status gleanvolt gleanvolt-plugin-solax --no-pager
```

Then go to step 5.

### B. Docker

Manual: [Docker](https://mpospisil.github.io/gleanvolt/latest/en/installation/docker/).

Gleanvolt and every plugin are services in one compose file. Each plugin carries a compose profile, and
`COMPOSE_PROFILES` in `.env` names the ones to run.

1. Download the compose file, and the example settings as `.env`:

   ```bash
   sudo mkdir -p /opt/gleanvolt && cd /opt/gleanvolt
   sudo curl -fsSLO https://github.com/mpospisil/gleanvolt/releases/latest/download/docker-compose.yml
   sudo curl -fsSL -o .env https://github.com/mpospisil/gleanvolt/releases/latest/download/env.example
   ```

2. In `.env`, set two lines. `TZ` is already there. `COMPOSE_PROFILES` is there commented out:
   remove its `#`. Use the user's time zone and plugins, separated by commas, no spaces:

   ```bash
   TZ=Europe/Prague
   COMPOSE_PROFILES=solax-inverter,solax,volkswagen,openweather
   ```

   Edit only these lines, for example with `sudo sed -i` or by showing the user what to change in
   `sudo nano .env`. The rest of `.env` stays as it is: the setup wizard asks for everything else. If
   port 8090 is taken, also set `WEB_PORT=8091` and use that port below.

3. Make the folders, one per plugin chosen, owned by uid 1654:

   ```bash
   sudo mkdir -p data logs plugins/solax-inverter plugins/solax plugins/volkswagen plugins/openweather
   sudo chown -R 1654:1654 data logs plugins
   sudo chmod 700 plugins/*
   ```

4. Start everything and check it:

   ```bash
   sudo docker compose up -d
   sudo docker compose ps
   ```

   `gleanvolt-controller` and one `gleanvolt-plugin-<name>` per chosen plugin should be **running**. A
   missing plugin has its name misspelt in `COMPOSE_PROFILES`.

Explain these if the user asks, and don't change them:

- **uid 1654** is the user Gleanvolt and the plugins run as inside the containers. If the folders aren't
  owned by it, nothing can save its settings: the controller keeps restarting, and its log says
  `Access to the path '/app/data/keys' is denied`.
- **`network_mode: host`** in the compose file puts the containers on the home network. Without it, the
  plugins' device search only sees Docker's own `172.x` network, and `gleanvolt.local` isn't announced.
- **`restart: on-failure`** for Gleanvolt, not `always` or `unless-stopped`: those restart it after
  **Stop service** in the web UI, so it could never be stopped from there.
- **`TZ`** makes each day's history start at the user's midnight.

Stop it with `sudo docker compose stop` in `/opt/gleanvolt`, which pauses the charger first. Never use
`docker kill`.

### C. NAS

Manual: [NAS](https://mpospisil.github.io/gleanvolt/latest/en/installation/nas/). It has a tab for each
of Synology, QNAP, Unraid and TrueNAS SCALE.

You usually can't run commands on a NAS. Guide the user through their NAS's container app instead:

1. Ask which NAS it is, and for its model or processor. A 32-bit ARM NAS can't run Gleanvolt. It needs
   about 300 MB of free memory for Gleanvolt and two or three plugins.
2. Send them to the manual page. It shows the compose file with a copy button. The same file is in the
   repository at
   [`deploy/docker-compose.nas.yml`](https://github.com/mpospisil/gleanvolt/blob/main/deploy/docker-compose.nas.yml).
3. Help them change the file before pasting it:
   - **Switch on their plugins:** in each chosen plugin's service (`gleanvolt-plugin-<name>:`), delete
     its `profiles: ["<name>"]` line. A plugin with that line left in doesn't start.
   - **`TZ`:** in `${TZ:-Europe/Prague}`, their zone after `:-`. Every service has this line.
   - **The folder** `${GLEANVOLT_DIR:-.}`, as their NAS's tab says (on Synology it stays as it is).
   - **`WEB_PORT`**, only if 8090 is taken.

   You can write out the edited lines for them to paste.
4. Walk them through their NAS's tab step by step, one step at a time.
5. Tell them a stopped container called `gleanvolt-init` is normal. It runs once at each start to set
   the folders' owner.

If the NAS offers a network choice, it must be **host**. Gleanvolt's restart policy must stay
`on-failure`.

### D. Windows

Manual: [Windows](https://mpospisil.github.io/gleanvolt/latest/en/installation/windows/).

```powershell
winget install MartinPospisil.Gleanvolt
```

Then **the user starts it, not you.** Gleanvolt runs in the foreground of the terminal it is started
in, and would stop when your session ends. Ask them to:

1. Open a **new** terminal (so the new `gleanvolt` command is found) and type `gleanvolt`.
2. When Windows asks about the firewall, allow it on **private networks**. Without that, their phone
   can't reach it.
3. Leave that window open. Closing it stops Gleanvolt.

**The plugins** have no winget packages yet. Each is a zip from its repository's releases: the newest
release named `gleanvolt-plugin-<name> <version>`, file `gleanvolt-plugin-<name>-<version>-win-x64.zip`:

| Plugins | Releases | Program to start |
|---|---|---|
| `solax-inverter`, `huawei-inverter` | [gleanvolt-inverters](https://github.com/mpospisil/gleanvolt-inverters/releases) | `Gleanvolt.Plugin.SolaxInverter.exe`, `.HuaweiInverter.exe` |
| `solax`, `huawei`, `goe`, `shelly` | [gleanvolt-chargers](https://github.com/mpospisil/gleanvolt-chargers/releases) | `Gleanvolt.Plugin.Solax.exe`, `.Huawei.exe`, `.GoE.exe`, `.Shelly.exe` |
| `volkswagen`, `skoda`, `vwgroup` | [gleanvolt-cars](https://github.com/mpospisil/gleanvolt-cars/releases) | `Gleanvolt.Plugin.Volkswagen.exe`, `.Skoda.exe`, `.VwGroup.exe` |
| `openweather`, `spotovky` | [gleanvolt-feeds](https://github.com/mpospisil/gleanvolt-feeds/releases) | `Gleanvolt.Plugin.OpenWeather.exe`, `.Spotovky.exe` |

You may download and unpack the zips into a folder that can stay, such as `Documents\Gleanvolt`. The
user starts each program from its `win-x64` folder, and leaves its window open too. Nothing needs .NET
installed.

Without winget: download `gleanvolt-<version>-win-x64.zip` from
[the releases page](https://github.com/mpospisil/gleanvolt/releases), unzip it, and run
`Gleanvolt.Worker.exe` in the `win-x64` folder.

## 5. Check that it answers

Wait about 20 seconds after the start, then on the host:

```bash
curl -s -o /dev/null -w '%{http_code} %{redirect_url}\n' http://localhost:8090/
```

On Windows, use `curl.exe` with the same arguments.

| Answer | Meaning |
|---|---|
| `302 …/setup` | A fresh install, waiting for a password. **Done.** |
| `302 …/wizard` | A password is set, but the setup wizard isn't finished. Existing data was found. |
| `302 …/login` | An existing, configured install. Normal after an update. |
| `000` | Nothing is listening. Look at the log (below). |

If it doesn't answer, read the last lines of the log and explain what they say:

```bash
journalctl -u gleanvolt -n 60 --no-pager                        # A. Linux package
cd /opt/gleanvolt && sudo docker compose logs --tail 60 gleanvolt-controller   # B. Docker
```

On a NAS, the log is in the container app. On Windows, it is the terminal window.
[Troubleshooting](https://mpospisil.github.io/gleanvolt/latest/en/troubleshooting/) covers the usual
causes. The most common ones: port 8090 already in use ("port 8090 is already in use"), folders not
owned by 1654 ("Access to the path '/app/data/keys' is denied"), and a 32-bit OS.

Check the plugins too: each service or container should be running. Until the user accepts it, a
plugin waits to be paired. Its log should not keep repeating that it can't reach Gleanvolt.

```bash
systemctl is-active gleanvolt-plugin-solax                      # A
journalctl -u gleanvolt-plugin-solax -n 30 --no-pager           # A
sudo docker compose logs --tail 30 gleanvolt-plugin-solax       # B, in /opt/gleanvolt
```

Then find the address the user's phone or computer will use:

```bash
hostname -I | awk '{print $1}'
```

Tell the user to open **`http://gleanvolt.local:8090`**. If that doesn't open, they should use
`http://<that address>:8090`. Older Android phones, guest Wi-Fi and Docker without host networking
can't resolve `.local` names. On Windows, `http://localhost:8090` works on the same PC.

## 6. Hand over

The rest happens in the browser, in this order. Tell the user, or suggest the `gleanvolt-setup` skill:

1. **Set a password** of at least 8 characters, and save the **recovery key** it shows. It is shown
   only once.
2. **Run the setup wizard:** **Inverter** (**Accept** the inverter's plugin under **Plugins asking to
   connect**, then enter the inverter's IP address on its page, which opens in the step, and save there),
   **Site** (latitude, longitude, time zone, the home battery's usable capacity),
   **Finish** (**Restart**). **Save** on each step before **Next**. Manual:
   [setup wizard](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/setup-wizard/).
3. **Accept the charger's plugin:** a band at the top of the page says a plugin is asking to connect.
   On **Settings → Plugins**, press **Accept** beside it (marked **This machine**). Manual:
   [Plugins](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/plugins/).
4. **Enter the charger's IP address** on the plugin's page in the **Charger** section of **Settings**,
   and save. If Gleanvolt turns the plugin away, see
   [If the charger plugin is turned away](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/charger-refused/).
5. **Optional:** accept the car's plugin the same way and sign in to the car's account on its page
   ([The car](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/car/)), and accept
   `openweather` ([Weather](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/weather/)) and
   `spotovky` ([Prices](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/export-price/)).
6. **First charge:** plug in the car, open **Charging plan** and start a mode. Gleanvolt starts with
   charging **Off** and doesn't touch the charger until a mode is chosen.

## 7. Updating an existing install

Manual: [Updating, backup and uninstalling](https://mpospisil.github.io/gleanvolt/latest/en/installation/updating/).
Settings, history and each plugin's pairing are kept on every path. The plugins are released on their
own, so their versions needn't match Gleanvolt's.

1. Ask whether the car is charging. The update pauses it while Gleanvolt restarts, then the running
   mode carries on by itself. Offer to wait if the user prefers.
2. Offer a backup first. It holds the sign-in to the car's account, so it stays in the user's home
   folder, never in a shared folder.
   - A: `sudo tar czf ~/gleanvolt-backup.tar.gz /var/lib/gleanvolt /etc/gleanvolt`
   - B: `sudo tar czf ~/gleanvolt-backup.tar.gz /opt/gleanvolt/data /opt/gleanvolt/plugins /opt/gleanvolt/.env`
3. Update:
   - **A. Linux package:** repeat step 4A for Gleanvolt, and for each installed plugin
     (`dpkg-query -W 'gleanvolt-plugin-*'`). apt replaces each package and restarts its service.
   - **B. Docker:** in `/opt/gleanvolt`, take the newest compose file (`.env` stays), then pull and
     restart. This updates the plugins too:

     ```bash
     cd /opt/gleanvolt
     sudo curl -fsSLO https://github.com/mpospisil/gleanvolt/releases/latest/download/docker-compose.yml
     sudo docker compose pull
     sudo docker compose up -d
     ```

     `IMAGE_TAG` and each `<NAME>_PLUGIN_TAG` in `.env` pin a version; unset is the newest. If `.env`
     pins `IMAGE_TAG`, ask before changing it. If `COMPOSE_PROFILES` is unset but the old install ran
     plugins, set it as in step 4B. If Gleanvolt was a single `docker run` container from an older
     release, it has no plugins: move it to the compose stack of step 4B, keeping its `data` folder.
   - **C. NAS:** the NAS tab of the manual page: update the images, then rebuild or redeploy the
     project. If the compose file was pasted before Gleanvolt 1.4, the user pastes the new one (with
     their edits): the old one takes the plugins' versions from `IMAGE_TAG`, and the update fails with
     "not found".
   - **D. Windows:** the user closes Gleanvolt's window. Copy the `data` folder somewhere safe (it is in
     `%LOCALAPPDATA%\Microsoft\WinGet\Packages\`, in the folder starting with
     `MartinPospisil.Gleanvolt`), run `winget upgrade MartinPospisil.Gleanvolt`, and the user starts
     `gleanvolt` again. If the settings are gone, copy `data` back next to the program. For a plugin:
     unzip the newest zip into a new folder and copy the `data` folder from the old `win-x64` folder
     into the new one, or the plugin asks to be accepted again.
4. Check it as in step 5. The answer should be `302 …/login`.
5. **Coming from 1.3 or earlier:** the charger moved into a plugin. If no charger plugin runs after the
   update, install one as in step 4, then accept it and enter the charger's IP address (step 6, points
   3 and 4).
6. **Coming from 1.4 or earlier:** the inverter moved into a plugin. Install the one for the inverter as
   in step 4, accept it, and enter the inverter's IP address on its page under **Settings → Inverter**.
   The wizard's **Inverter** step, at `/wizard`, shows the address Gleanvolt used before.

## What to report at the end

A short summary for the user:

- where Gleanvolt is installed, how, and which version (`dpkg-query -W 'gleanvolt*'`, or
  `sudo docker compose images` in `/opt/gleanvolt`);
- which plugins are installed, and their versions;
- the address to open;
- how to stop, start and read the logs of Gleanvolt and each plugin on this path;
- what is next: the password page, the setup wizard, accepting the plugins and the charger's IP
  address.
