# Agent skills

Five [Agent Skills](https://agentskills.io) for AI agents that read `SKILL.md` (Claude Code, Codex CLI,
Cursor, Gemini CLI and others). The install and setup skills are also listed on [Agensi](https://www.agensi.io)
(#390); `gleanvolt-inverter-plugin`, `gleanvolt-charger-plugin` and `gleanvolt-grid-price-plugin` will be once each has
written its first plugin.

| Skill | What it does |
|---|---|
| [`gleanvolt-install`](gleanvolt-install/SKILL.md) | Picks the install path for the host (Linux package, Docker, NAS, Windows), checks the prerequisites, installs or updates Gleanvolt and the plugins for the inverter, charger, car and weather, and checks that the web UI answers on port 8090 |
| [`gleanvolt-setup`](gleanvolt-setup/SKILL.md) | Prepares the inverter and charger, writes a setup file with the site and the car and applies it with `setup --file`, guides the user through accepting the inverter, charger, car and weather plugins, and ends with a check of the Overview. On a NAS, the browser wizard instead |
| [`gleanvolt-inverter-plugin`](gleanvolt-inverter-plugin/SKILL.md) | Writes an inverter plugin for an inverter Gleanvolt doesn't support yet: finds the Modbus registers, reads the real inverter in dry run and compares it with the manufacturer's app, records it as tests, adds the battery hold and export control, and opens a pull request on gleanvolt-inverters. For an inverter on the user's network, or elsewhere (a friend's) through rounds with a lent computer |
| [`gleanvolt-charger-plugin`](gleanvolt-charger-plugin/SKILL.md) | Writes a charger plugin for a wallbox Gleanvolt doesn't support yet: checks the charger can be controlled on the local network, maps its registers or API, reads it in dry run and compares it with the charger's app, adds the current, pause, stop and start, and opens a pull request on gleanvolt-chargers. For a charger on the user's network, elsewhere (a friend's) through rounds with a lent computer, or from the manufacturer's documentation only, marked expected |
| [`gleanvolt-grid-price-plugin`](gleanvolt-grid-price-plugin/SKILL.md) | Writes a grid price plugin for a market Gleanvolt has no prices for: works out what the owner's contract charges and pays, finds an official price source, checks the prices slot by slot against its publication on a local Gleanvolt, records clock changes and negative prices as tests, and opens a pull request on gleanvolt-feeds |

The plugin skills (inverters, chargers and grid prices today) write a plugin for a device or a market Gleanvolt doesn't support
yet and hand it in as a pull request; a skill for cars will follow. The manual's
[Add your own device](https://mpospisil.github.io/gleanvolt/latest/en/devices/add-your-own/) is where people find it.

The [user manual](https://mpospisil.github.io/gleanvolt/latest/en/) is the source of truth. The
skills link to it for each step and don't replace it. The agent never handles the web UI password or its
recovery key. It takes a Solcast key only when the user agrees to give it. The skills
contain no scripts: every command is written out in `SKILL.md`.

## Using one without Agensi

Copy the skill's folder into your agent's skills folder, e.g. for Claude Code:

```bash
cp -r skills/gleanvolt-install skills/gleanvolt-setup skills/gleanvolt-inverter-plugin \
  skills/gleanvolt-charger-plugin skills/gleanvolt-grid-price-plugin ~/.claude/skills/
```

Then ask the agent to "install Gleanvolt on this machine", "write a Gleanvolt plugin for my inverter", or "add grid prices for my country to Gleanvolt".

## Changing a skill

- Keep each skill self-contained: one folder, `SKILL.md` at its root, no hidden files, no symlinks, no
  scripts. Plain Markdown pages in a `references/` folder are fine when `SKILL.md` would pass its 500-line
  limit; link them from `SKILL.md`.
- Link to the manual under `https://mpospisil.github.io/gleanvolt/latest/`, English pages.
- `metadata.version` is the skill's own version. It changes when the skill does, not with every Gleanvolt
  release. `metadata.gleanvolt-min` is the oldest Gleanvolt line it works with (e.g. `"1.4"`).
- Keep it release-independent: download from `releases/latest`, look versions up when the skill runs,
  write versions in examples only, and leave UI wording that changes often to links into the manual.
  Then a Gleanvolt patch or minor release needs no change to the skill.
- **A plugin skill tests against a separate test Gleanvolt** started from the release zip on port 8190, in a loop
  that restarts it on exit code 75, never against the owner's own Gleanvolt. Docker is only the alternative, for
  macOS (see DECISIONS.md, 2026-12-16).
- The manual's build lints this folder (`docs/manual/scripts/check-skills.mjs`): the frontmatter, the
  name and description limits, and every manual link against the built manual.
- Re-publishing to Agensi is a release step: see [Releasing](../docs/RELEASING.md#agent-skills).
