namespace Gleanvolt.Plugins;

/// <summary>
/// The directory a single-file plugin was installed in (#498). WinGet's PortableCommandAlias starts it through
/// <c>Links\&lt;alias&gt;.exe</c>, a symbolic link, and on Windows both <see cref="AppContext.BaseDirectory"/> and
/// <see cref="Environment.ProcessPath"/> are then the link's own path. Unresolved, the plugin looked for its
/// static-assets manifest beside the link and failed to start, and kept its data wherever the owner happened to be.
/// Only <see cref="FileSystemInfo.ResolveLinkTarget(bool)"/> gives the real directory, as Gleanvolt.Worker's
/// Program.cs found for the same shim.
/// </summary>
internal static class InstallDirectory
{
    /// <summary>This process's install directory, or null when it is not a single-file app.</summary>
    internal static string? Current { get; } = Resolve(
#pragma warning disable IL3000 // Read only for emptiness, the single-file marker it always is; never used as a path.
        System.Reflection.Assembly.GetEntryAssembly()?.Location,
#pragma warning restore IL3000
        Environment.ProcessPath,
        AppContext.BaseDirectory);

    /// <summary>
    /// The directory of the executable <paramref name="processPath"/> points at, through any link, when the entry
    /// assembly has no location (a single-file app); null otherwise, so <c>dotnet run</c>, the image and the .deb keep
    /// their own content root.
    /// </summary>
    internal static string? Resolve(string? entryAssemblyLocation, string? processPath, string baseDirectory)
    {
        if (!string.IsNullOrEmpty(entryAssemblyLocation))
        {
            return null;
        }

        var exePath = processPath is { Length: > 0 }
            ? new FileInfo(processPath).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? processPath
            : baseDirectory;
        return Path.GetDirectoryName(exePath) ?? baseDirectory;
    }
}
