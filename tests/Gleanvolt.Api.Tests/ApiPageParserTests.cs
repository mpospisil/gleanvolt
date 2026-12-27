using System.Text.Json;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// The reader of <c>docs/HTTP_API.md</c> and the check against the OpenAPI document, on short pages of
/// their own: what they accept matters less than that each mistake is reported.
/// </summary>
public sealed class ApiPageParserTests : IAsyncDisposable
{
    private const string Section =
        """
        ## Targeted plans

        ### Preview a targeted charge

        `POST /api/v1/plans/targeted/preview`

        <!-- fields: TargetedChargeRequestBody -->
        | Field | Meaning |
        |---|---|
        | `departBy` | When, see [errors](#targeted-plans) |
        | `energyWh` | How much |

        ```bash
        # A comment is not a call.
        curl -X POST http://gleanvolt.local:8090/api/v1/plans/targeted/preview \
          -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
          -d '{"energyWh": 22000,
               "departBy": "2026-06-16T07:00:00+02:00"}'
        ```

        <!-- response: 200 shortened -->
        ```json
        {"cheapestPlan": null}
        ```

        <!-- errors -->
        | Status | When |
        |---|---|
        | `400` | It can't be read |
        | `503` | No poll yet |
        """;

    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private async Task<SchemaCheck> CheckAsync()
    {
        var client = await _host.StartAsync();
        return new SchemaCheck(await (await client.GetAsync(GleanvoltApi.DocumentPath)).ReadAsync());
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static ApiPage Edited(string from, string to)
    {
        Assert.Contains(from, Section, StringComparison.Ordinal);
        return ApiPage.Parse(Section.Replace(from, to, StringComparison.Ordinal));
    }

    private static void AssertReadsTheSection(ApiPage page)
    {
        Assert.Empty(page.Problems);
        var section = Assert.Single(page.Sections);
        Assert.Equal("Preview a targeted charge", section.Heading);
        Assert.Equal("POST", section.Method);
        Assert.Equal("/api/v1/plans/targeted/preview", section.PathTemplate);

        var call = Assert.Single(section.Calls);
        Assert.Equal("POST", call.Method);
        Assert.Equal("/api/v1/plans/targeted/preview", call.PathAndQuery);
        Assert.Equal(22000, Parse(call.Body!).Number("energyWh"));
        Assert.True(call.SendsKey);
        Assert.Equal(200, call.ExpectedStatus);
        Assert.True(call.Shortened);
        Assert.Equal(JsonValueKind.Null, call.Response!.Value.GetProperty("cheapestPlan").ValueKind);

        Assert.Equal([ApiPageTableKind.Fields, ApiPageTableKind.Errors], section.Tables.Select(table => table.Kind));
        Assert.Equal("TargetedChargeRequestBody", section.Tables[0].Schema);
        Assert.Equal(["departBy", "energyWh"], section.Tables[0].Names);
        Assert.Equal(["400", "503"], section.Tables[1].Names);
        Assert.Equal(["targeted-plans", "preview-a-targeted-charge"], page.Anchors);
        Assert.Equal(["targeted-plans"], page.InPageLinks);
    }

    [Fact]
    public void Reads_a_section() => AssertReadsTheSection(ApiPage.Parse(Section.ReplaceLineEndings("\n")));

    [Fact]
    public void Reads_the_same_page_with_windows_line_endings() =>
        AssertReadsTheSection(ApiPage.Parse(Section.ReplaceLineEndings("\r\n")));

    [Fact]
    public void Repeated_headings_get_numbered_anchors() =>
        Assert.Equal(
            ["low--high-prices", "low--high-prices-1", "get-status"],
            ApiPage.Parse("## Low & high prices\n\n## Low & high prices\n\n## `GET` status").Anchors);

    [Fact]
    public void Rejects_a_body_that_is_not_json() =>
        Assert.Contains("line 15", Assert.Single(Edited("22000,", ",").Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("<!-- fields: TargetedChargeRequestBody -->\n", "")]
    [InlineData("<!-- response: 200 shortened -->\n", "")]
    [InlineData("<!-- errors -->", "<!-- error -->")]
    public void Reports_an_unmarked_block(string from, string to) => Assert.NotEmpty(Edited(from, to).Problems);

    [Fact]
    public void Reports_a_call_to_another_endpoint() =>
        Assert.Contains("/api/v1/status", Assert.Single(Edited("8090/api/v1/plans/targeted/preview", "8090/api/v1/status").Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData(" -H \"Content-Type: application/json\"", "", "Content-Type")]
    [InlineData("\"Authorization: Bearer $API_KEY\"", "'Authorization: Bearer $API_KEY'", "single quotes")]
    [InlineData("targeted/preview \\", "targeted/preview?a=1&b=2 \\", "&")]
    public void Reports_a_curl_the_shell_or_the_api_would_misread(string from, string to, string named) =>
        Assert.Contains(Edited(from, to).Problems, problem => problem.Contains(named, StringComparison.Ordinal));

    [Theory]
    [InlineData("```json", "```jsonc")]
    [InlineData("```bash", "```sh")]
    [InlineData("curl -X", "  curl -X")]
    [InlineData("curl -X", "time curl -X")]
    [InlineData("```bash", "  ```bash")]
    [InlineData("| Field | Meaning |", "  | Field | Meaning |")]
    public void Reports_a_block_nothing_would_check(string from, string to) => Assert.NotEmpty(Edited(from, to).Problems);

    [Fact]
    public void Reports_a_block_of_another_language_in_a_section() =>
        Assert.Contains("jsonc", Assert.Single(ApiPage.Parse($"{Section}\n\n```jsonc\n{{}}\n```").Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("""{"energyWh": 22000, "departBy": "2026-06-16T07:00:00+02:00"}""", null)]
    [InlineData("""{"energyWh": 22000, "departAt": "2026-06-16T07:00:00+02:00"}""", "departAt")]
    [InlineData("""{"departBy": "2026-06-16T07:00:00"}""", "departBy")]
    [InlineData("""{"editable": {"priceLimit": {"max": 1}}}""", "editable.priceLimit.max")]
    public async Task A_request_body_has_only_fields_the_api_reads(string body, string? named)
    {
        var problems = (await CheckAsync()).Request("POST", "/api/v1/charging/start/targeted", Parse(body));

        if (named is null)
        {
            Assert.Empty(problems);
        }
        else
        {
            Assert.Contains(named, Assert.Single(problems), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_body_sent_to_an_endpoint_without_one_is_wrong() =>
        Assert.Single((await CheckAsync()).Request("POST", "/api/v1/charging/stop", Parse("{}")));

    [Fact]
    public void A_path_with_an_id_belongs_to_its_template()
    {
        var page = ApiPage.Parse(
            """
            ### One session

            `GET /api/v1/sessions/{id}`

            ```bash
            curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/sessions/3f0c2a9e-6f0b-4c55-9d53-0c8f3a5b7e21
            ```
            """);

        Assert.Empty(page.Problems);
        Assert.Equal(200, page.Sections[0].Calls[0].ExpectedStatus);
    }

    [Fact]
    public async Task An_unknown_field_is_wrong_even_when_shortened()
    {
        var check = await CheckAsync();

        Assert.Contains("untilfull", Assert.Single(check.Response("GET", "/api/v1/charging/until-full", 200, Parse("""{"untilfull": true}"""), shortened: true)), StringComparison.Ordinal);
        Assert.Contains("slots[0].begin", Assert.Single(check.Response("GET", "/api/v1/grid-prices", 200, Parse("""{"slots": [{"begin": null}]}"""), shortened: true)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_field_is_wrong_unless_shortened()
    {
        var check = await CheckAsync();
        var example = Parse("""{"untilFull": true}""");

        Assert.Contains("session", Assert.Single(check.Response("GET", "/api/v1/charging/until-full", 200, example, shortened: false)), StringComparison.Ordinal);
        Assert.Empty(check.Response("GET", "/api/v1/charging/until-full", 200, example, shortened: true));
        Assert.Contains(
            check.Response("GET", "/api/v1/grid-prices", 200, Parse("""{"slots": [{"import": null}]}"""), shortened: false),
            problem => problem.Contains("slots[0].export", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"solarPowerWatts": "5300"}""", "solarPowerWatts")]
    [InlineData("""{"mode": "turbo"}""", "turbo")]
    [InlineData("""{"mode": null}""", "mode")]
    [InlineData("""{"timestamp": "2026-06-15"}""", "timestamp")]
    public async Task A_value_of_the_wrong_type_is_wrong(string example, string named) =>
        Assert.Contains(named, Assert.Single((await CheckAsync()).Response("GET", "/api/v1/status", 200, Parse(example), shortened: true)), StringComparison.Ordinal);

    [Fact]
    public async Task Null_is_accepted_only_where_the_schema_allows_it()
    {
        var check = await CheckAsync();

        Assert.Empty(check.Response("GET", "/api/v1/status", 200, Parse("""{"dayPlan": null, "surplusWatts": null}"""), shortened: true));
        Assert.Single(check.Response("GET", "/api/v1/status", 200, Parse("""{"solarPowerWatts": null}"""), shortened: true));
    }

    [Fact]
    public async Task Table_names_must_match_exactly()
    {
        var check = await CheckAsync();

        IReadOnlyList<string> Problems(ApiPageTableKind kind, string? schema, string path, params string[] names) =>
            check.Table(new ApiPageTable(kind, schema, names, 1), "GET", path);

        Assert.Empty(Problems(ApiPageTableKind.Fields, "UntilFullResponse", "/api/v1/status", "untilFull", "session"));
        Assert.Equal(2, Problems(ApiPageTableKind.Fields, "UntilFullResponse", "/api/v1/status", "untilFull", "sesion").Count);
        Assert.Equal(2, Problems(ApiPageTableKind.Values, "TariffRate", "/api/v1/tariff", "low", "medium").Count);
        Assert.Equal(2, Problems(ApiPageTableKind.Parameters, null, "/api/v1/grid-prices", "from", "until").Count);
        Assert.Single(Problems(ApiPageTableKind.Fields, "NoSuchSchema", "/api/v1/status", "a"));

        // The document need not declare every refusal, so a page may say more, never less.
        Assert.Single(Problems(ApiPageTableKind.Errors, null, "/api/v1/grid-prices", "400"));
        Assert.Empty(Problems(ApiPageTableKind.Errors, null, "/api/v1/grid-prices", "400", "409", "503"));
    }
}
