using System.Text.RegularExpressions;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     Every product type split across three or more partial files, with the exact
///     set of files that may declare it and a ceiling on the CLASS total — the
///     summed code bytes of those files (<see cref="CodeSize" />, #1795). A partial makes the FILE
///     small, not the CLASS (root <c>AGENTS.md</c>, "Split types"), and a new
///     partial is the easy way past <see cref="SourceFileSizeBudgetTests" />.
///     <para>
///         <b>The table may only tighten.</b> A file set may only SHRINK: a new
///         partial fails (extract a collaborator instead), and a partial that went
///         away fails until its entry is deleted. A ceiling may only go DOWN: when a
///         type shrinks by more than <see cref="MaxSlackBytes" />, lower its ceiling
///         in the same change; never raise one to turn the gate green. A type that
///         reaches three partials and is not listed fails too.
///     </para>
///     <para>
///         Each listed file opens with a one-line <c>//</c> header saying what it
///         holds (after the BOM, before any <c>using</c>), so <c>head -1</c> over
///         the set finds the sibling to open. <c>docs/agents/MAP.md</c>'s class-total
///         column is read off this table.
///     </para>
/// </summary>
public sealed partial class SplitTypePartialRatchetTests
{
    private const int MaxSlackBytes = 4 * 1024;

    private const int SplitThreshold = 3;

    private sealed record SplitType(string Type, string Folder, int CeilingBytes, string Reason, string[] Files,
        bool RequireHeader = true)
    {
        // JuceSharp C# lives in the submodule (#1687): scanned from JuceSharp/src, partials need no header.
        public string Project => Folder.StartsWith("JuceSharp/", StringComparison.Ordinal) ? "JuceSharp/src" : Folder.Split('/')[0];

        public IEnumerable<string> Paths => Files.Select(file => $"{Folder}/{file}");
    }

    // Ceilings are code bytes (CodeSize: no comments, blank lines or whitespace between tokens), re-measured
    // 2026-12-13 (#1795) and rounded up to a KiB.
    private static readonly SplitType[] Splits =
    [
        new("ChartRenderer", "DotCharter.UI/Controls", 31 * 1024,
            "the 2D timeline control; the right-click menu and the offscreen frame for MCP render_measures (#1390) read its private " +
                "snapshot context and layer stack, so they stay partials of it",
            ["ChartRenderer.cs", "ChartRenderer.ContextMenu.cs", "ChartRenderer.Offscreen.cs"]),
        new("MainWindow", "DotCharter.UI/Views", 25 * 1024,
            "one window's code-behind over one namescope; four former partials are already collaborators under Views/Shell/",
            ["MainWindow.axaml.cs", "MainWindow.Docking.cs", "MainWindow.Input.cs", "MainWindow.WindowChrome.cs"]),
        new("ToneDesignViewModel", "DotCharter.UI/ViewModels/PlayMode", 18 * 1024,
            "this app's two blocks over the shared ToneDesignCoreViewModel; the section flow already lives in ToneSectionsViewModel",
            ["ToneDesignViewModel.cs", "ToneDesignViewModel.Match.cs", "ToneDesignViewModel.Sections.cs"]),
        new("RigDockUnit", "DotCharter.Tone.UI/ViewModels/PlayMode", 25 * 1024,
            "one dock unit's projections of the same PedalNodeViewModel, one partial per editor face",
            ["RigDockUnit.cs", "RigDockUnit.Cabinet.cs", "RigDockUnit.CaptureSearch.cs", "RigDockUnit.Details.cs",
                "RigDockUnit.Enclosure.cs", "RigDockUnit.Faces.cs", "RigDockUnit.Families.cs", "RigDockUnit.Mic.cs"]),
        new("RigSampler", "DotCharter.Services/Ai/Match", 25 * 1024,
            "one sampler in three parts (vocabulary, knob priors, algorithm), each header numbering the part",
            ["RigSampler.cs", "RigSampler.Knobs.cs", "RigSampler.Vocabulary.cs"]),
        new("JuceDspChainService", "DotCharter.Tone/Audio/Dsp", 12 * 1024,
            "metering and spillover share the chain's engine lifetime gate with the root",
            ["JuceDspChainService.cs", "JuceDspChainService.Metering.cs", "JuceDspChainService.Spillover.cs"]),
        new("JuceAudioEngine", "JuceSharp/src/JuceSharp", 52 * 1024,
            "one native engine handle and its lock order, shared by every partial (#1687); JuceSharp is a submodule, so the " +
                "partials carry no one-line header and the budget lives here",
            ["JuceAudioEngine.cs", "JuceAudioEngine.Async.cs", "JuceAudioEngine.ChartSource.cs",
                "JuceAudioEngine.ExternalInsert.cs", "JuceAudioEngine.Interface.cs", "JuceAudioEngine.Reamp.cs"],
            RequireHeader: false),
    ];

    [Fact]
    public void EachSplitTypeIsDeclaredInExactlyItsListedPartials()
    {
        var root = TestPaths.RepoRoot();
        var failures = new List<string>();

        foreach (var split in Splits)
        {
            var declaring = DeclaringFiles(root, split.Project, split.Type);
            var allowed = split.Paths.ToArray();
            var added = declaring.Except(allowed, StringComparer.Ordinal).ToArray();
            var gone = allowed.Except(declaring, StringComparer.Ordinal).ToArray();

            failures.AddRange(added.Select(file => $"{split.Type}: new partial {file} — extract a collaborator instead"));
            failures.AddRange(gone.Select(file => $"{split.Type}: {file} no longer declares it — delete its entry"));
        }

        Assert.True(failures.Count == 0,
            "A split type's partial set may only shrink:\n  " + string.Join("\n  ", failures));
    }

