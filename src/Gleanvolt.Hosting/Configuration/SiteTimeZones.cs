using System.Globalization;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Hosting.Configuration;

/// <summary>
/// The zone names the time zone field suggests: the host's own zones, as IANA names.
///
/// <para>Linux lists IANA names already. Windows lists its own ids, about 140, and each converts to one IANA name
/// without a country ("Central Europe Standard Time" is Budapest's); converted for every country, it is also Prague,
/// Bratislava and the rest that share it. Legacy names (<c>Etc/GMT+1</c>, <c>EST5EDT</c>, <c>UTC</c>) are left out:
/// they still work typed, they only would crowd the list.</para>
/// </summary>
public static class SiteTimeZones
{
    private static readonly string[] LegacyAreas = ["Etc/", "SystemV/", "posix/", "right/"];

    private static readonly Lazy<string[]> Regions = new(() =>
    [
        .. CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => RegionOf(culture.Name))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal),
    ]);

    /// <summary>The host's zones, distinct, in ordinal order of their names.</summary>
    public static IReadOnlyList<TimeZoneChoice> Known { get; } = From(TimeZoneInfo.GetSystemTimeZones());

    /// <summary>The choices <paramref name="zones"/> give: IANA names only, without the legacy ones.</summary>
    internal static IReadOnlyList<TimeZoneChoice> From(IEnumerable<TimeZoneInfo> zones) =>
    [
        .. zones
            .SelectMany(zone => Names(zone.Id).Select(name => new TimeZoneChoice(name, zone.BaseUtcOffset)))
            .Where(choice => choice.Id.Contains('/', StringComparison.Ordinal)
                && !LegacyAreas.Any(area => choice.Id.StartsWith(area, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(choice => choice.Id, StringComparer.Ordinal)
            .OrderBy(choice => choice.Id, StringComparer.Ordinal),
    ];

    private static IEnumerable<string> Names(string id)
    {
        if (id.Contains('/', StringComparison.Ordinal))
        {
            yield return id;
            yield break;
        }

        // A Windows id, or a legacy name the filter drops anyway.
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var golden))
        {
            yield return golden;
        }

        foreach (var region in Regions.Value)
        {
            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, region, out var iana))
            {
                yield return iana;
            }
        }
    }

    private static string? RegionOf(string culture)
    {
        try
        {
            return new RegionInfo(culture).TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
