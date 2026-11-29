# A band for any plugin that needs its owner — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Any connected plugin reporting `NeedsOwner` gets a band on every page linking to its Settings section.

**Architecture:** A layout component reads `IExternalProviders.All`, follows `Changed`, and renders one band per
connected kind with `NeedsOwner`. The kind → Settings section map moves out of `ExternalProvidersForm` so the band
and the form share it. `VehicleFeedAlert` is removed.

**Tech Stack:** .NET 10, Blazor (interactive server), bUnit, xUnit, resx.

**Spec:** docs/superpowers/specs/2026-11-29-plugin-needs-owner-band-design.md

## Global Constraints

- Every UI string in both `SharedText.resx` and `SharedText.cs.resx`; mode names stay English.
- No protocol, SDK, API, MQTT or Home Assistant change.
- UI changes update docs/manual en+cs and pass `screenshots:check`.

## Review Focus

- Two kinds need the owner at once: two bands, each with its own link.
- A plugin with `NeedsOwner` but disconnected: no band (its last word is stale; the panel says disconnected).
- `NeedsOwner` with no status text: the band still says something (generic sentence).
- Viewer on the kind's own Settings tab: that kind's band is hidden, the others stay.
- A browser left open: the band appears and clears on `Changed`.

---

### Task 1: Shared kind → Settings section map

**Files:**
- Create: `src/Gleanvolt.Web/Components/ProviderSections.cs`
- Modify: `src/Gleanvolt.Web/Components/ExternalProvidersForm.razor` (drop private `Section`, call the shared one)

**Interfaces:**
- Produces: `internal static class ProviderSections { static string SettingsPath(string kind); static string PathOnly(string kind); }` — `PathOnly` is `SettingsPath` without `#fragment`.

- [ ] Move the switch verbatim; existing `ExternalProvidersForm` tests stay green.

### Task 2: `PluginNeedsOwnerAlert`

**Files:**
- Create: `src/Gleanvolt.Web/Components/PluginNeedsOwnerAlert.razor`, `tests/Gleanvolt.Web.Tests/PluginNeedsOwnerAlertTests.cs`
- Modify: `MainLayout.razor` (replace `<VehicleFeedAlert />`), `SharedText.resx`, `SharedText.cs.resx`
- Delete: `VehicleFeedAlert.razor`, `VehicleFeedAlertTests.cs`, its now-unused strings if nothing else uses them

Strings: `PluginNeedsOwner` = "{0} needs you" / "{0}: je potřeba váš zásah"; `PluginNeedsOwnerGeneric` =
"Only you can fix what it reports." / "Opravit to, co hlásí, můžete jen vy."; `PluginNeedsOwnerOpen` = "Open {0}" / "Otevřít {0}".

Markup per kind: `<div id="needs-owner-{kind}" class="alert attention" role="alert"><strong>…</strong> — message <a class="button-link" href="SettingsPath">Open name</a></div>`; name is `ProviderName ?? Name`.

Tests (bUnit with `FakeExternalProviders`):
- `Nothing_is_shown_while_no_plugin_needs_its_owner`
- `A_plugin_that_needs_its_owner_is_named_with_what_it_said_and_linked_to_its_section` (vehicle → `/settings/car#car-editor`, text contains "Volkswagen needs you" and the message)
- `Each_kind_gets_its_own_band`
- `A_disconnected_plugin_gets_no_band`
- `Without_a_message_the_band_still_says_why`
- `The_band_is_not_shown_on_its_own_settings_tab`
- `It_appears_and_clears_on_a_page_already_open`
- [ ] Write tests, see them fail, implement, see them pass, run the whole Web test project in Release, commit.

### Task 3: Docs and PR

- [ ] Update the manual's en+cs mention of the car band, run `screenshots:check`, refresh shots if needed.
- [ ] IMPLEMENTATION_LOG entry; PR body from it; `gh pr create`.
