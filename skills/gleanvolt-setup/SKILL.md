---
name: gleanvolt-setup
description: Configure a freshly installed Gleanvolt solar EV-charging controller. Prepares the inverter and charger, finds the inverter with Gleanvolt's own device search, writes a setup file with the site's and the car's details and applies it with Gleanvolt's command line, then guides the user through accepting the charger, car and weather plugins and checks the readings. Falls back to the browser setup wizard on a NAS. Use when the user has installed Gleanvolt and asks to set it up or configure it, to connect its charger or car, or when the readings are zero, frozen or missing after setup.
compatibility: Best with a shell on the machine Gleanvolt runs on (Linux package, Docker or Windows). Without one, the user clicks through the browser wizard.
metadata:
  version: "1.4.0"
  gleanvolt-min: "1.4"
  homepage: https://github.com/mpospisil/gleanvolt
  manual: https://mpospisil.github.io/gleanvolt/latest/en/
---

# Set up Gleanvolt

Gleanvolt is installed and its web UI answers on port 8090. If it isn't installed yet, use the
`gleanvolt-install` skill first, or the manual's
[Installation](https://mpospisil.github.io/gleanvolt/latest/en/installation/choosing/) chapter.

Gleanvolt reads the inverter itself. The charger, the car and the weather each come through a
**plugin**, a small program beside Gleanvolt that the install put in place. So setting up has two
halves:

1. **Gleanvolt itself.** You collect what it needs, find the inverter, write it all into one **setup
   file**, and Gleanvolt applies it with its own command line (`setup --file`). The command checks and
   saves exactly what the web wizard would. After one restart the controller runs.
2. **The plugins, in the browser.** The user accepts each plugin and gives it what it needs on its own
   page: the charger's IP address, the car's account, the weather key. You tell them where and check
   the result.

The user manual is the source of truth: the
[setup wizard](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/setup-wizard/) page covers the
same settings, and [Plugins](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/plugins/) the
second half. Button names and page layouts change between releases: where this skill and the manual
disagree, follow the manual and tell the user that the skill is out of date. Czech manual: replace
`/en/` with `/cs/` in any link.

## Rules

- **The web UI password is never yours.** The user types it into `set-password` in their own terminal,
  and that command prints the recovery key there. Never ask for either. Don't let anyone paste them into
  the chat.
- **Keys only with the user's agreement.** That is the Solcast key here. Ask whether they want to give
  it to you. Say that a key typed into the chat stays in the conversation history and passes through
  the AI service, and that the alternative is to paste it on **Settings** in the browser afterwards. If
  they decline, leave it out of the file. The car's account and the weather key are never yours: they
  go into the plugins' own pages, in the browser.
- **Not in the file:** the charger (a setup file with charger keys is refused), Home Assistant/MQTT and
  API access. The last two are left off.
- **Say what you will run before you run it.** When `sudo` asks for a password you can't type, give
  the user the commands, complete, to run in a terminal of their own, and wait. Don't suggest your own
  shell passthrough (such as a `!` prefix): sudo has no terminal there.
- **Don't talk to the devices yourself.** Only Gleanvolt's own `discover` and the plugins talk to them.
  Many devices accept only one Modbus client, so a second connection is dropped or knocks off the one
  there.
- **Gleanvolt starts with charging Off,** and doesn't touch the charger until the user picks a mode.
  Setting up is safe while the car is plugged in.

## 0. Which route

| Gleanvolt runs on | Route |
|---|---|
| Linux package (Raspberry Pi, Debian, Ubuntu) and you have a shell there | **The setup file**, with the Linux commands |
| Docker (the compose stack in `/opt/gleanvolt`), and you have a shell on the Docker host | **The setup file**, with the Docker commands |
| Windows, and you are running on that PC | **The setup file**, with the Windows commands |
| A NAS, or you have no shell on that machine, or the user prefers clicking | **The browser wizard**: section 8 |

Check that it is a fresh install: `curl -s -o /dev/null -w '%{http_code} %{redirect_url}\n'
http://localhost:8090/` gives `302 …/setup` or `302 …/wizard`. `302 …/login` means Gleanvolt itself is
already set up: change things on **Settings**, not with the setup file, unless the user wants to start
over. Section 7 (the plugins) still applies.

Check which plugins are installed, so you know what section 7 covers:

```bash
dpkg-query -W 'gleanvolt-plugin-*' 2>/dev/null            # Linux package
cd /opt/gleanvolt && sudo docker compose ps               # Docker: the gleanvolt-plugin-… rows
```

On Windows, ask which plugin windows are open. **No charger plugin** means nothing can charge: install
one with the `gleanvolt-install` skill, or the manual's
[Your charger](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/charger/) page. Setting up
Gleanvolt itself can go ahead meanwhile.

## 1. Prepare the devices

Manual: [Preparing your inverter and charger](https://mpospisil.github.io/gleanvolt/latest/en/installation/preparing-devices/).
It has a row per supported brand. Ask which inverter and which charger the user has, and check with
them what that page says to switch on. The usual ones:

| Device | Turn on |
|---|---|
| SolaX inverter, SolaX charger | Modbus TCP. Unlink the charger from the inverter's "Green"/"ECO" charging. |
| Huawei SUN2000 | Modbus TCP, **Enable (Unrestricted)**, as the installer in FusionSolar. Needs a Huawei smart meter or an EMMA. |
| Huawei SCharger | Modbus TCP |
| go-e | **Local HTTP API v2**. Switch off its "Eco" mode. |
| Shelly TopAC | Its password at hand if authentication is on. Switch off **Auto balance**. |

- **Only one controller per device.** If Home Assistant's SolaX or Huawei Solar integration, evcc, or
  the charger app's own solar or scheduled charging uses these devices, the user switches it off for
  them. At the least, stop it while you search.
- **Fixed addresses.** Ask the user to reserve the inverter's and the charger's current addresses in the
  router (**DHCP reservation** or **static lease**). After a power cut the router may hand out new ones,
  and Gleanvolt or the plugin would lose the device.

## 2. Ask for the site and the car

Ask in one go, and explain why each is needed:

| Setting | Why | Notes |
|---|---|---|
| **Latitude, longitude** | weather, sunrise and sunset, the forecast | Right-click the house in an online map. Two decimals are enough. Don't ask for the street address. |
| **Time zone** | when each day starts | Offer the host's: `timedatectl show -p Timezone --value`. If that is UTC, ask. |
| **Usable capacity of the home battery (kWh)** | the forecast-based modes plan with it | from the data sheet or the inverter app |
| **A name for the site** (optional) | shown in the UI | e.g. "Home" |
| **The car** (recommended) | its **phases** and **usable battery (kWh)** make every power figure and plan right; also its minimum and maximum current (A) | Phases is how many the **car** charges on: many cars charge on 1 even from a 3-phase wallbox. Usable is a bit below the brochure figure. |
| **Solcast** (optional) | the solar forecast the forecast-based modes plan with | Does the user have a free [Solcast](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/solar-forecast/) account? Its **API key** and **Rooftop site resource id**, if they agree to give them to you (Rules). |
| **Weather** (optional) | records the weather during each charge | Only whether they want it. It comes from the OpenWeather plugin, which takes its own key on its own page. See [Weather](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/weather/). |

## 3. Find the inverter

Gleanvolt's own search, read-only. It takes a minute or two.

```bash
/opt/gleanvolt/Gleanvolt.Worker discover --json                                     # Linux package
cd /opt/gleanvolt && sudo docker compose run --rm --no-deps gleanvolt-controller discover --json   # Docker
gleanvolt discover --json                                                            # Windows
```

`discover --help` lists the options. If the devices are on another network than this machine's (a
separate IoT Wi-Fi, say), add `--subnet 192.168.1.0/24` with that network's range. If the user already
knows the inverter's address, skip the search, and ask for its brand, address, port and unit id instead.

In the JSON, `devices` lists what answered. For each one: `host`, `port`, `unitId`, `role`, `model`,
`driver`, `topology` and `note`. `warnings` says anything about the scan itself.

- Pick **the inverter by its `role`**, not by the order. Show the user its model and address, and ask
  them to confirm. A charger may answer too, or show as unidentified: it is only there to tell the two
  apart. The charger's address goes to its plugin (section 7), never into the setup file.
- **Swapped addresses are the mistake that matters.** Inverter and charger may both answer Modbus on
  port 502, so a charger chosen as the inverter connects without an error. It shows up later only as a
  battery level that never changes and solar showing 0. If the role is missing or doubtful, ask, and
  compare with the router's device list.
- Rows that weren't identified (a router, a printer) are not candidates.

When it finds nothing useful:

| What you see | Cause | Fix |
|---|---|---|
| No devices, or only unidentified ones | Modbus TCP is off in the inverter | Step 1 |
| `note` says port open, no Modbus reply | Another client holds the device: Home Assistant, evcc, a second Gleanvolt | The user stops it, then search again |
| It scanned a `172.x` network | The container isn't on the host's network | Add `--subnet` with the LAN's range. The compose file uses host networking: if this one doesn't, the `gleanvolt-install` skill. |

## 4. Write the setup file

Write it **private from the start**: it may hold a key.

```bash
umask 077
cat > ~/gleanvolt-site.json <<'EOF'
{
  "Pv": {
    "Id": "home",
    "Name": "Home",
    "Latitude": 50.08,
    "Longitude": 14.44,
    "Inverter": { "Driver": "solax", "Host": "192.168.1.10", "Port": 502, "UnitId": 1 }
  },
  "Controller": { "TimeZone": "Europe/Prague" },
  "ChargeControl": { "Forecast": { "BatteryCapacityKWh": 9 } },
  "Ev": { "Vehicles": [ { "Name": "Car", "Phases": 3, "BatteryCapacityKWh": 77,
                          "MinChargingCurrentAmps": 6, "MaxChargingCurrentAmps": 16 } ] },
  "Solcast": { "ApiKey": "…", "ResourceId": "…" },
  "Weather": { "Source": "External" }
}
EOF
```

- **Print the schema first and follow it**, not this example: every key the file may hold, and the
  allowed values, are in `setup --print-schema` (same command prefix as `discover` above). Anything
  else is refused by name, so a key that moved between releases shows up at `--validate`.
- `Driver`, `Host`, `Port`, `UnitId` come from the inverter's search result. If it has a `topology`
  (a Huawei inverter behind an EMMA), add `"Topology"` with that value to the inverter.
- `Id` is lowercase letters, digits, `-` or `_`.
- `Ev:Vehicles` holds one car. Leave it out if the user doesn't know the phases and battery size: they
  can fill it in on **Settings → Car** later.
- `Weather:Source` is `External` when the user wants the weather (from the plugin), or `NotProvided`
  when not.
- Leave out what the user didn't give: the `Solcast` block, the battery, the car, the name. Never
  write an empty placeholder: an empty value means "remove the saved one".

Then check it. This writes nothing:

```bash
/opt/gleanvolt/Gleanvolt.Worker setup --validate ~/gleanvolt-site.json      # Linux package
gleanvolt setup --validate gleanvolt-site.json                               # Windows
```

With Docker, it runs in the apply step below. Fix every problem it lists, then show the user the file
**with the keys masked** and say what it will set.

## 5. Apply it, set the password, restart

Explain first: the command saves the settings, `set-password` asks for the web UI password twice and
prints a **recovery key** that is shown only once. They keep it in a password manager or on paper, and
don't paste it here.

### Linux package

`setup` must run as the service user, `gleanvolt`, or the service couldn't read what it writes. So the
user runs this block in their own terminal:

```bash
sudo install -o gleanvolt -g gleanvolt -m 600 ~/gleanvolt-site.json /var/lib/gleanvolt/site.json
sudo -u gleanvolt /opt/gleanvolt/Gleanvolt.Worker setup --file /var/lib/gleanvolt/site.json
sudo -u gleanvolt /opt/gleanvolt/Gleanvolt.Worker set-password
sudo rm /var/lib/gleanvolt/site.json
sudo systemctl restart gleanvolt
```

### Docker

In `/opt/gleanvolt`, with the same image, folders and settings as the running controller:

```bash
cd /opt/gleanvolt
sudo install -o 1654 -g 1654 -m 600 ~/gleanvolt-site.json data/site.json
sudo docker compose run --rm --no-deps gleanvolt-controller setup --file /app/data/site.json
sudo docker compose run --rm --no-deps gleanvolt-controller set-password
sudo rm data/site.json
sudo docker compose restart gleanvolt-controller
```

If Gleanvolt isn't in a compose stack in `/opt/gleanvolt`, find its data folder
(`docker inspect gleanvolt-controller --format '{{.HostConfig.Binds}}'`) and ask before going on.

### Windows

You can apply the file yourself, as the same Windows user Gleanvolt runs as. The keys are sealed to that
user.

```powershell
gleanvolt setup --file gleanvolt-site.json
```

Then the user, in their own terminal: `gleanvolt set-password`. Then they close Gleanvolt's window and
start `gleanvolt` again.

### After the block

If `setup --file` printed problems, nothing was saved: fix the file and give them the block again.
Otherwise, **delete `~/gleanvolt-site.json`** (or `gleanvolt-site.json` on Windows). The keys are in
Gleanvolt's secret store now.

## 6. Check that it runs

About 20 seconds after the restart:

```bash
curl -s -o /dev/null -w '%{http_code} %{redirect_url}\n' http://localhost:8090/
```

- `302 …/login`: the configuration is complete and the controller is running.
- `302 …/wizard`: something required is still missing. Run `setup --validate` on what was applied, or
  ask the user to open the web UI, which says what is missing.

The log isn't readable without sudo. Ask the user to run `sudo journalctl -u gleanvolt -n 40 --no-pager`
(Docker: `sudo docker compose logs --tail 40 gleanvolt-controller` in `/opt/gleanvolt`) and paste it.
`Timed out connecting to Modbus device at <address>` means that address is wrong, or Modbus TCP is off
there.

## 7. The plugins, in the browser

The user opens `http://gleanvolt.local:8090`, or `http://<this machine's address>:8090`
(`hostname -I | awk '{print $1}'`), and signs in. Then, for each plugin installed (section 0):

1. **Accept it.** A band at the top of the page says a plugin is asking to connect. On
   **Settings → Plugins**, under **Plugins asking to connect**, it is marked **This machine**: press
   **Accept**. There is no token to copy and nothing to restart. A plugin on another computer shows a
   six-digit code: accept only if it matches the one in the plugin's log or on its page. Manual:
   [Accepting a plugin](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/plugins/#accepting-a-plugin).
2. **Give it what it needs, on its own page**, which appears inside Gleanvolt's Settings once it is
   accepted:
   - **The charger's plugin**, in the **Charger** section of **Settings**: the charger's IP address (or
     its own search), then save. Manual:
     [Your charger](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/charger/).
   - **The car's plugin**, under **Battery level** on **Settings → Car**: the car account's sign-in
     (Volkswagen's password, Škoda's API key, or the EU Data Act portal). If the car's details weren't in
     the setup file, fill in **The car** there too, save, and restart Gleanvolt. Manual:
     [Your car and its battery level](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/car/).
   - **The OpenWeather plugin**, under **Weather** on **Settings**: a free OpenWeatherMap key, then
     **Save and check**. A new key can take a couple of hours to work. Manual:
     [Weather](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/weather/).
3. **Any Solcast key** the user kept to themselves goes on **Settings**, under the solar forecast.

**If the charger plugin is turned away** (only one charger plugin is let in, and Gleanvolt remembers the
first), the **Charger** section says why. Manual:
[If the charger plugin is turned away](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/charger-refused/).
**If no plugin asks to connect** within a minute or two, check that it runs (its service, container or
window) and read its log:

```bash
journalctl -u gleanvolt-plugin-<name> -n 40 --no-pager                       # Linux package
sudo docker compose logs --tail 40 gleanvolt-plugin-<name>                   # Docker, in /opt/gleanvolt
```

## 8. The browser wizard (NAS, or no shell)

Manual: [The setup wizard](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/setup-wizard/).
Steps 1 and 2 of this skill still apply. Then walk the user through it, one step at a time, with the
manual page beside you for the current button names:

1. **Password.** The user opens `http://gleanvolt.local:8090` (or the machine's address with `:8090`),
   sets a password of at least 8 characters, and saves the recovery key it shows once.
2. **Inverter.** **Search**, then **Use as inverter** on the row identified as the inverter, never the
   charger's. In a NAS container, the network must be **host**; the table in step 3 covers a search that
   finds nothing.
3. **Site.** Latitude, longitude, time zone and the home battery's usable kWh.
4. **Finish.** **Restart**. The Overview opens after about half a minute.

**Each step needs Save.** Next only moves on. Then continue with section 7, and put the car's details
on **Settings → Car**.

## 9. Check the readings

The user reads the **Overview** to you.
Manual: [The Overview](https://mpospisil.github.io/gleanvolt/latest/en/using/overview/).

| Check | Good | If not |
|---|---|---|
| **LIVE** next to the title | shown | reload the page |
| **Battery** | a plausible %, moving over minutes while it charges or discharges | frozen, with Solar 0 in daylight: **the charger was chosen as the inverter.** Correct the inverter's address on Settings, Save, restart |
| **Solar** | plausible for the time of day, close to the inverter's own app | everything 0: Gleanvolt can't reach the inverter |
| **The headline** | no warning about the charger | says no charger plugin is connected, or the charger is unavailable: section 7 |
| **Car** | plugged in or not, as it really is; its battery level once the car plugin has signed in | the car plugin isn't accepted or signed in yet: section 7 |
| **Solar forecast** | today and tomorrow in kWh, if Solcast was set | empty: the forecast section on **Settings** says why |
| **Settings → System → Last poll** | a few seconds ago | Gleanvolt isn't polling: read the log |

**A Solcast "429" or "limit reached" is the daily quota, not a fault.** The free plan allows only about
ten forecasts a day, and Gleanvolt spends one at every start. Don't restart to retry: each start spends
another. The forecast arrives the next day.

If the figures are clearly wrong rather than missing, keep charging **Off** until they agree with the
devices' own apps. Suggest reporting it on [GitHub](https://github.com/mpospisil/gleanvolt/issues) with
the models. If the house seems to eat all the sun every afternoon and no solar mode starts, the grid
meter may miss a phase: see
[When the grid meter misses a phase](https://mpospisil.github.io/gleanvolt/latest/en/how-it-works/unmetered-phase/).
Everything else: [Troubleshooting](https://mpospisil.github.io/gleanvolt/latest/en/troubleshooting/).

## What to report at the end

- which inverter Gleanvolt uses, at which address, and a reminder to reserve it and the charger's in the
  router;
- which plugins are accepted, and what each still needs (the charger's address, the car's sign-in, the
  weather key), or that none is missing;
- what was set, and what is left for the browser (any keys not given, the
  [grid tariff](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/grid-tariff/) if wanted);
- that charging is **Off** until the user chooses a mode on **Charging plan**. See
  [Which charging mode?](https://mpospisil.github.io/gleanvolt/latest/en/using/modes/choosing/).
