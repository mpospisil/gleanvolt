# Releasing

How a release is actually cut, as of the four-phase rework in [#144](https://github.com/mpospisil/gleanvolt/issues/144).

Read this before reaching for a tag. The obvious move — `git tag v1.2.3 && git push --tags` — does
**not** produce a release any more, and understanding why is most of understanding the rest.

## The version is not typed by anyone

Two halves, decided by two different parties.

| Half | Who decides | Where it lives |
|---|---|---|
| major and minor — the product line | a human, in a reviewed commit | `<MajorMinorVersion>` in `Directory.Build.props` |
| the build number | `release.yml` | the lowest number not already claimed by a `v<line>.*` tag |

So the next release number is knowable without running anything: read the product line, list the
tags. The `version` job prints it as the first thing it does — *"Product line 1.0, next free build
0"*.

A build with no build number passed to it is stamped `-dev` and is self-evidently local:
`1.0.0-dev`. That is why a version ending in `-dev` in a log or on a device page means nobody
released it.

**To move to a new line**, edit `<MajorMinorVersion>` and both Dockerfiles' `ARG VERSION` default in
the same commit. `DockerfileTests` fails if you change one and not the others; that is what it is
for.

## The tag is an output, not a trigger

`release.yml` is `workflow_dispatch` only. It builds, tests, packs, publishes and smoke-runs
*first*, and only then tags the commit with the number it just used. A tag therefore cannot name a
build that does not exist.

There is deliberately no `push: tags` trigger. It would be a second entrance that derives a version
from a name someone typed, which is the drift the build number exists to remove.

## Cutting one

### 1. Prove it, creating nothing

```
gh workflow run release.yml --ref main -f release=false
```

Four jobs — `version`, `build`, `publish` (three legs), `release` (skipped) — and every one of them
runs exactly as it would for a real release. The three publish legs each build on the platform they
name and then **start the binary they just made**, asserting it survives an unreachable inverter,
answers `/api/v1/health`, serves `/_framework/blazor.web.js` non-empty, and reports the version this
run built. Artifacts are uploaded; no tag, no release, nothing permanent.

A dry run stamps `-dev` onto the number it *would* have used, so `1.0.5-dev` proves build 5 without
producing a filename that claims a release.

Do this after any change to the workflow. It costs nothing.

### 2. Cut it

```
gh workflow run release.yml --ref main -f release=true
```

Same four jobs, and this time the `release` job runs: it collects every artifact, checks the three
zips, two `.deb` and twelve `.nupkg` all arrived, writes `SHA256SUMS`, attests build provenance, pushes the tag,
and creates the GitHub Release.

The tag push is the backstop under the whole scheme — it is rejected if the tag already exists, so
two runs that somehow chose the same number cannot both publish it.

### 3. The image

`publish-image.yml` triggers on a `v*` tag. **Whether step 2 starts it depends on one secret.**

- **With `RELEASE_TAG_TOKEN`** (a PAT with `contents: write`), the tag is pushed as a person and the
  image workflow starts on its own, carrying the same number.
- **Without it**, the tag is pushed with `GITHUB_TOKEN`, and GitHub does not start a workflow from a
  push made with it. No image is built. The run summary says so and gives the command:

  ```
  gh workflow run publish-image.yml --ref v1.0.0
  ```

The run summary tells you which of the two happened. Believe it rather than assuming.

### 4. Behave like a stranger

The smoke tests prove the binary starts. They cannot prove the *page* works. From the releases page,
in a browser, on a machine that has never had .NET installed:

- Download `gleanvolt-<version>-win-x64.zip`, unzip it, run it, open the UI.
- Repeat on the Pi with `linux-arm64`.
- On a clean Raspberry Pi OS Lite 64-bit and a clean Ubuntu, run the one-line install from the notes,
  open the UI, press **Stop service** and check `systemctl status gleanvolt` says *inactive* and not
  *failed*. CI installs and smoke-tests the `.deb` on both architectures, but on a runner, not on a
  Pi, and it cannot press a button in the UI.
- Check that the notes say what to download, and that following the README's install section lands
  somewhere.

This is the half a workflow cannot do for you, and it is the half a stranger meets first.

## Agent skills

The two skills in [`skills/`](../skills/) (#390) are listed on [Agensi](https://www.agensi.io) under the
project's creator account. They are published by hand, and not on every release: a release that only bumps
Gleanvolt's version needs nothing. Only when something they describe changed:

- an install path: the `.deb` or `SHA256SUMS` names, the compose file or its profiles, the plugin
  installers, winget;
- the setup file's keys, the `setup`/`discover` commands, or the wizard's steps;
- a manual page the skills link to moved (the manual's build catches that);
- a new pitfall in the troubleshooting page that belongs in `gleanvolt-setup`.

Then, for each skill that changed:

1. Follow it once in a fresh agent session against the new release: `gleanvolt-install` on a clean VM
   or Pi, `gleanvolt-setup` up to a populated Overview. Fresh means started in an empty folder outside
   this repository, with only the skills in its `.claude/skills`, so it sees neither `CLAUDE.md` nor
   the project's memory. On a site that already runs Gleanvolt, the test install reaches the same
   inverter and charger, and a charger takes one Modbus client: press **Stop service** on the
   production Gleanvolt first, and afterwards start it again (`docker compose start
   gleanvolt-controller`). A Stop service exits with 0, which the `on-failure` policy doesn't restart,
   not even after a reboot. Record the run in the implementation log.
2. Raise `metadata.version` in its `SKILL.md`, the skill's own version: minor for new or changed
   steps, patch for wording. Raise `metadata.gleanvolt-min` only if the skill no longer works with the
   older line. The manual's build lints the folder.
3. Zip it as one top-level folder, without hidden files:

   ```bash
   cd skills && zip -r -X ../gleanvolt-install.zip gleanvolt-install && cd ..
   ```

4. Upload the zip to the listing in the Agensi creator dashboard. Every version goes through Agensi's
   security scan and review again before it is live. Agensi's guides don't describe updating a listing.
   Correct this step after the first update.

## Publishing to nuget.org

The eight MIT packages go to nuget.org by **Trusted Publishing** (#439): no API key is stored anywhere. Set up
once, on nuget.org and on GitHub:

1. On nuget.org, under your name → **Trusted Publishing**, add a policy owned by the account (or organization)
   that owns the `Gleanvolt.*` packages: repository owner `mpospisil`, repository `gleanvolt`, workflow file
   `release.yml`, environment empty, glob pattern `Gleanvolt.*`, and the scope that allows new packages as well
   as new versions (the first release creates all four).
2. On GitHub, **Settings → Secrets and variables → Actions → Variables**, add `NUGET_USER`: the nuget.org
   profile name (not the email address).

The release job then logs in with `NuGet/login`, gets a key that lives one hour, and pushes. Without
`NUGET_USER` it pushes nothing and says so in the run's summary. A policy on nuget.org may start as
temporarily active for 7 days and is locked to the repository by the first successful push; if no release
comes in those 7 days, restart the window on nuget.org.

## Plugins

Plugins are not released here. Each is released from its own repository (gleanvolt-chargers, gleanvolt-cars,
gleanvolt-feeds) on a tag `<name>-v<version>`, through the shared workflow in
[gleanvolt-plugin-release](https://github.com/mpospisil/gleanvolt-plugin-release): the image, the zips, a `.deb` for
amd64 and arm64, and a winget package. A packaging fix is made once, in that repo, and released as a new `v1.x`.
Each plugin repo has a dry-run dispatch that builds and checks everything and publishes nothing.

If a real release's run failed after it created the Release (an upload cut off half way, say), delete the Release,
not the tag, and re-run: `gh release create` refuses a tag that already has a Release. A run that failed before the
Release existed is simply re-run.

The one-line Linux install for a plugin is served from the shared repo's own release, so it needs
gleanvolt-plugin-release to have a `v*.*.*` release (its `publish.yml` serves `releases/latest/download/install.sh`;
v1.0.0 exists):

```
curl -fsSL https://github.com/mpospisil/gleanvolt-plugin-release/releases/latest/download/install.sh | sudo sh -s solax
```

**1.4 checklist.** Before running `release.yml` for 1.4, release the four charger `.deb`s (solax, huawei, goe, shelly)
from gleanvolt-chargers, so the manual's Linux page works the day 1.4 is out. Their winget packages wait for #498
(until then every plugin keeps `"winget": false`; the manual's Windows page falls back to the zip). Ask the owner
before each tag.

## What a release carries

| | |
|---|---|
| `gleanvolt-<version>-win-x64.zip` | self-contained, ~51 MB |
| `gleanvolt-<version>-linux-x64.zip` | self-contained, ~48 MB |
| `gleanvolt-<version>-linux-arm64.zip` | self-contained, ~46 MB — this is the Pi |
| `gleanvolt_<version>_amd64.deb`, `gleanvolt_<version>_arm64.deb` | the same build as a systemd service for Debian, Ubuntu and Raspberry Pi OS (#205), ~50 MB each |
| `install.sh` | the one-line Linux install; it finds the `.deb` by name in `SHA256SUMS`, so both names above are a contract — and so does the `gleanvolt-install` skill, which repeats those steps |
| seventeen `.nupkg` and seventeen `.snupkg` | the libraries and their symbols: Api, Core, Hosting, Infrastructure, Web, the device packages Devices.Abstractions, Devices.Solax, Devices.Huawei, Providers.Server, and, under MIT, Providers.Contracts, Providers.Client, Providers.Testing, Plugins.Hosting (#472), Chargers.Hosting (#443), Cars.Hosting (#473), Feeds.Hosting and Modbus. The eight MIT ones are also pushed to nuget.org (#439), after the release is created, by Trusted Publishing when the `NUGET_USER` variable is set (see below); the rest go to no feed |
| `SHA256SUMS` | covers every file above, and not itself |

Each zip, `.deb`, `install.sh` and `.nupkg` also carries a build provenance attestation, verifiable with
`gh attestation verify <file> --repo mpospisil/gleanvolt` — which says *which run and which commit*
produced it, without trusting the release page.

Self-contained means the runtime ships inside: none of the three needs .NET installed.

A dry run's `.deb` is versioned `1.0.7~dev`, not `1.0.7-dev`. To dpkg a hyphen separates the Debian
revision, so `1.0.7-dev` would sort *above* `1.0.7` and a test build installed on a device would block
the real release from upgrading it. The tilde sorts below. Trimming is
off on purpose — the configuration binder and the options types are resolved reflectively, and a
trimmed build fails at startup rather than at compile time.

## Prereleases

A hyphen anywhere in the version makes `gh release create` pass `--prerelease`, so an `-rc` cannot
take `latest`. The build numbers this workflow derives never contain one, so this is a guard on the
product line rather than a routine path.

## The two workflows are not synchronised

`release.yml` and `publish-image.yml` are independent. A green release beside a failed image
manifest is reachable. If it happens, that is a follow-up to fix — **not** a reason to delete the
tag, which is the one thing in this process that cannot be taken back.
