namespace DotCharter.Tests.Infrastructure;

public sealed class SourceFileSizeBudgetTests
{
    public const int DefaultBudgetBytes = 60 * 1024;

    private const int MaxSlackBytes = 8 * 1024;

    private sealed record Budget(string Path, int CeilingBytes, string Reason);

    // Every entry below was DECIDED in #297: kept, with the reason it is not split.
    // Split candidates go through a real collaborator (a type or a child view) and
    // leave the list; ChartSpacingEnforcer (LinkNextRepair) and SheetMusicView
    // (SheetMusicViewLayers, SheetHitIndex) left it that way.
    private static readonly Budget[] OverBudget =
    [
        new("DotCharter.Tone.UI/Views/PlayMode/AmpFxRigView.axaml", 136 * 1024,
            "kept: stage, gear bar, routing map and footer share ONE namescope, and 86 of its 106 x:Names are " +
            "looked up by name from tests and the shell; a child view would move them out of reach. The gear " +
            "tile, the board lane, the styles and Tones mode are already their own files"),
        new("DotCharter.Rendering/Vulkan/VulkanRenderer.cs", 76 * 1024,
            "kept: Vulkan synchronization and lifetime code, untouched until the owner asks for it by name " +
            "(.claude/rules/tool-selection.md, Simplification limits)"),
        new("DotCharter.Tone/Audio/Dsp/Presets/DspTonePresetLibrary.cs", 129 * 1024,
            "kept: data, not logic. The built-in presets written through small C# builders and loudness-gated by " +
            "DspTonePresetLibraryTests; a resource file would need its own loader for no behaviour gain"),
        new("DotCharter.Services/Parsing/GuitarPro/GpLegacyImporter.cs", 72 * 1024,
            "kept: one sequential GP3-5 reader. Every Read* method advances the same GpLegacyBinaryReader in " +
            "file order, so any split cuts the format in half"),
        new("DotCharter.Services/Export/Sheet/AlphaTexExporter.cs", 68 * 1024,
            "kept: one alphaTex writer under the export-boundary rules; its span and beat maps are what " +
            "SheetMusicView hit-tests through, pinned by the AlphaTex* export tests"),
        new("DotCharter.Services/Export/Sng/SngFromDomainMapper.cs", 68 * 1024,
            "kept: the SNG the game reads, under the export-boundary rules; it maps every chart entity to " +
            "the chord-template indices RsChordTemplateExport assigns, so it stays one reviewable unit"),
        new("DotCharter.UI/Controls/ChartRenderer.cs", 72 * 1024,
            "kept: the composed-Vulkan timeline's frame content, input and hit-testing; rendering code, split " +
            "only when the owner asks for it by name (.claude/rules/tool-selection.md)"),

        // Types split over partial files, measured whole (#1754): one entry per type, keyed by its root file and
        // pinned at the 2026-12-13 size. SplitTypePartialRatchetTests holds the reasons the partials are kept.
        new("DotCharter.Services/Editing/FretAnchors/FretAnchorGenerationService.cs", 70 * 1024,
            "whole type over its partial files, pinned at today's size; shrink it by extracting collaborators (#1754)"),
        new("DotCharter.Tone.UI/ViewModels/PlayMode/PedalboardViewModel.cs", 62 * 1024,
            "whole type over its partial files, pinned at today's size; shrink it by extracting collaborators (#1754)"),
        new("DotCharter.Tone/Audio/JuceAudioPlaybackService.cs", 75 * 1024,
            "one file since its partials became collaborators (#1755), pinned at today's size; shrink it by extracting collaborators (#1754)"),
        new("DotCharter.UI/Views/MainWindow.axaml.cs", 71 * 1024,
            "whole type over its partial files, pinned at today's size; shrink it by extracting collaborators (#1754)"),
        new("JuceSharp/src/JuceSharp/Dsp/JuceDspChain.cs", 64 * 1024,
            "whole type over its partial files, pinned at today's size; shrink it by extracting collaborators (#1754)"),

        // JuceSharp C# (#1687): pinned at today's size, shrink-only. Budgeted from here because the
        // submodule cannot carry a parent-repo test.
        new("JuceSharp/src/JuceSharp/JuceAudioEngine.cs", 178 * 1024,
            "kept: the engine root, one native handle and one lock order; the split-type ratchet holds its partials"),
        new("JuceSharp/src/JuceSharp/Interop/NativeMethods.cs", 96 * 1024,
            "kept: the P/Invoke mirror of the C ABI, one declaration per export, generated-style and logic-free"),
    ];

