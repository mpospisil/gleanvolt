# Plugin release (.deb and winget) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every Gleanvolt plugin release ships a `.deb` (systemd service, amd64 + arm64), a winget package and a
one-line Linux install, beside today's image and zips, from one shared reusable workflow. This is part of Gleanvolt
1.4.

**Architecture:** A new public MIT repo `mpospisil/gleanvolt-plugin-release` holds a reusable `release.yml`, a
reusable `winget.yml`, packaging templates rendered by `envsubst` and fed to nfpm, and `install.sh`. Every step with
logic is a shell script tested with bats, and the YAML only wires them. gleanvolt-chargers, -cars and -feeds replace
their `release.yml` with a caller of `@v1`.

**Tech Stack:** GitHub Actions (reusable workflows), bash/POSIX sh, nfpm, bats-core, shellcheck, actionlint,
winget-releaser (komac), .NET 10 self-contained publish.

**Spec:** `docs/superpowers/specs/2026-12-02-plugin-release-design.md` (gleanvolt repo). Read it first.

## Global Constraints

- The new repo is `mpospisil/gleanvolt-plugin-release`: public, MIT, local clone at `~/git/gleanvolt-plugin-release`.
- Package name `gleanvolt-plugin-<name>`. File names: `gleanvolt-plugin-<name>_<version>_<arch>.deb`, with arch
  `amd64` or `arm64`, and the zips as today, `gleanvolt-plugin-<name>-<version>-<rid>.zip`.
- Paths: `/opt/gleanvolt-plugin-<name>/`, `/usr/lib/systemd/system/gleanvolt-plugin-<name>.service`,
  `/etc/gleanvolt-plugin-<name>/plugin.env` (conffile, noreplace), `/var/lib/gleanvolt-plugin-<name>` (0700),
  `/usr/share/doc/gleanvolt-plugin-<name>/`. System user and group: `gleanvolt-plugin-<name>`.
- The binary in `/opt/...` is `Gleanvolt.Plugin.<project>`.
- `kind` is one of `charger`, `car`, `feed`. A charger or car `.deb` has `Provides`, `Conflicts` and `Replaces`
  `gleanvolt-<kind>-plugin`. A feed has none of the three.
- `Depends` is copied unchanged from gleanvolt's `packaging/linux/nfpm.yaml`; `passwd` stays because postinst runs
  `useradd`. `Recommends: gleanvolt, avahi-daemon`.
- A dry-run version is `<version>~dev` in the `.deb` and nothing is published: no GHCR push, no Release, no winget.
- Secrets have the names `RELEASE_TAG_TOKEN` and `WINGET_TOKEN`. Without `RELEASE_TAG_TOKEN` the workflow falls back
  to `GITHUB_TOKEN` and writes a run-summary line telling the owner to dispatch winget by hand.
- winget id: `<winget-id-prefix><project>`, prefix default `MartinPospisil.Gleanvolt.Plugin.`. Command alias
  `gleanvolt-plugin-<name>`.
- Tags in plugin repos stay `<name>-v<version>`. The shared repo is tagged `v1.0.0`, with `v1` moved along.
- **Never** push a release tag, run a non-dry release, create the repo, or submit to winget without the owner's
  explicit yes for that step ([ask-before-official-release]). No stacked PRs: each repo's PR is based on its main.
- Each user-facing text in the Gleanvolt manual goes in both en and cs. Grid "import"/"export" and mode names stay
  untranslated in Czech.

## Review Focus

1. **A repo holding several plugins.** `install.sh solax` must pick the newest `solax-v*` non-prerelease release, even
   when a `huawei-v*` or a prerelease `solax-v1.1.0-rc1` is newer. This is covered by bats tests in Task 4.
2. **Upgrade keeps the owner's edits.** Installing a newer `.deb` over an edited `plugin.env` (including a PageUrl the
   owner changed) must not touch it, and postinst must not write PageUrl a second time. This is covered in Task 2,
   `postinst_upgrade_keeps_page_url`.
3. **Purge leaves nothing; remove keeps data.** `apt remove` stops and disables the service but keeps `/var/lib`.
   `apt purge` removes `/etc/...`, `/var/lib/...` and the user. This is covered by `deb-check.sh` in Task 3.
