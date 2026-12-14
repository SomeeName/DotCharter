namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     A test file that lists a folder tree on its own (<c>Directory.EnumerateFiles</c> or <c>Directory.GetFiles</c>
///     with a recursive search) while it resolves the repo root should go through <see cref="RepoSnapshot" />
///     instead (#1701): lint classes run in parallel and every private walk repeats the same disk work. The files
///     below still walk themselves on purpose (they write into the tree they read, use a temp or corpus folder,
///     or deliberately see untracked files). The list may only SHRINK: converting a file means removing its line.
/// </summary>
public sealed class RepoSnapshotAdoptionRatchetTests
{
    private static readonly string[] StillWalking =
    [
        // Walks the stem-store folder it just wrote into (a temp store), not the repo.
        "Ai/AudioEval/AudioEvalTests.cs",
        // Reads the local song corpus folder (outside the repo) and a temp stem store.
        "Ai/Sections/SectionProposalEvalTests.cs",
        // Exports into a temp folder and lists what the export wrote.
        "Infrastructure/PublicSnapshotExportTests.cs",
        // Lists a per-test temp folder to check that no stray file is left behind.
        "Services/Infrastructure/AtomicFileTests.cs",
        // Walks golden-image folders that tests pass in (temp copies and the untracked golden output).
        "UI/Goldens/ScreenGoldens.cs",
    ];

    private static readonly string[] Walks = ["Directory." + "EnumerateFiles(", "Directory." + "GetFiles("];

    private static readonly string[] Recursive = ["All" + "Directories", "Recurse" + "Subdirectories"];

    [Fact]
    public void NoNewFileWalksTheTreeItself()
    {
        var offenders = Candidates().Where(f => !StillWalking.Contains(f, StringComparer.Ordinal)).ToList();

        Assert.True(
            offenders.Count == 0,
            "These test files walk a folder tree themselves; use RepoSnapshot.EnumerateFiles / RepoSnapshot.ReadAllText "
            + $"(or add the file to {nameof(StillWalking)} with a reason):{Environment.NewLine}{string.Join(Environment.NewLine, offenders)}");
    }

    [Fact]
    public void TheListOnlyShrinks()
    {
        var current = Candidates().ToHashSet(StringComparer.Ordinal);
        var converted = StillWalking.Where(f => !current.Contains(f)).ToList();

        Assert.True(
            converted.Count == 0,
            $"These files no longer walk the tree themselves: remove them from {nameof(StillWalking)}:{Environment.NewLine}{string.Join(Environment.NewLine, converted)}");
    }

    private static IEnumerable<string> Candidates() =>
        RepoSnapshot.TrackedFiles
            .Where(f => f.StartsWith("DotCharter.Tests/", StringComparison.Ordinal) && f.EndsWith(".cs", StringComparison.Ordinal))
            .Select(f => f["DotCharter.Tests/".Length..])
            .Where(f => !IsSnapshotHelper(f))
            .Where(f => RepoSnapshot.Text("DotCharter.Tests/" + f) is { } text
                && Walks.Any(w => text.Contains(w, StringComparison.Ordinal))
                && Recursive.Any(r => text.Contains(r, StringComparison.Ordinal))
                && (text.Contains("TestPaths.RepoRoot", StringComparison.Ordinal) || text.Contains("FindRepoRoot(", StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal);

    private static bool IsSnapshotHelper(string relative) =>
        relative is "Infrastructure/RepoSnapshot.cs" or "Infrastructure/RepoFileList.cs" or "Infrastructure/UiSourceTree.cs"
            or "Infrastructure/RepoSnapshotAdoptionRatchetTests.cs";
}
