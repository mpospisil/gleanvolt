# Gleanvolt overview picture Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One owner-facing picture of Gleanvolt, its plugins and the devices they drive, in the README and on the
manual's "How Gleanvolt connects to your devices" (en, cs), light and dark.

**Architecture:** Hand-written SVG files, the same drawing in two palettes and two languages. The README picks light or
dark with `<picture>` + `prefers-color-scheme`; the manual shows both `<img>`s and hides one with Starlight's own
`light:sl-hidden` / `dark:sl-hidden` classes, so it follows the site's theme switch. No code changes.

**Tech Stack:** SVG 1.1, GitHub-flavoured Markdown, Starlight MDX, `google-chrome --headless=new`, `xmllint`, Node 24
(`npm run build` in `docs/manual`).

**Spec:** `docs/superpowers/specs/2026-12-17-gleanvolt-overview-picture-design.md`

## Global Constraints

- Branch `docs/overview-picture` (from `origin/main`, already holds the spec); land by `gh pr create`, never a push to main.
- For owners. No brand names or logos. Roles only: "Inverter plugin", "Charger plugin", "Car plugin", and for the
  internet sources "Grid prices", "Weather", "Solar forecast".
- Contents: solar panels → inverter ⇄ home battery; the grid; charger → car; "Your home computer (Raspberry Pi, NAS or
  PC)" holding Gleanvolt and the plugins; the internet above; the web UI on a phone talking to Gleanvolt. Every device
  link goes through its plugin, never straight to Gleanvolt. The car plugin reaches the car through "the car maker's
  cloud".
- Optional pieces (car plugin, grid prices, weather, solar forecast) drawn dashed, with a legend entry "optional".
- Not on the picture: ports, protocols, processes, other machines, Home Assistant, MQTT, the API.
- Same conventions as the gleanvolt-tesla picture (`~/git/gleanvolt-tesla/docs/two-ways-to-reach-the-car*.svg`): real
  `<text>` with the system font stack, no outlined text or embedded fonts, white background `<rect>` in the light file,
  its dark palette, no text below 13 px at an 880-px display width.
- Czech labels follow `docs/manual/src/content/docs/cs/devices/how-it-connects.mdx` (e.g. "střídač", "nabíječka",
  "domácí baterie"); "import"/"export" stay untranslated.

## Review Focus

1. Legibility at README width (~880 px): a wide drawing shrinks; every label stays readable, no text below 13 px.
2. Dark mode: dark strokes and the dark Gleanvolt box vanish on `#0d1117` unless the dark files recolour them.
3. The manual's theme switch: with the system in dark mode and the site switched to light (and the reverse), exactly
   one picture shows, the matching one.
4. Czech label lengths: Czech words are longer; boxes must fit them without overflow.
5. The manual build under a base path (`MANUAL_BASE=/gleanvolt/next/`): imported asset URLs must resolve, not 404.

---

### Task 1: The English light draft, shown to the maintainer

**Files:**
- Create: `docs/images/gleanvolt-and-your-devices.svg`

