using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// The OpenAPI document published with the manual, which <c>docs/HTTP_API.md</c> links to. It is the
/// generated one, so a change to the API that isn't published with it fails here.
///
/// <para>Regenerate with
/// <c>GLEANVOLT_UPDATE_OPENAPI_CONTRACT=1 dotnet test tests/Gleanvolt.Api.Tests</c>.</para>
/// </summary>
public sealed class PublishedOpenApiTests : IAsyncDisposable
{
    private const string Server = "http://gleanvolt.local:8090/";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ApiTestHost _host = new();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private static string PublishedPath => RepositoryFiles.PathTo("docs/manual/public/openapi.json");

    [Fact]
    public async Task The_published_document_is_the_generated_one()
    {
        var generated = await GenerateAsync();

        if (Environment.GetEnvironmentVariable("GLEANVOLT_UPDATE_OPENAPI_CONTRACT") == "1")
        {
            await File.WriteAllTextAsync(PublishedPath, generated);
        }

        Assert.Equal(generated, (await File.ReadAllTextAsync(PublishedPath)).ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task The_schemas_are_in_an_order_no_language_changes()
    {
        // The generator sorts them by the computer's language: Czech puts "ch" after "h".
        var names = JsonNode.Parse(await File.ReadAllTextAsync(PublishedPath))!["components"]!["schemas"]!.AsObject().Select(schema => schema.Key).ToList();

        Assert.Equal(names.Order(StringComparer.Ordinal), names);
    }

    [Fact]
    public async Task The_published_document_carries_nothing_of_the_test_host()
    {
        var text = await File.ReadAllTextAsync(PublishedPath);

        Assert.DoesNotContain("testhost", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("localhost", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Server, JsonNode.Parse(text)!["servers"]![0]!["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_introduction_matches_the_api()
    {
        var text = await File.ReadAllTextAsync(PublishedPath);
        var introduction = JsonNode.Parse(text)!["info"]!["description"]!.GetValue<string>();

        Assert.DoesNotContain("kilowatt-hours", introduction, StringComparison.Ordinal);
        Assert.DoesNotContain("SolaX", introduction, StringComparison.Ordinal);
        Assert.DoesNotContain("Two of these endpoints", introduction, StringComparison.Ordinal);
    }

    /// <summary>
    /// The document as an installation serves it. The test host leaves two marks on it: its own
    /// address, and its process name as the tag of an operation declared outside the API's group. The
    /// schemas are put in one order for every computer.
    /// </summary>
    private async Task<string> GenerateAsync()
    {
        var client = await _host.StartAsync();
        var document = JsonNode.Parse(await client.GetStringAsync(GleanvoltApi.DocumentPath))!;

        document["servers"] = new JsonArray(new JsonObject { ["url"] = Server });
        document["tags"] = new JsonArray(new JsonObject { ["name"] = "Gleanvolt" });

        foreach (var (_, path) in document["paths"]!.AsObject())
        {
            foreach (var (_, operation) in path!.AsObject())
            {
                operation!["tags"] = new JsonArray("Gleanvolt");
            }
        }

        var components = document["components"]!.AsObject();
        components["schemas"] = new JsonObject(components["schemas"]!.AsObject()
            .OrderBy(schema => schema.Key, StringComparer.Ordinal)
            .Select(schema => KeyValuePair.Create(schema.Key, schema.Value?.DeepClone())));

        return document.ToJsonString(Indented).ReplaceLineEndings("\n") + "\n";
    }
}
