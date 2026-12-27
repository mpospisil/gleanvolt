namespace Gleanvolt.Api.Tests;

/// <summary>Files of the checkout the tests run from: the documentation they check, and the snapshots they write back.</summary>
internal static class RepositoryFiles
{
    /// <summary>The absolute path of a file named relative to the repository's root.</summary>
    internal static string PathTo(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Gleanvolt.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(
            directory?.FullName ?? throw new InvalidOperationException("Gleanvolt.slnx was not found above the test's folder."),
            relative);
    }
}
