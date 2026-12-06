using System.Collections.Concurrent;
using System.Globalization;

namespace Gleanvolt.Hosting.Configuration;

/// <summary>
/// The site's currency (<c>Tariff:Currency</c>): which codes exist, which one a time zone suggests, and which one runs.
/// A currency only labels prices; nothing here converts one.
///
/// <para>The suggestion goes zone → country → currency. The country comes from tzdata's <c>zone.tab</c>, which keeps a
/// row per country even where zones are aliases (<c>Europe/Bratislava</c> is SK, though it is <c>Europe/Prague</c>'s
/// clock), and the currency from ICU's <see cref="RegionInfo"/>. Where there is no <c>zone.tab</c> (Windows), a small
/// table of European zones stands in. With no answer at all it is <see cref="Fallback"/>.</para>
/// </summary>
public static class SiteCurrency
{
    /// <summary>The currency when nothing says otherwise.</summary>
    public const string Fallback = "EUR";

    /// <summary>Where tzdata keeps the zone-to-country table on Linux.</summary>
    public const string DefaultZoneTab = "/usr/share/zoneinfo/zone.tab";

    // For a host without zone.tab: the zones a European site is most likely to name, to their country.
    private static readonly Dictionary<string, string> BuiltIn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Europe/Vienna"] = "AT", ["Europe/Brussels"] = "BE", ["Europe/Nicosia"] = "CY", ["Asia/Nicosia"] = "CY",
        ["Europe/Tallinn"] = "EE", ["Europe/Helsinki"] = "FI", ["Europe/Paris"] = "FR", ["Europe/Berlin"] = "DE",
        ["Europe/Athens"] = "GR", ["Europe/Dublin"] = "IE", ["Europe/Rome"] = "IT", ["Europe/Riga"] = "LV",
        ["Europe/Vilnius"] = "LT", ["Europe/Luxembourg"] = "LU", ["Europe/Malta"] = "MT", ["Europe/Amsterdam"] = "NL",
        ["Europe/Lisbon"] = "PT", ["Europe/Bratislava"] = "SK", ["Europe/Ljubljana"] = "SI", ["Europe/Madrid"] = "ES",
        ["Europe/Zagreb"] = "HR", ["Europe/Prague"] = "CZ", ["Europe/Warsaw"] = "PL", ["Europe/Budapest"] = "HU",
        ["Europe/Zurich"] = "CH", ["Europe/London"] = "GB", ["Europe/Copenhagen"] = "DK", ["Europe/Stockholm"] = "SE",
        ["Europe/Oslo"] = "NO", ["Europe/Bucharest"] = "RO", ["Europe/Sofia"] = "BG",
    };

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>?> ZoneTabs = new();

    /// <summary>Every currency code ICU knows a country for, upper case, in ordinal order.</summary>
    public static IReadOnlyList<string> Known { get; } =
    [
        .. CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => CurrencyOf(culture.Name))
            .OfType<string>()
            .Where(code => code.Length == 3 && code.All(char.IsAsciiLetterUpper))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Whether <paramref name="code"/>, trimmed and in any case, is in <see cref="Known"/>.</summary>
    public static bool IsKnown(string? code) =>
        code?.Trim().ToUpperInvariant() is { Length: > 0 } upper && Known.Contains(upper, StringComparer.Ordinal);

    /// <summary>The currency <paramref name="zone"/> suggests; <see cref="Fallback"/> when it suggests none.</summary>
    /// <param name="zone">The site's zone.</param>
    /// <param name="zoneTabPath">tzdata's zone-to-country table.</param>
    /// <param name="region">
    /// For a Windows zone id, the country to read it for (CLDR maps "Central Europe Standard Time" to Prague for CZ,
    /// to Budapest when no country is given); the host's own region when null.
    /// </param>
    public static string Suggest(TimeZoneInfo zone, string zoneTabPath = DefaultZoneTab, string? region = null)
    {
        var id = zone.Id;
        if (!id.Contains('/', StringComparison.Ordinal)
            && TimeZoneInfo.TryConvertWindowsIdToIanaId(id, region ?? HostRegion(), out var iana))
        {
            id = iana;
        }

        var country = ZoneTab(zoneTabPath) is { } table
            ? table.GetValueOrDefault(id)
            : BuiltIn.GetValueOrDefault(id);

        return country is not null && CurrencyOf(country) is { } currency ? currency : Fallback;
    }

    /// <summary>
    /// The currency the zone named <paramref name="timeZone"/> suggests, as typed: blank is the host's zone, and a name
    /// that does not resolve suggests <see cref="Fallback"/>. Never throws: it runs on every keystroke of the zone field.
    /// </summary>
    public static string SuggestFor(string? timeZone)
    {
        try
        {
            return Suggest(ZonedTimeProvider.Resolve(timeZone).LocalTimeZone);
        }
        // On Linux a name that is a directory of tzdata ("Europe/") is a SecurityException, not "not found".
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or System.Security.SecurityException
            or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Fallback;
        }
    }

    /// <summary>
    /// The currency that runs: <paramref name="configured"/> trimmed and upper-cased when it is set, otherwise what
    /// <paramref name="zone"/> suggests.
    /// </summary>
    public static string Resolve(string? configured, TimeZoneInfo zone) =>
        string.IsNullOrWhiteSpace(configured) ? Suggest(zone) : configured.Trim().ToUpperInvariant();

    private static string? HostRegion()
    {
        try
        {
            return RegionInfo.CurrentRegion.TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? CurrencyOf(string regionOrCulture)
    {
        try
        {
            return new RegionInfo(regionOrCulture).ISOCurrencySymbol.ToUpperInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // zone → country, read once per path; null when the file cannot be read.
    private static IReadOnlyDictionary<string, string>? ZoneTab(string path) =>
        ZoneTabs.GetOrAdd(path, static path =>
        {
            try
            {
                var table = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadLines(path))
                {
                    if (line.StartsWith('#'))
                    {
                        continue;
                    }

                    var columns = line.Split('\t');
                    if (columns.Length >= 3)
                    {
                        // zone1970.tab lists several countries in the first column; the first is the zone's own.
                        table.TryAdd(columns[2].Trim(), columns[0].Split(',')[0].Trim());
                    }
                }

                return table;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
}
