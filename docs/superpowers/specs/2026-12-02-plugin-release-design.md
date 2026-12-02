# Plugin release: a .deb and winget for every plugin

Date: 2026-12-02. Status: for the owner's approval.

## Intent

A plugin must install on every platform Gleanvolt installs on, in the same way: whoever installed Gleanvolt from
the `.deb` installs their charger plugin from a `.deb`, whoever used winget uses winget. Each plugin is its own
package, as Gleanvolt is.

Why now: #445 (1.4) removes the built-in charger drivers. After it, a `.deb` user, which is the manual's recommended
Pi path, can only run the charger plugin from a zip started by hand. Nothing restarts it after a reboot, so charge
control silently stops. Docker users are already covered by `GLEANVOLT_PLUGINS` in the compose file.

## Goals

- Each released plugin ships, besides today's image and zips:
  - `gleanvolt-plugin-<name>_<version>_amd64.deb` and `_arm64.deb`: a systemd service, enabled and started on
    install, upgraded by installing again.
  - a winget package `MartinPospisil.Gleanvolt.Plugin.<Project>` (e.g. `…Plugin.Solax`) after its first manual
    submission.
  - a one-line Linux install that finds the newest release of that plugin.
- One shared release workflow, in a new public MIT repo `mpospisil/gleanvolt-plugin-release`, called by
  gleanvolt-chargers, gleanvolt-cars and gleanvolt-feeds. A packaging fix is made once.
- The same checks as Gleanvolt's release before anything is published: start each built binary and query it,
  install and purge the `.deb` on both architectures, attest the files.
- Usable by a third-party plugin on GitHub: the workflow takes everything plugin-specific as inputs.

## Non-goals

- No Windows container image for plugins: a plugin must reach a LAN device, and Windows containers have no host
  networking. winget covers Windows.
- No Windows service. A winget plugin runs in a terminal window, exactly as Gleanvolt does on Windows, with the same
  caveat in the manual.
- Gleanvolt itself does not move onto the shared workflow. Its release (dispatch, computed build number, NuGet) stays
  as it is.
- Gleanvolt never installs, starts or supervises a plugin (agreed 2026-11-23). Its installer does not offer plugins.
- No packaging in the SDK (approach C, below). It may be added later for non-GitHub authors.
- No .rpm, no 32-bit ARM. These have the same limits as Gleanvolt's `.deb`.

## Anti-goals

- A one-line install that, in a repo holding several plugins, installs the wrong plugin, because GitHub's
  `releases/latest` is whichever plugin was released last.
- A `.deb` plugin whose **Open** link in Gleanvolt points at `localhost`, so it only works from the Pi's own
  browser.
- A dry run or a failed check that leaves anything permanent: a GHCR tag, a GitHub Release, a winget PR.

## Approaches

- **A. Copy Gleanvolt's packaging into each plugin repo.** Quick for chargers, but three near-identical copies drift
  apart.
- **B. A shared reusable workflow in its own repo, called by each plugin repo.** One place for the packaging, the
  checks and the install script. Any public GitHub repo can call it. **Chosen.**
- **C. Packaging as MSBuild targets in the SDK (`Gleanvolt.Plugins.Hosting`).** This would build the `.deb` only.
  Publishing (GHCR, the Release, attestations, the winget PR, hosting `install.sh`) still needs CI, so B is
  needed anyway. A packaging fix would also need an SDK release and every plugin to bump. Rejected for now. It
  can be added later under B if a non-GitHub author asks.

## Design

### The new repo: `mpospisil/gleanvolt-plugin-release` (public, MIT)

```
.github/workflows/release.yml     reusable (on: workflow_call); the whole release of one plugin
.github/workflows/winget.yml      reusable; submits one plugin's win-x64 zip to winget
.github/workflows/ci.yml          lints the templates, shellchecks install.sh, builds a sample .deb
packaging/nfpm.yaml               templated by env: name, version, arch, port, description, licence
packaging/plugin.service          templated unit (see below)
packaging/plugin.env              the conffile template
packaging/scripts/{postinst,prerm,postrm}.sh
install.sh                        the one-line install for any plugin
README.md                         how a plugin repo calls it; how to submit a new plugin to winget
```

