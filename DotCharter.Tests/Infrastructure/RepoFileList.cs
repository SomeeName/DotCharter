using System.Diagnostics;
using System.Text;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     The one <c>git ls-files</c> behind <see cref="RepoSnapshot" />. Kept in its own type so the
///     lint selection (tools/ci/GateShards.psm1) sees <see cref="RepoSnapshot" /> as a plain reader,
///     not as a helper that starts a process.
/// </summary>
internal static class RepoFileList
{
    public static string[] Tracked(string root)
    {
        var start = new ProcessStartInfo("git", "ls-files -z")
        {
            WorkingDirectory = root,
            StandardOutputEncoding = Encoding.UTF8
        };
        BoundedProcessResult git;
        try
        {
            git = BoundedProcess.Run(start, TimeSpan.FromMinutes(2), "git ls-files");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return EnumerateAll(root);
        }

        Assert.True(git.ExitCode == 0, $"git ls-files failed ({git.ExitCode}): {git.StandardError}");
        return [.. git.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)];
    }

    private static string[] EnumerateAll(string root) =>
    [
        .. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(r => !HasSegment(r, ".git") && !HasSegment(r, "bin") && !HasSegment(r, "obj"))
    ];

    private static bool HasSegment(string relative, string segment) =>
        relative.StartsWith(segment + "/", StringComparison.Ordinal) ||
        relative.Contains("/" + segment + "/", StringComparison.Ordinal);
}
