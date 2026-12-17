# A picture of Gleanvolt, its plugins and the devices they drive

Agreed in conversation, 2026-12-17. A small change: one drawing, in the README and the user manual.

## Why

The README and the manual's "How Gleanvolt connects to your devices" explain in words and a table that Gleanvolt
decides and a plugin per device does the talking. An owner reading them should see their own home in one picture:
panels, inverter, home battery, grid, charger and car, each reached through a plugin, with Gleanvolt in the middle.

**For owners**, not developers. A developer picture (plugin as its own process, the web port, the SDK, pairing) is a
separate, later piece, planned for the top of `docs/PROVIDERS.md` and linked from the README's "Add your own device"
and the manual's "Add your own device".

## Goals

- The owner's home, as an owner would recognise it:
  - **Devices:** solar panels → inverter ⇄ home battery, the grid, the charger → the car.
  - **The home computer** (Raspberry Pi, NAS or PC) holding Gleanvolt and one plugin per role: **Inverter plugin**,
    **Charger plugin**, **Car plugin**. Each plugin is linked to its device over the home network (the car plugin
    through the car maker's cloud).
  - **The internet** above: grid prices and weather, each reached through a plugin, and the solar forecast,
    which Gleanvolt reads itself (a plugin can replace it; corrected in the final review).
  - **The web UI** on a phone or computer, talking to Gleanvolt.
- Optional pieces (car plugin, prices, weather, forecast) are drawn so they read as optional, as the manual's table says.
- A caption under it links to Find your device.

## Non-goals

- Brand names or logos. Roles only: brands will grow and would crowd the picture (maintainer's decision).
- Ports, protocols, processes, plugins on another machine, Home Assistant, MQTT, the API: text, or the developer
  picture.
- The developer picture itself (above).

## Anti-goals

- A flowchart that doesn't read as a home.
- A picture that suggests Gleanvolt talks to a device without a plugin.

## Approaches

- **A. Hand-written SVG, light and dark** (picked by the maintainer, same as the gleanvolt-tesla picture). Full control
  over layout. Cost: edits are SVG text, and there are four files (en/cs × light/dark).
- **B. Mermaid.** Text, easy to translate, but it lays out a flowchart, not a home; rejected for Tesla for the same
  reason, and Starlight would need a plugin.
- **C. Excalidraw / draw.io export.** Editable by dragging, but four re-exports per change, a source file to keep,
  and a look that doesn't match the Tesla picture.

## The design

- Files: `docs/images/gleanvolt-and-your-devices.svg` and `-dark.svg` (English, used by the README); the manual gets
  English and Czech copies, light and dark, under `docs/manual/src/assets/`.
- Same conventions as the Tesla picture: real `<text>` with a system font stack, no outlined paths, the same arrow and
  colour language where it applies.
- README: a `<picture>` with `prefers-color-scheme`, under the "It works with your devices through plugins" paragraph,
  with alt text that says what the picture shows.
- Manual: above the table on `devices/how-it-connects.mdx`, en and cs, following Starlight's own light/dark theme
  switch (not only the system setting).
- Czech labels follow the manual's existing Czech wording; import/export stay untranslated.
- `docs/IMPLEMENTATION_LOG.md` entry; lands through a pull request.

## Left to the builder

Exact layout and coordinates; how optional pieces are marked (e.g. dashed); the dark palette, checked on GitHub's dark
background; how Starlight shows the light or dark copy. Render drafts with headless Chrome and show them to the
maintainer before the PR, as for Tesla.