It is versioned by tags `v1`, `v1.0.0`, …. Plugin repos call `@v1`, a moving major tag. A breaking input change means
`v2`.

### Inputs to `release.yml`

From the caller, which reads its own `plugins.json` and the pushed tag (`<name>-v<version>`), as today:

| Input | Example | Use |
|---|---|---|
| `name` | `solax` | package, image, service and tag name |
| `project` | `Solax` | `<name>/src/Gleanvolt.Plugin.<project>/…csproj`, winget id |
| `section` | `Solax` | image build arg, as today |
| `port` | `8098` | the page's port in the image, the unit and the smoke test |
| `version` | `1.0.1` | from the tag |
| `kind` | `charger` | the package description and the release notes' wording |
| `winget` | `true` | submit to winget after the release |
| `dry-run` | `false` | build and check everything, publish nothing |

Secrets: `RELEASE_TAG_TOKEN` (a PAT with `contents: write`, so the Release it creates triggers the winget workflow)
and `WINGET_TOKEN` (classic PAT, `public_repo`, owner of the winget-pkgs fork). These are the names Gleanvolt uses. As
of 2026-12-02 only gleanvolt has them. The owner adds both to gleanvolt-chargers, -cars and -feeds (a fine-grained
PAT that covers those repos) before the first real release. Without `RELEASE_TAG_TOKEN` the workflow falls back to
`GITHUB_TOKEN` and says in the run summary that winget must be dispatched by hand, as Gleanvolt's does.

