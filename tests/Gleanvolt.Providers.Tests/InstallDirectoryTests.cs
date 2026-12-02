using Gleanvolt.Plugins;

namespace Gleanvolt.Providers.Tests;

/// <summary>
/// #498: a single-file plugin started through WinGet's <c>Links\</c> shim must run from the directory it was installed
/// in, where its static-assets manifest, wwwroot and data are, not from the link's directory or the owner's current one.
/// </summary>
public sealed class InstallDirectoryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("gleanvolt-installdir-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ASingleFilePluginStartedThroughALinkRunsFromTheLinkTargetsDirectory()
    {
        var installed = Directory.CreateDirectory(Path.Combine(_root, "win-x64")).FullName;
        var exe = Path.Combine(installed, "Gleanvolt.Plugin.Solax");
        File.WriteAllText(exe, "");
        var links = Directory.CreateDirectory(Path.Combine(_root, "Links")).FullName;
        var link = Path.Combine(links, "gleanvolt-plugin-solax");
        File.CreateSymbolicLink(link, exe);

        Assert.Equal(installed, InstallDirectory.Resolve(entryAssemblyLocation: "", processPath: link, baseDirectory: links + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void ASingleFilePluginStartedDirectlyRunsFromItsOwnDirectory()
    {
        var exe = Path.Combine(_root, "Gleanvolt.Plugin.Solax");
        File.WriteAllText(exe, "");

        Assert.Equal(_root, InstallDirectory.Resolve(entryAssemblyLocation: "", processPath: exe, baseDirectory: _root + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void WithoutAProcessPathTheBaseDirectoryIsUsed()
    {
        Assert.Equal(_root, InstallDirectory.Resolve(entryAssemblyLocation: "", processPath: null, baseDirectory: _root + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void APluginThatIsNotSingleFileKeepsTheDefaults()
    {
        Assert.Null(InstallDirectory.Resolve(entryAssemblyLocation: Path.Combine(_root, "Gleanvolt.Plugin.Solax.dll"), processPath: "/usr/bin/dotnet", baseDirectory: _root));
    }
}
