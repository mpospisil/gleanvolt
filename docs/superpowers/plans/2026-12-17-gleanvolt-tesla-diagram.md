# gleanvolt-tesla diagram Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A light and a dark SVG of the two ways a Tesla is reached (proxy, ESP32), embedded in gleanvolt-tesla's READMEs.

**Architecture:** Two hand-written SVG files in `~/git/gleanvolt-tesla/docs/`, the same drawing in two palettes, shown
by a `<picture>` element that picks one by `prefers-color-scheme`. No code changes; checked by rendering with headless
Chrome.

**Tech Stack:** SVG 1.1, GitHub-flavoured Markdown, `google-chrome --headless=new`, `xmllint`.

**Spec:** `docs/superpowers/specs/2026-12-17-gleanvolt-tesla-diagram-design.md` (in the Gleanvolt repo)

**Starting point:** the approved draft `/tmp/claude-1000/s/799129882865/scratchpad/diagram/two-ways.svg`.

## Global Constraints

- Work in `~/git/gleanvolt-tesla` on a branch from `origin/main` (e.g. `docs/two-ways-diagram`); land by `gh pr create`, never a push to main.
- Two panels: "1 · TeslaBleHttpProxy on a Linux machine", "2 · An ESP32 in the garage"; each with Gleanvolt, Car plugin (`tesla`), Charger plugin (`tesla-wallconnector`), the link, Wall Connector, Tesla.
- Bluetooth-reach area: around Gleanvolt's whole machine in panel 1; around only ESP32, Wall Connector and car in panel 2.
- Arrow styles: blue = commands and readings; dotted purple = Bluetooth; grey dashed "status only" Wall Connector → charger plugin; solid line = charging cable. Legend under the panels.
- Closing line, exact: "Gleanvolt never commands the Wall Connector: start, stop and current always go to the car."
- Wording matches the READMEs: "a Linux machine with Bluetooth, such as a Raspberry Pi".
- No status (Expected/Verified) on the picture. No ports, URLs or endpoints on it.
- Text stays `<text>` with the system font stack; no embedded fonts or outlined text.

## Review Focus

1. Legibility at README width: GitHub shows the image at about 880 px, so a 1220-px drawing shrinks to ~72 %. Every label must stay readable at that size: no text below 13 px in the SVG.
2. Dark mode: the black cable, the dark Wall Connector icon and the black Gleanvolt box vanish on GitHub's dark background unless the dark file recolours them.
3. Light file on GitHub's dark theme (if `<picture>` is ignored, e.g. in a viewer without media queries): it must keep its own white background so it never shows dark text on dark.
4. Relative paths: the plugin READMEs live one folder down, so their `srcset`/`src` start with `../docs/`; a wrong path shows a broken image only on GitHub.
5. The Czech half of `tesla/README.md`: the picture's text is English; it is embedded in the English part only (builder's call in the spec's spirit), and the Czech part is left as it is.

---

### Task 1: The two SVG files

**Files:**
- Create: `docs/two-ways-to-reach-the-car.svg` (light, from the draft)
- Create: `docs/two-ways-to-reach-the-car-dark.svg`

**Interfaces:**
- Produces: the two paths above, used by Task 2.

- [ ] **Step 1: Copy the draft to `docs/two-ways-to-reach-the-car.svg` and apply the wording and size fixes**

Subtitle of panel 1: "Gleanvolt's machine must be within Bluetooth reach of the car"; machine label: "A Linux machine with
Bluetooth, such as a Raspberry Pi". Raise every font size below 13 px to 13 px (`.code`, `.lbl`, `.lbl-grey`, `.zone`,
`.mach`) and move boxes and labels so nothing overlaps or leaves its panel; widen the canvas if needed (keep the
`viewBox` equal to `width`/`height`). Keep the white background `<rect>`.

- [ ] **Step 2: Create the dark copy**

Same geometry; only the `<style>` and the `fill` attributes inside `#car` / `#wallbox` / markers / background change.
Palette (GitHub dark): background `#0d1117`; text `#e6edf3`, muted `#9198a1`; node fill `#161b22`, stroke `#3d444d`;
machine fill `#151b23`, stroke `#3d444d`; Gleanvolt box fill `#e6edf3` with text `#0d1117`; link fill `#2a1f3d`,
stroke `#ab7df8`; blue `#4493f8`, label blue `#79c0ff`; Bluetooth `#ab7df8`; status-only grey `#9198a1`; cable
`#e6edf3`; reach fill `#388bfd` at 0.12, stroke `#4493f8`; Wall Connector body `#59636e` with stroke `#9198a1`; car
`#f85149`.

- [ ] **Step 3: Check both parse**

Run: `xmllint --noout docs/two-ways-to-reach-the-car.svg docs/two-ways-to-reach-the-car-dark.svg`
Expected: no output, exit 0.

- [ ] **Step 4: Render both at README width and look**

For each file, a scratchpad HTML `<img src="<abs path>" width="880">` on a `#ffffff` (light) and `#0d1117` (dark) page;
`google-chrome --headless=new --hide-scrollbars --window-size=900,560 --screenshot=<png> file://<html>`; read the PNGs.
Expected: every label readable, no overlaps or clipping, cable, Wall Connector and Gleanvolt box clearly visible in dark.
Fix and re-render until so.

- [ ] **Step 5: Commit**

```bash
git add docs/two-ways-to-reach-the-car.svg docs/two-ways-to-reach-the-car-dark.svg
git commit -m "Docs: a diagram of the two ways to reach the car, light and dark"
```

### Task 2: Embed it and open the PR

**Files:**
- Modify: `README.md` (section "Two ways to reach the car", after its first paragraph, before the table)
- Modify: `tesla-wallconnector/README.md` (section "Choose how Gleanvolt reaches the car", before the table)
- Modify: `tesla/README.md` (English section "Set up the Bluetooth link", after its first paragraph; not the Czech part)

**Interfaces:**
- Consumes: the two files from Task 1.

- [ ] **Step 1: Insert the picture in the three places**

```html
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/two-ways-to-reach-the-car-dark.svg">
  <img src="docs/two-ways-to-reach-the-car.svg" width="100%"
       alt="Two ways to reach the car. 1: Gleanvolt, both plugins and TeslaBleHttpProxy on a Linux machine within Bluetooth reach of the car. 2: Gleanvolt anywhere on the network, an ESP32 in the garage within Bluetooth reach. In both, the Wall Connector only reports its status; start, stop and current always go to the car.">
</picture>
```

In the two plugin READMEs both paths start with `../docs/`.

- [ ] **Step 2: Check the paths resolve**

Run: `for f in README.md tesla/README.md tesla-wallconnector/README.md; do d=$(dirname $f); grep -o 'docs/two-ways[^"]*\.svg' $f | sed "s|^|$d/|;s|^\./||" ; done` and confirm with `ls` that each printed path (taking `../` into account) exists.
Expected: six references, all existing files.

- [ ] **Step 3: Commit, push the branch, open the PR**

```bash
git add README.md tesla/README.md tesla-wallconnector/README.md
git commit -m "READMEs: show the two ways to reach the car"
git push -u origin docs/two-ways-diagram
gh pr create -t "Docs: a diagram of the two ways to reach the car" -b "<what the picture shows, light/dark via <picture>, where it is embedded, Czech part left text-only>"
```

- [ ] **Step 4: Look at it on GitHub**

Open the PR's README view of the branch (`gh browse -b docs/two-ways-diagram` gives the URL) and confirm all three
images load. Expected: images, not broken-image icons.