Third parties (decided by Claude, for `v1`): `winget-id-prefix` (default `MartinPospisil.Gleanvolt.Plugin.`),
`maintainer`, `homepage` (default: the calling repo) and `license` (default `MIT`) are inputs with defaults. The
layout (`<name>/src/Gleanvolt.Plugin.<project>/`, `<name>/Gleanvolt.Plugin.<project>.slnx`, `docker/Dockerfile` with
today's build args, `LICENSE` and `THIRD-PARTY-NOTICES.md` at the root) is a documented convention, not an input.
The GHCR owner is always the calling repo's owner. A third party follows the layout or forks the workflow.

A plugin repo's `release.yml` becomes: on a tag `*-v*` or a dispatch with `tag` and `dry-run`, a tiny job reads
`plugins.json`, then `uses: mpospisil/gleanvolt-plugin-release/.github/workflows/release.yml@v1`. `plugins.json` gains
an optional `"winget": false` for a plugin not yet submitted. It defaults to false until its first manual submission
is merged.

### Jobs, in order

1. **test**: `dotnet test <name>/Gleanvolt.Plugin.<project>.slnx -c Release`.
2. **build** (matrix `win-x64`, `linux-x64`, `linux-arm64`, each leg on its own runner OS, as in Gleanvolt):
   self-contained publish, then **smoke-start**. The binary runs with `Urls=http://127.0.0.1:<port>`, no Gleanvolt
   reachable and a temp `DataDirectory`. It must stay up and answer `GET /` with 200 within 30 s. Then the zip is
   made, as today. The two Linux legs also build the `.deb` with nfpm, install it with apt, check
   `systemctl is-active gleanvolt-plugin-<name>` and the page on its port, then `apt purge` and check that nothing
   is left.
3. **image**: as today (linux/amd64 + arm64, `:<version>` and `:latest`). In a dry run it builds without pushing.
4. **release** (skipped in a dry run): `SHA256SUMS` over the zips, the `.deb`s and `install.sh`; build provenance
   attestations; `gh release create <tag>` with `RELEASE_TOKEN`, `--prerelease` when the version has a hyphen.
5. **winget** (on the release event, in the plugin repo, via the reusable `winget.yml`): `winget-releaser` with
   `identifier: MartinPospisil.Gleanvolt.Plugin.<project>` and
   `installers-regex: '^gleanvolt-plugin-<name>-[0-9][0-9A-Za-z.+-]*-win-x64\.zip$'`. It only runs for plugins
   whose `plugins.json` row has `"winget": true`.

Tags stay the trigger, as today. A tag whose run fails has published nothing, because every publishing step comes
after every check, so deleting and re-pushing it is harmless. The order today (image before checks) changes so that
the image is pushed only after the build legs pass.

### The .deb

- **Package** `gleanvolt-plugin-<name>`, MIT, `Depends` as Gleanvolt's (libc, ICU alternatives, libssl3, …).
  **Recommends** `gleanvolt` and `avahi-daemon`, not Depends: the plugin may run on another machine than Gleanvolt.
- **One per kind** (decided by Claude): every `.deb` declares `Provides: gleanvolt-<kind>-plugin` and
  `Conflicts: gleanvolt-<kind>-plugin`, so apt replaces one charger plugin with another rather than running two.
  The charger serves one Modbus client, and the deploy scripts refuse two charger plugins for the same reason.
  Feeds are exempt: `kind: feed` declares neither, because several feeds can run side by side.
- **Files**: `/opt/gleanvolt-plugin-<name>/` (publish output), `/usr/lib/systemd/system/gleanvolt-plugin-<name>.service`,
  `/etc/gleanvolt-plugin-<name>/plugin.env` (conffile, `noreplace`), `/usr/share/doc/gleanvolt-plugin-<name>/`
  (LICENSE, notices, README).
- **User** `gleanvolt-plugin-<name>`, a system user, created in postinst. **Data** `/var/lib/gleanvolt-plugin-<name>`,
  mode 0700. This keeps each plugin's saved settings and keys separate from Gleanvolt's and from other plugins'.
- **Unit**: `Type=simple` (plugin hosts do not call `AddSystemd`; adding it is a later SDK change, see "Left to the
  builder"), `Restart=on-failure`, `SuccessExitStatus=143`, `WorkingDirectory=/var/lib/…`,
  `Environment=DataDirectory=/var/lib/…`, `Environment=Urls=http://0.0.0.0:<port>`, then
  `EnvironmentFile=-/etc/…/plugin.env` so that the owner's values win. Hardening as Gleanvolt's
  (`ProtectSystem=strict`, `ProtectHome`, `PrivateTmp`, `PrivateDevices`, `NoNewPrivileges`,
  `ReadWritePaths=/var/lib/…`). Logs go to the journal; plugins have no file sink.
- **plugin.env** as shipped: `Gleanvolt__Endpoint=http://localhost:8090`, and a commented `Gleanvolt__PageUrl`.
- **postinst** writes `Gleanvolt__PageUrl=` into plugin.env **only on first install and only if the line is still
  commented**, so the **Open** link works from a phone: `http://<hostname>.local:<port>/` when `avahi-daemon` is
  active, otherwise `http://<first non-loopback IPv4>:<port>/`, with a printed hint that a fixed address keeps it
  valid (decided by Claude). It enables and starts the
  service, and prints the page's address and that the plugin now waits to be accepted under Gleanvolt's
  **Settings → Plugins**.
- **Upgrade** = install the newer `.deb`; the service restarts. **Remove** stops and disables it. **Purge** also
  deletes `/etc/…` and `/var/lib/…`, as Gleanvolt's does.
- A dry run's version is `<version>~dev`, as in Gleanvolt, so it sorts below the release.

### install.sh

Served from the shared repo's own latest release:

```sh
curl -fsSL https://github.com/mpospisil/gleanvolt-plugin-release/releases/latest/download/install.sh | sudo sh -s solax
```

- It knows the official plugins' repos: `solax|huawei|goe|shelly` → gleanvolt-chargers,
  `volkswagen|skoda|vwgroup` → gleanvolt-cars, `openweather` → gleanvolt-feeds. Any other plugin is reached with
  `--repo owner/repo <name>`.
- It finds the newest **non-prerelease** release whose tag starts with `<name>-v` through the GitHub API
  (`/repos/<repo>/releases?per_page=100`, the first match). It doesn't use `releases/latest`.
  `PLUGIN_VERSION=1.0.1` pins a version.
- Before installing, it warns and stops (override `--force`) if a container named `gleanvolt-plugin-*` of the same
  kind is running, or if the plugin's port is already taken. Two copies of one charger plugin would fight over the
  charger and the port (decided by Claude).
- Then it works as Gleanvolt's: check the architecture (arm64/amd64; it refuses 32-bit), download `SHA256SUMS` and the
  `.deb`, verify, `apt install`, print the page address.
- Gleanvolt's manual (en + cs) installation pages for Linux link the one-liner beside their charger section.

### winget

- Per plugin: `MartinPospisil.Gleanvolt.Plugin.<project>`, a zip holding a portable exe, command alias
  `gleanvolt-plugin-<name>`. Its first version is a manual PR to microsoft/winget-pkgs, the same as Gleanvolt's
  first (`packaging/winget/README.md` in this repo). The shared repo's README holds the manifest template and the
  steps.
- On Windows the plugin runs in a terminal and its data goes to `data/` beside the exe, under winget's packages
  folder. The plugin READMEs and the manual say so, with the same "closes with the window" caveat as Gleanvolt.

### Rollout

1. Create `gleanvolt-plugin-release` with the workflows, templates, `install.sh` and CI. Tag `v1.0.0` and `v1`. The
   repo publishes nothing on its own except `install.sh` in its Release.
2. gleanvolt-chargers: switch `release.yml` to the shared workflow, with dry-run dispatch. Prove it with a dry run
   of `solax`.
3. Ask before the first real tag. Then `solax-v1.4.0`: the first `.deb` tags are above the released 1.3.3 and match
   Gleanvolt 1.4, `solax|huawei|goe|shelly-v1.4.0`; cars and feeds follow, when asked, as `volkswagen-v1.0.2`,
   `skoda-v1.0.1`, `vwgroup-v1.0.1` and `openweather-v1.4.1`. It is proven on the owner's **second Raspberry Pi, freshly
   installed** (decided by the owner); the production Pi stays on its Docker plugin. On the test Pi:
   - Gleanvolt from a `release.yml` dry run's arm64 `.deb` (`1.4.0~dev`). The latest release, 1.3.2, predates
     pairing (needs 1.3.3+). The `~dev` version sorts below 1.4.0, so the real release upgrades it later.
   - Gleanvolt must leave setup mode for pairing (plugin hubs are not mapped in setup mode), so the wizard gets the
     inverter's address (.10). Whether the inverter takes a second Modbus client beside the production Pi is checked
     first; if not, the production controller is stopped for the test.
   - The plugin by the one-line install. Check: the service runs, the plugin asks to be paired, Accept works, the
     **Open** link opens from a phone, the page survives a reboot, `apt purge` leaves nothing.
   - Reading the charger (.6) needs the production plugin stopped for the duration, because the charger serves one
     Modbus client. The production Pi's charging is idle during the test.
4. Submit the first winget manifests by hand, for the chargers first, once the plugin SDK resolves WinGet's
   `Links\` shim (#498). Flip `"winget": true` after each is merged.
5. gleanvolt-cars and gleanvolt-feeds: the same switch, released only when asked.
6. Docs: each plugin README gets ".deb" and "winget" sections. Gleanvolt manual (en + cs) installation pages for
   Linux and Windows describe adding the plugin. `docs/DECISIONS.md` records B over A/C. RELEASING.md in each plugin
   repo points at the shared repo.

### Part of the 1.4 release (decided by the owner)

Gleanvolt 1.4 is not cut until the plugin packages are out, at least the four chargers' `.deb`s and their
`install.sh`. Their winget packages follow as their manual submissions are merged. The manual's Linux and Windows
installation pages (en + cs), describing adding the charger plugin by `.deb` and winget, ship in 1.4's docs.
`docs/RELEASING.md` gains a 1.4 checklist line: charger plugin `.deb`s released before `release.yml` runs.

## Left to the builder

- The exact nfpm templating (env substitution versus generating the yaml), and the `description` text per kind.
- Whether the smoke test also checks `/` returns the page's frame, or only 200.
- Whether gleanvolt-chargers' CI also builds a `.deb` on PRs. Nice to have, not required.
- A later SDK change, `AddSystemd()` in `PluginWebHost`, lets the unit become `Type=notify`. Not part of this
  work.
