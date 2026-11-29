# The car moves to a Settings tab

Agreed 2026-11-28.

## Why

The Car page was built up in layers: the built-in manufacturer feeds, then external providers (#408), then car
plugins (#473), then the built-in feeds removed (#477, #486). It now reads like the history of those changes, not
like a page about the car. It shows the car's specs twice (the form, then "Running"). It shows the reading and its
read button twice (Gleanvolt's **Ask the car**, then `CarFrame`'s **Read now** inside the plugin's iframe). It shows
the plugin's status three times. It also leans towards Volkswagen in its wording: the retired-feed notice, the
MySkoda text, and the manual's ID.4 example and VW migration section.

The page's job is **configuration**: describe the car, and connect a feed if a plugin supports it. Charging modes
use the data, and the Overview shows it. The page is not a place to watch the car.

## Goals

- One car page that is the same for every make. Anything specific to a manufacturer lives only in the plugin's
  iframe.
- It is set up the way the charger is set up: an accepted plugin *is* the feed, with nothing to choose.
- Each fact appears once.

## Non-goals

- Changing what the car's fields mean or how they are validated (`IEvEditor`, `EvSettingKeys`).
- Changing how readings reach Gleanvolt (`VehicleHub`, `ExternalVehicleFeed`, `VehicleStateHolder`).
- Changing the Overview's car card, apart from where its links point.

## Anti-goals

- A page that again needs a manufacturer's name to make sense.
- Losing the user's ability to tell whether the feed works. One status line has to answer that.

## Approaches considered

- **How the feed is picked.**
  - **A**: keep the "What reads this car" dropdown (a car plugin / nothing) and add a setup checklist.
  - **B (chosen)**: no dropdown. An accepted car plugin is the feed, as the charger has been since #457.
    Accepting the plugin under Settings → Plugins is already the owner's explicit yes, so the dropdown only
    repeats that step, needs a restart, and is one more thing to get wrong.
- **Where the page lives.**
  - Keep it as a top-level page and only trim it.
  - **Chosen**: a new Settings tab. It is configuration, and Settings already holds the charger's plugin and
    the other configuration, with tabs in setup order.

## The design

### Place

- A **Car** tab at `/settings/car`, right after **Installation**: Installation, Car, Plugins, Forecast & prices,
  Integrations, System. Add it to `SettingsTab` and `SettingsTabs.razor`.
- **Car** leaves the top menu (`MainLayout.razor`).
- `/car` and `/vehicle-portal` redirect to `/settings/car`, so bookmarks and the manual keep working.
- Every link that points at `/car` moves to `/settings/car`:
  - `OptionalSettings.cs`
  - `ExternalProvidersForm.razor`
  - `VehicleFeedAlert.razor`
  - `Health.razor`
  - `Dashboard.razor`
  - the Installation tab's car link (`PvSystem.razor`, which can then go, because the tab sits next to it)
  - `SetupGate.cs`'s path allowance

### Layout

```
Settings: [Installation] [Car] [Plugins] [Forecast & prices] [Integrations] [System]

 The car                                   (i)
   Name  Make  Model  Phases  Min A  Max A  Usable kWh  Efficiency
   The installation allows 6–16 A; the narrower range is used.
   [Save] [Discard]

 Battery level                             (i)
   ● <plugin name>: connected, last reading 14:21 (64 %)
   ┌─ plugin's own page (iframe) ─────────────────────────┐
   │  sign-in, account, VIN: whatever this make needs     │
   └──────────────────────────────────────────────────────┘
   — or, with no car plugin —
   No car plugin connected: charge targets are in kWh. How to add one →
```

- **The car**: `CarEditorForm` keeps its fields, the "saved, not applied" banner and the restart.
  - The overrides-file note moves into an (i) tip, as on Installation.
  - The "narrower of the two ranges" line goes under the current fields. It replaces the Running table.
- **Battery level**: the status of the vehicle kind, then `ExternalProviderPage Kind="vehicle"`, built the same
  way as `ChargerProviderForm`. The status line says:
  - whether a plugin is connected and which one
  - when the last reading came and its battery level
  - anything that needs the owner (`NeedsOwner`)

  `ExternalProviderPanel` can be reused if it reads as one compact status. Otherwise it gets a compact variant.
- With no car plugin: one line saying charge targets are in kWh, and a manual link on how to add one.
- The retired-feed notice (#477) stays until a plugin connects, as it does now, but its text names no
  manufacturer apart from the plugin it replaces with (`replacement.Name`).

### What goes

- The "What reads this car" dropdown, its feed note and its "feed changes" pending item.
- **Ask the car**, its stat cards and its result handling.
- **Running** and **Feed**.
- `Car.razor`'s top-level page. It becomes the tab page.

### The feed without the dropdown

- **The car kind remembers one plugin, like the charger kind** (agreed). `VehicleHub` gets
  `RemembersProvider = true`.
  - The remembered plugin is "the car plugin" while it is offline too.
  - A second car plugin cannot claim the car.
  - Forgetting it is on the Plugins tab, as it is for the charger.
- **"Is there a car feed" means "is a car plugin remembered"** (agreed), not `Vehicle:External:Enabled`. Every
  surface that checks for the feed today follows it:
  - `ConfiguredVehicleFeed`
  - `HaDiscovery`
  - the API's vehicle source
  - Health
  - `VehicleFeedAlert`
  - the Overview card
  - `VehicleUpdateWorker`
  - whether **% targets** are offered

  An installation with no car plugin remembered looks exactly like "charge only" does today, on every surface,
  including the Home Assistant entities and the API.
- **The web pages follow it live**: accepting or forgetting a plugin needs no restart there. The **Home Assistant
  discovery entities** follow at the next restart, because discovery is read once at startup. Making them live is
  out of scope.
- The vehicle hub is registered always, as the charger hub is. The builder chooses how the feed's presence is
  modelled, as long as the rule above holds.
- Existing `Vehicle__External__Enabled` settings are ignored: they are harmless and not removed. `RetiredCarFeed`
  no longer needs to set the key.
- *My call:* an owner who chose "nothing" but still has a car plugin paired will find that plugin becomes the
  feed after the upgrade. There is no migration. They can forget it on the Plugins tab, and the release notes say
  so.

### `CarFrame` (Gleanvolt.Cars.Hosting)

- `CarFrame` stops drawing the generic reading section and **Read now**. Gleanvolt's tab already shows the status
  and the last reading.
- It keeps the plugin's status line, its own `ChildContent` and `Settings`: sign-in, account and VIN.
- *My call:* the plan includes the SDK change in this repo and a matching PR in `gleanvolt-cars` (based on its
  `main`). It stops before any release: an SDK version, plugin tags, NuGet and GHCR each need the owner's explicit
  yes. Until the plugins move to the new SDK, their iframes keep their own reading, so "each fact appears once"
  only fully holds after that.

### Docs

- Update the manual's `setting-up/car.mdx` in en and cs:
  - the new location
  - no dropdown
  - a neutral battery-size example
  - the "After upgrading" section shortened to one generic paragraph
- Retake its screenshots and run `screenshots:check`.
- Update `settings.mdx` for the new tab.
- New UI text goes in `CarText.resx` and `CarText.cs.resx`.
- Make the matching entries in `docs/DECISIONS.md` and `IMPLEMENTATION_LOG.md`.

## Left to the builder

- Whether `ExternalProviderPanel` is reused or gets a compact variant.
- How "% targets are offered" is computed without the flag (see above).
- The test changes (the bUnit tests for the page, the hosting registration tests).