    [Fact]
    public void NoProductSourceFileOutgrowsItsBudget()
    {
        var root = TestPaths.RepoRoot();
        var budgets = OverBudget.ToDictionary(b => b.Path, StringComparer.Ordinal);
        var failures = new List<string>();

        foreach (var (unit, (size, files)) in MeasureUnits(root))
        {
            var ceiling = budgets.TryGetValue(unit, out var budget)
                ? budget.CeilingBytes
                : DefaultBudgetBytes;

            if (size > ceiling)
            {
                failures.Add($"{Describe(unit, files)}: {size:N0} bytes, budget {ceiling:N0}");
            }
        }

        Assert.True(failures.Count == 0,
            "These files outgrew their size budget. A type split over partial files is measured whole, so a new " +
            "partial file does not help: extract a collaborator with its own responsibility and tests, not a " +
            "partial and not a higher ceiling:\n  " +
            string.Join("\n  ", failures));
    }

    [Fact]
    public void EveryOverBudgetEntryIsStillNeededAndTight()
    {
        var root = TestPaths.RepoRoot();
        var units = MeasureUnits(root);
        var failures = new List<string>();

        foreach (var budget in OverBudget)
        {
            if (!units.TryGetValue(budget.Path, out var unit))
            {
                failures.Add(File.Exists(Path.Combine(root, budget.Path))
                    ? $"{budget.Path}: part of the split type {PartialTypeIndex.UnitName(budget.Path)}, key the entry by that file"
                    : $"{budget.Path}: file no longer exists, delete the entry");
                continue;
            }

            var size = unit.Size;
            if (size <= DefaultBudgetBytes)
            {
                failures.Add($"{budget.Path}: {size:N0} bytes is inside the default budget, delete the entry");
            }
            else if (budget.CeilingBytes - size > MaxSlackBytes)
            {
                failures.Add($"{budget.Path}: {size:N0} bytes against a ceiling of {budget.CeilingBytes:N0}, lower the ceiling");
            }
        }

        Assert.True(failures.Count == 0,
            "The over-budget list may only shrink. When a listed file shrinks, lower or delete its entry:\n  " +
            string.Join("\n  ", failures));
    }

    /// <summary>
    ///     Each product file's size, except that every file of a type split over partial files counts toward ONE
    ///     unit named by <see cref="PartialTypeIndex.UnitName(string)" /> (#1754): moving code into a new partial
    ///     file never lowers the measured size.
    /// </summary>
    private static Dictionary<string, (int Size, int Files)> MeasureUnits(string root)
    {
        var units = new Dictionary<string, (int Size, int Files)>(StringComparer.Ordinal);
        foreach (var file in ProductSourceFiles(root))
        {
            var relative = Relative(root, file);
            var unit = relative.EndsWith(".cs", StringComparison.Ordinal) ? PartialTypeIndex.UnitName(relative) : relative;
            var (size, files) = units.GetValueOrDefault(unit);
            units[unit] = (size + NormalizedSize(file), files + 1);
        }

        return units;
    }

    private static string Describe(string unit, int files) =>
        files == 1 ? unit : $"{unit} (one type over {files} partial files)";

    [Fact]
    public void EveryOverBudgetEntryIsListedOnceWithAReason()
    {
        Assert.Equal(OverBudget.Length, OverBudget.Select(b => b.Path).Distinct(StringComparer.Ordinal).Count());
        Assert.All(OverBudget, b => Assert.False(string.IsNullOrWhiteSpace(b.Reason), b.Path));
        Assert.All(OverBudget, b => Assert.True(b.CeilingBytes > DefaultBudgetBytes, b.Path));
    }

    [Fact]
    public void TheScanSeesTheProductTree()
    {
        var root = TestPaths.RepoRoot();
        var files = ProductSourceFiles(root).Select(f => Relative(root, f)).ToHashSet(StringComparer.Ordinal);

        Assert.True(files.Count > 1000, $"only {files.Count} product source files found; the scan is broken");
        Assert.Contains("DotCharter.UI/Views/PlayMode/PlayModeView.axaml", files);
        Assert.Contains("DotCharter.Core/Domain/Guitar/Chord.cs", files);
        Assert.Contains("JuceSharp/src/JuceSharp/JuceAudioEngine.cs", files);
        Assert.Contains("JuceSharp/src/JuceSharp/Interop/NativeMethods.cs", files);
        Assert.DoesNotContain(files, f => f.StartsWith("DotCharter.Tests/", StringComparison.Ordinal));
        Assert.DoesNotContain(files, f => f.Contains("/obj/", StringComparison.Ordinal));
    }

    // Test files (#1705). Measured in lines, not bytes: they are long and mostly short lines.
    public const int TestFileLineBudget = 1500;

    private sealed record LineBudget(string Path, int CeilingLines, string Reason);

