using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gleanvolt.Api.Tests;

internal enum ApiPageTableKind
{
    Parameters,
    Fields,
    Values,
    Errors,
}

/// <summary>A table under a marker, and the names in its first column.</summary>
internal sealed record ApiPageTable(ApiPageTableKind Kind, string? Schema, IReadOnlyList<string> Names, int Line);

/// <summary>A <c>curl</c> example and the response shown under it, if any.</summary>
internal sealed record ApiPageCall(
    string Method,
    string PathAndQuery,
    string? Body,
    bool SendsKey,
    int ExpectedStatus,
    JsonElement? Response,
    bool Shortened,
    int Line)
{
    internal string Path => PathAndQuery.Split('?')[0];
}

/// <summary>One endpoint's part of the page.</summary>
internal sealed record ApiPageSection(
    string Heading,
    string Anchor,
    string Method,
    string PathTemplate,
    IReadOnlyList<ApiPageCall> Calls,
    IReadOnlyList<ApiPageTable> Tables,
    int Line);

/// <summary>
/// <c>docs/HTTP_API.md</c>, read for the parts that can be checked.
///
/// <para>An endpoint's section is a <c>###</c> heading whose first line is <c>`METHOD /api/v1/...`</c>.
/// Its tables and responses are marked by an HTML comment on the line above, which GitHub doesn't show:
/// <c>parameters</c>, <c>fields: Schema</c>, <c>values: Enum</c>, <c>errors</c>, <c>response: 200</c>, and
/// <c>response: 200 shortened</c> for one that leaves fields out. Inside a section an unmarked table or
/// JSON block, one that is indented, or a block of another language is a problem, because nothing would
/// check it.</para>
/// </summary>
internal sealed partial record ApiPage(
    IReadOnlyList<ApiPageSection> Sections,
    IReadOnlyList<ApiPageCall> Calls,
    IReadOnlyList<ApiPageTable> Tables,
    IReadOnlyList<string> Anchors,
    IReadOnlyList<string> InPageLinks,
    IReadOnlyList<string> Problems)
{
    private const string Address = "http://gleanvolt.local:8090";

    internal static ApiPage Parse(string markdown) => new Reader(markdown.ReplaceLineEndings("\n").Split('\n')).Read();

    /// <summary>Whether a concrete path is one a template describes: <c>/sessions/3f…</c> and <c>/sessions/{id}</c>.</summary>
    internal static bool Matches(string template, string path) =>
        Regex.IsMatch(
            path.TrimEnd('/'),
            "^" + Regex.Replace(Regex.Escape(template.TrimEnd('/')), @"\\\{[^}]+}", "[^/]+") + "$");

    [GeneratedRegex(@"^(#{1,6}) (.+?)\s*$")]
    private static partial Regex HeadingLine();

    [GeneratedRegex(@"^`(GET|PUT|POST|DELETE) (/api/v1[^`\s]*)`$")]
    private static partial Regex OperationLine();

    [GeneratedRegex(@"^<!-- (?:(?<kind>parameters|errors)|(?<kind>fields|values): (?<schema>\w+)|response: (?<status>\d{3})(?<short> shortened)?) -->$")]
    private static partial Regex MarkerLine();

    [GeneratedRegex(@"^\|\s*`([^`]+)`")]
    private static partial Regex FirstCell();

    [GeneratedRegex(@"^\s+(\||```)")]
    private static partial Regex IndentedBlock();

    [GeneratedRegex(@"(^|\s)curl\s")]
    private static partial Regex CurlWord();

    [GeneratedRegex(@"\]\(#([^)]+)\)")]
    private static partial Regex InPageLink();

    private sealed class Reader(string[] lines)
    {
        private readonly List<ApiPageSection> _sections = [];
        private readonly List<ApiPageCall> _calls = [];
        private readonly List<ApiPageTable> _tables = [];
        private readonly List<string> _anchors = [];
        private readonly List<string> _links = [];
        private readonly List<string> _problems = [];

        // Where the section being read began in the two lists above; null outside one.
        private (string Heading, string Anchor, string Method, string Path, int Line, int FirstCall, int FirstTable)? _open;
        private Match? _marker;

        internal ApiPage Read()
        {
            var at = 0;
            while (at < lines.Length)
            {
                at = ReadAt(at);
            }

            Close();
            return new ApiPage(_sections, _calls, _tables, _anchors, _links, _problems);
        }

        /// <summary>Reads the block that starts here and returns the line after it.</summary>
        private int ReadAt(int at)
        {
            var line = lines[at];
            var marker = _marker;
            _marker = null;

            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                return Fence(at, marker);
            }

            if (line.StartsWith('|'))
            {
                return Table(at, marker);
            }

            if (_open is not null && IndentedBlock().IsMatch(line))
            {
                Problem(at, "an indented table or code block isn't read; start it at the beginning of the line");
            }

            if (marker is not null)
            {
                Problem(at - 1, "a marker must be directly above its table or code block");
            }

            if (line.StartsWith("<!--", StringComparison.Ordinal))
            {
                _marker = MarkerLine().Match(line) is { Success: true } match ? match : null;
                if (_marker is null)
                {
                    Problem(at, $"unknown marker {line}");
                }
            }
            else if (HeadingLine().Match(line) is { Success: true } heading)
            {
                Heading(at, heading.Groups[1].Length, heading.Groups[2].Value);
            }

            Links(line);
            return at + 1;
        }

        private void Heading(int at, int level, string text)
        {
            var slug = Slug(text);
            var repeats = _anchors.Count(anchor => Regex.IsMatch(anchor, $@"^{Regex.Escape(slug)}(-\d+)?$"));
            var unique = _anchors.Contains(slug) ? $"{slug}-{repeats}" : slug;
            _anchors.Add(unique);

            if (level is not (2 or 3))
            {
                return;
            }

            Close();

            var next = lines.Skip(at + 1).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line)) ?? string.Empty;
            if (level == 3 && OperationLine().Match(next) is { Success: true } operation)
            {
                _open = (text, unique, operation.Groups[1].Value, operation.Groups[2].Value, at + 1, _calls.Count, _tables.Count);
            }
        }

        private void Close()
        {
            if (_open is { } open)
            {
                _sections.Add(new ApiPageSection(
                    open.Heading, open.Anchor, open.Method, open.Path, [.. _calls.Skip(open.FirstCall)], [.. _tables.Skip(open.FirstTable)], open.Line));
            }

            _open = null;
        }

        private int Table(int at, Match? marker)
        {
            var end = at;
            while (end < lines.Length && lines[end].StartsWith('|'))
            {
                Links(lines[end]);
                end++;
            }

            if (marker is null || !marker.Groups["kind"].Success)
            {
                if (_open is not null || marker is not null)
                {
                    Problem(at, "this table has no marker saying what it lists");
                }

                return end;
            }

            var names = new List<string>();
            for (var row = at + 2; row < end; row++)
            {
                if (FirstCell().Match(lines[row]) is { Success: true } cell)
                {
                    names.Add(cell.Groups[1].Value);
                }
                else
                {
                    Problem(row, "the first cell of a marked table must be a name in backticks");
                }
            }

            _tables.Add(new ApiPageTable(
                Enum.Parse<ApiPageTableKind>(marker.Groups["kind"].Value, ignoreCase: true),
                marker.Groups["schema"].Success ? marker.Groups["schema"].Value : null,
                names,
                at + 1));
            return end;
        }

        private int Fence(int at, Match? marker)
        {
            var language = lines[at][3..].Trim();
            var end = Array.IndexOf(lines, "```", at + 1);
            if (end < 0)
            {
                Problem(at, "this code block is never closed");
                return lines.Length;
            }

            if (language == "json" && marker?.Groups["status"].Success == true)
            {
                Response(at, string.Join('\n', lines[(at + 1)..end]), marker);
            }
            else if (marker is not null || (language == "json" && _open is not null))
            {
                Problem(at, "this block has no response marker, or its marker belongs to something else");
            }
            else if (language == "bash")
            {
                Commands(at + 1, end);
            }
            else if (_open is not null)
            {
                Problem(at, $"a section has only json and bash blocks, and this one is \"{language}\"");
            }

            return end + 1;
        }

        private void Response(int at, string json, Match marker)
        {
            if (_calls.Count == (_open?.FirstCall ?? 0) || _calls[^1].Response is not null)
            {
                Problem(at, "this response has no call of its own above it");
                return;
            }

            try
            {
                _calls[^1] = _calls[^1] with
                {
                    ExpectedStatus = int.Parse(marker.Groups["status"].Value, System.Globalization.CultureInfo.InvariantCulture),
                    Response = JsonDocument.Parse(json).RootElement,
                    Shortened = marker.Groups["short"].Success,
                };
            }
            catch (JsonException exception)
            {
                Problem(at, $"this response is not JSON: {exception.Message}");
            }
        }

        /// <summary>The <c>curl</c> commands of a block; anything else in it is not a call.</summary>
        private void Commands(int from, int to)
        {
            var start = from;
            while (start < to)
            {
                var first = start;
                var text = new StringBuilder();

                // A command goes on past a trailing backslash, and past a line that ends inside quotes.
                do
                {
                    text.Append(lines[start].TrimEnd('\\')).Append('\n');
                    start++;
                }
                while (start < to && (lines[start - 1].EndsWith('\\') || text.ToString().Count(c => c == '\'') % 2 == 1)
                    && !text.ToString().StartsWith('#'));

                if (text.ToString().StartsWith("curl ", StringComparison.Ordinal))
                {
                    Curl(first, Words(first, text.ToString()));
                }
                else if (!text.ToString().StartsWith('#') && CurlWord().IsMatch(text.ToString()))
                {
                    Problem(first, "a curl is only read at the start of a line");
                }
            }
        }

        private void Curl(int at, List<string> words)
        {
            string? method = null, body = null, url = null;
            var sendsKey = false;
            var sendsJson = false;

            for (var i = 1; i < words.Count; i++)
            {
                switch (words[i])
                {
                    case "-X":
                        method = words[++i];
                        break;
                    case "-H":
                        i++;
                        sendsKey |= words[i] == "Authorization: Bearer $API_KEY";
                        sendsJson |= words[i] == "Content-Type: application/json";
                        break;
                    case "-d":
                        body = words[++i];
                        break;
                    case var word when word.StartsWith("http", StringComparison.Ordinal):
                        url = word;
                        break;
                    default:
                        Problem(at, $"this curl uses {words[i]}, which the check doesn't read");
                        break;
                }
            }

            if (url is null || !url.StartsWith(Address, StringComparison.Ordinal))
            {
                Problem(at, $"this call doesn't go to {Address}");
                return;
            }

            if (body is not null)
            {
                if (!sendsJson)
                {
                    Problem(at, "a body needs -H \"Content-Type: application/json\"");
                }

                try
                {
                    JsonDocument.Parse(body);
                }
                catch (JsonException exception)
                {
                    Problem(at, $"this body is not JSON: {exception.Message}");
                }
            }

            var call = new ApiPageCall(method ?? "GET", url[Address.Length..], body, sendsKey, 200, null, false, at + 1);
            if (_open is { } open && (open.Method != call.Method || !Matches(open.Path, call.Path)))
            {
                Problem(at, $"{call.Method} {call.Path} is not this section's {open.Method} {open.Path}");
            }

            _calls.Add(call);
        }

        /// <summary>A command split as the shell splits it: on blanks, with either quote keeping a word together.</summary>
        private List<string> Words(int at, string command)
        {
            var words = new List<string>();
            var word = new StringBuilder();
            char? quote = null;

            foreach (var c in command)
            {
                if (quote is { } open)
                {
                    if (c == open)
                    {
                        quote = null;
                    }
                    else
                    {
                        if (open == '\'' && c == '$')
                        {
                            Problem(at, "the shell doesn't replace a variable in single quotes");
                        }

                        word.Append(c);
                    }
                }
                else if (c is '&' or ';' or '|')
                {
                    Problem(at, $"the shell ends the command at an unquoted {c}");
                }
                else if (c is '\'' or '"')
                {
                    quote = c;
                }
                else if (!char.IsWhiteSpace(c))
                {
                    word.Append(c);
                }
                else if (word.Length > 0)
                {
                    words.Add(word.ToString());
                    word.Clear();
                }
            }

            return words;
        }

        private void Links(string line) => _links.AddRange(InPageLink().Matches(line).Select(match => match.Groups[1].Value));

        private void Problem(int at, string what) => _problems.Add($"line {at + 1}: {what}");

        /// <summary>GitHub's anchor for a heading: lower case, letters, digits, hyphens and underscores, blanks as hyphens.</summary>
        private static string Slug(string heading) =>
            string.Concat(heading.ToLowerInvariant()
                .Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')
                .Select(c => c == ' ' ? '-' : c));
    }
}
