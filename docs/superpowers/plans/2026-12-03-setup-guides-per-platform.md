# Setup guides per platform Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Four end-to-end setup guides (Raspberry Pi / Linux, Windows, Docker, NAS), each going from nothing to a
first charge checked on the Overview. The shared steps are written once. The Docker path works with plain
`docker compose` and `COMPOSE_PROFILES`.

**Architecture:** The four `installation/<platform>.mdx` pages become the guides, keeping their URLs. The shared
steps are MDX partials in `docs/manual/src/partials/{en,cs}/`, imported into each guide. The reference pages lose
their install tabs and link to the guides instead. On the repo side, the release attaches `docker-compose.yml` and
`.env.example`, `.env.example` gets a `COMPOSE_PROFILES` block, and the stale token comment is fixed.

**Tech Stack:** Astro 7 + Starlight 0.42 (MDX, `<Steps>`), GitHub Actions (`release.yml`), Docker Compose.

**Spec:** `docs/superpowers/specs/2026-12-03-setup-guides-per-platform-design.md`

## Global Constraints

- Scope: 1.4 as shipped. Nothing about #505 (plugin pages through 8090).
- The deploy scripts (`deploy/_lib.sh`, `deploy.sh`, `deploy-controller-only.sh`) are not changed.
- The guides use no platform tabs. A guide never shows `GLEANVOLT_PLUGINS`, except in the Docker guide's single
  link to `deploy/README.md`.
- Every page and partial exists in en and cs. In cs, "import"/"export" stay untranslated, and mode names stay
  English (Solar, Fast…).
- Writing style: plain, short steps, no rationale essays.
- Charger table: SolaX X1/X3-HAC, X1/X3-EVC → `solax`. Huawei SCharger-7KS-S0, -22KT-S0 → `huawei`. go-e
  Charger → `goe`. Shelly TopAC → `shelly`.
- Car table: `volkswagen` (a Volkswagen ID., volkswagen.de). `skoda` (a Škoda, MyŠkoda Public API, API key from
  the MySkoda app). `vwgroup` (any VW Group brand, EU Data Act portal). The car step is marked optional.
- Containers run as uid 1654. The Docker folder step is
  `sudo mkdir -p /opt/gleanvolt/{data,logs,plugins/<charger>,plugins/<car>}` followed by
  `sudo chown -R 1654:1654 /opt/gleanvolt/data /opt/gleanvolt/logs /opt/gleanvolt/plugins`.
- First charge: the charger starts the car on its own (Fast, 16 A) when it is plugged in. Pick Solar in daylight,
  or Fast for a quick check. Confirm on the Overview.
- Never run a real plugin against the site charger (192.168.2.6). Never run a local `dotnet run` (it spends a
  Solcast call).
- The PR needs an `IMPLEMENTATION_LOG.md` entry at the top and a `DECISIONS.md` record. Branch from `origin/main`,
  no stacked PRs.

## Review Focus

1. **A partial imported into pages at different depths.** Links must work from every guide. Partials use
   root-relative manual links (`/en/setting-up/plugins/`), and `npm run build`'s link check must pass (Task 2,
   Task 7).
2. **A cs guide importing an en partial, or the reverse.** A reader would get mixed languages. The grep check in
   Task 7 fails when any `cs/` page imports from `partials/en/` or any `en/` page imports from `partials/cs/`.
3. **A Docker owner who sets the profiles but skips the folder step.** The plugin starts, but can't save its
   pairing. The guide must put the folder step before `docker compose up -d`, and say what the symptom is
   (`docker logs gleanvolt-plugin-<name>` shows "access denied" on `/data`). This is checked by the clean-VM run in
   Task 4.
4. **Two charger profiles, or a typo in a profile name.** Compose silently ignores an unknown profile, so the
   charger never starts. The Docker guide's check step must say that `docker compose ps` should list exactly
   `gleanvolt-controller` and the chosen plugins (Task 4).
5. **Anchors other pages and `skills/` link to on the pages being trimmed** (the install sections of
   `charger.mdx`, `weather.mdx` and `car.mdx`). These links must still resolve. `check-links.mjs` and
   `check-skills.mjs` run in `npm run build` (Task 6).

---

### Task 1: Make the Docker path work without the deploy scripts

