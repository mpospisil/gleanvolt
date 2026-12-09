using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// Edits the installation's configuration from the web UI (issue #204) without touching the running
/// process: a save writes the configuration the <i>next</i> start will read, and a restart applies it.
///
/// <para><b>Saved is not applied.</b> The running <see cref="PvSystemInfo"/> stays exactly as they started. Everything here is about the file the next start reads,
/// and <see cref="PvSystemSettings.Pending"/> is the difference between the two.</para>
///
/// <para><b>Only a configuration that would start is saved.</b> A save runs the merged result through
/// the same resolver startup uses, and a refusal writes nothing: a file that stopped the controller
/// from starting could only be removed from a shell.</para>
///
/// <para>Implemented in <c>Gleanvolt.Hosting</c>, which owns the configuration; the web UI only asks.</para>
/// </summary>
public interface IPvSystemEditor
{
    /// <summary>Every editable key as the next start would see it, read afresh from the overrides file.</summary>
    PvSystemSettings Read();

    /// <summary>The currency codes <c>Tariff:Currency</c> may name, in the order a drop-down shows them.</summary>
    IReadOnlyList<string> Currencies { get; }

    /// <summary>
    /// The zone names <c>Controller:TimeZone</c> is suggested from, with their standard offsets, in the order a list
    /// shows them. A name not listed may still be valid: the save is what checks it.
    /// </summary>
    IReadOnlyList<TimeZoneChoice> TimeZones { get; }

    /// <summary>
    /// The currency <paramref name="timeZone"/> suggests, which is what an unset <c>Tariff:Currency</c> runs as: blank
    /// means the host's own zone, and a zone that does not resolve suggests EUR. Never throws.
    /// </summary>
    string SuggestCurrency(string? timeZone);

    /// <summary>
    /// Stores <paramref name="values"/> (configuration key to value; an empty string clears a value)
    /// in the overrides file, merged with what is there already — if the merged configuration passes
    /// the startup resolver. A value equal to what the key would be without the file is not stored,
    /// so the file only ever holds real differences.
    /// </summary>
    SettingsSaveResult Save(IReadOnlyDictionary<string, string> values);

    /// <summary>
    /// Removes <paramref name="key"/> from the overrides file, so it comes from the environment or
    /// <c>appsettings.json</c> again. Checked by the resolver like a save; removing the last key
    /// deletes the file.
    /// </summary>
    SettingsSaveResult Revert(string key);
}