    [Fact]
    public void NoSplitTypeOutgrowsItsClassTotalCeiling()
    {
        var root = TestPaths.RepoRoot();
        var failures = Splits
            .Select(split => (split, total: ClassTotal(root, split)))
            .Where(x => x.total > x.split.CeilingBytes)
            .Select(x => $"{x.split.Type}: {x.total:N0} bytes, ceiling {x.split.CeilingBytes:N0}")
            .ToArray();

        Assert.True(failures.Length == 0,
            "These classes outgrew their ceiling (code bytes). Extract a collaborator with its own job and tests that "
            + "gets the data it needs, never its parent; never split the file and never raise the ceiling:\n  " + string.Join("\n  ", failures));
    }

    [Fact]
    public void EveryClassTotalCeilingIsTight()
    {
        var root = TestPaths.RepoRoot();
        var failures = Splits
            .Select(split => (split, total: ClassTotal(root, split)))
            .Where(x => x.split.CeilingBytes - x.total > MaxSlackBytes)
            .Select(x => $"{x.split.Type}: {x.total:N0} bytes against a ceiling of {x.split.CeilingBytes:N0}, lower the ceiling")
            .ToArray();

        Assert.True(failures.Length == 0,
            "A class-total ceiling may only go down. When a type shrinks, lower its ceiling "
            + "(and MAP.md's class-total column):\n  " + string.Join("\n  ", failures));
    }

    [Fact]
    public void EveryListedPartialOpensWithAOneLineHeader()
    {
        var root = TestPaths.RepoRoot();
        var failures = Splits
            .Where(split => split.RequireHeader)
            .SelectMany(split => split.Paths)
            .Where(path => File.Exists(Path.Combine(root, path)))
            .Where(path => !OpensWithHeader(Path.Combine(root, path)))
            .ToArray();

        Assert.True(failures.Length == 0,
            "These partials do not open with a one-line `//` header saying what they hold "
            + "(first line after the BOM, before any `using`):\n  " + string.Join("\n  ", failures));
    }

    [Fact]
    public void EveryTypeSplitAcrossThreeOrMoreFilesIsListed()
    {
        var root = TestPaths.RepoRoot();
        var listed = Splits.Select(split => (split.Project, split.Type)).ToHashSet();
        var unlisted = Directory.EnumerateDirectories(root, "DotCharter.*")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(project => project != "DotCharter.Tests")
            .SelectMany(project => PartialDeclarations(root, project)
                .GroupBy(d => d.Type, StringComparer.Ordinal)
                .Where(g => g.Count() >= SplitThreshold)
                .Select(g => (Project: project, Type: g.Key, Count: g.Count())))
            .Where(x => !listed.Contains((x.Project, x.Type)))
            .Select(x => $"{x.Project}: {x.Type} ({x.Count} files)")
            .ToArray();

        Assert.True(unlisted.Length == 0,
            $"These types are split across {SplitThreshold}+ partial files and are not in the table — "
            + "list them with a reason and a ceiling, or fold them into collaborators:\n  " + string.Join("\n  ", unlisted));
    }

    [Fact]
    public void TheTableIsWellFormed()
    {
        Assert.Equal(Splits.Length, Splits.Select(s => (s.Project, s.Type)).Distinct().Count());
        Assert.All(Splits, s => Assert.False(string.IsNullOrWhiteSpace(s.Reason), s.Type));
        Assert.All(Splits, s => Assert.True(s.Files.Length >= SplitThreshold, s.Type));
        Assert.All(Splits, s => Assert.Equal(s.Files.Length, s.Files.Distinct(StringComparer.Ordinal).Count()));
        Assert.All(Splits, s => Assert.All(s.Files, f => Assert.StartsWith(s.Type + ".", f, StringComparison.Ordinal)));
    }

    private static string[] DeclaringFiles(string root, string project, string type) =>
    [
        .. PartialDeclarations(root, project)
            .Where(d => d.Type == type)
            .Select(d => d.Path)
            .Order(StringComparer.Ordinal),
    ];

    private static readonly Dictionary<string, (string Type, string Path)[]> DeclarationCache = [];

    private static (string Type, string Path)[] PartialDeclarations(string root, string project)
    {
        lock (DeclarationCache)
        {
            if (DeclarationCache.TryGetValue(project, out var cached)) return cached;

            var found = RepoSnapshot.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
                .Where(relative => !relative.Contains("/bin/", StringComparison.Ordinal)
                    && !relative.Contains("/obj/", StringComparison.Ordinal))
                .SelectMany(relative => PartialDeclaration()
                    .Matches(SourceText.StripComments(RepoSnapshot.ReadAllText(Path.Combine(root, relative))))
                    .Select(m => m.Groups["type"].Value)
                    .Distinct(StringComparer.Ordinal)
                    .Select(type => (Type: type, Path: relative)))
                .ToArray();
            DeclarationCache[project] = found;
            return found;
        }
    }

    private static int ClassTotal(string root, SplitType split) =>
        split.Paths
            .Where(path => File.Exists(Path.Combine(root, path)))
            .Sum(CodeSize.FileBytes);

    private static bool OpensWithHeader(string file)
    {
        using var reader = new StreamReader(file, detectEncodingFromByteOrderMarks: true);
        var first = reader.ReadLine() ?? "";
        return first.StartsWith("// ", StringComparison.Ordinal) && first.Length > "// ".Length;
    }

    [GeneratedRegex(@"\bpartial\s+(?:class|record|struct)\s+(?<type>\w+)")]
    private static partial Regex PartialDeclaration();
}
