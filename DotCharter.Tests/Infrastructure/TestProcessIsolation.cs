using System.Runtime.CompilerServices;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     Keeps the whole test process away from the user's real
///     <c>%APPDATA%\DotCharter</c> and <c>%LOCALAPPDATA%\DotCharter</c>.
///     <c>TestEntryPoint</c> (the test project's own <c>Main</c>) calls <see cref="Apply" /> first thing, before
///     any test runs:
///     <list type="number">
///         <item>
///             it points <see cref="UserDataFolders.DataRootVariable" /> at a fresh
///             folder for this process, so config, logs and every cache resolve
///             there (and child processes inherit it);
///         </item>
///         <item>
///             it turns on <see cref="UserDataFolders.ForbidRealFoldersForTesting" />,
///             so anything that would still resolve a real folder throws and fails
///             its test instead of reading or writing the user's files.
///         </item>
///     </list>
///     A test that needs its own root still sets one on top
///     (<see cref="UserDataFolders.UseDataRootForTesting" />,
///     <see cref="WritablePaths.OverrideRootsForTesting" />).
/// </summary>
internal static class TestProcessIsolation
{
    /// <summary>The folder under the temp path that holds one data root per test process.</summary>
    public const string ParentFolderName = "dotcharter-test-roots";

    private static readonly TimeSpan StaleAfter = TimeSpan.FromDays(2);

    /// <summary>This process's data root, set by <see cref="Apply" />.</summary>
    public static string? DataRoot { get; private set; }

    /// <summary>
    ///     Isolates the process. Safe to call more than once; only the first call
    ///     acts. A module initializer, and also called by the other module
    ///     initializers and by <c>TestEntryPoint</c>, because the runtime
    ///     runs module initializers in no promised order and before Main.
    /// </summary>
    [ModuleInitializer]
    public static void Apply()
    {
        if (DataRoot != null) return;

        var parent = Path.Combine(Path.GetTempPath(), ParentFolderName);
        SweepStaleRoots(parent);
        var root = Path.Combine(parent, $"{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        // Always a fresh root, even when the caller already set one: two shards
        // or two worktrees must not share config files or logs.
        Environment.SetEnvironmentVariable(UserDataFolders.DataRootVariable, root);
        UserDataFolders.ForbidRealFoldersForTesting();
        DataRoot = root;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => BestEffortDelete.Directory(root);
    }

    // Roots of crashed or killed runs never get their exit handler; drop the old ones.
    private static void SweepStaleRoots(string parent)
    {
        if (!Directory.Exists(parent)) return;
        var cutoff = DateTime.UtcNow - StaleAfter;
        foreach (var dir in Directory.EnumerateDirectories(parent).Where(d => Directory.GetLastWriteTimeUtc(d) < cutoff))
            BestEffortDelete.Directory(dir);
    }
}
