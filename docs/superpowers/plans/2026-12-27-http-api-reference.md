# HTTP API Reference Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `docs/HTTP_API.md` shows, for every endpoint, how to call it, what to send and what comes back, checked by tests, and a public `openapi.json` is linked from it.

**Architecture:** The page is handwritten Markdown. HTML comments, invisible on GitHub, mark its examples and tables. A parser in the API test project reads the page, sends every example request to the in-memory `ApiTestHost`, and compares examples and tables with the generated OpenAPI document. The same document is committed under the manual's `public/` folder, which the existing workflow publishes.

**Tech Stack:** .NET 10, xunit 2.9, `System.Text.Json`, `Microsoft.AspNetCore.TestHost`; Astro Starlight (static file only).

**Spec:** `docs/superpowers/specs/2026-12-27-http-api-reference-design.md`

## Global Constraints

- No change to what an endpoint does. No OpenAPI viewer. No Czech version. No new package.
- The page is one file, `docs/HTTP_API.md`, in plain English for people who call the API.
- Keep every rule in today's page that matters to a caller, moved to its endpoint. Drop explanations of why something was built that way.
- Example address `http://gleanvolt.local:8090`, key `$API_KEY`. No real address, key, coordinates or serial number. Don't copy `192.168.2.10` or the street from `Fixtures.Site`; use `192.168.1.10` and `Example Street 1`.
- All examples are one installation at **2026-06-15T10:00:00+02:00**, zone `Europe/Prague`, currency `CZK`, car battery 77 kWh. Figures agree within an example and between related ones.
- Published file: `docs/manual/public/openapi.json`. Its server is `http://gleanvolt.local:8090/`; its only tag is `Gleanvolt`.
- Run tests with `DOTNET_USE_POLLING_FILE_WATCHER=true` (the machine's inotify limit is low).
- Work on branch `docs-http-api-reference`, based on `origin/main`; one pull request.

## Review Focus

1. **A copied `curl` fails because of quoting or a wrong field**: every example is parsed out of the page and sent. Task 2 (`Rejects_a_body_that_is_not_json`), Tasks 3–5 (`Every_example_request_gets_the_status_the_page_shows`).
2. **An example or table added without a marker is silently unchecked**: an unmarked `json` block or table in a reference section is an error. Task 2 (`Reports_an_unmarked_block`).
3. **A number shown as a string passes**, because the document types numbers as `["number","string"]`: such a type accepts only a JSON number. Task 2 (`A_number_written_as_a_string_is_wrong`).
4. **A new enum value is missing from the page**: value tables must match the enum exactly. Task 2 (`Table_names_must_match_exactly`), Task 6 (`Every_schema_is_described_once`).
5. **A link in the endpoint list leads nowhere** after a heading is reworded: Tasks 3–5 (`Every_link_inside_the_page_has_a_heading`).

## Files

| File | Responsibility |
|---|---|
| `docs/HTTP_API.md` | The reference |
| `docs/manual/public/openapi.json` | The published OpenAPI document |
| `src/Gleanvolt.Api/GleanvoltApi.cs`, `ApiOptions.cs` | Corrected introduction and comment |
| `tests/Gleanvolt.Api.Tests/RepositoryFiles.cs` | Finds files in the repo from a test |
| `tests/Gleanvolt.Api.Tests/PublishedOpenApiTests.cs` | The committed document equals the generated one |
| `tests/Gleanvolt.Api.Tests/ApiPage.cs` | Parses the page |
| `tests/Gleanvolt.Api.Tests/SchemaCheck.cs` | Compares JSON and tables with the OpenAPI document |
| `tests/Gleanvolt.Api.Tests/ApiPageParserTests.cs` | Tests of the two above, on short inline Markdown |
| `tests/Gleanvolt.Api.Tests/DocsInstallation.cs` | The host the page's examples run against |
| `tests/Gleanvolt.Api.Tests/HttpApiPageTests.cs` | Tests of the real page |

## Page format (used by Tasks 2–6)

````markdown
### Preview a targeted charge

`POST /api/v1/plans/targeted/preview`

<!-- fields: TargetedChargeRequestBody -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `departBy` | date-time | yes | ... |

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/plans/targeted/preview \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"energyWh": 22000, "departBy": "2026-06-16T07:00:00+02:00"}'
```

<!-- response: 200 -->
```json
{ }
```

<!-- errors -->
| Status | When |
|---|---|
| `400` | ... |
````

- A **reference section** is a `###` heading whose first non-empty line is `` `METHOD /api/v1/...` ``. It ends at the next `##` or `###`; `####` headings stay inside it.
- Markers: `parameters` (first column: the operation's parameters), `fields: <Schema>`, `values: <Enum>`, `errors`, `response: <status>` and `response: <status> shortened`. A marker is on the line directly above its table or code block.
- A `response` belongs to the `curl` before it. A `curl` with no response expects 200.
- `shortened` allows missing fields, never unknown ones. The text beside it says what was left out.
- Each schema and enum has one table in the whole page; other places link to it. `ProblemDetails` is explained in "Calling the API" and needs no table.

---

### Task 1: Publish `openapi.json`

**Files:**
- Create: `tests/Gleanvolt.Api.Tests/RepositoryFiles.cs`, `tests/Gleanvolt.Api.Tests/PublishedOpenApiTests.cs`, `docs/manual/public/openapi.json` (generated)
- Modify: `src/Gleanvolt.Api/GleanvoltApi.cs:78-90`, `src/Gleanvolt.Api/ApiOptions.cs:6`, `tests/Gleanvolt.Api.Tests/OpenApiContractTests.cs:28-44`

**Interfaces:**
- Produces: `RepositoryFiles.PathTo(string relative) -> string`, absolute, found by walking up from `AppContext.BaseDirectory` to the folder holding `Gleanvolt.slnx`. `OpenApiContractTests.SourcePath` uses it too.

- [ ] **Step 1: Write the failing tests** in `PublishedOpenApiTests`

  - `The_published_document_is_the_generated_one`: get `GleanvoltApi.DocumentPath` from `ApiTestHost`, replace the server URL and rename the tag `testhost` in the top-level `tags` and in every operation (dropping the duplicate), write it indented with `\n` line endings and one final newline, and compare with the committed file after `ReplaceLineEndings("\n")`. With `GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1` it writes the file first.
  - `The_published_document_carries_nothing_of_the_test_host`: the file contains neither `testhost` nor `localhost`, and `servers[0].url` is `http://gleanvolt.local:8090/`.
  - `The_introduction_matches_the_api`: `info.description` contains neither `kilowatt-hours` nor `SolaX` nor `Two of these endpoints`.

- [ ] **Step 2: Run them and see them fail**

  Run: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test tests/Gleanvolt.Api.Tests --filter PublishedOpenApiTests`
  Expected: FAIL, the file does not exist.

- [ ] **Step 3: Correct the introduction** in `GleanvoltApi.cs` to exactly:

  > The local control API of a Gleanvolt installation: the solar inverter, the home battery, the EV charger and the car.
  >
  > Everything is served on the local network. Power is in watts: grid power is positive for import, battery power is positive for charging. Energy is in watt-hours. The unit is in each field's name. Every timestamp is ISO-8601 with an offset.
  >
  > Starting and stopping a charge, the battery hold and the grid export settings can write to hardware. No other endpoint does.

  Before committing the last paragraph, check it against `ControlEndpoints.cs` and `GridExportEndpoints.cs`. In `ApiOptions.cs` replace "Two of these endpoints write to hardware" with "Some of these endpoints write to hardware".

- [ ] **Step 4: Generate the file and run the whole project's tests**

  Run the Step 2 command with `GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1`, then `dotnet test tests/Gleanvolt.Api.Tests` without it.
  Expected: PASS, and `git diff --stat` shows `OpenApiContract.json` unchanged.

- [ ] **Step 5: Check the manual serves it**

  Run: `cd docs/manual && npm run build && cmp public/openapi.json dist/openapi.json`
  Expected: the build passes and `cmp` prints nothing.

- [ ] **Step 6: Commit**: `API: publish openapi.json with the manual`

### Task 2: The page checker

**Files:**
- Create: `ApiPage.cs`, `SchemaCheck.cs`, `ApiPageParserTests.cs`, `DocsInstallation.cs` in `tests/Gleanvolt.Api.Tests/`

**Interfaces:**
- Produces:

```csharp
internal enum ApiPageTableKind { Parameters, Fields, Values, Errors }
internal sealed record ApiPageTable(ApiPageTableKind Kind, string? Schema, IReadOnlyList<string> Names, int Line);
internal sealed record ApiPageCall(string Method, string PathAndQuery, string? Body, bool SendsKey,
    int ExpectedStatus, JsonElement? Response, bool Shortened, int Line);
internal sealed record ApiPageSection(string Heading, string Method, string PathTemplate,
    IReadOnlyList<ApiPageCall> Calls, IReadOnlyList<ApiPageTable> Tables);
internal sealed record ApiPage(IReadOnlyList<ApiPageSection> Sections, IReadOnlyList<ApiPageTable> Tables,
    IReadOnlyList<string> Anchors, IReadOnlyList<string> InPageLinks, IReadOnlyList<string> Problems)
{ internal static ApiPage Parse(string markdown); }

internal sealed class SchemaCheck(JsonElement openApi)
{
    // Each returns the problems found, as readable sentences; empty means correct.
    internal IReadOnlyList<string> Response(string method, string pathTemplate, int status, JsonElement example, bool shortened);
    internal IReadOnlyList<string> Table(ApiPageTable table, string method, string pathTemplate);
}

internal static class DocsInstallation { internal static ApiTestHost Create(); }
```

  `ApiPage.Tables` holds every marked table, inside or outside a reference section.

- [ ] **Step 1: Write the failing tests** in `ApiPageParserTests`, each on a short Markdown string

  - `Reads_a_section`: the example in "Page format" gives one section with method `POST`, that path, one call with the body, `SendsKey` true and status 200, and `fields` and `errors` tables with their names.
  - `Reads_the_same_page_with_windows_line_endings`: the same string with `\r\n` gives the same result.
  - `Rejects_a_body_that_is_not_json`: `-d '{"energyWh": }'` gives one problem naming the line.
  - `Reports_an_unmarked_block`: a `json` block or a table without a marker in a reference section gives a problem.
  - `Reports_a_call_to_another_endpoint`: a `curl` whose path doesn't match the section's template gives a problem; `/api/v1/sessions/3f0c…` matches `/api/v1/sessions/{id}`.
  - `An_unknown_field_is_wrong_even_when_shortened`, `A_missing_field_is_wrong_unless_shortened`, both also on a field nested in an array.
  - `A_number_written_as_a_string_is_wrong`: `"solarPowerWatts": "5300"` in a status example.
  - `Null_is_accepted_only_where_the_schema_allows_it`.
  - `An_unknown_enum_value_is_wrong`: `"mode": "turbo"`.
  - `Table_names_must_match_exactly`: one name missing and one extra give two problems, for `fields`, `values` and `parameters`. An `errors` table must include every non-2xx status the document declares for the operation, and may list more.

- [ ] **Step 2: Run them and see them fail** with `--filter ApiPageParserTests`. Expected: they don't compile, the types don't exist.

- [ ] **Step 3: Implement `ApiPage` and `SchemaCheck`**

  Schema rules to handle: `$ref`, `oneOf` with `null`, `type` as a string or an array, `enum`, `items`, `additionalProperties`. A type listing `number` or `integer` together with `string` accepts only a number. Anchors follow GitHub: lower case, punctuation removed, spaces to `-`, repeated headings get `-1`, `-2`.

- [ ] **Step 4: Implement `DocsInstallation.Create()`**

  An unstarted `ApiTestHost` with `Now` set to the time in Global Constraints and enough seeded that no example response is an empty shell: a status with a running targeted plan, grid export status, the car at 42 %, two 15-minute intervals on 2026-06-15, grid price slots with import and export, one session with its document under id `3f0c2a9e-6f0b-4c55-9d53-0c8f3a5b7e21`, a two-day forecast, a tariff with prices, one connected provider. Use the setters on the existing fakes; extend `Fakes.cs` only where a fake has none.

- [ ] **Step 5: Run the tests.** Expected: PASS, and the rest of the project still passes.

- [ ] **Step 6: Commit**: `Tests: read the HTTP API page and check it against the API`

### Task 3: Calling the API, installation and status

**Files:**
- Create: `tests/Gleanvolt.Api.Tests/HttpApiPageTests.cs`
- Modify: `docs/HTTP_API.md`

**Interfaces:**
- Consumes: `ApiPage.Parse`, `SchemaCheck`, `DocsInstallation.Create`, `RepositoryFiles.PathTo`.
- Produces: the page tests that Tasks 4 and 5 must keep green.

- [ ] **Step 1: Write the page tests**, reading `docs/HTTP_API.md`. Each collects every problem and asserts the list is empty.

  - `The_page_has_reference_sections_and_can_be_read`: `Sections` isn't empty, `Problems` is.
  - `Every_example_request_gets_the_status_the_page_shows`: a fresh `DocsInstallation` per call, without the key when `SendsKey` is false. For a non-2xx example, the example's fields equal the real ones and `title` and `detail` match exactly. With `GLEANVOLT_API_SAMPLES=<folder>` set, each real response is also written there, indented, for the author to copy from.
  - `Every_response_example_matches_the_schema`
  - `Every_table_matches_the_api`
  - `Every_link_inside_the_page_has_a_heading`

- [ ] **Step 2: Run them and see them fail.** Expected: FAIL, no reference sections.

- [ ] **Step 3: Write "Calling the API"**: switching it on and the settings table (kept), the key and its name, a first `curl`, a table of units, timestamps and `null`, the error format with the 401 example, and `succeeded: false` on a 200. Say the page is valid for Gleanvolt 1.5. Link both OpenAPI documents: `https://mpospisil.github.io/gleanvolt/latest/openapi.json` and `/api/v1/openapi.json` on the installation.

- [ ] **Step 4: Write the sections** for `GET /api/v1/`, `/site`, `/status`, `/health`, moving their text out of the old table and deleting those rows. `GET /status` holds the tables of every schema inside the status. The index example is shortened to two operations.

- [ ] **Step 5: Run the tests.** Expected: PASS.

- [ ] **Step 6: Commit**: `Docs: how to call the API, and the status reference`

### Task 4: The actions

**Files:** Modify: `docs/HTTP_API.md`

- [ ] **Step 1: Write the charging sections**: `POST /charging/start`, `POST /charging/stop`, `GET` and `PUT /charging/settings`, `/charging/price-limit`, `/charging/until-full`. Show one start request for each mode. For `fastNoBattery` show all four variants in today's page (full, energy, SOC, with `departBy`). Describe the price limit from `ControlContracts.cs`: one shared `maxPricePerKwh`, an on/off per mode, the per-mode `maxPricePerKwh` deprecated. Show the 400 with `problems` for `minBatterySocPercent: 130`.

- [ ] **Step 2: Write the targeted sections**: `POST /plans/targeted/preview` and `POST /charging/start/targeted`, with the `editable` rules from today's page, a quote-edit-start walkthrough, and the 400 for a departure in the past.

- [ ] **Step 3: Write** `PUT /battery-hold`, `GET /grid-export`, `PUT /grid-export/settings`. Break the long settings cell into a field table and a list of rules, keeping all of them: the order fields are applied in, the maximum only while disabled (409), dry run, and the limit staying at 0 if Gleanvolt is stopped.

- [ ] **Step 4: Delete the old text these replace, and run the tests.** Expected: PASS. Action responses are shortened and link to `GET /status`.

- [ ] **Step 5: Commit**: `Docs: reference for the API's actions`

### Task 5: The data endpoints

**Files:** Modify: `docs/HTTP_API.md`

- [ ] **Step 1: Write the history and forecast sections**: `GET /energy/intervals`, `/energy/days/{date}`, `/sessions`, `/sessions/{id}`, `/forecast`, `/vehicle`. Each range endpoint states its default range and its limit (`Api:MaxQueryRange`, `Api:MaxSessions`).
- [ ] **Step 2: Write the price sections**: `GET /grid-prices`, `/grid-prices/timeline`, `/tariff`, `/tariff/providers`, `GET` and `PUT /tariff/settings`, and `GET /providers`.
- [ ] **Step 3: Write "Deprecated endpoints"**: `GET /export-prices` and `GET` and `PUT /charging/low-tariff-only`, each naming its replacement and when it is removed.
- [ ] **Step 4: Delete the old text these replace, and run the tests.** Expected: PASS.
- [ ] **Step 5: Commit**: `Docs: reference for the API's data endpoints`

### Task 6: Completeness, notes and pull request

**Files:**
- Modify: `tests/Gleanvolt.Api.Tests/HttpApiPageTests.cs`, `docs/HTTP_API.md`, `docs/DECISIONS.md`, `docs/IMPLEMENTATION_LOG.md`

- [ ] **Step 1: Write the completeness tests**

  - `Every_operation_has_exactly_one_section`: the page's method and path pairs equal the document's (33 today).
  - `Every_schema_is_described_once`: every object and enum schema except `ProblemDetails` has exactly one `fields` or `values` table.
  - `Every_section_shows_a_request_and_its_response`: each section has a call with a response. An operation with parameters has a `parameters` table, and one that declares errors has an `errors` table.
  - `The_endpoint_list_links_every_section`: each section's anchor is among the in-page links.

- [ ] **Step 2: Run them, then fix what they find.** Write the endpoint list: method, path, one short line, link. Keep "What the API does not do" and "Changes that can break a client" as they are, at the end.

- [ ] **Step 3: Check no rule was lost.** Go through `git show origin/main:docs/HTTP_API.md` paragraph by paragraph and table row by row. Each rule is in the new page, or is a reason rather than a rule. List what was dropped in the pull request.

- [ ] **Step 4: Prove the tests catch drift.** Temporarily rename one field in a response example, remove one table row and break one `curl` body. Each must fail a test with a message naming the line. Revert.

- [ ] **Step 5: Look at the page as GitHub renders it**: push nothing yet; render with `gh api markdown -f mode=gfm -F text=@docs/HTTP_API.md` to an HTML file in the scratchpad and view it in headless Chrome. No marker is visible and no table is broken.

- [ ] **Step 6: Update the notes.** `DECISIONS.md`: the page is handwritten and checked by tests, `openapi.json` is published for tools, there is no viewer, and an API change must update both. `IMPLEMENTATION_LOG.md`: an entry at the top.

- [ ] **Step 7: Run everything**: `DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Gleanvolt.slnx --configuration Release` and `npm run build` in `docs/manual`. Expected: PASS.

- [ ] **Step 8: Commit, push the branch and open the pull request** to `main` with `gh pr create`, its body written from the log entry.

### Task 7: Publish for the released 1.5 (after the merge)

The API is unchanged between v1.5.0 and `main`, so `/latest/` gets the file now. `docs.yml` refuses `main` as the source because `src/` and `deploy/` differ from the tag for other reasons; a docs-only branch passes.

**Files:** none on `main`

- [ ] **Step 1: Confirm the API is still that of the release**: `git diff v1.5.0 origin/main -- tests/Gleanvolt.Api.Tests/OpenApiContract.json` prints nothing.
- [ ] **Step 2: Make the branch** `docs-1.5-openapi` from the commit `/latest/` was last published from (named in the newest `Manual: v1.5 latest from …` commit on `gh-pages`; `198fdea6` today), and add only `docs/manual/public/openapi.json`, taken from `origin/main`. `git diff --name-only v1.5.0 HEAD -- src deploy tests/Gleanvolt.Web.Screenshots tests/Gleanvolt.Web.Tests` prints nothing.
- [ ] **Step 3: Push it and publish**: `gh workflow run docs.yml --ref main -f tag=v1.5.0 -f ref=docs-1.5-openapi`, then wait for the run to succeed.
- [ ] **Step 4: Check**: `https://mpospisil.github.io/gleanvolt/latest/openapi.json` equals the file on `main`, and `/latest/en/` still opens. Delete the branch only if the earlier one was deleted too.
