# Running on a NAS

> **Setting Gleanvolt up?** The user manual's [NAS guide](https://mpospisil.github.io/gleanvolt/latest/en/installation/nas/) takes you from nothing to the first charge, plugins included. This page is the reference behind it.

A NAS that is on all the time, on the same LAN as the inverter and the charger, is as good a host as the
Pi. The controller uses about 75 MB of RAM, so any NAS that runs containers has room for it.

**What it needs:** a **64-bit** NAS, x86-64 (Intel, AMD) or arm64, that runs Docker containers. The image
has no 32-bit build: **32-bit ARM (armv7) is not supported**, and on such a NAS the pull fails with
`no matching manifest for linux/arm/v7`. Older ARM models from Synology and QNAP, and most from before
2020, are 32-bit; the vendor's spec sheet names the CPU.

**What it runs:** the controller, its web UI and the plugins you switch on, from its own compose file,
[`docker-compose.nas.yml`](../deploy/docker-compose.nas.yml). `deploy.sh` and `deploy-controller-only.sh` are for
the Pi: they work over ssh from a developer machine and assume `/opt/gleanvolt`. On a NAS the vendor's
container UI does their job, and the compose file does the one step they did on the Pi, giving the data
directory to the controller's user.

## The compose file

Copy [`docker-compose.nas.yml`](../deploy/docker-compose.nas.yml) into the NAS's container UI as it is. It differs
from the Pi's `docker-compose.yml` in four ways:

