# The site's currency, set by the owner: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `Tariff:Currency` becomes a site setting the owner chooses in the wizard and on Settings → PV system,
suggested from the time zone, applied on restart.

**Architecture:** One new static helper, `SiteCurrency` (Hosting), answers "which currencies exist", "which one does
this zone suggest" and "which one runs". The key joins `PvSystemSettingKeys`, so `pv-system.json`, the editor, the
setup document and the wizard's Site step take it through the existing path, as `Controller:TimeZone` does. Startup
resolves it once and hands it to everything that already reads `TariffCurrency(...)`.

**Tech Stack:** .NET 10, Blazor (interactive), bUnit, xUnit, ICU (`RegionInfo`), tzdata's `zone.tab`.

**Spec:** `docs/superpowers/specs/2026-12-06-site-currency-design.md`

## Global Constraints

- Key stays `Tariff:Currency`; env `Tariff__Currency` keeps working. Values are upper-cased ISO 4217 codes.
- No conversion anywhere: a currency labels prices, it never changes a number.
- A restart applies a change (no live switch).
- Suggestion: zone → country via `zone.tab` → `RegionInfo(country).ISOCurrencySymbol`; built-in zone→country table when
  `zone.tab` is missing; **EUR** when there is no answer.
- Unset at runtime = the suggestion for the running time zone. `appsettings.json` no longer ships `"CZK"`.
- Every new UI string in both `SettingsText.resx` and `SettingsText.cs.resx`; service problem text as a `Phrase` in
  `ServiceText.resx` + `ServiceText.cs.resx`. Mode names and "import"/"export" stay English in Czech.
- No PR stacked on another branch: branch `site-currency` from `origin/main`.

## Review Focus

1. **Upgrade with nothing set, on `Europe/Prague`:** still CZK, so the Pi and HA's Grid price unit don't move (Task 2 test).
2. **An existing `Tariff__Currency=eur`:** still wins, upper-cased, over the suggestion (Task 2 test).
3. **No `zone.tab` (Windows, a slim image):** the built-in table answers; nothing throws (Task 1 test).
4. **An invalid or half-typed time zone in the form while the currency field is shown:** the suggestion falls back to
   EUR, no exception reaches the page (Task 3 test).
5. **A headless setup document with `Tariff:Currency=CKZ`:** refused with the problem text, nothing written (Task 2 test).

---

### Task 1: `SiteCurrency`

**Files:**
- Create: `src/Gleanvolt.Hosting/Configuration/SiteCurrency.cs`
- Test: `tests/Gleanvolt.Hosting.Tests/SiteCurrencyTests.cs`

**Interfaces:**
- Produces:
  - `public static class SiteCurrency`
  - `public const string Fallback = "EUR";`
  - `public const string DefaultZoneTab = "/usr/share/zoneinfo/zone.tab";`
  - `public static IReadOnlyList<string> Known { get; }` — distinct `RegionInfo(...).ISOCurrencySymbol` over
    `CultureInfo.GetCultures(CultureTypes.SpecificCultures)`, ordinal-sorted, upper case.
  - `public static bool IsKnown(string? code)` — trimmed, case-insensitive membership in `Known`.
  - `public static string Suggest(TimeZoneInfo zone, string zoneTabPath = DefaultZoneTab)`
  - `public static string Resolve(string? configured, TimeZoneInfo zone)` — configured trimmed + upper-cased when
    non-blank, else `Suggest(zone)`.

- [ ] **Step 1: Write the failing tests.** Write a temp `zone.tab` holding the real format (comment lines start with
  `#`; columns: country code(s), coordinates, zone, comment; tab-separated) with rows for CZ `Europe/Prague`, SK
  `Europe/Bratislava`, DE `Europe/Berlin`.