**Files:**
- Modify: `.github/workflows/release.yml:517-520` (the "Add the Linux installer" step)
- Modify: `deploy/.env.example` (the plugin block near line 300; the `GLEANVOLT_PROVIDER_TOKEN` comment near
  line 323; the `COMPOSE_PROFILES` side note near line 123)
- Modify: `deploy/docker-compose.yml` (the header comments at lines 15–30 that say plugins are picked "by .env …
  GLEANVOLT_PLUGINS")

**Interfaces:**
- Produces: the release assets `docker-compose.yml` and `.env.example`, at
  `https://github.com/mpospisil/gleanvolt/releases/latest/download/docker-compose.yml` and `…/.env.example`. Task 4
  and Task 5 link to these.

- [ ] **Step 1: Check that the profiles select the right services**

Run:
```bash
cd deploy && COMPOSE_PROFILES=solax,volkswagen docker compose --env-file .env.example config --services | sort
```
Expected: exactly `gleanvolt-controller`, `gleanvolt-plugin-solax`, `gleanvolt-plugin-volkswagen`. Record this.
It is the behaviour the guide documents. If compose reads a stray `.env` in `deploy/`, run it from a scratch copy.

- [ ] **Step 2: Release assets**

In the "Add the Linux installer" step, also run `cp deploy/docker-compose.yml artifacts/docker-compose.yml` and
`cp deploy/.env.example artifacts/.env.example`, and make the step's comment say why: the Docker guide downloads
them from `releases/latest/download/`. The step already runs before the checksums, so `SHA256SUMS` covers both.

- [ ] **Step 3: `.env.example` edits**

- Below `#GLEANVOLT_PLUGINS=openweather,solax`, add:
  ```
  # Running `docker compose` yourself, without the deploy scripts? Then the same names go here instead:
  # your charger, your car, and any extras. One charger and one car.
  #COMPOSE_PROFILES=solax,volkswagen,openweather
  ```
  Then mark the `GLEANVOLT_PLUGINS` line as the deploy scripts' setting.
- Replace "Required for any plugin above; a new token there means a new one here, and a deploy." with: plugins pair
  by being accepted under Settings → Plugins, so no token is needed. A token set here is optional, and wins over
  being accepted.

- [ ] **Step 4: Compose header comment**

The header comments name `GLEANVOLT_PLUGINS` for the scripts and `COMPOSE_PROFILES` for plain compose, in one
sentence each.

- [ ] **Step 5: Verify**

Run Step 1's command again (same output). Then run
`grep -n "Required for any plugin" deploy/.env.example`. Expected: no match.
Run `actionlint .github/workflows/release.yml` if it is installed. Otherwise, run
`python3 -c "import yaml,sys;yaml.safe_load(open('.github/workflows/release.yml'))"`. Expected: no error.

- [ ] **Step 6: Commit**

```bash
git add .github/workflows/release.yml deploy/.env.example deploy/docker-compose.yml
git commit -m "Docker without the deploy scripts: compose files on the release, COMPOSE_PROFILES in .env.example"
```

### Task 2: Shared partials (en + cs)

**Files:**
- Create: `docs/manual/src/partials/en/{password,wizard,accept-plugin,charger-table,car-table,first-charge,next-steps}.mdx`
- Create: `docs/manual/src/partials/cs/` (the same seven names)
- Source the content from: `docs/manual/src/content/docs/{en,cs}/setting-up/{setup-wizard,plugins,charger,car}.mdx`,
  `using/overview.mdx`, `using/modes/choosing.mdx`

**Interfaces:**
- Produces: partial components imported as
  `import Password from '../../../../partials/en/password.mdx';` from `src/content/docs/en/installation/*.mdx`.
  Names: `Password`, `Wizard`, `AcceptPlugin`, `ChargerTable`, `CarTable`, `FirstCharge`, `NextSteps`.
  `AcceptPlugin` takes a prop `kind` with the value `"charger"`, `"car"` or `"weather"`, which picks the line about
  what to do on the plugin's page: the charger's address, signing in to the car account, or choosing External under
  Settings → Weather.

- [ ] **Step 1: Check that a partial renders inside `<Steps>`**

Before writing all seven, create `partials/en/password.mdx` and import it as a list item's body inside `<Steps>`
in `en/installation/linux.mdx`. Run `npm run build` in `docs/manual`. Then open
`dist/en/installation/linux/index.html` and confirm that the partial's text sits inside the `<ol>` item. If
Starlight's `<Steps>` rejects a component as a list item's content, put the partial *after* the step's lead
sentence (`1. Set a password.\n\n   <Password />`). Use whichever works, and use it for all partials.

- [ ] **Step 2: Write the seven partials, en**

Content per the spec's "Shape of every guide":
- `password`: open `http://gleanvolt.local:8090` (or the machine's address), set the password, save the recovery
  key. Use the screenshots `setup-password.png` and `setup-recovery-key.png`.
- `wizard`: Inverter, Site, Finish. Use `wizard-inverter.png`, `wizard-site.png`, `wizard-finish.png`.
- `accept-plugin`: Settings → Plugins, compare the code, Accept.
- `charger-table` and `car-table`: the Global Constraints tables.
- `first-charge`: the Global Constraints text, the three likely causes, and a link to `/en/troubleshooting/`.
- `next-steps`: solar forecast, grid tariff, choosing a mode, updating.

No headings in partials. Manual links are root-relative (`/en/...`). Images are imported from
`../../assets/screenshots/`.

- [ ] **Step 3: Write the seven partials, cs**

Translate from the matching cs reference pages' existing wording, so the terms stay consistent.

- [ ] **Step 4: Build**

Run: `cd docs/manual && npm run build`
Expected: the build succeeds, ending with "All links in N pages lead somewhere" and the skills check passing.

- [ ] **Step 5: Commit**

```bash
git add docs/manual/src/partials docs/manual/src/content/docs/en/installation/linux.mdx
git commit -m "Manual: shared setup steps as partials (en, cs)"
```

### Task 3: Raspberry Pi / Linux guide, and Windows guide (en + cs)

**Files:**
- Modify: `docs/manual/src/content/docs/{en,cs}/installation/linux.mdx`
- Modify: `docs/manual/src/content/docs/{en,cs}/installation/windows.mdx`
- Read for facts: `plugins.json` in `~/git/gleanvolt-chargers`, `~/git/gleanvolt-cars` and `~/git/gleanvolt-feeds`
  (each row's `"winget"` flag, and the winget id), and the existing pages

**Interfaces:**
- Consumes: the Task 2 partials.

- [ ] **Step 1: Linux guide**

Order (one `<Steps>`):
1. Before you start: the inverter's and charger's addresses (`preparing-devices`, `finding-devices`).
2. Install Gleanvolt with the `.deb` one-liner. Keep the page's current command.
3. `<Password />`
4. `<Wizard />`
5. Charger: `<ChargerTable />`, then
   `curl -fsSL https://github.com/mpospisil/gleanvolt-plugin-release/releases/latest/download/install.sh | sudo sh -s <name>`.
6. `<AcceptPlugin kind="charger" />`
7. Car (optional): `<CarTable />`, the same install line, then `<AcceptPlugin kind="car" />`.
8. Weather (optional): `install.sh … openweather`, then `<AcceptPlugin kind="weather" />`.
9. `<FirstCharge />`
10. `<NextSteps />`

One line says that the packages allow only one charger and one car plugin, and that installing another replaces
the first. Logs: `journalctl -u gleanvolt` and `journalctl -u gleanvolt-plugin-<name>`.

- [ ] **Step 2: Windows guide**

The same order. Install Gleanvolt with `winget install MartinPospisil.Gleanvolt`. For plugins, use the
`winget install` id from `plugins.json` for the rows where `"winget": true`. Below the plugin step, a single
"Not on winget yet?" paragraph covers the zip for the rest. If no row is `true` yet, the zip is the main step and
winget is mentioned as coming. Keep the firewall prompt, the console window with the pairing code, and running at
sign-in, from the current page.

- [ ] **Step 3: cs versions of both**

- [ ] **Step 4: Build**

Run: `cd docs/manual && npm run build`. Expected: success and a clean link check.

- [ ] **Step 5: Commit**

```bash
git add docs/manual/src/content/docs/{en,cs}/installation/{linux,windows}.mdx
git commit -m "Manual: Raspberry Pi / Linux and Windows guides, start to first charge"
```

### Task 4: Docker guide (en + cs), checked on a clean machine

**Files:**
- Modify: `docs/manual/src/content/docs/{en,cs}/installation/docker.mdx`

**Interfaces:**
- Consumes: the Task 1 release asset URLs and the Task 2 partials.

- [ ] **Step 1: Write the guide (en)**

Replace the `docker run` flow with:
1. Before you start (as in Linux).
2. Download the files:
   `sudo mkdir -p /opt/gleanvolt && cd /opt/gleanvolt`, then
   `sudo curl -fsSLO …/releases/latest/download/docker-compose.yml` and the same for `.env.example`, then
   `sudo cp .env.example .env`.
3. Pick the plugins: `<ChargerTable />`, `<CarTable />`, then edit `.env` to set `TZ`, `INVERTER_HOST`,
   `EV_CHARGER_HOST` and `COMPOSE_PROFILES=<charger>,<car>[,openweather]`.
4. Prepare the folders (the Global Constraints command), with one sentence on uid 1654.
5. `sudo docker compose up -d`, then `docker compose ps`. It lists `gleanvolt-controller` and exactly the plugins
   picked. If one is missing, the profile name is misspelled.
6. `<Password />`, `<Wizard />`
7. `<AcceptPlugin kind="charger" />`, `<AcceptPlugin kind="car" />` (optional), weather (optional)
8. `<FirstCharge />`
9. Changing a plugin: edit `COMPOSE_PROFILES`, make its `plugins/<name>` folder (same chown), then run
   `docker compose up -d --remove-orphans`.
10. A paragraph "Managing a Pi from another computer", linking to `deploy/README.md` on GitHub.
11. `<NextSteps />`

The troubleshooting line for step 4's symptom: the plugin's log shows access denied on `/data`, which means the
chown is missing.

- [ ] **Step 2: Check that `--remove-orphans` removes a plugin dropped from the profiles**

Run in a scratch copy, with `COMPOSE_PROFILES=solax` and then `goe`:
`docker compose config --services` and `docker compose up -d --remove-orphans --dry-run`.
Expected: the dry run stops `gleanvolt-plugin-solax`. If it doesn't, change step 9 to name
`docker compose rm -sf gleanvolt-plugin-<old>`. Use `--dry-run` only, and start nothing.

- [ ] **Step 3: Clean-machine run (the spec's Verification)**

On a throwaway Linux VM or a scratch Docker-in-Docker container, **not the Pi and not with the site's addresses**,
follow the en guide literally, using this branch's `deploy/docker-compose.yml` and `.env.example` in place of the
release downloads. Set `EV_CHARGER_HOST=192.0.2.1` (a documentation address) and `INVERTER_HOST=192.0.2.2`.
Expected:
- `docker compose ps` lists the controller and the chosen plugins as running.
- `docker logs gleanvolt-plugin-solax` shows it knocking, with its pairing code, and no `/data` write error.
- The controller's Settings → Plugins (port 8090 on the VM) lists it as waiting to be accepted.

Then repeat without the chown step, and confirm the symptom matches what the guide says. Record both results for
the implementation log.

- [ ] **Step 4: cs version**

- [ ] **Step 5: Build, then commit**

Run: `cd docs/manual && npm run build`. Expected: success.
```bash
git add docs/manual/src/content/docs/{en,cs}/installation/docker.mdx
git commit -m "Manual: Docker guide with COMPOSE_PROFILES, start to first charge"
```

### Task 5: NAS guide (en + cs)

**Files:**
- Modify: `docs/manual/src/content/docs/{en,cs}/installation/nas.mdx`
- Modify: `docs/NAS.md` (point to the manual page, and keep only what the manual lacks)

**Interfaces:**
- Consumes: the Task 1 asset URLs and the Task 2 partials.

- [ ] **Step 1: Write the guide**

Same order as Docker. The compose file and `.env` content are pasted into or uploaded to the NAS container app
(keep the page's current per-app instructions and its #509 port note). `COMPOSE_PROFILES` is set as an
environment variable of the project, or in the `.env` the app reads. Folder ownership: the NAS app's way of
giving uid 1654 write access to the folders, and the page's existing advice on that if present. Otherwise, a
`chown` over SSH.

- [ ] **Step 2: cs version, `docs/NAS.md` trimmed to a pointer plus its NAS-specific extras**

- [ ] **Step 3: Build, then commit**

Run: `cd docs/manual && npm run build`. Expected: success.
```bash
git add docs/manual/src/content/docs/{en,cs}/installation/nas.mdx docs/NAS.md
git commit -m "Manual: NAS guide, start to first charge"
```

### Task 6: Reference pages point to the guides

**Files:**
- Modify: `docs/manual/src/content/docs/{en,cs}/setting-up/{charger,weather,car,plugins,setup-wizard}.mdx`
- Modify: `docs/manual/src/content/docs/{en,cs}/installation/choosing.mdx`
- Modify: `docs/DOCKER.md`

- [ ] **Step 1: Find inbound anchors before cutting**

Run:
```bash
grep -rnoE "(charger|weather|car|plugins)/#[a-z0-9-]+" docs/manual/src skills README.md docs/*.md | sort -u
```
Keep every heading those anchors name, or point the linking page to the new target.

- [ ] **Step 2: Trim**

- `charger.mdx`, `weather.mdx`, `car.mdx`: replace the install `<Tabs>` with a single line linking to the
  plugin step of each guide (`/en/installation/linux/`, `windows/`, `docker/`, `nas/`). Drop the stale Linux tab
  text, and drop the `Tabs` import if it is no longer used.
- `setup-wizard.mdx`: the note "the charger isn't part of setup" links to the guides' charger step.
- `choosing.mdx`: each platform paragraph ends with a link to its guide.
- `docs/DOCKER.md`: point to the manual's Docker guide for setup, and keep the operator reference that the manual
  lacks.

- [ ] **Step 3: cs pages, the same**

- [ ] **Step 4: Build**

Run: `cd docs/manual && npm run build`. Expected: success, a clean link check, and the skills check passing.

- [ ] **Step 5: Commit**

```bash
git add docs/manual/src/content/docs docs/DOCKER.md
git commit -m "Manual: charger, car and weather pages link to the platform guides"
```

### Task 7: Final checks, notes, and the PR

**Files:**
- Modify: `docs/DECISIONS.md` (append), `docs/IMPLEMENTATION_LOG.md` (new entry at the top)

- [ ] **Step 1: Language check**

Run:
```bash
grep -rln "partials/cs/" docs/manual/src/content/docs/en; grep -rln "partials/en/" docs/manual/src/content/docs/cs
```
Expected: no output.

- [ ] **Step 2: No platform tabs and no `GLEANVOLT_PLUGINS` in the guides**

Run:
```bash
grep -ln "<Tabs" docs/manual/src/content/docs/*/installation/{linux,windows,docker,nas}.mdx; grep -n "GLEANVOLT_PLUGINS" docs/manual/src/content/docs/*/installation/*.mdx docs/manual/src/partials -r
```
Expected: no output.

- [ ] **Step 3: Screenshots**

Run: `cd docs/manual && npm run screenshots:check`. Expected: pass. If a fingerprint fails because a page
changed, run `npm run screenshots` and commit the result.

- [ ] **Step 4: DECISIONS.md record (2026-12-03)**

What was found (setup spread over about six pages, stale Linux tabs), what was decided (per-platform guides in
`installation/`, shared partials, `COMPOSE_PROFILES` for plain compose, compose files as release assets, folder
ownership as a guide step and not a root entrypoint), and the consequences accepted (four guides × two languages
to maintain, and plain compose doesn't enforce one charger).

- [ ] **Step 5: IMPLEMENTATION_LOG.md entry at the top**

Covers the files changed, the Task 4 clean-machine results (including the no-chown symptom), and the
`--remove-orphans` finding.

- [ ] **Step 6: Commit, push, PR**

```bash
git add docs/DECISIONS.md docs/IMPLEMENTATION_LOG.md
git commit -m "Notes: setup guides per platform"
git push -u origin docs/setup-guides-design
gh pr create -t "Setup guides per platform, start to first charge" -b "<from the log entry: architecture, Docker findings, files>"
```
Check first that `origin/main` hasn't moved past a merge that conflicts (`git fetch && git rebase origin/main`).
The branch must be based on main.
