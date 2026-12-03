# Setup guides per platform — design

Status: **agreed 2026-12-03**, for 1.4 as shipped. Plugin pages through 8090 (#505) is 1.5 and out of scope here.

## Intent

An owner should be able to go from nothing to a car charging under Gleanvolt by following a single page for their
platform, top to bottom. Since 1.4, the charger, the car and the weather are external plugins, so a working setup
means installing Gleanvolt, installing the right plugins and connecting the two. Today that path is spread over
about six manual pages, and the steps for installing plugins are duplicated and inconsistent. For example, the
Linux tabs in `setting-up/charger.mdx` and `setting-up/weather.mdx` still say "Docker is simplest… or the zip",
not the `.deb`. The setup wizard says the charger isn't part of it, so the charger is exactly where a new owner
gets lost.

## Goals

- One guide per platform that reads straight through with no platform tabs: Raspberry Pi / Linux, Windows,
  Docker, NAS.
- Each guide ends with a **first charge running in a chosen mode, checked on the Overview**, not just with the
  plugins accepted.
- The steps every platform shares are written once, in en and in cs.
- The Docker path works with plain `docker compose`, without the deploy scripts. The owner names their charger
  and car plugins in one `.env` line.

## Non-goals

- Changing the deploy scripts. They fit the owner's own Pi and stay as they are, documented in
  `deploy/README.md` and linked from the Docker guide as the advanced path.
- Plugin pages through 8090, which is #505 (1.5).
- New product features.
- Home Assistant and MQTT. They stay a side doc.

## Anti-goals

- A guide that makes the owner pick tabs or jump to another page in the middle of a step.
- An owner following a guide literally and ending up with a plugin that can't save its settings, or doing a token
  step that isn't needed.
- Install steps for the same thing written in two places, which is how the stale Linux tabs happened.

## Approaches

| | What | Trade-off |
| --- | --- | --- |
| **A (chosen)** | A guide per platform. The shared steps are MDX partials imported into each guide. The reference pages keep the detail. | The most work up front, but every guide is a single path, and fixing a shared step once fixes it everywhere. |
| B | A single getting-started page with tabs at the steps that differ | Half the pages, but the tabs are what makes the current pages hard to follow. It doesn't stop the duplication either. |
| C | A checklist page that links the existing pages in order | Cheapest, but the owner still jumps between about six pages, and the inconsistent steps stay. |

The owner picked A.

## Design

### Where the guides live

The four existing `installation/` pages (`linux`, `windows`, `docker`, `nas`) become the full guides, so their
URLs and the links to them keep working. `installation/choosing` stays the entry point and sends the owner to one
of them. *My call:* the alternative was a new "Getting started" section, but that would leave the four install
pages as near-duplicates.

### Shape of every guide

1. **Before you start.** What you need: the inverter's and the charger's addresses
   (link: `preparing-devices`, `finding-devices`), which charger and which car you have, and the platform's
   prerequisites.
2. **Install Gleanvolt.** This step is specific to the platform.
3. **Open Gleanvolt, set the password, and save the recovery key.** *(Shared.)*
4. **The setup wizard:** Inverter, Site, Finish. *(Shared.)*
5. **Install your charger plugin.** Specific to the platform, preceded by a shared table:

   | Charger | Plugin |
   | --- | --- |
   | SolaX X1/X3-HAC, X1/X3-EVC | `solax` |
   | Huawei SCharger-7KS-S0, -22KT-S0 | `huawei` |
   | go-e Charger | `goe` |
   | Shelly TopAC | `shelly` |

6. **Accept it** under Settings → Plugins (the code check), and **set the charger's address** on its page.
   *(Shared.)*
7. **Install your car plugin.** A table (`volkswagen`, `skoda`, `vwgroup`, with the brands each covers), then the
   install step for the platform, then accepting it and signing in on its page *(shared)*. The guide marks this
   step as optional: without a car plugin, Gleanvolt still charges, it just doesn't know the car's battery level.
8. **Optional: weather** (`openweather`). Install it like the others and choose External under Settings →
   Weather. A short step that points to the `weather` page for details.
9. **First charge.** *(Shared.)* Plug in the car. The charger starts it on its own (Fast, 16 A) before any mode
   is picked. Pick a mode: Solar in daylight, or Fast for a quick check. Then confirm on the Overview that the
   charger's state and power show, and the car's level, if there's a car plugin. If it doesn't work, a link to
   troubleshooting, with the likely causes listed: the plugin isn't accepted, the charger's address is wrong, or
   another client holds the charger's Modbus connection.
10. **Next steps.** Links to the solar forecast, the grid tariff, choosing a mode, and updating.

### Per platform

- **Raspberry Pi / Linux:** Gleanvolt through the `.deb` (the `install.sh` one-liner). Each plugin through
  `curl … gleanvolt-plugin-release … install.sh | sudo sh -s <name>`. Logs through `journalctl`. One charger and
  one car are enforced by the packages (Provides/Conflicts).
- **Windows:** Gleanvolt through `winget install MartinPospisil.Gleanvolt`. Each plugin through winget where its
  package is listed, otherwise the zip. The builder checks each `plugins.json` `"winget"` flag when writing, and
  shows the zip as the fallback in a single place, not as a tab. Also covers the firewall prompt, the console
  window for the pairing code, and running at sign-in.
- **Docker** (a Pi or any Linux server):
  - Download `docker-compose.yml` and `.env.example` into `/opt/gleanvolt` (new release assets, below), and copy
    `.env.example` to `.env`.
  - Prepare the folders, one step:
    `sudo mkdir -p /opt/gleanvolt/{data,logs,plugins/<charger>,plugins/<car>}` then `sudo chown -R 1654:1654`.
    The guide explains that the containers run as user 1654.
  - In `.env`: `INVERTER_HOST`, `EV_CHARGER_HOST`, `TZ`, and
    `COMPOSE_PROFILES=<charger>,<car>[,openweather]`, picked from the tables. One charger and one car. If a second
    charger is started by mistake, Gleanvolt turns it away with a reason on Settings → Plugins.
  - Run `docker compose up -d`. To change a plugin later, edit the line and run the same command again.
  - A link to `deploy/README.md` for managing the Pi from another computer with the deploy scripts
    (`GLEANVOLT_PLUGINS`). The guide doesn't show that name anywhere else.
- **NAS:** the same compose file and `.env`, entered through the NAS's container app (as `nas.mdx` describes today),
  with `COMPOSE_PROFILES` set there. The folder ownership step is done in the NAS's own way. The page's existing NAS
  quirks stay.

### Shared steps as partials

- Location: `docs/manual/src/partials/{en,cs}/` (outside `content/docs`, so they don't become pages). Each partial
  is imported into each guide in its language.
- Partials: `password`, `wizard`, `accept-plugin`, `charger-table`, `car-table`, `first-charge`, `next-steps`.
- A partial must read correctly inside a numbered `<Steps>` list, so its headings and numbering come from the
  guide, not from the partial.
- A partial links with root-relative paths, because the same partial is imported from pages at different depths.

### Reference pages

- `setting-up/charger.mdx`, `car.mdx`, `weather.mdx`, `plugins.mdx`: the install tabs are replaced by one line
  linking to "Install your charger plugin" in each platform guide. The stale Linux tabs go with them. These pages
  keep what they're for: the plugin's page, its settings, refusals, disconnects.
- `setup-wizard.mdx`: keeps the detail, and its "the charger isn't part of setup" note points to the guide's
  charger step.
- The cs pages get the same changes.

### Making the Docker path work without the scripts

1. **Release assets.** `release.yml` attaches `docker-compose.yml` and `.env.example` to each Gleanvolt release,
   so the guide can link `…/releases/latest/download/docker-compose.yml`.
2. **Folder ownership.** It's a guide step (above), not an image change. *My call:* having the images fix their
   own folders would mean starting as root and then dropping to uid 1654, which is a security change that is
   too big for 1.4.
3. **`.env.example`:**
   - Next to the plugin lists, add a `COMPOSE_PROFILES=` block (commented) for plain compose, with the same
     lists. `GLEANVOLT_PLUGINS` stays and is marked as the deploy scripts' name.
   - Remove "Required for any plugin above" from `GLEANVOLT_PROVIDER_TOKEN`. The comment says instead that
     plugins pair by being accepted under Settings → Plugins, and that a token is optional and overrides that.
4. **Compose file comments** that say plugins are opted in "by .env … GLEANVOLT_PLUGINS" also mention
   `COMPOSE_PROFILES`.

### Docs housekeeping

- `docs/DOCKER.md` and `docs/NAS.md` point to the manual guides instead of repeating them.
- `DECISIONS.md`: a record on the per-platform guides with partials, and on `COMPOSE_PROFILES` as the plain-compose
  switch.
- `IMPLEMENTATION_LOG.md`: an entry before the PR.
- Screenshots: if a guide shows the wizard, Settings → Plugins or the Overview, it uses the existing screenshots
  where they fit, and new ones go through `npm run screenshots`. Run `screenshots:check` before the PR.

## Verification

- `npm run build` in `docs/manual`, link check clean, en and cs.
- **The Docker guide followed literally on a clean Linux machine or VM:** the files downloaded from a release (or
  the branch's copies until the release exists), the folders made, the profiles set, then `docker compose up -d`
  and the controller and plugins starting. The plugins' `/data` must be writable. Without a real charger, the
  check stops at the plugin knocking and being acceptable. That's enough to prove the path. Run it only with the
  folder and env steps from the guide, and never against the site's real charger (.6), which serves a single
  Modbus client.
- The `.deb` and winget guides are checked against the existing install pages and `plugins.json`, not run again.

## Left to the builder

- The exact wording, in en and in cs (plain, through the manual's existing style: no rationale essays).
- Whether `installation/choosing` gets a short "which guide" table or stays prose.
- How the NAS page phrases the ownership step for the NAS apps it covers.
- How the release workflow attaches the two files (as an extra step in the existing job).
