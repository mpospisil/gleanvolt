using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// <c>docs/HTTP_API.md</c> against the API it describes: every example request is sent, every example
/// response and every table is compared with the generated document. A field added, renamed or removed
/// fails here until the page says so too.
///
/// <para>To see real responses while writing, run with <c>GLEANVOLT_API_SAMPLES=&lt;folder&gt;</c>: each
/// example's answer is written there. The page is about <see cref="DocsInstallation"/>.</para>
/// </summary>
public sealed class HttpApiPageTests
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly ApiPage Page = ApiPage.Parse(File.ReadAllText(RepositoryFiles.PathTo("docs/HTTP_API.md")));

    private static async Task<SchemaCheck> CheckAsync()
    {
        await using var host = new ApiTestHost();
        var client = await host.StartAsync();
        return new SchemaCheck(await (await client.GetAsync(GleanvoltApi.DocumentPath)).ReadAsync());
    }

    [Fact]
    public void The_page_has_reference_sections_and_can_be_read()
    {
        Assert.NotEmpty(Page.Sections);
        Assert.Empty(Page.Problems);
    }

    [Fact]
    public async Task Every_example_request_gets_the_status_the_page_shows()
    {
        var samples = Environment.GetEnvironmentVariable("GLEANVOLT_API_SAMPLES");
        var problems = new List<string>();

        foreach (var call in Page.Calls)
        {
            // A host each, so that no example depends on the ones above it.
            await using var host = DocsInstallation.Create();
            var client = await host.StartAsync();
            using var request = new HttpRequestMessage(new HttpMethod(call.Method), call.PathAndQuery);
            if (call.Body is not null)
            {
                request.Content = new StringContent(call.Body, Encoding.UTF8, "application/json");
            }

            var response = await (call.SendsKey ? client : host.Anonymous()).SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            var status = (int)response.StatusCode;

            if (samples is { Length: > 0 })
            {
                Directory.CreateDirectory(samples);
                await File.WriteAllTextAsync(
                    Path.Combine(samples, $"{call.Line.ToString("D4", CultureInfo.InvariantCulture)}-{call.Method}{call.Path.Replace('/', '_')}-{status}.json"),
                    body.Length > 0 ? JsonSerializer.Serialize(JsonDocument.Parse(body).RootElement, Indented) : string.Empty);
            }

            if (status != call.ExpectedStatus)
            {
                problems.Add($"line {call.Line}: {call.Method} {call.PathAndQuery} answers {status}, not {call.ExpectedStatus}: {body}");
            }
            else if (status >= 400 && call.Response is { } shown)
            {
                problems.AddRange(Refusal(shown, JsonDocument.Parse(body).RootElement).Select(problem => $"line {call.Line}: {problem}"));
            }
        }

        AssertNone(problems);
    }

    [Fact]
    public async Task Every_request_body_matches_the_schema()
    {
        var check = await CheckAsync();

        AssertNone(Page.Calls
            .Where(call => call.Body is not null)
            .SelectMany(call => check.Request(call.Method, call.Path, JsonDocument.Parse(call.Body!).RootElement)
                .Select(problem => $"line {call.Line}: {problem}")));
    }

    [Fact]
    public async Task Every_response_example_matches_the_schema()
    {
        var check = await CheckAsync();

        AssertNone(Page.Calls
            .Where(call => call.Response is not null && call.ExpectedStatus < 300)
            .SelectMany(call => check.Response(call.Method, call.Path, call.ExpectedStatus, call.Response!.Value, call.Shortened)
                .Select(problem => $"line {call.Line}: {problem}")));
    }

    [Fact]
    public async Task Every_table_matches_the_api()
    {
        var check = await CheckAsync();
        var inSections = Page.Sections.SelectMany(section => section.Tables.Select(table => (Table: table, section.Method, Path: section.PathTemplate))).ToList();
        var outside = Page.Tables.Except(inSections.Select(entry => entry.Table)).Select(table => (Table: table, Method: "GET", Path: "outside a section"));

        AssertNone(inSections.Concat(outside).SelectMany(entry =>
            check.Table(entry.Table, entry.Method, entry.Path).Select(problem => $"line {entry.Table.Line}: {problem}")));
    }

    [Fact]
    public void Every_link_inside_the_page_has_a_heading() =>
        AssertNone(Page.InPageLinks.Except(Page.Anchors).Select(link => $"#{link} leads nowhere"));

    [Fact]
    public async Task Every_operation_has_exactly_one_section()
    {
        var operations = (await CheckAsync()).Operations.Select(operation => $"{operation.Method} {operation.Path.TrimEnd('/')}").ToList();
        var sections = Page.Sections.Select(section => $"{section.Method} {section.PathTemplate.TrimEnd('/')}").ToList();

        AssertNone(
        [
            .. operations.Except(sections).Select(operation => $"{operation} has no section"),
            .. sections.Except(operations).Select(section => $"{section} is not in the API"),
            .. sections.GroupBy(section => section).Where(group => group.Count() > 1).Select(group => $"{group.Key} has {group.Count()} sections"),
        ]);
    }

    [Fact]
    public async Task Every_schema_is_described_once()
    {
        // The error body is explained in "Errors", for every endpoint at once.
        var expected = (await CheckAsync()).Described.Except(["ProblemDetails"]).ToList();
        var described = Page.Tables.Where(table => table.Schema is not null).Select(table => table.Schema!).ToList();

        AssertNone(
        [
            .. expected.Except(described).Select(schema => $"{schema} has no table"),
            .. described.GroupBy(schema => schema).Where(group => group.Count() > 1).Select(group => $"{group.Key} has {group.Count()} tables"),
        ]);
    }

    [Fact]
    public async Task Every_section_shows_a_request_and_its_response()
    {
        var check = await CheckAsync();
        var problems = new List<string>();

        foreach (var section in Page.Sections)
        {
            void Need(bool there, string what)
            {
                if (!there)
                {
                    problems.Add($"line {section.Line}: {section.Method} {section.PathTemplate} lacks {what}");
                }
            }

            Need(section.Calls.Any(call => call.ExpectedStatus < 300 && call.Response is not null), "a request with its response");

            if (check.Operations.FirstOrDefault(operation =>
                    operation.Method == section.Method && operation.Path.TrimEnd('/') == section.PathTemplate.TrimEnd('/')) is { Method: not null } found)
            {
                Need(SchemaCheck.Parameters(found.Operation).Count == 0 || section.Tables.Any(table => table.Kind == ApiPageTableKind.Parameters), "a table of its parameters");
                Need(SchemaCheck.Refusals(found.Operation).Count == 0 || section.Tables.Any(table => table.Kind == ApiPageTableKind.Errors), "a table of its errors");
            }
        }

        AssertNone(problems);
    }

    [Fact]
    public void The_endpoint_list_links_every_section() =>
        AssertNone(Page.Sections.Where(section => !Page.InPageLinks.Contains(section.Anchor)).Select(section => $"nothing links to {section.Heading}"));

    /// <summary>A refusal is shown word for word, because the words are what a reader searches for.</summary>
    private static IEnumerable<string> Refusal(JsonElement shown, JsonElement real)
    {
        var shownNames = shown.EnumerateObject().Select(member => member.Name).ToList();
        var realNames = real.EnumerateObject().Select(member => member.Name).ToList();

        foreach (var name in shownNames.Except(realNames).Concat(realNames.Except(shownNames)))
        {
            yield return $"{name} is only on one side of the refusal";
        }

        foreach (var name in (string[])["title", "detail"])
        {
            if (shown.Text(name) != real.Text(name))
            {
                yield return $"{name} is really \"{real.Text(name)}\"";
            }
        }
    }

    private static void AssertNone(IEnumerable<string> problems)
    {
        var found = problems.ToList();
        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
    }
}
