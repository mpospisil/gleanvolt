# The site's currency, set by the owner

Date: 2026-12-06. Revisits the #265 decision in DECISIONS.md ("`Tariff:Currency` is configuration, not a Settings field").

## Why

Currency is a fact about the site, like the time zone, but today nothing asks for it. A clean installation silently
gets CZK from `appsettings.json`, and the only way to change it is a `Tariff__Currency` environment variable that no
user doc mentions. With export prices (#520, Spotovky) it now matters outside the Czech Republic: a euro-area owner
would see every price labelled CZK, and a plugin like Spotovky would send CZK prices.

## Goals

- The owner chooses the currency in the setup wizard and can change it later on Settings, the same way as the time zone.
- A sensible currency is suggested, so most owners just confirm it.

## Non-goals

- No conversion between currencies, ever. A currency labels prices; it never changes a number.
- No live switch: a restart applies it, as it does the time zone.

## Anti-goals

- An owner switching currency without being told that the prices they entered were not converted.
- An existing Czech installation changing currency on upgrade.

## Approaches

1. **A site setting next to the time zone (chosen).** `Tariff:Currency` becomes one of the PV-system settings kept in
   `pv-system.json`, shown in the Location group, asked by the wizard's Site step and the CLI, and applied on
   restart. Everything that reads it at startup stays as it is. It reuses the time zone's path end to end.
2. Live, without a restart: every user of the currency (plugin welcomes, Home Assistant discovery, the tariff
   schedule) would have to pick up a change. Much more code for a setting changed perhaps once.
3. A field on Settings → Tariff: that page is optional, while the currency also labels export prices and Home
   Assistant, and the wizard must set it. It would split the site's facts across two pages.

## Design

- **The setting.** Key stays `Tariff:Currency` (an existing `Tariff__Currency` keeps working). Added to
  `PvSystemSettingKeys` in the Site and Location lists, so `pv-system.json`, Settings → PV system, the wizard's Site step
  and the setup document all get it through the existing editor. A restart applies it; until then the field says what
  is still running, as the time zone does.
- **Decided:** a change later is allowed, with a warning on the field: the low/high prices on Settings → Tariff, an
  external tariff, and fees in plugins (such as Spotovky's) are not converted and should be checked. Stored export
  prices keep the currency they were stored with; the Energy page already refuses to sum mixed currencies.
- **The suggestion.** From the site's time zone (`Controller:TimeZone`, else the host's): zone → country from tzdata's
  `zone.tab` (both its and the zone's own name, so `Europe/Bratislava` gives SK) → `RegionInfo(country).ISOCurrencySymbol`.
  Where `zone.tab` is missing (Windows), a small built-in table of the European zones. No answer (UTC, an unknown zone):
  **EUR**.
- **The default when unset** (my call): the same suggestion, worked out at startup, replacing the `"CZK"` shipped in
  `appsettings.json`. An installation on `Europe/Prague` stays CZK. One that relied on the implicit CZK under another
  zone would change: said in the release notes.
- **Validation** (my call): an ISO 4217 code that ICU knows, upper-cased; anything else is refused by the editor, the
  setup document and the CLI with the usual problem text. The field is a list of those codes with the suggestion
  pre-selected.
- **CLI** (my call): `setup` asks "Currency (ISO 4217, e.g. EUR)" after the time zone, with the suggestion as the fallback.
- **Setup status:** no new problem. A currency always resolves to something.

## Left to the builder

- Where the zone → currency lookup lives (Hosting, beside `ZonedTimeProvider`, is the obvious place) and its tests,
  including a host without `zone.tab`.
- Wording of the label, help, hint and warning, in English and Czech resources.
- Docs: DECISIONS.md record superseding the #265 line; manual pages (en + cs) for the wizard and Settings → PV system,
  with screenshots; `.env.example` mention of `Tariff__Currency` as the optional override; HOME_ASSISTANT.md's Grid price
  row already says `Tariff:Currency`/kWh.