4. **Two charger plugins.** Installing `gleanvolt-plugin-huawei` with `gleanvolt-plugin-solax` installed removes the
   SolaX package rather than running both, and `install.sh` refuses when a `gleanvolt-plugin-<same-kind>` container
   is running. This is covered in Task 2 (`charger_deb_provides_and_conflicts`) and Task 4.
5. **No mDNS daemon.** On a host without `avahi-daemon` active, PageUrl is the first non-loopback IPv4, not
   `<hostname>.local`. With neither available, the line stays commented and a hint is printed. This is covered in
   Task 2.

---

### Task 1: The shared repo and its CI

**Files** (in `~/git/gleanvolt-plugin-release`):
- Create: `README.md`, `LICENSE` (MIT, "Martin Pospisil"), `.github/workflows/ci.yml`, `tests/helpers.bash`

**Interfaces:**
- Produces: CI jobs `lint` (shellcheck on `**/*.sh`, actionlint on `.github/workflows/*.yml`) and `bats` (runs
  `bats tests/`). Later tasks add their tests under `tests/` and they run with no CI change.

- [ ] **Step 1:** Ask the owner to confirm `gh repo create mpospisil/gleanvolt-plugin-release --public`. Create it,
  clone it to `~/git/gleanvolt-plugin-release`, and branch `initial`.
- [ ] **Step 2:** Write `ci.yml`: on push to main and on pull_request. `lint` installs shellcheck and actionlint;
  `bats` runs `sudo apt-get install -y bats nfpm-or-go-install` (nfpm by its apt repo or
  `go install github.com/goreleaser/nfpm/v2/cmd/nfpm@latest`) and then `bats tests/`. Add one placeholder test
  `tests/smoke.bats: "bats runs"` that asserts `true`.
