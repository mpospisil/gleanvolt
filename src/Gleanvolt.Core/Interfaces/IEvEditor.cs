using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// Edits the car from the Car settings tab (issue #214), on the mechanism
/// <see cref="IPvSystemEditor"/> already built for the installation: a save writes the configuration
/// the <i>next</i> start will read, and a restart applies it.
///
/// <para><b>Saved is not applied.</b> The car is built at startup out of these very keys.</para>
///
/// <para><b>Only a configuration that would start is saved.</b> A save runs the merged result through
/// the same rules startup uses — <c>EvRules</c> against the charger's amp band, and
/// the car's own fields — and a refusal writes nothing. No key here is a secret since #477: a car plugin keeps the
/// account on its own page.</para>
///
/// <para>Implemented in <c>Gleanvolt.Hosting</c>, which owns the configuration; the web UI only asks.</para>
/// </summary>
public interface IEvEditor
{
    /// <summary>Every editable key as the next start would see it, read afresh from the overrides file.</summary>
    EvSettings Read();

    /// <summary>
    /// Stores <paramref name="values"/> (configuration key to value; an empty string clears a value) — if the merged configuration passes
    /// the same rules startup applies. A value equal to what the key would be without the file is not
    /// stored, so the file only ever holds real differences.
    /// </summary>
    SettingsSaveResult Save(IReadOnlyDictionary<string, string> values);

    /// <summary>
    /// Removes <paramref name="key"/> from the overrides file, so it comes from the environment or <c>appsettings.json</c> again. Checked like a save;
    /// removing the last key deletes the file.
    /// </summary>
    SettingsSaveResult Revert(string key);
}
