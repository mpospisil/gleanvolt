# A band for any plugin that needs its owner (#488)

## Why

A plugin that reports `NeedsOwner` (only the owner can fix it: the Volkswagen one-time code, a password, a
consent screen) is shown on every page only when it is the car, and the band links to `/settings/car`, not to the
plugin's own page where the code goes. A charger, tariff, forecast or weather plugin that needs its owner is shown
only on its own Settings panel.

## Scope

Internal only: what a plugin already tells Gleanvolt, and what Gleanvolt shows in its own UI. No phone, email,
Home Assistant notify or web push (decided with the owner).

## Approaches

1. **Generic band from the status plugins already send** — chosen. No protocol change; `NeedsOwner` already means
   "only you can fix this".
2. A notification message in the plugin protocol, separate from health, with a dismissable list. Rejected: an SDK
   minor and plugin releases to say what `NeedsOwner` already says.

## Design

- `PluginNeedsOwnerAlert.razor` in the layout: one band per kind in `IExternalProviders.All` that is connected and
  `NeedsOwner`. It names the plugin and what it said (`StatusSaid`, in the viewer's language), with a button
  "Open <plugin>" to the kind's Settings section, where the plugin's own page is already framed
  (`ExternalProviderPage`, #410). Not to `PagePath` directly: the frame keeps the owner in Gleanvolt, and
  its tab carries the new-tab link for a page that refuses to be framed.
- Live: follows `IExternalProviders.Changed`, as `PairingAlert` does.
- Replaces `VehicleFeedAlert`: since #477 every car is a plugin.
- Text through `SharedText.resx` and `SharedText.cs.resx`; the manual's en and cs pages and screenshots follow.

## Calls made (the owner may correct)

- Gleanvolt refusing a charger plugin (limits, another remembered) stays on the Settings panel: it is Gleanvolt
  saying no, not a plugin asking for its owner.
- No band on the plugin's own Settings tab, where the same thing is already said.

## Not changed

The plugin protocol and SDK, Home Assistant, MQTT, the API.
