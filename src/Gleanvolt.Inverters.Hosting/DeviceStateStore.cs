using Gleanvolt.Providers.Client;

namespace Gleanvolt.Inverters;

/// <summary>
/// What the driver must remember across restarts, a crash included: the battery's original discharge limit while it is
/// held, that export was switched off. One file per key in the plugin's data directory (<c>state-&lt;key&gt;</c>), so it
/// survives a container recreated on the same volume. A key is any text; it is made safe for a file name.
/// </summary>
public sealed class DeviceStateStore(IProviderSecretStore files)
{
    /// <summary>The value, or null when none is kept.</summary>
    public string? Get(string key) => files.Read(FileName(key));

    /// <summary>Keeps the value, or forgets the key when it is null.</summary>
    public void Set(string key, string? value)
    {
        if (value is null)
        {
            files.Delete(FileName(key));
        }
        else
        {
            files.Write(FileName(key), value);
        }
    }

    private static string FileName(string key) =>
        "state-" + string.Concat(key.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));
}