- [ ] **Step 1: Draw it.** Layout, top to bottom: the internet band (three dashed sources + the car maker's cloud);
  the home computer box with Gleanvolt in the middle and the plugins around it, the phone with the web UI beside it;
  the house band with panels, inverter, home battery, grid, charger and car. Arrows only between a plugin and its
  device or source, and between Gleanvolt and each plugin. Legend: "plugin", "optional (dashed)". Caption is in the
  pages, not the SVG.
- [ ] **Step 2: Check it parses.** Run `xmllint --noout docs/images/gleanvolt-and-your-devices.svg`. Expected: no output, exit 0.
- [ ] **Step 3: Render at 880 px and look.** Scratchpad HTML `<img src="<abs path>" width="880">` on `#ffffff`;
  `google-chrome --headless=new --hide-scrollbars --window-size=900,<h> --screenshot=<png> file://<html>`; read the
  PNG. Expected: readable, no overlap or clipping. Fix until so.
- [ ] **Step 4: Show the PNG to the maintainer and wait for approval.** Iterate on feedback. Nothing further until
  approved.
- [ ] **Step 5: Commit** `docs/images/gleanvolt-and-your-devices.svg`, "Docs: a picture of Gleanvolt, its plugins and your devices".

### Task 2: Dark and Czech copies

**Files:**
- Create: `docs/images/gleanvolt-and-your-devices-dark.svg`
- Create: `docs/manual/src/assets/diagrams/gleanvolt-and-your-devices.en.svg`, `…-dark.en.svg`, `….cs.svg`, `…-dark.cs.svg`

**Interfaces:**
- Consumes: the approved light SVG from Task 1.
- Produces: the six paths above, used by Task 3.

- [ ] **Step 1: Dark copy.** Same geometry; only `<style>` and fills change, using the Tesla dark palette
  (background `#0d1117`, text `#e6edf3`, muted `#9198a1`, node `#161b22`/`#3d444d`, Gleanvolt box `#e6edf3` with text
  `#0d1117`, blue `#4493f8`).
- [ ] **Step 2: Manual copies.** The English pair are byte copies of the two `docs/images` files. The Czech pair
  translate every label (Global Constraints); widen boxes where a Czech label needs it, in both Czech files alike.
- [ ] **Step 3: Parse all six.** `xmllint --noout` on each. Expected: exit 0.
- [ ] **Step 4: Render all four distinct drawings** (en/cs × light/dark) at 880 px, dark ones on `#0d1117`, and read
  the PNGs. Expected: every element visible in dark, Czech labels inside their boxes.
- [ ] **Step 5: Commit** the five new files, "Docs: the picture in dark and in Czech".

### Task 3: Embed it, log it, open the PR

**Files:**
- Modify: `README.md` (after the "It works with your devices through plugins." paragraph)
- Modify: `docs/manual/src/content/docs/en/devices/how-it-connects.mdx` and `…/cs/devices/how-it-connects.mdx` (after
  the second paragraph, before the table)
- Modify: `docs/IMPLEMENTATION_LOG.md` (new entry at the top)

- [ ] **Step 1: README.**

```html
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/gleanvolt-and-your-devices-dark.svg">
  <img src="docs/images/gleanvolt-and-your-devices.svg" width="100%"
       alt="Gleanvolt on your home computer, with a plugin for each device: the inverter plugin reaches the inverter, home battery and grid, the charger plugin the charger, and the optional car plugin the car through the car maker's cloud. Optional plugins bring grid prices, weather and the solar forecast from the internet. You use Gleanvolt from its web UI.">
</picture>
```

  Followed by one line: "Is your device covered? See [Find your device](<manual URL>/devices/find-your-device/)." using
  the manual base URL the README already links.
- [ ] **Step 2: Manual, en and cs.** At the top of each page's body import the two SVGs for its language, e.g.
  `import light from '../../../../assets/diagrams/gleanvolt-and-your-devices.en.svg';`, then
  `<img src={light.src} class="dark:sl-hidden" alt="…" />` and `<img src={dark.src} class="light:sl-hidden" alt="…" />`,
  followed by a caption linking `../find-your-device/`. Alt text: the README's (en) and its Czech translation (cs).
- [ ] **Step 3: Build and look.** In `docs/manual`: `MANUAL_BASE=/gleanvolt/next/ npm run build`. Expected: exit 0.
  Then `npx astro preview` (or open `dist`) and screenshot `/en/devices/how-it-connects/` and the cs page with
  headless Chrome, once with `localStorage.starlight-theme` = `light` and once `dark` (set by a small scratchpad page
  or puppeteer). Expected: exactly one picture each time, the matching one, no 404 for the SVGs.
- [ ] **Step 4: Implementation log.** Entry at the top of `docs/IMPLEMENTATION_LOG.md`: what the picture shows, why
  hand-written SVG, the `<picture>` vs `sl-hidden` theme handling, files changed.
- [ ] **Step 5: Commit, push, PR.**

```bash
git add README.md docs/manual/src/content/docs/en/devices/how-it-connects.mdx docs/manual/src/content/docs/cs/devices/how-it-connects.mdx docs/IMPLEMENTATION_LOG.md
git commit -m "README and manual: show how Gleanvolt reaches your devices"
git push -u origin docs/overview-picture
gh pr create -t "Docs: a picture of Gleanvolt, its plugins and your devices" -b "<from the log entry: what it shows, for whom, theme handling, where embedded; developer picture is a later piece>"
```

- [ ] **Step 6: Look on GitHub.** The branch's README on GitHub shows the image, not a broken icon.
