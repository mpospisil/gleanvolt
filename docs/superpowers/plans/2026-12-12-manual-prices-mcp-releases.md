# Manual: prices re-split, MCP for Assist, plugin release links — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Price pages in both languages that are correct and read simply, a new MCP page so Assist can read and control Gleanvolt, and links to every plugin's Releases page.

**Architecture:** Docs only, in the Starlight site under `docs/manual`. Each topic gets a pair of pages, `src/content/docs/en/…` and `src/content/docs/cs/…`, with the same slug; the menu is the `sidebar` in `astro.config.mjs` (slugs only, titles come from each page's frontmatter). The build's `scripts/check-links.mjs` fails on a broken link or anchor and serves as this plan's test.

**Tech Stack:** Astro Starlight 0.42 MDX, Node 24 (`npm run build`).

**Spec:** `docs/superpowers/specs/2026-12-12-manual-prices-mcp-releases-design.md`

## Global Constraints

- Every change goes into **both** `en/` and `cs/`. The Czech is written as Czech, not translated word for word.
- In Czech, "import" and "export" stay as they are, and mode names stay English (**Fast (no battery)**, **Solar + grid**, **Targeted**).
- UI labels are quoted exactly as the UI shows them, in **bold**: EN **Price limit**, **Settings → Forecast & prices**; CS **Cenový limit**, **Nastavení → Předpověď a ceny**. Check any other label against `src/Gleanvolt.Web/**/*Text.resx` / `*.cs.resx`.
- No new screenshots, and no changes to the UI, compose, deploy scripts or gleanvolt-mcp.
- Slugs: Prices keeps `setting-up/export-price`; new `setting-up/price-limit`, `setting-up/assist-mcp`.
- Menu order in "Setting up": … `weather`, `grid-tariff`, `export-price`, `price-limit`, `car`, `settings`, `home-assistant`, `assist-mcp`.
- Write plain user wording; keep rules, cut rationale (docs focus: Gleanvolt, API, web UI).
- Relative link forms: sibling page `../price-limit/`; from `using/modes/*` `../../../setting-up/price-limit/`; from `using/*` `../../setting-up/price-limit/`.

## Review Focus

1. A reader on spot import sets the price limit to their distribution price only → the Price limit page must say plainly that the whole price (spot + supplier fee + distribution) is compared. Task 1 check: the page contains the spot sentence in both languages.
2. An old link `grid-tariff/#price-limit` or `#prices` / `#cenový-limit` / `#ceny` left anywhere → caught by `npm run build`; Task 1 and 2 grep steps also assert none remain.
3. Czech and English drift apart (a section in one only) → each task's last check compares the `^## ` headings of en and cs side by side.
4. An Assist user without an AI conversation agent wonders why nothing happens → the MCP page states the requirement in "What you need" and again in the troubleshooting line of "Check it". Task 3 check greps for it.
5. A user runs `docker restart` after adding `GLEANVOLT_MCP_ALLOW_WRITES=true` and still gets 12 tools → the MCP page says to remove and run again. Task 3 check greps for `docker rm -f gleanvolt-mcp`.

---

### Task 1: The Price limit page, and every link to it

**Files:**
- Create: `src/content/docs/en/setting-up/price-limit.mdx`, `src/content/docs/cs/setting-up/price-limit.mdx`
- Modify: `astro.config.mjs` (sidebar), `src/content/docs/{en,cs}/setting-up/grid-tariff.mdx` (remove `## Price limit` / `## Cenový limit`, rewrite the intro's second paragraph to link to the new page), `src/content/docs/{en,cs}/setting-up/settings.mdx:74-76`, `src/content/docs/{en,cs}/using/modes/{fast,solar-grid,targeted}.mdx` (their `## Price limit` sections)

**Interfaces:**
- Produces: page `setting-up/price-limit`; anchors other tasks may link to: EN `#what-is-compared`, CS `#co-se-porovnává`.

- [ ] **Step 1: Check what exists now.** Run from `docs/manual`:
  `grep -rn "grid-tariff/#price-limit\|grid-tariff/#cenový-limit" src` should print 8 lines (settings, fast, solar-grid, targeted × 2 languages).

- [ ] **Step 2: Write `en/setting-up/price-limit.mdx`.** Frontmatter `title: Price limit`, `description: The most a kWh from the grid may cost while the car charges, one value for every mode.` Sections, in order:
  1. Intro (2–3 sentences): what it is; one value for every mode; each mode turns it on with its **Price limit** tick; it needs a `[tariff](../grid-tariff/)`.
  2. `## Set it`: the four `<Steps>` moved from grid-tariff, with the `settings-price-limit.png` image and its alt text unchanged (path `../../../../assets/screenshots/settings-price-limit.png`).
  3. `## Charge only in the low tariff`: enter the low tariff's price exactly (example **3.574**, shown in the hint under the box).
  4. `## What is compared`: with a fixed import price, the tariff's price; with import from the grid price plugin (spot), the plugin's price plus the distribution you enter on `[Prices](../export-price/#import-price)`, so enter the **whole** price you are willing to pay, not only the distribution. While no price is known the car waits. The value can't be cleared while a mode has it ticked.
  5. `## In each mode`: one line each for **Fast (no battery)** (waits, then full power; battery hold off while waiting), **Solar + grid** (above the limit the car gets nothing, the sun goes to the battery or the grid), **Targeted** (plans only on hours at or under it before departure), each linking to its mode page's `#price-limit`.

- [ ] **Step 3: Write `cs/setting-up/price-limit.mdx`** with the same sections: `title: Cenový limit`; headings `## Nastavení`, `## Nabíjení jen v nízkém tarifu`, `## Co se porovnává`, `## V jednotlivých režimech`; the example is **3,574**; link `../export-price/#cena-za-import`.

- [ ] **Step 4: Remove the price-limit section from both grid-tariff pages**, and change the intro's sentence "once you set a `[price limit](#price-limit)` and tick it in the mode" to link `../price-limit/` (CS likewise).

- [ ] **Step 5: Shorten the three mode pages' `## Price limit` sections** in both languages to: when ticked, what this mode does (keep the mode-specific sentences) + "The value and what is compared: `[Price limit](../../../setting-up/price-limit/)`." Delete the "price compared is…" paragraph from Fast (its "with a grid price plugin" wording was wrong: it applies only with spot import). Point `settings.mdx` to `../price-limit/`.

- [ ] **Step 6: Add `{ slug: 'setting-up/price-limit' }` to the sidebar** right after `setting-up/grid-tariff` (the export-price swap is Task 2).

- [ ] **Step 7: Verify.** From `docs/manual`:
  - `grep -rn "grid-tariff/#price-limit\|grid-tariff/#cenový-limit" src` prints nothing.
  - `grep -c "whole price\|celou cenu" src/content/docs/{en,cs}/setting-up/price-limit.mdx` prints 1 for each.
  - `diff <(grep '^## ' src/content/docs/en/setting-up/price-limit.mdx | wc -l) <(grep '^## ' src/content/docs/cs/setting-up/price-limit.mdx | wc -l)` prints nothing.
  - `npm run build` ends without a broken-link or anchor error. (Task 2 creates the `#import-price` / `#cena-za-import` anchors; until then the check reports exactly those two. Accept only those, and recheck in Task 2.)

- [ ] **Step 8: Commit** `git add -A docs/manual && git commit -m "Manual: the price limit gets a page of its own"` (with the Co-Authored-By line).

### Task 2: Grid tariff holds the hours; Prices holds both prices

**Files:**
- Modify: `src/content/docs/{en,cs}/setting-up/grid-tariff.mdx`, `src/content/docs/{en,cs}/setting-up/export-price.mdx`, `src/content/docs/{en,cs}/using/energy.mdx:35-36`, `astro.config.mjs`, and any other page whose text names the page "Grid prices" (`grep -rn "Grid prices\](\|\[Ceny elektřiny\](" src`)

**Interfaces:**
- Consumes: Task 1's page `setting-up/price-limit`.
- Produces: anchors EN `export-price/#import-price`, `#export-price`; CS `#cena-za-import`, `#cena-za-export`.

- [ ] **Step 1: Rewrite `en/setting-up/export-price.mdx`** as **Prices**: `title: Prices`, description about what grid energy costs and what export earns. Sections:
  1. Intro: Gleanvolt can know two prices, the import price and the export price; each is fixed (from the tariff) or from a grid price plugin such as Spotovky; both are optional; what each changes (the export price drives grid export control and Energy's earnings; the import price is what the `[price limit](../price-limit/)` compares and what Energy's costs use).
  2. `## Import price`: the import bullet moved from grid-tariff `## Prices` (fixed from the tariff, the default; or spot + **Distribution, low tariff** / **Distribution, high tariff**; each choice keeps its own prices). It needs a tariff for the low/high times.
  3. `## Export price`: the export bullet (plugin, the default; or fixed in low and high), plus the current "Without a plugin" steps folded in.
  4. `## Connect a grid price plugin`: kept as is, minus the last paragraph, which moves into Import price.
  5. `## What Gleanvolt does with the prices`: kept, plus the sentence about a plugin choice with no plugin paired (price unknown), and "if your price is the same at every hour, use a Table with no periods".
  Replace "**Charge only at or under**" with the link to `[Price limit](../price-limit/)`.

- [ ] **Step 2: Rewrite `cs/setting-up/export-price.mdx` the same way**, keeping `title: Ceny elektřiny`; headings `## Cena za import`, `## Cena za export`, `## Připojení pluginu s cenami elektřiny`, `## Co Gleanvolt s cenami dělá`. Replace "**Nabíjet jen při ceně nejvýše**" with the link to `[Cenový limit](../price-limit/)`.

- [ ] **Step 3: Trim both grid-tariff pages** to: intro (hours only; prices are on `[Prices](../export-price/)`, the limit on `[Price limit](../price-limit/)`), Find your low-tariff hours, Enter them (step 4 links to `../export-price/#import-price` / `#cena-za-import`), Rules for the periods, Or let another program supply it. Delete `## Prices` / `## Ceny`. In the plugin section, drop "such as day-ahead spot prices" and "Gleanvolt does not come with one"; say that spot prices come through a grid price plugin such as Spotovky (`[Prices](../export-price/)`), and that a tariff plugin supplies only the low/high hours.

- [ ] **Step 4: Point `using/energy.mdx`** (both) at `../../setting-up/export-price/#import-price` / `#cena-za-import`, and fix any link text that says "Grid prices".

- [ ] **Step 5: Sidebar:** move `setting-up/export-price` to after `setting-up/grid-tariff`, giving `grid-tariff`, `export-price`, `price-limit`.

- [ ] **Step 6: Verify.** From `docs/manual`:
  - `grep -rn "grid-tariff/#prices\|grid-tariff/#ceny\|Charge only at or under\|Nabíjet jen při ceně" src` prints nothing.
  - `grep -n "Gleanvolt does not come with one\|Gleanvolt žádný nemá" src/content/docs/*/setting-up/grid-tariff.mdx` prints nothing.
  - `paste <(grep '^## ' src/content/docs/en/setting-up/export-price.mdx) <(grep '^## ' src/content/docs/cs/setting-up/export-price.mdx)` gives matching pairs; the same for grid-tariff.
  - `npm run build` passes with no errors at all.
  - Read both versions of all three price pages from top to bottom: each fact appears once, and no sentence contradicts another page.

- [ ] **Step 7: Commit** `"Manual: the tariff page holds the hours, Prices holds both prices"`.

### Task 3: The MCP page for Assist

**Files:**
- Create: `src/content/docs/en/setting-up/assist-mcp.mdx`, `src/content/docs/cs/setting-up/assist-mcp.mdx`
- Modify: `astro.config.mjs` (after `home-assistant`), `src/content/docs/{en,cs}/setting-up/home-assistant.mdx` (one closing line linking to the new page)

**Interfaces:**
- Consumes: the "Make a key for Home Assistant" section in `home-assistant.mdx` (anchor EN `#make-a-key-for-home-assistant`; take the CS anchor from the CS page's heading).

- [ ] **Step 1: Check the facts against the source.** In the gleanvolt-mcp README (`~/git/gleanvolt-mcp/README.md`, "Serving it over HTTP" and "Turning writes on") and Home Assistant's MCP integration page (https://www.home-assistant.io/integrations/mcp/), confirm: the minimum HA version (the spec says 2025.2), the name of the conversation-agent option that selects the MCP integration, the integration's name in the Add integration list, and that the tool counts are 12 read / 18 with writes. Use what the sources say if anything differs.

- [ ] **Step 2: Write `en/setting-up/assist-mcp.mdx`**, `title: Assist (MCP)`, `description: Ask Home Assistant's Assist about Gleanvolt, and let it start and stop charging.` Sections exactly as the spec's "MCP" design, items 1–9, with these fixed strings:
  - the `docker run` block from the spec, verbatim;
  - `docker logs gleanvolt-mcp | head -2`, expecting `18 tools` and `writes are ENABLED`;
  - to change a setting: `docker rm -f gleanvolt-mcp` then the `docker run` again; `docker restart` keeps the old setting;
  - Home Assistant URL `http://<the machine's address>:8091/mcp`;
  - `:::caution[Before you rely on it]` with the three points from the spec, and how to get a read-only server (leave out `-e GLEANVOLT_MCP_ALLOW_WRITES=true`);
  - Updating: `docker pull ghcr.io/mpospisil/gleanvolt-mcp:latest`, then remove and run again;
  - links: [gleanvolt-mcp](https://github.com/mpospisil/gleanvolt-mcp) and its [releases](https://github.com/mpospisil/gleanvolt-mcp/releases).
  Under "Check it", one line: if Assist answers without using Gleanvolt, the conversation agent is the built-in one, or the MCP integration isn't selected in its options.

- [ ] **Step 3: Write `cs/setting-up/assist-mcp.mdx`** with the same sections and the same commands, `title: Assist (MCP)`. HA's UI labels stay in English unless HA's Czech UI is confirmed; put the English label in bold.

- [ ] **Step 4: Sidebar and link:** `{ slug: 'setting-up/assist-mcp' }` after `setting-up/home-assistant`; at the end of both home-assistant pages, one sentence: to talk to Gleanvolt through Assist, see `[Assist (MCP)](../assist-mcp/)`.

- [ ] **Step 5: Verify.** From `docs/manual`:
  - `grep -c "docker rm -f gleanvolt-mcp" src/content/docs/{en,cs}/setting-up/assist-mcp.mdx` ≥ 1 each.
  - `grep -ci "conversation agent\|konverzační agent" src/content/docs/{en,cs}/setting-up/assist-mcp.mdx` ≥ 2 each.
  - en/cs `## ` headings pair up (as in Task 2).
  - `npm run build` passes.

- [ ] **Step 6: Commit** `"Manual: Assist (MCP), controlling Gleanvolt from Home Assistant's chat"`.

### Task 4: Links to plugin releases

**Files:**
- Modify: `src/content/docs/{en,cs}/setting-up/plugins.mdx`, `src/content/docs/{en,cs}/setting-up/{charger,inverter,car}.mdx`

- [ ] **Step 1: Add `## Where to get plugins` / `## Kde pluginy najdete`** to both plugins pages, after the paragraph "Each plugin is released on its own…". A table, `| Repository | What's in it | Releases |`, rows in this order: gleanvolt-chargers (charger plugins), gleanvolt-inverters (inverter plugins), gleanvolt-cars (car plugins), gleanvolt-feeds (weather, Spotovky, samples), gleanvolt-mcp (the MCP server for Assist; link to `../assist-mcp/`). Each repo name links to `https://github.com/mpospisil/<repo>`, each Releases cell to `https://github.com/mpospisil/<repo>/releases`.

- [ ] **Step 2: On charger, inverter and car pages** (both languages), next to the existing repo link, add "([releases](https://github.com/mpospisil/<repo>/releases))" / "(`[vydání](…)`)".

- [ ] **Step 3: Verify.** `grep -c "/releases" src/content/docs/en/setting-up/plugins.mdx` ≥ 5, likewise cs; `grep -l "gleanvolt-chargers/releases" src/content/docs/*/setting-up/charger.mdx` lists both; `npm run build` passes.

- [ ] **Step 4: Commit** `"Manual: where to get each plugin's releases"`.

### Task 5: Log, final check, PR

**Files:**
- Modify: `docs/IMPLEMENTATION_LOG.md` (new entry at the top)

- [ ] **Step 1: Write the log entry** at the top of `docs/IMPLEMENTATION_LOG.md`, in its existing format: the three price pages and why they were split this way, the stale wording fixed, the MCP page and its choice of a separate `docker run` over a compose profile or host networking, the release links, the files changed, and as left out: `docs/MODE_TARGETED.md:80` still says "Charge only at or under", and the gleanvolt-mcp README's tool table describes per-mode price limits.

- [ ] **Step 2: Final build.** `cd docs/manual && npm run build` passes. `npm run screenshots:check` is not needed (no UI change), but run it if `src/` changed.

- [ ] **Step 3: Commit, then check `origin/main` hasn't moved under the branch** (`git fetch && git log --oneline HEAD..origin/main`); rebase onto it if it has.

- [ ] **Step 4: Push and open the PR**, based on `main`: `git push -u origin manual-prices-mcp`, then `gh pr create -t "Manual: price pages re-split, Assist (MCP), plugin release links" -b "<body from the log entry, ending with the Claude Code line>"`. Confirm with `gh pr view --json baseRefName,state`.
