using System.Globalization;
using System.Text.Json;

namespace Gleanvolt.Api.Tests;

/// <summary>
/// The page's examples and tables against the generated OpenAPI document. Every method returns the
/// problems it found, as sentences; none means the page is right.
/// </summary>
internal sealed class SchemaCheck(JsonElement openApi)
{
    private JsonElement Schemas => openApi.GetProperty("components").GetProperty("schemas");

    /// <summary>Every operation of the API, as its method in capitals and its path template.</summary>
    internal IReadOnlyList<(string Method, string Path, JsonElement Operation)> Operations =>
        [.. openApi.GetProperty("paths").EnumerateObject().SelectMany(path => path.Value.EnumerateObject()
            .Select(operation => (operation.Name.ToUpperInvariant(), path.Name, operation.Value)))];

    /// <summary>The names of the schemas that have fields, and of those that are a list of values.</summary>
    internal IReadOnlyList<string> Described =>
        [.. Schemas.EnumerateObject()
            .Where(schema => schema.Value.TryGetProperty("properties", out _) || schema.Value.TryGetProperty("enum", out _))
            .Select(schema => schema.Name)];

    /// <param name="path">The path called, or its template.</param>
    /// <param name="shortened">Whether the page says the example leaves fields out.</param>
    internal IReadOnlyList<string> Response(string method, string path, int status, JsonElement example, bool shortened)
    {
        if (Find(method, path) is not { } operation)
        {
            return [$"the API has no {method} {path}"];
        }

        if (!operation.GetProperty("responses").TryGetProperty(status.ToString(CultureInfo.InvariantCulture), out var response)
            || !response.TryGetProperty("content", out var content))
        {
            return [$"{method} {path} declares no {status} with a body"];
        }

        var problems = new List<string>();
        Compare(content.EnumerateObject().First().Value.GetProperty("schema"), example, string.Empty, shortened, problems);
        return problems;
    }

    /// <summary>An example body. Fields may be left out, but one the API doesn't read would be ignored without a word.</summary>
    internal IReadOnlyList<string> Request(string method, string path, JsonElement body)
    {
        if (Find(method, path) is not { } operation)
        {
            return [$"the API has no {method} {path}"];
        }

        if (!operation.TryGetProperty("requestBody", out var request))
        {
            return [$"{method} {path} takes no body"];
        }

        var problems = new List<string>();
        Compare(request.GetProperty("content").GetProperty("application/json").GetProperty("schema"), body, string.Empty, shortened: true, problems);
        return problems;
    }

    internal IReadOnlyList<string> Table(ApiPageTable table, string method, string path)
    {
        List<string> expected;

        switch (table.Kind)
        {
            case ApiPageTableKind.Fields or ApiPageTableKind.Values:
                if (!Schemas.TryGetProperty(table.Schema!, out var schema)
                    || !schema.TryGetProperty(table.Kind == ApiPageTableKind.Fields ? "properties" : "enum", out var members))
                {
                    return [$"the API has no {table.Schema} with {table.Kind.ToString().ToLowerInvariant()}"];
                }

                expected = table.Kind == ApiPageTableKind.Fields
                    ? [.. members.EnumerateObject().Select(member => member.Name)]
                    : [.. members.EnumerateArray().Where(member => member.ValueKind == JsonValueKind.String).Select(member => member.GetString()!)];
                break;

            default:
                if (Find(method, path) is not { } operation)
                {
                    return [$"the API has no {method} {path}"];
                }

                expected = table.Kind == ApiPageTableKind.Parameters ? Parameters(operation) : Refusals(operation);
                break;
        }

        // A page may name a refusal the document doesn't declare; everything else has to match both ways.
        var extra = table.Kind == ApiPageTableKind.Errors ? [] : table.Names.Except(expected);

        return
        [
            .. expected.Except(table.Names).Select(name => $"{table.Schema ?? path}: the table lacks {name}"),
            .. extra.Select(name => $"{table.Schema ?? path}: the table has {name}, which the API doesn't"),
            .. table.Names.GroupBy(name => name).Where(group => group.Count() > 1).Select(group => $"{table.Schema ?? path}: {group.Key} is listed twice"),
        ];
    }

    internal static List<string> Parameters(JsonElement operation) =>
        operation.TryGetProperty("parameters", out var parameters)
            ? [.. parameters.EnumerateArray().Select(parameter => parameter.GetProperty("name").GetString()!)]
            : [];

