# Time Zone List Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The time zone field on Settings → PV system and the wizard's Site step suggests the zone names the host knows, as a browser `<datalist>`.

**Architecture:** `SiteTimeZones` (Hosting/Configuration, beside `SiteCurrency`) builds the list once from `TimeZoneInfo.GetSystemTimeZones()`; Windows ids are expanded to IANA names per region. `IPvSystemEditor.TimeZones` carries it to `PvSystemEditorForm`, which attaches a `<datalist>` to the unchanged text input.

**Tech Stack:** .NET 10, interactive Blazor, xUnit, bUnit, ICU.

**Spec:** `docs/superpowers/specs/2026-12-06-time-zone-list-design.md`

## Global Constraints

- The field stays free text: typing any name still works, the save still validates it, a configured value not on the list stays in the field.
- The CLI `setup` prompt is unchanged. Validation and restart-to-apply are unchanged.
- Every new UI string in both `SettingsText.resx` and `SettingsText.cs.resx`; zone names and offset labels are not translated.
- Tests run with `DOTNET_USE_POLLING_FILE_WATCHER=true`; CI tests Release.
- Manual pages en + cs for the field; `cd docs/manual && npm run screenshots:check` clean before the PR.

## Review Focus

1. **A Windows host lists only "golden" zones.** `TryConvertWindowsIdToIanaId(id, out iana)` without a region gives one name per Windows id ("Central Europe Standard Time" → Europe/Budapest), so `Europe/Prague` would be missing on Windows. Expected: every IANA name any region maps the id to is listed. Pinned by `AWindowsIdListsTheZonesOfEveryRegion`.
2. **A configured value not on the list** (a Windows id, an alias like `Europe/Kiev`) must still show in the field and survive a save of another field. Pinned by `A_time_zone_not_on_the_list_stays_in_the_field`.
3. **Legacy names** (`Etc/GMT+1`, `EST5EDT`, `UTC`) must not crowd the list. Pinned by `LegacyNamesAreLeftOut`.
4. **Negative and half-hour offsets** format as `UTC-05:00`, `UTC+05:30`. Pinned by `The_time_zone_field_suggests_the_hosts_zones`.
5. **The pseudo-locale tests** must not flag zone names or offsets as untranslated text. Pinned by the existing `Every_string_on_the_form_comes_from_a_resource`, `PvSystemPageTests` and `WizardTests` allow-lists.

---

### Task 1: The host's zones, on the editor

**Files:**
- Create: `src/Gleanvolt.Core/Models/TimeZoneChoice.cs`
- Create: `src/Gleanvolt.Hosting/Configuration/SiteTimeZones.cs`
- Modify: `src/Gleanvolt.Core/Interfaces/IPvSystemEditor.cs` (after `Currencies`)
- Modify: `src/Gleanvolt.Hosting/Configuration/PvSystemEditor.cs:68` (beside `Currencies`)
- Modify: `tests/Gleanvolt.Web.Tests/Fakes.cs:805` (FakePvSystemEditor, so the solution builds)
- Test: `tests/Gleanvolt.Hosting.Tests/SiteTimeZonesTests.cs` (new), `tests/Gleanvolt.Hosting.Tests/PvSystemEditorTests.cs`

**Interfaces:**
- Produces: `public sealed record TimeZoneChoice(string Id, TimeSpan StandardOffset);` in `Gleanvolt.Core.Models`.
- Produces: `SiteTimeZones.Known` (`IReadOnlyList<TimeZoneChoice>`, ordinal by Id, distinct Id) and `internal static IReadOnlyList<TimeZoneChoice> From(IEnumerable<TimeZoneInfo> zones)` (Hosting has InternalsVisibleTo the tests; check, else make it public).
- Produces: `IReadOnlyList<TimeZoneChoice> TimeZones { get; }` on `IPvSystemEditor`; `PvSystemEditor.TimeZones => SiteTimeZones.Known`.

