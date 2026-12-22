# gleanvolt-tesla: a diagram of the two ways to reach the car

Agreed in conversation, 2026-12-17. A small change to the gleanvolt-tesla repository.

## Why

The repo README explains the two Bluetooth links (TeslaBleHttpProxy on a Linux machine, or an ESP32 in the garage) in a
table. An owner deciding whether either fits their garage has to work out from prose where each box must stand and why
the Wall Connector is never commanded. One picture shows that at a glance.

**For owners**, not developers: it shows where things physically are and what each arrow carries. Ports, endpoints and
protocols stay in the text.

## Goals

- One diagram, two panels side by side: **1 · TeslaBleHttpProxy on a Linux machine** and **2 · An ESP32 in the garage**.
  Each panel has Gleanvolt, the car plugin (`tesla`), the charger plugin (`tesla-wallconnector`), the link (proxy or
  ESP32), the Wall Connector and the Tesla.
- The difference is shown by placement: a blue "within Bluetooth reach" area around **Gleanvolt's whole machine** in
  panel 1, and around **only the garage** (ESP32, Wall Connector, car) in panel 2.
- The arrows say what flows: blue for commands and readings (plugins → link), dotted purple for Bluetooth (link → car),
  grey dashed "status only" (Wall Connector → charger plugin), black for the charging cable. A legend, and one line:
  "Gleanvolt never commands the Wall Connector: start, stop and current always go to the car."

## Non-goals

- Ports, URLs, API endpoints, the pairing flow, the Charging Manager role: text, not picture.
- A diagram in Gleanvolt's own docs or docs site. Gleanvolt only points to the repo (Tesla design, non-goals).
- Diagrams for other plugin repos, or a house style written up for them.

## Anti-goals

- A picture that reads as "verified". It carries no status. The README's **Expected** stays next to it.
- A picture that suggests the Wall Connector takes commands, or that the car plugin needs the Wall Connector.

## Approaches

- **A. Mermaid in the README.** Plain text, editable by anyone, dark mode for free. But Mermaid places the boxes
  itself: in the draft it put the ESP32 panel first and could not show that the proxy machine must be near the car.
- **B. Hand-written SVG** (picked by the maintainer after comparing rendered drafts of both). Full control over
  placement, the Bluetooth-reach areas, icons and arrow styles. Cost: edits mean editing SVG text, and a second copy
  is needed for dark mode.
- **C. draw.io / Excalidraw SVG with embedded source.** Editable in a GUI, but generating its XML by hand is clumsy
  and the look is the tool's. Dropped.

## The design

- Files in gleanvolt-tesla: `docs/two-ways-to-reach-the-car.svg` (light) and `docs/two-ways-to-reach-the-car-dark.svg`
  (same drawing, dark colours), starting from the approved draft.
- Text stays real `<text>` with a system font stack (no outlined paths), so the files stay small and editable.
- Embedded with `<picture>` and `prefers-color-scheme` so GitHub shows the matching version, with alt text that says
  the same as the closing line:
  - the repo README, at the top of "Two ways to reach the car", above the table;
  - `tesla-wallconnector/README.md` and `tesla/README.md`, where each page has the owner choose a backend
    (relative path `../docs/...`).
- Wording on the picture matches the READMEs ("a Linux machine with Bluetooth, such as a Raspberry Pi"; "Car plugin",
  "Charger plugin" with the plugin names beneath).
- Lands through a pull request on gleanvolt-tesla, not a push to main. Gleanvolt itself is unchanged.

## Left to the builder

Exact coordinates and the dark palette (checked for contrast on GitHub's dark background); rendering both versions with
headless Chrome to check them before the PR.