    internal static List<string> Refusals(JsonElement operation) =>
        [.. operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).Where(status => status[0] != '2')];

    private JsonElement? Find(string method, string path)
    {
        // A literal path before a template that would also match it.
        var found = Operations
            .Where(operation => operation.Method == method && ApiPage.Matches(operation.Path, path))
            .OrderBy(operation => operation.Path.Contains('{', StringComparison.Ordinal))
            .ToList();
        return found.Count > 0 ? found[0].Operation : null;
    }

    private void Compare(JsonElement schema, JsonElement value, string at, bool shortened, List<string> problems)
    {
        if (schema.TryGetProperty("$ref", out var reference))
        {
            Compare(Schemas.GetProperty(reference.GetString()!.Split('/')[^1]), value, at, shortened, problems);
            return;
        }

        if (schema.TryGetProperty("oneOf", out var branches))
        {
            // The generator writes a nullable reference as one of null and the reference.
            if (value.ValueKind != JsonValueKind.Null || !branches.EnumerateArray().Any(branch => Types(branch).Contains("null")))
            {
                Compare(branches.EnumerateArray().First(branch => !Types(branch).SequenceEqual(["null"])), value, at, shortened, problems);
            }

            return;
        }

        if (schema.TryGetProperty("enum", out var values))
        {
            if (!values.EnumerateArray().Any(member => JsonElement.DeepEquals(member, value)))
            {
                problems.Add($"{Name(at)} is {value.GetRawText()}, which is not one of its values");
            }

            return;
        }

        var types = Types(schema);
        if (types.Count == 0)
        {
            return;
        }

        if (!Fits(types, schema, value))
        {
            problems.Add($"{Name(at)} is {Shown(value)}, but the API says {string.Join(" or ", types)}");
            return;
        }

        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                Compare(items, item, $"{at}[{index++}]", shortened, problems);
            }
        }

        if (value.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out var properties))
        {
            foreach (var member in value.EnumerateObject())
            {
                if (properties.TryGetProperty(member.Name, out var declared))
                {
                    Compare(declared, member.Value, Join(at, member.Name), shortened, problems);
                }
                else
                {
                    problems.Add($"{Join(at, member.Name)} is not a field the API has");
                }
            }

            if (!shortened)
            {
                problems.AddRange(properties.EnumerateObject()
                    .Where(declared => !value.TryGetProperty(declared.Name, out _))
                    .Select(declared => $"{Join(at, declared.Name)} is missing"));
            }
        }
    }

    private static List<string> Types(JsonElement schema)
    {
        if (!schema.TryGetProperty("type", out var type))
        {
            return [];
        }

        List<string> types = type.ValueKind == JsonValueKind.Array
            ? [.. type.EnumerateArray().Select(name => name.GetString()!)]
            : [type.GetString()!];

        // Numbers are declared as "number or string" because the API also reads quoted ones. It never
        // writes them, so an example that shows one is wrong.
        if (types.Contains("number") || types.Contains("integer"))
        {
            types.Remove("string");
        }

        return types;
    }

    private static bool Fits(List<string> types, JsonElement schema, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => types.Contains("null"),
        JsonValueKind.True or JsonValueKind.False => types.Contains("boolean"),
        JsonValueKind.Number => types.Contains("number") || (types.Contains("integer") && value.TryGetInt64(out _)),
        JsonValueKind.Array => types.Contains("array"),
        JsonValueKind.Object => types.Contains("object"),
        _ => types.Contains("string") && FitsFormat(schema, value.GetString()!),
    };

    private static bool FitsFormat(JsonElement schema, string text) =>
        (schema.TryGetProperty("format", out var format) ? format.GetString() : null) switch
        {
            // With its offset: a time without one is the mistake the page warns about.
            "date-time" => DateTimeOffset.TryParseExact(
                text, ["yyyy-MM-ddTHH:mm:sszzz", "yyyy-MM-ddTHH:mm:ss.FFFFFFFzzz"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "date" => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "uuid" => Guid.TryParse(text, out _),
            _ => true,
        };

    private static string Join(string at, string name) => at.Length == 0 ? name : $"{at}.{name}";

    private static string Name(string at) => at.Length == 0 ? "the body" : at;

    private static string Shown(JsonElement value) =>
        value.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? $"an {value.ValueKind.ToString().ToLowerInvariant()}" : value.GetRawText();
}