```csharp
[Theory]
[InlineData("Europe/Prague", "CZK")]
[InlineData("Europe/Bratislava", "EUR")]
[InlineData("Europe/Berlin", "EUR")]
public void SuggestReadsZoneTab(string zone, string expected) =>
    Assert.Equal(expected, SiteCurrency.Suggest(Zone(zone), _zoneTab));

[Theory]
[InlineData("Europe/Warsaw", "PLN")]
[InlineData("Europe/Prague", "CZK")]
[InlineData("Europe/Vienna", "EUR")]
public void WithoutZoneTabTheBuiltInTableAnswers(string zone, string expected) =>
    Assert.Equal(expected, SiteCurrency.Suggest(Zone(zone), "/nonexistent/zone.tab"));

[Fact]
public void UtcAndUnknownZonesFallBackToEuro()
{
    Assert.Equal("EUR", SiteCurrency.Suggest(TimeZoneInfo.Utc, _zoneTab));
    Assert.Equal("EUR", SiteCurrency.Suggest(TimeZoneInfo.CreateCustomTimeZone("Mars/Base", TimeSpan.Zero, "Mars", "Mars"), _zoneTab));
}

[Fact]
public void ResolvePrefersTheConfiguredCode()
{
    Assert.Equal("CZK", SiteCurrency.Resolve(" czk ", Zone("Europe/Berlin")));
    Assert.Equal("CZK", SiteCurrency.Resolve(null, Zone("Europe/Prague")));
}

[Fact]
public void KnownHoldsRealCodesOnly()
{
    Assert.Contains("CZK", SiteCurrency.Known);
    Assert.Contains("EUR", SiteCurrency.Known);
    Assert.True(SiteCurrency.IsKnown(" eur "));
    Assert.False(SiteCurrency.IsKnown("CKZ"));
    Assert.False(SiteCurrency.IsKnown(""));
}
```

- [ ] **Step 2: Run, expect a compile failure.** `dotnet test tests/Gleanvolt.Hosting.Tests --filter SiteCurrencyTests`

- [ ] **Step 3: Implement.** Zone id: `zone.Id`; when it is a Windows id, `TimeZoneInfo.TryConvertWindowsIdToIanaId`.
  Look the id up in `zone.tab` (read once per path, cached; any read error = missing). A row's first column may list
  several countries (`zone1970.tab` style): take the first. Built-in table (zone → country) for when the file is
  missing: the eurozone capitals' zones plus `Europe/Prague` CZ, `Europe/Warsaw` PL, `Europe/Budapest` HU,
  `Europe/Zurich` CH, `Europe/London` GB, `Europe/Copenhagen` DK, `Europe/Stockholm` SE, `Europe/Oslo` NO,
  `Europe/Bucharest` RO, `Europe/Sofia` BG. Country → `new RegionInfo(cc).ISOCurrencySymbol`; an `ArgumentException`
  there, or no row, is `Fallback`.

- [ ] **Step 4: Run, expect PASS.**

- [ ] **Step 5: Commit** `Site currency: suggested from the time zone, EUR when nothing says`.

### Task 2: The key, its check, and startup

**Files:**
- Modify: `src/Gleanvolt.Core/Models/PvSystemSettings.cs` (keys)
- Modify: `src/Gleanvolt.Hosting/Configuration/PvSystemEditor.cs` (`CheckSite`)
- Modify: `src/Gleanvolt.Hosting/Configuration/TariffOptions.cs` (`Currency` default → `string.Empty`, doc comment)
- Modify: `src/Gleanvolt.Hosting/GleanvoltHostingExtensions.cs:1370-1372` and its two callers (lines ~161, ~181)
- Modify: `src/Gleanvolt.Worker/appsettings.json` (remove `"Currency": "CZK"`)
- Modify: `src/Gleanvolt.Web/Resources/ServiceText.resx`, `ServiceText.cs.resx` (`Config.BadCurrency`)
- Test: `tests/Gleanvolt.Hosting.Tests/PvSystemEditorTests.cs`, `SetupDocumentTests.cs`, `TariffRegistrationTests.cs`

**Interfaces:**
- Consumes: `SiteCurrency.IsKnown`, `SiteCurrency.Resolve` (Task 1).
- Produces: `PvSystemSettingKeys.Currency = "Tariff:Currency"`, in `Site` after `TimeZone` and in `All` after
  `TimeZone`. `TariffCurrency(TariffOptions options, TimeZoneInfo zone)` returns `SiteCurrency.Resolve(options.Currency, zone)`;
  callers pass `provider.GetRequiredService<TimeProvider>().LocalTimeZone`.

