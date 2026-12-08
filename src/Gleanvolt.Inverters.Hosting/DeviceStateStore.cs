using Gleanvolt.Providers.Client;

namespace Gleanvolt.Inverters;

/// <summary>
/// What the driver must remember across restarts, a crash included: the battery's original discharge limit while it is
/// held, that export was switched off. One file per key in the plugin's data directory (<c>state-&lt;key&gt;</c>), so it
/// survives a container recreated on the same volume. A key is any text; it is made safe for a file name.
///
/// <para>A driver must not change the inverter on the strength of a value it could not keep: <see cref="Set"/> says
/// whether it was kept. On Windows the values are sealed for the user the plugin runs as (DPAPI), so one kept by the
/// plugin run by hand cannot be read by the same plugin run as a service: <see cref="Get"/> throws rather than read
/// that as nothing kept.</para>
/// </summary>
public sealed class DeviceStateStore(IProviderSecretStore files)
{
    /// <summary>The value, or null when none is kept.</summary>
    /// <exception cref="IOException">A value is kept but could not be read.</exception>
    public string? Get(string key)
    {
        var name = FileName(key);
        if (files.Read(name) is { } value)
        {
            return value;
        }

        return File.Exists(Path.Combine(files.Directory, name))
            ? throw new IOException($"A value is kept for '{key}' in {files.Directory}, but it could not be read.")
            : null;
    }

    /// <summary>Keeps the value, or forgets the key when it is null; false when that could not be done.</summary>
    public bool Set(string key, string? value) =>
        value is null ? files.Delete(FileName(key)) : files.Write(FileName(key), value);

    private static string FileName(string key) =>
        "state-" + string.Concat(key.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));
}
