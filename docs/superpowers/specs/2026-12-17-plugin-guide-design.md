# The plugin guide: PROVIDERS.md rewritten for plugin writers, with a picture

Agreed in conversation, 2026-12-17. A project: a rewrite of one long reference page.

## Why

`docs/PROVIDERS.md` (~1,200 lines) is where a developer ends up when they want to write a plugin: the README's "Add
your own device" and the manual's "Add your own device" both send them there. It has every fact they need, but it
grew by accretion:

- 38 issue numbers and history ("Before #406 each kind had its own token…", "removed in #477").
- Stale facts: the opening says there are five kinds (grid price and inverter are missing); "Shipped plugins" lists
  only OpenWeather and four chargers; a remark that the shipped samples "still require `Gleanvolt:Token`".
- Three readers mixed together: plugin writers; people running Gleanvolt (compose profiles, `.env`, deploy scripts);
  Gleanvolt's maintainers (waiting-list sizes, rate limits, frame-ancestors details).
- Long sentences packing several facts, and private words ("knock", "ticket", "the clamp").
- No starting path: it opens with a table of kinds and goes straight into SDK calls.

Many readers are not native English speakers. The page must read easily for them.

## Goals

- **One page for plugin writers**, in plain English: short sentences, one fact per sentence, each term explained the
  first time it appears, the same word for the same thing throughout.
- **A start path:** what a plugin is, a picture, then a "Start here" table per kind and four steps.
- **Correct today:** every list (kinds, packages, contract versions, shipped plugins, samples, skills) checked against
  the code and the plugin repos.
- **A developer picture** at the top (below).
- The README's "Add your own device" points to this page, and no longer says charger skills are "coming".

## Non-goals

- Splitting the page into a guide and a reference (option 3, declined).
- A Czech version. PROVIDERS.md is English only.
- Changing the SDK, the contract, or any code. Docs only.
- Rewriting the plugin repos' READMEs or the skills.

## Anti-goals

- **Losing a fact a plugin writer needs.** Every rule, limit, field, method, refusal code and status code that
  affects a plugin stays, in plainer words. Cutting history must not cut rules.
- **Inventing behaviour.** Where the current text and the code disagree, the code wins; where it is unclear, say so
  in the PR rather than guess.
- Breaking the 29 inbound links.

## Approaches

- **1. Cut history and issue numbers, move deploy details to `deploy/README.md`, keep maintainer internals in a
  last section** (picked by the maintainer). The page becomes a guide for plugin writers; the history stays in the
  issues and git.
- 2. Keep everything, only rewrite the language. Smallest change; stays long and mixed.
- 3. Split into a guide and a reference. Clearest; biggest change; links need sorting.

## The design

### Outline (top to bottom)

1. **What a plugin is.** Three or four sentences: its own program, any machine on the network, connects to
   Gleanvolt's web port, one kind each, a crash only makes its own data stale. Then the picture.
2. **Start here.** A table, one row per kind: the NuGet package to reference, the plugin or sample to copy, the AI
   skill if there is one. Then four steps: copy, build, test without Gleanvolt, pair with a real Gleanvolt (dry run
   first for anything that writes to a device).
3. **Writing one in .NET.** The short example; a paragraph per kind (the `Add…Provider` call, the interface, the
   connection); the shared packages (`Gleanvolt.Plugins.Hosting`, `Gleanvolt.Devices.Hosting`, `Gleanvolt.Modbus`);
   secrets; versions.
4. **Testing without Gleanvolt.** `Gleanvolt.Providers.Testing`: the charger test hub, the inverter harness, the
   fake and replayed Modbus.
5. **Pairing and the token.** Where the token comes from, in order; what a plugin does without one; the owner's
   Accept; what happens after; a new token.
6. **The session.** Hello, welcome, publish, requests, refusals, goodbye, status (codes and languages).
7. **The plugin's own page.**
8. **Contract versions.** The table; the rule (major must match, minor may differ). No per-minor history beyond what
   a plugin must know to use a field (e.g. "`needsOwner` needs 1.1 or later").
9. **The kinds:** tariff, grid price, solar forecast, vehicle, weather, charger, inverter. Each: the hub path, how
   it is turned on, the methods and data, the rules.
10. **The protocol, for a client in another language.**
11. **How Gleanvolt handles it inside.** Maintainer details a plugin writer may skip: the waiting list's size,
    expiry and rate limit; frame-ancestors; similar.

### Words

- "plugin" throughout (the page today says "provider" and "plugin" for the same thing). Keep "provider" only where
  it is a code name (`Gleanvolt.Providers.Client`, `GET /api/v1/providers`). The title becomes **Writing a
  plugin**.
- "pairing request" for the knock; code names (`PairingKnock`) stay as they are.
- "hub": explained once (the address on Gleanvolt's web port a plugin connects to, one per kind).

### What moves out

- To `deploy/README.md` → "Shipped plugins": compose profiles, images, ports, `*_PLUGIN_TAG`, `GLEANVOLT_PLUGINS`,
  data directories and uids, the release zips. The guide keeps one sentence and a link.
- Removed: issue numbers, "before/after #NNN", "removed in", what a section replaced.

### Links

- Keep the anchors other pages use. Before changing a heading, list the inbound anchors (`grep -rn
  "PROVIDERS.md#"` outside `node_modules`, `superpowers/`, `IMPLEMENTATION_LOG.md`, `DECISIONS.md`) and either keep
  the heading text or update every link to it. Links in the plugin repos and skills count too.

### The picture

- **For plugin writers.** Left: "Your plugin, its own program", with "your code" (read, commands) on top of the
  SDK host package (connection, pairing, its own page). Right: Gleanvolt. Between them, numbered: ① pairing request,
  ② the owner presses Accept → the token, ③ the hub `/providers/<kind>` with the token: hello, publish, requests,
  commands. The plugin's own page shown inside Gleanvolt's Settings. Below the plugin: the device or data source
  (Modbus, HTTP, a cloud API).
- Hand-written SVG, light and dark, same conventions as the owner picture (`docs/images/gleanvolt-and-your-devices*`):
  `docs/images/how-a-plugin-works.svg` and `-dark.svg`, shown with `<picture>`. English only.

### Which plugins the lists show (maintainer's decision)

Every plugin that is public on a plugin repository's main branch, released or not: today that adds Alfen
(gleanvolt-chargers) and the Tesla car and Wall Connector plugins (gleanvolt-tesla) to the released ones. One not yet
released says so ("not released yet"). Work on an unmerged branch (GoodWe) is not listed. gleanvolt-tesla is a
repository of its own, so the guide says that a writer may keep a plugin in their own repository, as Tesla's are.

### Which version the guide describes (builder's call)

Main: the page lives on main and code changes update it. Where the current text and the code disagree (e.g. the
contract table says tariff minor 3, the code 4), the code on main wins. A field that needs a newer contract minor
keeps that as a rule ("`needsOwner` needs minor 1.1 or later"), not as history.

### Also

- README "Add your own device": link this page; list the skills that exist (inverter, charger, grid price).
- `docs/IMPLEMENTATION_LOG.md` entry; the changes go into the open PR #579 (branch `docs/overview-picture`), beside the
  owner picture (maintainer's decision); its title and body are updated to cover both.

## Left to the builder

The wording; the order inside each section; which maintainer details go to section 11; exact layout and palette of
the picture. Render drafts with headless Chrome and show the picture to the maintainer before the PR.