- [ ] **Step 1: Write the failing tests.**
  - `PvSystemEditorTests.SavesAKnownCurrency`: `Save({ ["Tariff:Currency"] = "eur" })` succeeds; `Read()["Tariff:Currency"].Saved == "eur"`
    (stored as given; upper-casing happens on read at startup).
  - `PvSystemEditorTests.RefusesAnUnknownCurrency`: `Save({ ["Tariff:Currency"] = "CKZ" })` fails, problem text
    `Tariff:Currency ('CKZ') is not a currency code (ISO 4217, such as EUR or CZK).`, file not written.
  - `SetupDocumentTests.RefusesAnUnknownCurrency`: a document with `Tariff:Currency=CKZ` is refused, nothing written.
  - `TariffRegistrationTests.UnsetCurrencyFollowsTheTimeZone`: `Controller:TimeZone=Europe/Prague`, no currency →
    `ITariffEditor.Currency == "CZK"`; with `Europe/Berlin` → `"EUR"`. Keep the existing `eur` → `"EUR"` test passing.

- [ ] **Step 2: Run, expect FAIL.** `dotnet test tests/Gleanvolt.Hosting.Tests --filter "PvSystemEditorTests|SetupDocumentTests|TariffRegistrationTests"`

- [ ] **Step 3: Implement.** Key in both lists; `CheckSite` adds the problem with
  `Phrase.Of("Config.BadCurrency", new PhraseArg.Text(code))` for a non-blank, unknown code. Resources: en
  `Tariff:Currency ('{0}') is not a currency code (ISO 4217, such as EUR or CZK).`, cs
  `Tariff:Currency ('{0}') není kód měny (ISO 4217, například EUR nebo CZK).` Startup wiring as in Interfaces.

- [ ] **Step 4: Run the Hosting tests, expect PASS.** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Hosting.Tests`

- [ ] **Step 5: Commit** `Site currency: Tariff:Currency is a site setting, unset follows the time zone`.

### Task 3: The field on Settings and in the wizard

**Files:**
- Modify: `src/Gleanvolt.Core/Interfaces/IPvSystemEditor.cs`
- Modify: `src/Gleanvolt.Hosting/Configuration/PvSystemEditor.cs`
- Modify: `src/Gleanvolt.Web/Components/PvSystemEditorForm.razor` (Location group, `Labels`, `Help`, the `Field` select, `Note`)
- Modify: `src/Gleanvolt.Web/Resources/SettingsText.resx`, `SettingsText.cs.resx`
- Modify: every test fake of `IPvSystemEditor` (find with `grep -rn ": IPvSystemEditor" tests`)
- Test: `tests/Gleanvolt.Web.Tests/PvSystemEditorFormTests.cs`, `tests/Gleanvolt.Hosting.Tests/PvSystemEditorTests.cs`

**Interfaces:**
- Consumes: `SiteCurrency.Known`, `SiteCurrency.Suggest`, `PvSystemSettingKeys.Currency`.
- Produces on `IPvSystemEditor`:
  - `IReadOnlyList<string> Currencies { get; }` — `SiteCurrency.Known`.
  - `string SuggestCurrency(string? timeZone)` — blank → the host's zone; a zone that doesn't resolve → `SiteCurrency.Fallback`; never throws.

- [ ] **Step 1: Write the failing tests.**
  - Hosting `SuggestCurrencyNeverThrows`: `SuggestCurrency("Europe/Prague") == "CZK"`, `SuggestCurrency("Europe/Prag") == "EUR"`.
  - Web `CurrencyIsASelectInTheLocationGroup`: `#pv-Tariff-Currency` is a `<select>` listing the fake's `Currencies`, after the time zone field.
  - Web `EmptyCurrencyShowsTheSuggestionForTheTimeZoneBeingEdited`: with the time zone input set to `Europe/Prague`
    and a fake returning `CZK` for it, the select's value is `CZK`, and choosing `CZK` is not an edit (Save disabled).
  - Web `ChangingTheCurrencyWarnsPricesAreNotConverted`: picking `EUR` when the effective currency is `CZK` shows
    `#pv-currency-not-converted` with `NoteCurrencyNotConverted`; picking back hides it.

