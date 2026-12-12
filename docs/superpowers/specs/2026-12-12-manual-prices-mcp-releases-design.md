# Manual: prices re-split, MCP for Home Assistant Assist, plugin release links

## Why

#536–#559 changed how prices work (spot import with its own distribution, one shared price limit). The
manual's price text was patched along the way and no longer reads simply: it is split over two pages in
the wrong order, and some wording is out of date. Separately, the MCP server (gleanvolt-mcp, v1.0.0) lets
Home Assistant's Assist control Gleanvolt by chat, and the manual doesn't mention it. Plugins are released
on their own, but the manual rarely links to where their releases are.

## Goals

- Price pages that are correct, simple and readable in **English and Czech**.
- A page of its own on running the MCP server so Assist can read **and control** Gleanvolt.
- Links to every plugin repo's Releases page.

Non-goals: changing the UI, screenshots, compose, deploy scripts or the MCP server itself. Claude Code
over MCP stays in the gleanvolt-mcp README.

Anti-goals: an MCP page that reads like the README (two secrets, loopback trust, host networking), and
a price limit explained in three places that disagree.

## Approaches

**Prices.**
- A. Fix the four errors in place, two pages unchanged. Small, but the confusing split stays.
- **B. Re-split by topic (chosen).** One page per question, in setup order.
- C. One long page holding everything (~1,800 words). Nothing points elsewhere, but it's hard to scan.

**Where the MCP server runs.**
- **A. A separate `docker run` on any machine in the home network (chosen).** Works with every
  Home Assistant install, needs no Gleanvolt change.
- B. An `mcp` profile in Gleanvolt's compose. Simpler for Pi users, but a compose/script change, and NAS
  and Windows would still need A.
- C. Host networking beside Home Assistant, with a token and trusted loopback. The safest, but only works
  when Home Assistant runs in Docker on that same host.

## Design

### Prices: three pages, in menu order

1. **Grid tariff** (`setting-up/grid-tariff`): the low/high hours only (finding them, entering them,
   rules for the periods) and the tariff plugin. The "let another program supply it" section stops
   suggesting spot prices and points to Spotovky / Prices for those.
2. **Prices** (`setting-up/export-price`, slug kept so links don't break; title "Grid prices" →
   "Prices" / "Ceny elektřiny"): the import price (fixed from the tariff, or spot plus distribution),
   the export price (from the plugin, or fixed), connecting Spotovky, and what Gleanvolt does with the prices.
3. **Price limit** (new, `setting-up/price-limit`): what it is, setting it, what price is compared
   (fixed, or spot plus distribution), the trick for charging only in the low tariff, waiting when no
   price is known, and how Fast, Solar + grid and Targeted use it (one short line each, then a link to
   the mode page).

Menu order: … Weather, **Grid tariff, Prices, Price limit**, Car …

Errors fixed along the way, in both languages:
- "Charge only at or under" / "Nabíjet jen při ceně nejvýše" → **Price limit** / **Cenový limit**.
- Fast (and every other place that says it): the plugin's price plus distribution applies only when
  import is set to spot, not just when a plugin is connected.
- The tariff plugin section no longer says Gleanvolt comes with no plugin and offers spot prices as its example.

Every link to `grid-tariff/#price-limit` and `grid-tariff/#prices` (the mode pages, settings,
glossary, the setup wizard, skills/) moves to the new page or anchor. The build's link check catches any
that are missed.

Czech: written as Czech, not translated word for word; import/export stay as they are, and mode names stay English.

### MCP: new page, "Assist: talk to Gleanvolt (MCP)"

Slug `setting-up/assist-mcp`, after Home Assistant in the menu, in both languages. Sections:

1. **What you get**: example questions and commands for Assist.
2. **What you need**: Gleanvolt with the API on; Docker on any machine in the home network; Home
   Assistant 2025.2+ with an **AI conversation agent** (OpenAI, Anthropic, Google, Ollama…). The built-in
   Assist agent can't use MCP tools; the page says this up front.
3. **Make a key** named `mcp` (the same steps as on the Home Assistant page, linked, not repeated in full).
   Writes then show in a charge's history as "API (mcp) …".
4. **Start the server**:
   ```sh
   docker run -d --name gleanvolt-mcp --restart unless-stopped -p 8091:8091 \
     -e GLEANVOLT_URL=http://<Gleanvolt's address>:8090 \
     -e GLEANVOLT_API_KEY=<the key> \
     -e GLEANVOLT_MCP_ALLOW_WRITES=true \
     ghcr.io/mpospisil/gleanvolt-mcp:latest
   ```
5. **Check it**: `docker logs gleanvolt-mcp | head -2` says **18 tools** and **writes are ENABLED**. 12 tools
   and "disabled" means writes are off. To change a setting, remove the container and run it again
   (`docker restart` keeps the old setting).
6. **Add it to Home Assistant**: Settings → Devices & services → Add integration → Model Context
   Protocol, URL `http://<host>:8091/mcp` (ignore the field's "SSE endpoint" hint). Then in the
   conversation agent's options, under the setting for controlling Home Assistant, select the MCP integration.
7. **Try it**: one question that only reads, then one command that changes something.
8. **Before you rely on it** (caution box): no token is possible from Home Assistant, so anyone on the
   network who can reach port 8091 can control the charger; Assist acts without anyone checking each
   command; Home Assistant gives each call 10 s, and quoting a Targeted plan can take longer on a Pi.
   Leaving out `GLEANVOLT_MCP_ALLOW_WRITES` gives a read-only server.
9. **Updating**: pull the image and run it again. Links to the gleanvolt-mcp README and Releases page.

### Plugin release links

- **Plugins** page: a "Where to get plugins" table with gleanvolt-chargers, gleanvolt-inverters,
  gleanvolt-cars, gleanvolt-feeds and gleanvolt-mcp, each linking to its `/releases` page.
- Charger, inverter and car pages: a "Releases" link next to the existing repo link.

## Left to the builder

- Exact wording, and which sentences move where between the price pages.
- Whether the Price limit page reuses the `settings-price-limit.png` screenshot (yes, if it fits;
  no new screenshots).
- Updating `docs/IMPLEMENTATION_LOG.md` and running `npm run build` (the link check) before the PR.

Outside this work, noted: the gleanvolt-mcp README's tool table still describes per-mode price limits
(out of date since #558).