- [ ] **Step 1: Write the failing tests** in `SiteTimeZonesTests`:

```csharp
[Fact]
public void TheHostsZonesAreListed()
{
    var prague = Assert.Single(SiteTimeZones.Known, zone => zone.Id == "Europe/Prague");
    Assert.Equal(TimeSpan.FromHours(1), prague.StandardOffset);
    Assert.Equal(SiteTimeZones.Known.Select(z => z.Id).Order(StringComparer.Ordinal), SiteTimeZones.Known.Select(z => z.Id));
}

[Fact]
public void LegacyNamesAreLeftOut()
{
    var ids = SiteTimeZones.From([Custom("Etc/GMT+1", -1), Custom("EST5EDT", -5), Custom("UTC", 0),
        Custom("SystemV/EST5", -5), Custom("posix/Europe/Prague", 1), Custom("right/Europe/Prague", 1), Custom("Europe/Prague", 1)])
        .Select(z => z.Id);
    Assert.Equal(["Europe/Prague"], ids);
}

[Fact]
public void AWindowsIdListsTheZonesOfEveryRegion()
{
    var ids = SiteTimeZones.From([Custom("Central Europe Standard Time", 1)]).Select(z => z.Id).ToList();
    Assert.Contains("Europe/Prague", ids);
    Assert.Contains("Europe/Budapest", ids);
    Assert.All(ids, id => Assert.Contains('/', id));
}

[Fact]
public void ADuplicateIsListedOnce() =>
    Assert.Single(SiteTimeZones.From([Custom("Europe/Prague", 1), Custom("Europe/Prague", 1)]));

private static TimeZoneInfo Custom(string id, int hours) =>
    TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(hours), id, id);
```

In `PvSystemEditorTests`, beside the `Currencies` test: `Assert.Equal(SiteTimeZones.Known, Editor(Configuration()).TimeZones);`

- [ ] **Step 2: Run them to see them fail**

Run: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Hosting.Tests --filter "SiteTimeZonesTests|PvSystemEditorTests"`
Expected: build error, `SiteTimeZones` / `TimeZones` not defined.

- [ ] **Step 3: Implement**

`From`: for each zone, if its id contains `/`, take it; otherwise (a Windows id) take `TryConvertWindowsIdToIanaId(id, null)` plus `TryConvertWindowsIdToIanaId(id, region)` for every distinct `TwoLetterISORegionName` of `CultureInfo.GetCultures(SpecificCultures)` (regions computed once). Each candidate keeps the source zone's `BaseUtcOffset`. Keep only ids with a `/` that start with none of `Etc/`, `SystemV/`, `posix/`, `right/` (ordinal, ignore case). Distinct by Id (first wins), ordinal order. `Known` = `From(TimeZoneInfo.GetSystemTimeZones())`, built once (static readonly). Add `TimeZones` to `IPvSystemEditor` with a doc comment ("The zone names `Controller:TimeZone` is suggested from, with their standard offsets; a name not listed may still be valid."), to `PvSystemEditor`, and to `FakePvSystemEditor`:

```csharp
public IReadOnlyList<TimeZoneChoice> TimeZones { get; set; } =
    [new("America/New_York", TimeSpan.FromHours(-5)), new("Asia/Kolkata", new TimeSpan(5, 30, 0)), new("Europe/Prague", TimeSpan.FromHours(1))];
```

- [ ] **Step 4: Run the tests to see them pass**

Run: the Step 2 command. Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/Gleanvolt.Core src/Gleanvolt.Hosting tests/Gleanvolt.Hosting.Tests tests/Gleanvolt.Web.Tests/Fakes.cs
git commit -m "Time zone list: the host's zones, on the editor"
```

### Task 2: The field suggests them, with docs