- [ ] **Step 2: Run, expect FAIL.** `dotnet test tests/Gleanvolt.Web.Tests --filter PvSystemEditorFormTests`

- [ ] **Step 3: Implement.** Field placed after `TimeZone` in the Location group. Select mirrors the driver's pattern:
  empty value means "the suggestion", choosing what is effectively configured leaves the value as saved, and a
  configured code not in `Currencies` is still shown as an option. Resources (en / cs):
  - `FieldCurrency`: `Currency` / `Měna`
  - `HelpCurrency`: `What every price is in: the tariff, export prices and Home Assistant's Grid price. Gleanvolt only labels prices with it and never converts them. Suggested from the time zone.` /
    `V čem jsou všechny ceny: tarif, výkupní ceny a cena ze sítě v Home Assistantu. Gleanvolt jí ceny jen označuje a nikdy je nepřepočítává. Navržena podle časového pásma.`
  - `NoteCurrencyNotConverted`: `Prices you entered are not converted: check the tariff's prices, an external tariff and any plugin's fee after the restart.` /
    `Zadané ceny se nepřepočítají: po restartu zkontrolujte ceny tarifu, externí tarif a poplatky v pluginech.`

- [ ] **Step 4: Run Web and Hosting tests, expect PASS** (`-c Release` too: CI tests Release).

- [ ] **Step 5: Commit** `Site currency: chosen on Settings and in the wizard's Site step`.

### Task 4: The CLI asks for it

**Files:**
- Modify: `src/Gleanvolt.Hosting/Cli/GleanvoltCli.cs` (after the time zone `Ask`, ~line 333)
- Test: `tests/Gleanvolt.Hosting.Tests/CliTests.cs`

**Interfaces:**
- Consumes: `SiteCurrency.Suggest`, `PvSystemSettingKeys.Currency`.

- [ ] **Step 1: Write the failing test** `SetupAsksForTheCurrencyWithTheZonesSuggestion`: answers `Europe/Prague` for the
  zone and Enter for currency → the written document holds `Tariff:Currency=CZK`; answering `eur` → `EUR`.
- [ ] **Step 2: Run, expect FAIL.** `dotnet test tests/Gleanvolt.Hosting.Tests --filter CliTests`
- [ ] **Step 3: Implement.** Prompt `Currency (ISO 4217, e.g. EUR)`, fallback the suggestion for the zone just answered
  (else the host's); an unknown code is refused by the same check as Task 2.
- [ ] **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `Site currency: the CLI setup asks for it`.

### Task 5: Docs and screenshots

**Files:**
- Modify: `docs/DECISIONS.md` (new dated record superseding the #265 line "`Tariff:Currency` … is configuration, not a Settings field")
- Modify: `docs/manual/src/content/docs/en/setting-up/setup-wizard.mdx` (Site step list, after **Time zone**) and the `cs` twin
- Modify: `docs/manual/src/content/docs/en/setting-up/settings.mdx` and the `cs` twin, where the Location fields are described
- Modify: `.env.example`, `deploy/.env.example` (optional `Tariff__Currency` override, commented out, "usually set in the wizard")
- Regenerate: manual screenshots (`wizard-site.png` and the Settings → PV system one)

- [ ] **Step 1: Write the DECISIONS record**: what changed (owner-set, suggested from the zone, EUR fallback, restart
  applies), why (export prices made currency matter outside CZ; it is a site fact like the zone), consequences
  accepted (entered prices are not converted, only warned; an install that relied on implicit CZK under another zone
  switches, said in release notes).
- [ ] **Step 2: Manual pages en + cs, .env examples.**
- [ ] **Step 3: Regenerate screenshots, then check.** `cd docs/manual && npm run screenshots && npm run screenshots:check` → no differences reported.
- [ ] **Step 4: Full test run.** `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release` → all pass.
- [ ] **Step 5: Commit** `Site currency: decision, manual and screenshots`.
- [ ] **Step 6: Before the PR:** IMPLEMENTATION_LOG.md entry at the top (files, the zone.tab/ICU behaviour, the
  upgrade note), then the PR body from it, per CLAUDE.md.
