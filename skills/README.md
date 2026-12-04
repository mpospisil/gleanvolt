# Agent skills

Two [Agent Skills](https://agentskills.io) for AI agents that read `SKILL.md` (Claude Code, Codex CLI,
Cursor, Gemini CLI and others). They are also listed on [Agensi](https://www.agensi.io) (#390).

| Skill | What it does |
|---|---|
| [`gleanvolt-install`](gleanvolt-install/SKILL.md) | Picks the install path for the host (Linux package, Docker, NAS, Windows), checks the prerequisites, installs or updates Gleanvolt and the plugins for the charger, car and weather, and checks that the web UI answers on port 8090 |
| [`gleanvolt-setup`](gleanvolt-setup/SKILL.md) | Prepares the inverter and charger, finds the inverter with Gleanvolt's device search, writes a setup file with the site and the car and applies it with `setup --file`, guides the user through accepting the charger, car and weather plugins, and ends with a check of the Overview. On a NAS, the browser wizard instead |

The [user manual](https://mpospisil.github.io/gleanvolt/latest/en/) is the source of truth. The
skills link to it for each step and don't replace it. The agent never handles the web UI password or its
recovery key. It takes a Solcast key only when the user agrees to give it. The skills
contain no scripts: every command is written out in `SKILL.md`.

## Using one without Agensi

Copy the skill's folder into your agent's skills folder, e.g. for Claude Code:

```bash
cp -r skills/gleanvolt-install skills/gleanvolt-setup ~/.claude/skills/
```

Then ask the agent to "install Gleanvolt on this machine".

## Changing a skill

- Keep each skill self-contained: one folder, `SKILL.md` at its root, no hidden files, no symlinks, no
  scripts.
- Link to the manual under `https://mpospisil.github.io/gleanvolt/latest/`, English pages.
- `metadata.version` is the skill's own version. It changes when the skill does, not with every Gleanvolt
  release. `metadata.gleanvolt-min` is the oldest Gleanvolt line it works with (e.g. `"1.4"`).
- Keep it release-independent: download from `releases/latest`, look versions up when the skill runs,
  write versions in examples only, and leave UI wording that changes often to links into the manual.
  Then a Gleanvolt patch or minor release needs no change to the skill.
- The manual's build lints this folder (`docs/manual/scripts/check-skills.mjs`): the frontmatter, the
  name and description limits, and every manual link against the built manual.
- Re-publishing to Agensi is a release step: see [Releasing](../docs/RELEASING.md#agent-skills).