- **The controller and the plugins**: every charger, car and weather plugin, each switched off by its
  `profiles:` line until you ask for it. No broker, no Home Assistant. If you already run Home Assistant and a broker elsewhere, add their settings as in
  [To a Home Assistant you already run](HOME_ASSISTANT.md#to-a-home-assistant-you-already-run).
- **A one-shot `gleanvolt-init` container** runs before the controller, as root, and changes the owner
  of `data/`, `logs/` and every `plugins/<name>/` to uid 1654, the user the images run as. It then exits, and a NAS UI shows it as
  *stopped* or *exited (0)*. That is its normal state, not a fault.
- **`GLEANVOLT_DIR`** says where `data/` and `logs/` are. The default, `.`, is the folder the compose
  file is in.
- **Few settings.** The setup wizard asks for everything else. Any other setting in
  [`.env.example`](../deploy/.env.example) can still be added as a line under `environment:`, in the same form as
  in `docker-compose.yml`.

Set these three before the first start, either in an `.env` file beside the compose file, in the UI's
environment variables, or by editing the default after `:-` in the file itself:

| Variable | Default | Why it matters on a NAS |
|---|---|---|
| `TZ` | `Europe/Prague` | Containers run in UTC unless told otherwise, and a site on the wrong zone files every charging session against the wrong day. Any IANA name, e.g. `Europe/Berlin`. |
| `GLEANVOLT_DIR` | `.` | Where the data lives. Use an absolute path on a share that is backed up, e.g. `/volume1/docker/gleanvolt`, `/mnt/user/appdata/gleanvolt`. |
| `WEB_PORT` | `8090` | The web UI's port on the NAS. Change it if another app already has 8090. |

Then start it. The web UI is at `http://gleanvolt.local:8090` (or `http://<nas-address>:8090`) and
opens on the setup wizard: choose a
password, let it find the inverter and the charger, and restart from the last step. See
[The setup wizard](WEB_UI.md#the-setup-wizard) for what to expect after that.

## The weather plugin

The weather each charging session ran in can come from the OpenWeather plugin, released on its own from
[gleanvolt-feeds](https://github.com/mpospisil/gleanvolt-feeds) (#426). It is in the compose file under the `openweather` profile and doesn't start unless asked for:

1. Set `COMPOSE_PROFILES` to `openweather`, where you set `TZ` (or start it with
   `docker compose --profile openweather up -d`).
2. The plugin asks to be paired: accept it under **Settings → Plugins**. (`GLEANVOLT_PROVIDER_TOKEN`, set to
   the token from that tab, still works instead.)
3. Under **Settings → Weather**, choose **A plugin** and save, then enter the OpenWeatherMap key on the
   plugin's page that appears there.

Its page is the NAS's port 8096 (`OPENWEATHER_PORT`): Settings shows it, and `http://<nas-address>:8096` opens it
on its own, after Gleanvolt's login. Its version is `OPENWEATHER_PLUGIN_TAG` (unset is the newest), not `IMAGE_TAG`.
If your compose file was pasted before 1.4, change the plugin's image to
`ghcr.io/mpospisil/gleanvolt-plugin-openweather:${OPENWEATHER_PLUGIN_TAG:-latest}` (or paste the new file): the
old line takes the plugin's version from `IMAGE_TAG`, and a Gleanvolt version the plugin has no image for makes
the pull fail with "not found", so the controller doesn't update either.

Its key is kept in `plugins/openweather/` beside
`data/`, with the token it is given. A NAS UI that ignores profiles starts it with everything else; it then
waits to be accepted, so delete its service from the file if you don't want it.

## The grid price plugin

Spot prices for import and export can come from the Spotovky plugin (Czech day-ahead prices from spotovky.cz), released
on its own from [gleanvolt-feeds](https://github.com/mpospisil/gleanvolt-feeds). It is in the compose file under the
`spotovky` profile:

1. Add `spotovky` to `COMPOSE_PROFILES` (`openweather,spotovky`, …).
2. The plugin asks to be paired: accept it under **Settings → Plugins**, where it is listed under **Grid prices**.
3. Enter your supplier's import and export fees on the plugin's page, which is the NAS's port 8106 (`SPOTOVKY_PORT`).

Its version is `SPOTOVKY_PLUGIN_TAG` (unset is the newest). It keeps its token and fees in `plugins/spotovky/`. It
fetches the prices from `api.spotovky.cz`.

## The charger plugin

The charger is driven through a plugin from [gleanvolt-chargers](https://github.com/mpospisil/gleanvolt-chargers)
(#444): `solax`, `huawei`, `goe` or `shelly`, each in the compose file under its own profile. Since 1.4 it is the only
way: the controller never opens a connection to the charger (#445). To use one:

1. Add the charger's profile to `COMPOSE_PROFILES` (`openweather,solax`) and set `EV_CHARGER_HOST`: it is the
   charger's address, until one is saved on the plugin's page.
2. Accept the plugin under **Settings → Plugins**.
3. The plugin's page appears under **Settings → Charger**.

Upgrading a NAS that ran a built-in charger driver: do step 1 with the plugin that replaced it (`solax` for SolaX,
`huawei` for an SCharger, `goe` for a go-e), and remove `GLEANVOLT_CHARGER_PLUGIN` if you set it.

At most one: a NAS UI that ignores profiles starts all four, which is harmless but wasteful. Gleanvolt accepts the
first and refuses the rest, and a refused plugin never talks to its charger. Delete the services you don't use.

## Things that go wrong on a NAS

**Bridge networking.** The file uses `network_mode: host`, and that has to survive whatever the NAS UI
does with it. In a bridge network the setup wizard's device search scans Docker's 172.x network and
finds nothing, and the web UI is not on the NAS's port at all. If a UI offers a network choice, pick
**host**. The search's own message says when it is looking at a container network.

**The port is taken.** The log says `port 8090 is already in use by another program` and the container
restarts in a loop. Set `WEB_PORT` to a free port. NAS admin pages usually sit on 80/443, 5000/5001 (Synology) or 8080 (QNAP),
so 8090 is free on most of them.

**The time zone.** Set `TZ`. A controller on UTC runs, but its days start at 01:00 or 02:00 local time,
and the setup wizard lists the zone as a recommended fix. The zone can also be set later on
**Settings → Installation**.

**Ownership.** The controller cannot write to a directory it doesn't own. The symptom is a log line
`Could not open the charging session store`, or no files in `logs/`. `gleanvolt-init` fixes the
ownership on every start. If the controller still can't write, the share has ACLs that override the
owner (common on SMB shares): put the data on a share or dataset without them, or give uid 1654 write
access in the NAS's own permissions editor.

**The data is private.** `data/` holds the session databases, the settings saved in the web UI and the
car-account secrets (see [The data directory holds secrets](CONFIGURATION.md#the-data-directory-holds-secrets-the-secrets-section)).
Back the share up, and don't make it readable to every user on the NAS.

**Restart policy.** Keep `restart: on-failure`. With `always` or `unless-stopped`, the default in many
NAS UIs, **Stop service** in the web UI no longer stops it, because Docker starts it again at once.

## Synology (Container Manager, DSM 7.2 or later)

1. In **File Station**, create a folder for it, e.g. `docker/gleanvolt` on `volume1`.
2. **Container Manager → Project → Create.** Name it `gleanvolt`, set the path to that folder, choose
   **Create docker-compose.yml**, and paste [`docker-compose.nas.yml`](../deploy/docker-compose.nas.yml). Change `TZ`
   in it if you're not on Prague time.
3. Skip the web-portal step. The UI is on the NAS's own port 8090, not behind DSM's web portal.

`.` is the project folder here, so `GLEANVOLT_DIR` can stay as it is. If DSM's firewall is on, allow
port 8090 from the LAN.

## QNAP (Container Station 3)

1. Create a folder on a share for the data, e.g. `/share/Container/gleanvolt`.
2. **Container Station → Applications → Create.** Name it `gleanvolt` and paste the compose file.
3. Set `GLEANVOLT_DIR` to the folder's absolute path. Replace each `${GLEANVOLT_DIR:-.}` with it, because
   an application keeps its files in Container Station's own directory otherwise. Set `TZ` too.

## Unraid

Use the **Compose Manager** plugin from Community Applications. Unraid's single-container templates
can't run the one-shot ownership step.

1. **Docker → Compose → Add new stack**, named `gleanvolt`.
2. **Edit stack → Compose file:** paste the compose file.
3. **Edit stack → Env file:** add `GLEANVOLT_DIR=/mnt/user/appdata/gleanvolt` and your `TZ`. A stack's
   own folder is on the boot USB stick, which is not where data should go.
4. **Compose up.**

## TrueNAS SCALE (24.10 or later)

1. Create a dataset for it, e.g. `tank/apps/gleanvolt`, with the **Generic** preset. An SMB preset has
   ACLs that can keep the controller out.
2. **Apps → Discover Apps → ⋮ → Install via YAML.** Name it `gleanvolt` and paste the compose file.
3. Replace each `${GLEANVOLT_DIR:-.}` with the dataset's path, e.g. `/mnt/tank/apps/gleanvolt`, and set
   `TZ`. An app installed from YAML has no `.env` file to set them in.

Versions before 24.10 run apps on Kubernetes and don't take a compose file. Upgrade first.

## OpenMediaVault: the .deb instead

OpenMediaVault 7 and later is Debian 12 or newer underneath, so the native package is supported there,
with no Docker at all. Use the one-line install from
[`packaging/linux/README.md`](../packaging/linux/README.md). OpenMediaVault 6 is Debian 11, which lacks
the OpenSSL 3 the package needs. Use the compose file there, through the openmediavault-compose plugin.

The .deb is not supported on the other NAS systems. TrueNAS SCALE is Debian-based but doesn't allow
installing packages, and Synology, QNAP and Unraid aren't Debian.

## Updating on a NAS

An update means pulling the new image and recreating the controller's container. Everything that
matters is in `data/`, so nothing is lost. Over ssh, in the compose file's folder:

```bash
docker compose pull && docker compose up -d
```

In the UIs: in Synology Container Manager, update the image under **Image** (it shows *Update
available*), then rebuild the project so the container is recreated from it. In QNAP and Unraid, use the
application's or stack's update or pull. In TrueNAS, use the app's **Update** or **Pull image**.

To stay on a release rather than following `main`, set `IMAGE_TAG` to a version (e.g. `1.1.0`, with
no `v`). Changing it is also how you roll back. It pins the controller only: each plugin has its own
(`OPENWEATHER_PLUGIN_TAG`, `SOLAX_PLUGIN_TAG` and so on). A compose file pasted before 1.4 needs its
OpenWeather image line changed first: see [The weather plugin](#the-weather-plugin).

**Automatic updaters** such as Watchtower work, but think about when they run. Every update restarts
the controller, and a restart returns charge control to **Off**
([why](../deploy/README.md#the-controller-restarts-so-charge-control-returns-to-off)). An update during a charge stops the
charge. Schedule it for the night, or update by hand.
