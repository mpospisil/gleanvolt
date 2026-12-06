# The time zone field suggests the zones the host knows

Date: 2026-12-06. Small change. Follows the site currency (#524).

## Why

`Controller:TimeZone` is a free-text field: the owner has to know the exact tzdata name (`Europe/Prague`) and a typo
is only caught on save. Picking from a searchable list finds the name and avoids the typo.

## Goals and non-goals

- Settings → PV system and the wizard's Site step (the same form) suggest zone names while the owner types.
- The list comes from the host at run time, not a list shipped in the code.
- Non-goal: the CLI `setup` prompt stays as it is. Non-goal: no change to how a zone is validated or applied (restart).
- Anti-goal: a valid zone that is not on the list (a Windows id, an alias like `Europe/Kiev`) becomes impossible to
  enter or is lost from the field.

## Approaches

1. **The browser's suggestion list (chosen):** the text field gets a `<datalist>`; the browser filters it as the owner
   types. Free text still works and the save still validates. No JavaScript. It looks a little different per browser.
2. Our own Blazor combobox: same look everywhere, but keyboard, screen-reader and test work several times larger.

## Design

- **The list.** `SiteTimeZones.Known` in Hosting/Configuration, beside `SiteCurrency`: `TimeZoneInfo.GetSystemTimeZones()`
  read once. On Windows each id is converted to its IANA name (`TryConvertWindowsIdToIanaId`) so both hosts list the
  same kind of name. Kept: names of the `Area/City` form; dropped: `Etc/…`, `SystemV/…`, `posix/…`, `right/…` and
  names without a `/` (`EST5EDT`, `UTC`). Distinct, ordinal order. Each entry carries its standard offset
  (`BaseUtcOffset`), shown as `UTC+01:00`.
- **The editor.** `IPvSystemEditor.TimeZones` (`IReadOnlyList<TimeZoneChoice>`, id + offset), as `Currencies` is.
- **The field.** `<input list="pv-time-zones">` plus `<datalist>` with `<option value="Europe/Prague">UTC+01:00</option>`.
  Everything else about the field (hint, help, source, validation, the currency suggestion following it) is unchanged.
- **Text.** No new sentences; the offset label is not translated (allowed in the pseudo-locale tests, like currency
  codes). The help text gains "start typing to see the names" in English and Czech (my call).

## Left to the builder

- Tests: the filter (Linux list holds `Europe/Prague`, not `Etc/GMT+1` or `EST5EDT`), the Windows conversion where it
  can be tested, the datalist in bUnit, and that a value not on the list stays in the field.
- Manual pages for the field (en + cs) and screenshots if the rendered page changes; IMPLEMENTATION_LOG before the PR.