**Files:**
- Modify: `src/Gleanvolt.Web/Components/PvSystemEditorForm.razor` (the generic `<input>` branch, ~line 355)
- Modify: `src/Gleanvolt.Web/Resources/SettingsText.resx`, `SettingsText.cs.resx` (`HelpTimeZone`)
- Modify: `tests/Gleanvolt.Web.Tests/PvSystemEditorFormTests.cs`, `PvSystemPageTests.cs:603`, `WizardTests.cs:346`
- Modify: `docs/manual/src/content/docs/{en,cs}/setting-up/setup-wizard.mdx` (Time zone bullet), `.../settings.mdx` only if it describes the field
- Regenerate: screenshots and `fingerprints.json` via `npm run screenshots`

**Interfaces:**
- Consumes: `IPvSystemEditor.TimeZones`, `TimeZoneChoice(Id, StandardOffset)` from Task 1.

- [ ] **Step 1: Write the failing tests** in `PvSystemEditorFormTests`:

```csharp
[Fact]
public void The_time_zone_field_suggests_the_hosts_zones()
{
    var form = Render<PvSystemEditorForm>();

    var input = form.Find(Field(PvSystemSettingKeys.TimeZone));
    Assert.Equal("input", input.TagName, ignoreCase: true);
    var options = form.FindAll($"datalist#{input.GetAttribute("list")} option");
    Assert.Equal(["America/New_York", "Asia/Kolkata", "Europe/Prague"], options.Select(o => o.GetAttribute("value")));
    Assert.Equal(["UTC-05:00", "UTC+05:30", "UTC+01:00"], options.Select(o => o.TextContent));
}

[Fact]
public void A_time_zone_not_on_the_list_stays_in_the_field()
{
    // configure the fake's saved/running TimeZone as "Central Europe Standard Time" the way the other tests set a saved value
    var form = Render<PvSystemEditorForm>();
    Assert.Equal("Central Europe Standard Time", form.Find(Field(PvSystemSettingKeys.TimeZone)).GetAttribute("value"));
    // edit Latitude, save: the save holds Latitude only, not TimeZone
}
```

Extend `Every_string_on_the_form_comes_from_a_resource`'s allowed list with `.. _editor.TimeZones.Select(z => z.Id)` and the three offset labels; add the same names and labels to the allow-lists in `PvSystemPageTests:603` and `WizardTests:346`.

- [ ] **Step 2: Run them to see them fail**

Run: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Web.Tests --filter "PvSystemEditorFormTests|PvSystemPageTests|WizardTests"`
Expected: the two new tests FAIL (no `list` attribute / no datalist).

- [ ] **Step 3: Implement**

In the generic input branch, when `key == PvSystemSettingKeys.TimeZone`, add `list="pv-time-zones"` to the input and render after it:

```razor
<datalist id="pv-time-zones">
    @foreach (var zone in Editor.TimeZones)
    {
        <option value="@zone.Id">@Offset(zone.StandardOffset)</option>
    }
</datalist>
```

`private static string Offset(TimeSpan offset)` → `"UTC" + (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture)`. Help text: append to `HelpTimeZone` — en " Start typing to pick a name from the list.", cs " Začněte psát a vyberte název ze seznamu."

- [ ] **Step 4: Run the tests to see them pass**

Run: the Step 2 command. Expected: all pass.

- [ ] **Step 5: See it in a browser**

Render the Settings page in headless Chrome (memory: headless-chrome-for-ui-previews) and confirm the suggestion list appears for "prag". Expected: `Europe/Prague UTC+01:00` offered.

- [ ] **Step 6: Docs and screenshots**

Manual: in the wizard's Time zone bullet (en + cs) say that typing shows matching names from a list. Then:
Run: `cd docs/manual && npm run screenshots && npm run screenshots:check`
Expected: check passes.

- [ ] **Step 7: Full suite and commit**

Run: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test -c Release`
Expected: every test project passes.

```bash
git add src/Gleanvolt.Web tests/Gleanvolt.Web.Tests docs/manual
git commit -m "Time zone list: the field suggests the host's zones"
```