    // Pinned at today's size; the list may only shrink. Split a giant by topic into new
    // classes and lower or delete its entry.
    private static readonly LineBudget[] TestFilesOverBudget =
    [
        new("DotCharter.Tests/Perf/UiResolutionAuditUiPerfSmokeTests.cs", 2426,
            "pre-existing giant: one audit over every resolution; split by view group"),
        new("DotCharter.Tests/Perf/UiSweep.cs", 2180,
            "pre-existing giant: the headless sweep driver; split by view group"),
    ];

    [Fact]
    public void NoTestFileOutgrowsItsLineBudget()
    {
        var root = TestPaths.RepoRoot();
        var budgets = TestFilesOverBudget.ToDictionary(b => b.Path, StringComparer.Ordinal);
        var failures = new List<string>();

        foreach (var file in TestSourceFiles(root))
        {
            var relative = Relative(root, file);
            var lines = File.ReadLines(file).Count();
            var ceiling = budgets.TryGetValue(relative, out var budget) ? budget.CeilingLines : TestFileLineBudget;
            if (lines > ceiling)
            {
                failures.Add($"{relative}: {lines:N0} lines, budget {ceiling:N0}");
            }
        }

        Assert.True(failures.Count == 0,
            "These test files outgrew their line budget. Split them by topic into new test classes, not a higher ceiling:\n  " +
            string.Join("\n  ", failures));
    }

    [Fact]
    public void EveryOverBudgetTestFileEntryIsStillNeededAndTight()
    {
        var root = TestPaths.RepoRoot();
        var failures = new List<string>();

        foreach (var budget in TestFilesOverBudget)
        {
            var full = Path.Combine(root, budget.Path);
            if (!File.Exists(full))
            {
                failures.Add($"{budget.Path}: file no longer exists, delete the entry");
                continue;
            }

            var lines = File.ReadLines(full).Count();
            if (lines <= TestFileLineBudget)
            {
                failures.Add($"{budget.Path}: {lines:N0} lines is inside the default budget, delete the entry");
            }
            else if (lines < budget.CeilingLines)
            {
                failures.Add($"{budget.Path}: {lines:N0} lines against a ceiling of {budget.CeilingLines:N0}, lower the ceiling");
            }
        }

        Assert.Equal(TestFilesOverBudget.Length, TestFilesOverBudget.Select(b => b.Path).Distinct(StringComparer.Ordinal).Count());
        Assert.All(TestFilesOverBudget, b => Assert.False(string.IsNullOrWhiteSpace(b.Reason), b.Path));
        Assert.True(failures.Count == 0,
            "The test-file list may only shrink:\n  " + string.Join("\n  ", failures));
    }

    [Fact]
    public void TheTestScanSeesTheTestTree()
    {
        var root = TestPaths.RepoRoot();
        var files = TestSourceFiles(root).Select(f => Relative(root, f)).ToHashSet(StringComparer.Ordinal);

        Assert.True(files.Count > 500, $"only {files.Count} test files found; the scan is broken");
        Assert.Contains("DotCharter.Tests/Perf/UiSweep.cs", files);
        Assert.DoesNotContain(files, f => f.Contains("/obj/", StringComparison.Ordinal) || f.Contains("/bin/", StringComparison.Ordinal));
    }

    private static IEnumerable<string> TestSourceFiles(string root) =>
        RepoSnapshot.EnumerateFiles(Path.Combine(root, "DotCharter.Tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f =>
            {
                var relative = Relative(root, f);
                return !relative.Contains("/bin/", StringComparison.Ordinal) && !relative.Contains("/obj/", StringComparison.Ordinal);
            });

    private static IEnumerable<string> ProductSourceFiles(string root)
    {
        var juceSharpSources = Path.Combine(root, "JuceSharp", "src");
        var projects = Directory.EnumerateDirectories(root, "DotCharter.*").ToList();
        if (Directory.Exists(juceSharpSources))
        {
            projects.AddRange(Directory.EnumerateDirectories(juceSharpSources));
        }

        foreach (var project in projects)
        {
            if (Path.GetFileName(project) == "DotCharter.Tests")
            {
                continue;
            }

            foreach (var file in RepoSnapshot.EnumerateFiles(project, "*.*", SearchOption.AllDirectories))
            {
                if (!file.EndsWith(".cs", StringComparison.Ordinal) && !file.EndsWith(".axaml", StringComparison.Ordinal))
                {
                    continue;
                }

                var relative = Relative(root, file);
                if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
                {
                    continue;
                }

                yield return file;
            }
        }
    }

    private static int NormalizedSize(string file)
    {
        var bytes = File.ReadAllBytes(file);
        var carriageReturns = 0;
        foreach (var b in bytes)
        {
            if (b == (byte)'\r')
            {
                carriageReturns++;
            }
        }

        return bytes.Length - carriageReturns;
    }

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');
}