- [ ] **Step 3:** Run `bats tests/` and `shellcheck` locally. Expected: 1 test, 0 failures.
- [ ] **Step 4:** In the README, give the purpose, the plugin repo layout convention (from the spec's "Third
  parties"), and placeholders for "Calling it", "install.sh" and "winget", which later tasks fill in.
- [ ] **Step 5:** Commit, push the branch, `gh pr create`. CI must be green.

### Task 2: The .deb: templates, maintainer scripts, `build-deb.sh`

**Files:**
- Create: `packaging/nfpm.yaml.in`, `packaging/plugin.service.in`, `packaging/plugin.env.in`,
  `packaging/postinst.sh.in`, `packaging/prerm.sh.in`, `packaging/postrm.sh.in`, `packaging/build-deb.sh`
- Create: `tests/build-deb.bats`, `tests/postinst.bats`, `tests/fixture/Gleanvolt.Plugin.Fixture` (executable sh)

**Interfaces:**
- Produces:
  `packaging/build-deb.sh --publish-dir DIR --name N --project P --version V --arch amd64|arm64 --port PORT --kind K --docs-dir DIR --out DIR [--maintainer M] [--homepage URL] [--license L]`.
  It writes `$OUT/gleanvolt-plugin-N_V_ARCH.deb` and prints its path. `--docs-dir` holds `LICENSE`,
  `THIRD-PARTY-NOTICES.md` and `README.md`.
- The rendering variables (exported, then `envsubst` with an **explicit variable list** so that the scripts' own `$`
  survive): `PLUGIN_NAME PLUGIN_PROJECT PLUGIN_VERSION PLUGIN_ARCH PLUGIN_PORT PLUGIN_KIND PLUGIN_MAINTAINER PLUGIN_HOMEPAGE PLUGIN_LICENSE PLUGIN_DESCRIPTION PUBLISH_DIR DOCS_DIR`.
- The fixture is a shell script that reads `Urls`, parses the port and runs `exec python3 -m http.server <port>`. It
  stands in for a plugin binary in the bats tests and in Task 3's CI install test.

- [ ] **Step 1: Write the failing tests** in `tests/build-deb.bats`. Each builds from the fixture publish dir into a
  temp out dir and reads fields with `dpkg-deb -f` and `dpkg-deb -c`:
  - `deb_name_and_fields`: the file is `gleanvolt-plugin-fixture_1.2.3_amd64.deb`; `Package` is
    `gleanvolt-plugin-fixture`; `Version` is `1.2.3`; `Recommends` contains `gleanvolt` and `avahi-daemon`;
    `License` or the copyright is MIT.
  - `dev_version_keeps_tilde`: with `--version 1.2.3~dev`, `Version` is `1.2.3~dev`.
  - `charger_deb_provides_and_conflicts`: with `--kind charger`, `Provides`, `Conflicts` and `Replaces` all equal
    `gleanvolt-charger-plugin`.
  - `feed_deb_has_no_conflicts`: with `--kind feed`, there are no `Provides` and no `Conflicts`.
  - `contents_paths`: `dpkg-deb -c` lists `./opt/gleanvolt-plugin-fixture/Gleanvolt.Plugin.Fixture`,
    `./usr/lib/systemd/system/gleanvolt-plugin-fixture.service`, `./etc/gleanvolt-plugin-fixture/plugin.env`, and
    the three files under `./usr/share/doc/gleanvolt-plugin-fixture/`.
  - `unit_rendered`: the extracted unit contains `ExecStart=/opt/gleanvolt-plugin-fixture/Gleanvolt.Plugin.Fixture`,
    `Environment=Urls=http://0.0.0.0:8123`, `Environment=DataDirectory=/var/lib/gleanvolt-plugin-fixture`,
    `User=gleanvolt-plugin-fixture`, `ReadWritePaths=/var/lib/gleanvolt-plugin-fixture`, `Type=simple`,
    `SuccessExitStatus=143`, and the `EnvironmentFile=-/etc/...` line **after** the Environment lines. It contains
    no `${`.
- [ ] **Step 2:** Run `bats tests/build-deb.bats`. Expected: FAIL (no script).
- [ ] **Step 3: Implement the templates and `build-deb.sh`.**
  - The unit follows gleanvolt's `packaging/linux/gleanvolt.service` for `Restart=on-failure`, `RestartSec=10`,
    `TimeoutStopSec=60`, the hardening block and `network-online` ordering, with the spec's differences: `Type=simple`
    and no file log.
  - `plugin.env.in` ships `Gleanvolt__Endpoint=http://localhost:8090` and a commented `# Gleanvolt__PageUrl=`, with a
    header saying the file is the owner's, as in gleanvolt.env.
  - `build-deb.sh` renders into a temp dir and appends the `provides`, `conflicts` and `replaces` block to the
    rendered nfpm yaml when kind is not `feed`. It sets `PLUGIN_DESCRIPTION` per kind (charger: "EV charger plugin
    for Gleanvolt"; car: "Car plugin for Gleanvolt"; feed: "Data feed plugin for Gleanvolt"), then runs
    `nfpm package --packager deb --config <rendered> --target <path>` with `version_schema: none`.
- [ ] **Step 4:** Run `bats tests/build-deb.bats`. Expected: all pass.
- [ ] **Step 5: Write the failing postinst tests** in `tests/postinst.bats`. The rendered postinst runs with the
  overridable env `PLUGIN_ENV_FILE` (default `/etc/...`), `PLUGIN_SKIP_SYSTEMCTL=1` and `PLUGIN_SKIP_USERADD=1`, plus
  stub commands on `PATH` for `systemctl is-active avahi-daemon`, `hostname` and `ip`:
  - `postinst_writes_local_name_with_avahi`: when avahi is active and the hostname is `pi2`, the env file gets
    `Gleanvolt__PageUrl=http://pi2.local:8123/` and the commented line is gone.
  - `postinst_writes_ip_without_avahi`: when avahi is inactive and `ip -4 -o addr` stub lists `lo 127.0.0.1` and
    `eth0 192.168.2.50/24`, the result is `http://192.168.2.50:8123/`.
  - `postinst_leaves_comment_with_nothing`: with no avahi and no non-loopback address, the line stays commented, and
    stdout contains `Gleanvolt__PageUrl`.
  - `postinst_upgrade_keeps_page_url`: called as `postinst configure 1.0.0` (an upgrade) with an uncommented
    `Gleanvolt__PageUrl=http://mine:1/`, the file is byte-identical afterward. Called as `configure` with an empty
    old version but an owner-set line, it is also unchanged.
  - `postinst_prints_next_step`: stdout contains `:8123` and `Settings → Plugins`.
- [ ] **Step 6:** Run them. Expected: FAIL.
- [ ] **Step 7: Implement the maintainer scripts.**
  - postinst, on `configure`: create the system user and group if missing (`useradd --system --no-create-home --shell /usr/sbin/nologin`);
    create `/var/lib/gleanvolt-plugin-<name>` with owner user and mode 0700; `chgrp` the env file to the group,
    mode 0640; PageUrl only when `$2` is empty **and** the line is still commented; then `systemctl daemon-reload`,
    `enable`, and `restart` (start on install, restart on upgrade); finally print the page address and the pairing
    hint.
  - prerm, on `remove`: `systemctl disable --now`.
  - postrm, on `purge`: remove `/etc/...` and `/var/lib/...` and delete the user and group. Copy the guarded style of
    gleanvolt's `packaging/linux/scripts/*.sh`.
- [ ] **Step 8:** Run `bats tests/`. Expected: all pass. Also run `shellcheck packaging/*.sh tests/fixture/*` with no
  findings.
- [ ] **Step 9:** Commit with the message "The .deb: templates, maintainer scripts, build-deb.sh".

### Task 3: Smoke start and the install test

**Files:**
- Create: `packaging/smoke.sh`, `packaging/deb-check.sh`, `tests/smoke.bats`
- Modify: `.github/workflows/ci.yml` (adds the job `deb-install`)

**Interfaces:**
- Produces:
  - `packaging/smoke.sh BINARY PORT`: runs BINARY with `Urls=http://127.0.0.1:PORT`, `DataDirectory=<mktemp -d>`
    and `Gleanvolt__Endpoint=http://127.0.0.1:9` (unreachable). It exits 0 if `GET /` answers 200 within 30 s and
    the process is still alive, then kills it. Otherwise it exits 1 and prints the process's last 50 lines of output.
    It runs under bash on Linux and Windows runners; on Windows, BINARY is the `.exe`.
  - `packaging/deb-check.sh DEB NAME PORT`: needs root and systemd. It runs `apt-get install -y ./DEB`, then checks
    `systemctl is-active gleanvolt-plugin-NAME` and `curl -fsS http://127.0.0.1:PORT/` (retrying up to 30 s). Then
    `apt-get remove`: the unit is inactive and `/var/lib/...` still exists. Then `apt-get purge`: `/etc/...`,
    `/var/lib/...`, `/opt/...` and the user are all gone. It exits non-zero naming the first failure.

- [ ] **Step 1: Write the failing tests** in `tests/smoke.bats`: `smoke_passes_on_fixture` (the fixture, port 8124,
  exits 0) and `smoke_fails_on_dead_binary` (a script that does `exit 3` makes it exit 1, and the output contains
  `exit 3` or the script's stderr).
- [ ] **Step 2:** Run them. Expected: FAIL.
- [ ] **Step 3:** Implement `smoke.sh`, then `deb-check.sh`.
- [ ] **Step 4:** Run `bats tests/smoke.bats`. Expected: pass.
- [ ] **Step 5:** Add the CI job `deb-install` (ubuntu-latest, which has systemd): build the fixture deb with
  `build-deb.sh --kind charger`, then `sudo packaging/deb-check.sh <deb> fixture 8123`. Also build a second fixture
  deb named `fixture2`, same kind: install `fixture`, then `apt-get install ./fixture2.deb`, and assert
  `dpkg -s gleanvolt-plugin-fixture` fails (the conflict replaced it).
- [ ] **Step 6:** Push and check that CI's `deb-install` is green.
- [ ] **Step 7:** Commit with the message "Smoke start and the .deb install, remove and purge check".

### Task 4: `install.sh`

**Files:**
- Create: `install.sh`, `tests/install.bats`, `tests/fixture/releases.json`

**Interfaces:**
- Produces: `install.sh [--repo owner/repo] [--port N] [--force] NAME`. Its environment:
  - `PLUGIN_VERSION` pins a version.
  - `PLUGIN_API_URL` overrides `https://api.github.com/repos/<repo>/releases?per_page=100`.
  - `PLUGIN_BASE_URL` overrides `https://github.com/<repo>/releases/download/<tag>`.
  - `PLUGIN_DRY_RUN=1` prints the chosen tag, the `.deb` URL and the checks, and installs nothing. The tests use it.
- Built-in table (name → repo, kind, port), from the three repos' `plugins.json`:
  - gleanvolt-chargers, charger: solax 8098, huawei 8099, goe 8100, shelly 8097
  - gleanvolt-cars, car: volkswagen 8095, skoda 8101, vwgroup 8102
  - gleanvolt-feeds, feed: openweather 8096

- [ ] **Step 1: Write the failing tests.** `tests/fixture/releases.json` holds, newest first: `huawei-v1.0.2`,
  `solax-v1.1.0-rc1` (prerelease: true), `solax-v1.0.3`, `solax-v1.0.2`, `openweather-v1.4.0`. Tests, all with
  `PLUGIN_DRY_RUN=1` and stubbed `dpkg --print-architecture`, `docker` and `ss`:
  - `picks_newest_release_of_that_plugin`: `solax` gives `solax-v1.0.3` and URL
    `…/solax-v1.0.3/gleanvolt-plugin-solax_1.0.3_arm64.deb`.
  - `pinned_version`: `PLUGIN_VERSION=1.0.2` gives `solax-v1.0.2` and does not read the API.
  - `unknown_name_needs_repo`: `foo` fails, and the message mentions `--repo`.
  - `repo_flag`: `--repo someone/plugs foo` uses `someone/plugs` in the API URL and skips the port check unless
    `--port` is given.
  - `no_release_for_plugin`: `goe` (none in the fixture) fails with a message naming `goe-v`.
  - `refuses_32bit`: arch `armhf` fails with the 64-bit OS hint (Gleanvolt's install.sh wording).
  - `refuses_same_kind_container`: when the `docker ps --format {{.Names}}` stub lists `gleanvolt-plugin-huawei`,
    `install.sh solax` fails naming that container. With `--force` it goes on. A running
    `gleanvolt-plugin-openweather` does **not** block `solax`.
  - `refuses_taken_port`: when the `ss -ltnH` stub shows `:8098`, it fails naming port 8098, unless `--force`.
  - `checksum_mismatch_fails`: run without dry-run against a `PLUGIN_BASE_URL=file://` fixture whose `SHA256SUMS`
    does not match, with `apt-get` stubbed. It fails before calling `apt-get`.
- [ ] **Step 2:** Run them. Expected: FAIL.
- [ ] **Step 3: Implement `install.sh`.** It is POSIX sh, so `curl | sudo sh -s solax` works. Structure, messages,
  the systemd check, `fetch` and the checksum logic are taken from gleanvolt's `packaging/linux/install.sh`. The
  release is chosen from the API JSON **without jq**, which is not on a clean Pi: use `sed` and `grep` on
  `"tag_name"` and `"prerelease"` pairs, in order. The docker check is skipped when `docker` is absent; the port
  check is skipped when `ss` is absent.
- [ ] **Step 4:** Run `bats tests/install.bats`. Expected: pass. `shellcheck -s sh install.sh` must be clean.
- [ ] **Step 5:** Fill the README's "install.sh" section with the one-liner, the flags and the environment.
- [ ] **Step 6:** Commit with the message "install.sh: one plugin's newest .deb, checked before installing".

### Task 5: The reusable workflows

**Files:**
- Create: `.github/workflows/release.yml` (`on: workflow_call`), `.github/workflows/winget.yml` (`on: workflow_call`),
  `.github/workflows/publish.yml` (this repo's own release: on tag `v*.*.*`, it attaches `install.sh` and its
  `SHA256SUMS` to a GitHub Release)
- Modify: `.github/workflows/ci.yml` (adds the job `dry-run`), `README.md` ("Calling it")

**Interfaces:**
- `release.yml` inputs:
  - `name`, `project`, `section`, `version`, `kind` (string, required)
  - `port` (number, required)
  - `dry-run` (boolean, default false)
  - `winget-id-prefix` (default `MartinPospisil.Gleanvolt.Plugin.`)
  - `maintainer` (default `Martin Pospisil <mpospisil@users.noreply.github.com>`)
  - `homepage` (default `''`, meaning `https://github.com/<caller repo>`)
  - `license` (default `MIT`)
  - `source-repository` (default `''`, meaning the caller)
  - `source-ref` (default `''`)
  - `tools-ref` (default `v1`)
- `release.yml` secrets: `RELEASE_TAG_TOKEN` (optional).
- The caller grants `contents: write`, `packages: write`, `id-token: write` and `attestations: write`.
- `winget.yml` inputs: `name`, `project`, `tag`, `winget-id-prefix`; secret `WINGET_TOKEN` (required).
- The Release's tag is `<name>-v<version>`, the release title `gleanvolt-plugin-<name> <version>`, and the assets are
  three zips, two `.deb`s and `SHA256SUMS`. The `.deb`s are the files Task 4's `install.sh` reads.

- [ ] **Step 1:** Write `release.yml`, with these jobs in order. Every job checks out the plugin
  (`source-repository`/`source-ref`) at the root and this repo at `tools-ref` into `.release-tools/`.
  1. `test`: `dotnet test <name>/Gleanvolt.Plugin.<project>.slnx -c Release`.
  2. `build`: matrix of `{rid: win-x64, os: windows-latest}`, `{linux-x64, ubuntu-latest}` and
     `{linux-arm64, ubuntu-24.04-arm}`. Each leg publishes self-contained exactly as today's chargers
     `release.yml`, runs `.release-tools/packaging/smoke.sh`, and makes the zip. The Linux legs also run
     `build-deb.sh`, with version `<version>~dev` when dry-run, and `sudo deb-check.sh`. Artifacts are uploaded.
  3. `image`: as today, but `needs: build`, and `push: ${{ !inputs.dry-run }}`.
  4. `release`: `if: ${{ !inputs.dry-run }}`. It downloads the artifacts and asserts three zips and two `.deb`s by
     exact name. It writes `SHA256SUMS`, runs `actions/attest-build-provenance` on every file, and
     `gh release create`, adding `--prerelease` when the version has a hyphen. The token is
     `RELEASE_TAG_TOKEN || GITHUB_TOKEN`. When it falls back, it writes the "dispatch winget by hand" line to
     `$GITHUB_STEP_SUMMARY`.
- [ ] **Step 2:** Write `winget.yml`. It runs `vedantmgoyal9/winget-releaser@v2` with
  `identifier: <prefix><project>`, `installers-regex: '^gleanvolt-plugin-<name>-[0-9][0-9A-Za-z.+-]*-win-x64\.zip$'`,
  `release-tag: <tag>`, `max-versions-to-keep: '0'`, `token: WINGET_TOKEN` and `fork-user: github.repository_owner`.
  Copy the comments' reasoning from gleanvolt's `publish-winget.yml`.
- [ ] **Step 3:** Write `publish.yml` for this repo: on a `v*.*.*` tag, `sha256sum install.sh > SHA256SUMS` and
  `gh release create` with both files. It never moves `v1`; that is a manual step described in the README.
- [ ] **Step 4:** Add CI job `dry-run`:
  `uses: ./.github/workflows/release.yml` with `name: solax`, `project: Solax`, `section: Solax`, `port: 8098`,
  `version: 0.0.0`, `kind: charger`, `dry-run: true`,
  `source-repository: mpospisil/gleanvolt-chargers`, `source-ref: main` and `tools-ref: ${{ github.sha }}`.
- [ ] **Step 5:** Push. CI must be green, including `dry-run`: three smoke starts pass, two `.deb`s install and purge,
  the image builds and nothing is published. Check that GHCR has no new `0.0.0` tag and no Release was created.
- [ ] **Step 6:** Write the README "Calling it" section, with a full caller example (Task 6's file), the required
  permissions, the secrets and the layout convention. Also write the README "winget" section: the three manifest
  templates for a plugin's first submission (portable zip, nested `Gleanvolt.Plugin.<project>.exe`, command alias
  `gleanvolt-plugin-<name>`), modelled on gleanvolt's `packaging/winget/manifests/1.0.8/`, and the manual PR steps
  from gleanvolt's `packaging/winget/README.md`.
- [ ] **Step 7:** Commit. Merge the PR once the owner has reviewed it.
- [ ] **Step 8 (owner's yes first):** Tag `v1.0.0` and `v1`. Check that the Release has `install.sh` and that
  `releases/latest/download/install.sh` serves it.

### Task 6: gleanvolt-chargers on the shared workflow

**Files** (in `~/git/gleanvolt-chargers`, branched from `origin/main`):
- Modify: `.github/workflows/release.yml` (it becomes a caller), `plugins.json` (each row gains `"kind": "charger"`
  and `"winget": false`), each of `solax/README.md`, `huawei/README.md`, `goe/README.md`, `shelly/README.md`
  (new sections), `README.md` (the "Each runs from…" paragraph)
- Create: `.github/workflows/winget.yml` (caller)

**Interfaces:**
- Consumes: Task 5's `release.yml` and `winget.yml` at `@v1`.

- [ ] **Step 1:** Rewrite `release.yml`.
  - Triggers: `push: tags: ['*-v*']`, plus `workflow_dispatch` with inputs `tag` (string) and `dry-run`
    (boolean, default true).
  - Job `plugin`: today's resolution step, extended to output `kind`. The tag comes from `inputs.tag ||
    github.ref_name`.
  - Job `release`: `uses: mpospisil/gleanvolt-plugin-release/.github/workflows/release.yml@v1` with its outputs and
    `dry-run: ${{ inputs.dry-run || false }}`, `secrets: inherit`, and the four permissions.
- [ ] **Step 2:** Write the `winget.yml` caller. On `release: types: [released]` plus `workflow_dispatch` (`tag`), it
  resolves the name from the tag and reads `winget` from `plugins.json`. When true, it calls the shared `winget.yml`;
  otherwise it writes "not on winget yet" to the summary.
- [ ] **Step 3:** Run `actionlint .github/workflows/*.yml`. Expected: clean.
- [ ] **Step 4:** Add two sections to each plugin README, after "Docker":
  - "Debian, Ubuntu, Raspberry Pi OS (.deb)": the one-liner `… | sudo sh -s <name>`, the `apt install ./….deb`
    alternative, where `plugin.env` lives, `systemctl status`/`journalctl -u` and the upgrade (run it again).
  - "Windows (winget)": `winget install MartinPospisil.Gleanvolt.Plugin.<Project>`, then run
    `gleanvolt-plugin-<name>`, with the "closes with the window" caveat.
  Note in both that only one charger plugin runs at a time.
- [ ] **Step 5:** Commit, push, `gh pr create` (based on main). After merge, dispatch
  `gh workflow run release.yml -R mpospisil/gleanvolt-chargers -f tag=solax-v1.0.99 -f dry-run=true`. Expected: green,
  nothing published.

### Task 7: gleanvolt-cars and gleanvolt-feeds on the shared workflow

**Files:** the same as Task 6 in `~/git/gleanvolt-cars` (`kind: car`; volkswagen, skoda, vwgroup) and in
`~/git/gleanvolt-feeds` (`kind: feed`; openweather). The `solar-sample` and `tariff-sample` plugins in feeds are not
in `plugins.json` and stay unreleased.

- [ ] **Step 1:** Apply Task 6's steps 1–4 to gleanvolt-cars. The README note there: one car plugin at a time.
- [ ] **Step 2:** One PR, merge, then a dry run of `volkswagen-v1.0.99`. Expected: green.
- [ ] **Step 3:** Apply Task 6's steps 1–4 to gleanvolt-feeds. The README has no "only one" note; feeds can run side
  by side.
- [ ] **Step 4:** One PR, merge, then a dry run of `openweather-v1.4.99`. Expected: green.

### Task 8: Gleanvolt docs for 1.4

**Files** (in this repo, branched from `origin/main`):
- Modify: `docs/manual/src/content/docs/en/installation/linux.mdx` and `…/cs/installation/linux.mdx` (new section
  "The charger plugin" / "Plugin nabíječky": the one-liner with `solax` as the example, a table of the four charger
  names, the pairing step that links to the existing plugin pages, and that only one charger plugin runs at a time)
- Modify: `…/en/installation/windows.mdx` and `…/cs/installation/windows.mdx` (the same section, via winget, with the
  terminal caveat)
- Modify: `docs/RELEASING.md` (a "Plugins" section: plugins are released from their repos through
  `gleanvolt-plugin-release`; 1.4 checklist line: the four charger `.deb`s released before `release.yml`)
- Modify: `docs/DECISIONS.md` (record: B chosen over A and C, and why; plugin .debs one per kind; tested on a clean
  second Pi)
- Modify: `docs/IMPLEMENTATION_LOG.md` (top entry, before the PR)

- [ ] **Step 1:** Write the en pages, then the cs pages. The Czech is plain and correct; mode names stay English.
- [ ] **Step 2:** `cd docs/manual && npm run build`. Expected: no broken links. Then `npm run screenshots:check`.
  Expected: pass (text only, no screenshot changes).
- [ ] **Step 3:** Update RELEASING.md, DECISIONS.md and IMPLEMENTATION_LOG.md. Commit, then `gh pr create` based on
  main. The PR body comes from the log entry.

### Task 9: First real releases and the second-Pi test (owner-gated)

No code. Every bullet with a tag, a release or a submission waits for the owner's explicit yes.

- [ ] **Step 1 (owner):** Add `RELEASE_TAG_TOKEN` and `WINGET_TOKEN` to gleanvolt-chargers, gleanvolt-cars and
  gleanvolt-feeds. Check with `gh secret list -R mpospisil/<repo>`.
- [ ] **Step 2:** Run a dry-run Gleanvolt build: `gh workflow run release.yml -R mpospisil/gleanvolt --ref main -f release=false`.
  Download its arm64 `.deb` (`1.4.0~dev`).
- [ ] **Step 3 (yes):** Tag `solax-v1.4.0` in gleanvolt-chargers. The first `.deb` tags are all above the released
  1.3.3 of the charger plugins and match Gleanvolt 1.4: `solax`, `huawei`, `goe` and `shelly` at `v1.4.0`, then (only
  when asked) `volkswagen-v1.0.2`, `skoda-v1.0.1`, `vwgroup-v1.0.1` and `openweather-v1.4.1`. Check the Release has 3 zips, 2 `.deb`s and
  `SHA256SUMS`, and that the image tags are pushed.
- [ ] **Step 4:** Test on the owner's clean second Pi (spec, rollout step 3):
  1. Check whether the inverter (.10) accepts a second Modbus client beside the production Pi. If not, stop the
     production controller for the test.
  2. Install Gleanvolt from the `~dev` `.deb` and finish the wizard with the inverter's address.
  3. Stop the production SolaX plugin (`ssh martin@192.168.2.7 docker stop gleanvolt-plugin-solax`).
  4. Run the one-liner for `solax`. Check five things: the service is active; the plugin asks to be paired and
     Accept works; **Open** works from a phone, an Android one too (it must resolve the `.local` name); the plugin is back after a
     reboot; `apt purge` leaves nothing.
  5. Start the production plugin again (`docker start gleanvolt-plugin-solax`) and confirm the Pi's Overview reads
     the charger.
- [ ] **Step 5 (yes):** Tag `huawei-v1.4.0`, `goe-v1.4.0` and `shelly-v1.4.0`.
- [ ] **Step 6 (owner, after #498):** Submit the first winget manifests, generated from the README template, one PR per plugin to
  microsoft/winget-pkgs. After each merge, set `"winget": true` in `plugins.json` in a PR.
- [ ] **Step 7 (yes):** Cut Gleanvolt 1.4 by its RELEASING.md. Cars and feeds (`volkswagen-v1.0.2`, `skoda-v1.0.1`, `vwgroup-v1.0.1`, `openweather-v1.4.1`) are released only
  when asked.
