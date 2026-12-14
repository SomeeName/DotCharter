using DotCharter.Tone.Infrastructure.Storage;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     #1433: <c>Invoke-Gate.ps1 -Lints</c> runs every test class that reads the repository's
///     files, and the merge train never retries one as a flake (#1432). Both come from
///     <c>tools/ci/GateShards.psm1</c> (<c>Get-LintClassSelection</c>, <c>Get-LintClassPatterns</c>),
///     which finds them with plain text matching. This class finds them again on its own, from a
///     Roslyn parse of the test sources and by what they DO, not by name: a test class whose code
///     calls <c>TestPaths.RepoRoot()</c> (or <c>FindRepoRoot</c>), or uses a helper type that does
///     (a top-level type of a file without tests, such as <c>GuideManifest</c>), and waits on
///     nothing. Each such class must be in the lint set, or left out of it only as a headless class
///     or a release-lane class. Not a lint: a class that waits (threads, events, a clock, a process;
///     itself or through a helper that does), and a repo-root call that names a fixture folder. Such
///     a class can time out under load, so the merge train must be free to retry it.
/// </summary>
public sealed class LintSetCoverageTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "dotcharter-lint-set-" + Guid.NewGuid().ToString("N"));

    private static readonly HashSet<string> WaitTypes = new(StringComparer.Ordinal)
    {
        "ManualResetEvent", "ManualResetEventSlim", "AutoResetEvent", "SemaphoreSlim", "CountdownEvent", "Barrier",
        "TaskCompletionSource", "Stopwatch", "ProcessStartInfo",
    };

    public LintSetCoverageTests() => Directory.CreateDirectory(_scratch);

    public void Dispose() => BestEffortDelete.Directory(_scratch);

    [Fact]
    public void EveryClassThatReadsRepoFiles_IsInTheLintSet_AndMatchesALintPattern()
    {
        var root = TestPaths.RepoRoot();
        var readers = SourceReadingClasses(root);
        Assert.True(readers.Count >= 300, $"the Roslyn scan found only {readers.Count} source-reading classes: it is broken, so this test would pass vacuously.");

        var output = HeadlessShardsModule.RunModule(_scratch, $$"""
            $s = Get-LintClassSelection '{{root.Replace("'", "''")}}'
            foreach ($c in $s.Classes) { "IN|$c" }
            foreach ($e in $s.Excluded) { "OUT|$($e.Class)|$($e.Reason)" }
            foreach ($p in (Get-LintClassPatterns '{{root.Replace("'", "''")}}')) { "PATTERN|$p" }
            """, "tools", "ci", "GateShards.psm1");
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split('|')).ToList();
        var inSet = lines.Where(l => l[0] == "IN").Select(l => l[1]).ToHashSet(StringComparer.Ordinal);
        var outOfSet = lines.Where(l => l[0] == "OUT").ToDictionary(l => l[1], l => l[2], StringComparer.Ordinal);
        var suffixes = lines.Where(l => l[0] == "PATTERN").Select(l => l[1].TrimStart('*')).ToList();
        var releaseLane = File.ReadAllText(Path.Combine(root, "tools", "ci", "release-lane.json"));

        var missing = readers.Where(c => !inSet.Contains(c) && !LegitimatelyLeftOut(c, outOfSet, releaseLane)).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, LintReport.Of(
            "These classes read repo files but Invoke-Gate.ps1 -Lints would not run them:",
            missing,
            "make tools/ci/GateShards.psm1 Get-LintClassSelection find them (a new repo-root helper, a new way to reach the root).",
            "docs/agents/workflow.md (lint sweep)"));

        var unmatched = readers.Select(BareName).Distinct(StringComparer.Ordinal)
            .Where(b => !suffixes.Any(s => b.EndsWith(s, StringComparison.Ordinal))).Order(StringComparer.Ordinal).ToList();
        Assert.True(unmatched.Count == 0, LintReport.Of(
            "These source-reading classes match no Get-LintClassPatterns pattern, so the merge train would retry them as flakes:",
            unmatched,
            "make tools/ci/GateShards.psm1 Get-LintClassPatterns list them."));
    }

    [Fact]
    public void TheScan_FindsDirectCallsAndHelperUses_NotCommentsOrStrings()
    {
        var helper = Parse("""
            namespace N;
            internal static class DocSource { public static string Read() => File.ReadAllText(TestPaths.RepoRoot()); }
            """);
        var tests = Parse("""
            namespace N;
            public sealed class ReadsDirectly { [Fact] public void A() => _ = TestPaths.RepoRoot(); }
            public sealed class ReadsViaHelper { [Fact] public void A() => _ = DocSource.Read(); }
            public sealed class Outer { public sealed class Inner { [Theory] public void A() => _ = FindRepoRoot("x"); } }
            // TestPaths.RepoRoot() in a comment
            public sealed class OnlyMentions { [Fact] public void A() => _ = "TestPaths.RepoRoot()"; }
            public sealed class ReadsAndWaits { [Fact] public void A() { _ = TestPaths.RepoRoot(); new ManualResetEventSlim().Wait(1); } }
            public sealed class ReadsFixture { [Fact] public void A() => _ = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests", "Fixtures", "a.mp3"); }
            public sealed class UsesRunner { [Fact] public void A() => _ = Decoder.Run(); }
            """);
        var runner = Parse("""
            namespace N;
            internal static class Decoder { public static int Run() => Process.Start(Path.Combine(TestPaths.RepoRoot(), "tools", "ffmpeg.exe"))!.Id; }
            """);

        var helpers = HelperTypes([helper, tests, runner], runners: false);
        var runners = HelperTypes([helper, tests, runner], runners: true);
        var readers = Readers([helper, tests, runner], helpers, runners);

        Assert.Equal(["DocSource"], helpers.Order(StringComparer.Ordinal));
        Assert.Equal(["Decoder"], runners.Order(StringComparer.Ordinal));
        Assert.Equal(["N.Outer+Inner", "N.ReadsDirectly", "N.ReadsViaHelper"], readers.Order(StringComparer.Ordinal));
    }

    /// <summary>
    ///     #1439 review: resolving a repo path is not reading source. ClosableProgressTests read one
    ///     .cs file and raced two threads, and the module put it in the lint set, so a load timeout
    ///     in it stopped the train's flake retry. A class that waits, a class that reaches only a
    ///     fixture folder, and a class that uses a fixture helper which runs a tool are NOT lints.
    /// </summary>
    [Fact]
    public void TheModule_LeavesOutClassesThatWaitOrOnlyReachFixtures()
    {
        var tests = Path.Combine(_scratch, "repo", "DotCharter.Tests");
        Directory.CreateDirectory(tests);
        File.WriteAllText(Path.Combine(tests, "DocSource.cs"), """
            namespace N;
            internal static class DocSource { public static string Read() => File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "docs", "a.md")); }
            """);
        File.WriteAllText(Path.Combine(tests, "AudioFixture.cs"), """
            namespace N;
            internal static class AudioFixture { public static int Decode() => Process.Start(Path.Combine(TestPaths.RepoRoot(), "tools", "ffmpeg.exe"))!.Id; }
            """);
        File.WriteAllText(Path.Combine(tests, "Tests.cs"), """
            namespace N;

            public sealed class ReadsDocTests
            {
                [Fact] public void A() => _ = DocSource.Read();
            }

            public sealed class DecodesFixtureTests
            {
                [Fact] public void A() => _ = AudioFixture.Decode();
            }

            public sealed class FixtureFolderTests
            {
                [Fact] public void A() => _ = File.ReadAllBytes(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests", "Fixtures", "a.mp3"));
            }

            public sealed class ProgressRaceTests
            {
                [Fact] public void A() { _ = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "src", "A.cs")); using var gate = new ManualResetEventSlim(); gate.Wait(100); }
            }
            """);

        var repo = Path.Combine(_scratch, "repo").Replace("'", "''");
        var output = HeadlessShardsModule.RunModule(_scratch, $$"""
            $s = Get-LintClassSelection '{{repo}}' @('none')
            $lint = @('N.DecodesFixtureTests', 'N.FixtureFolderTests', 'N.ProgressRaceTests', 'N.ReadsDocTests') | ForEach-Object { Test-LintClassName $_ '{{repo}}' }
            ($s.Classes -join ',') + '|' + ($lint -join ',')
            """, "tools", "ci", "GateShards.psm1");

        Assert.Equal("N.ReadsDocTests|False,False,False,True", output.Trim());
    }

    private static bool LegitimatelyLeftOut(string cls, Dictionary<string, string> outOfSet, string releaseLaneJson) =>
        outOfSet.TryGetValue(cls, out var reason) && reason switch
        {
            "headless" => cls.EndsWith("UiPerfSmokeTests", StringComparison.Ordinal),
            "release lane" => releaseLaneJson.Contains($"\"{cls}\"", StringComparison.Ordinal),
            _ => false,
        };

    private static string BareName(string cls) => cls[(cls.LastIndexOf('.') + 1)..].Split('+')[0];

    private static HashSet<string> SourceReadingClasses(string root)
    {
        var units = new List<CompilationUnitSyntax>();
        foreach (var file in RepoSnapshot.EnumerateFiles(Path.Combine(root, "DotCharter.Tests"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal)) continue;
            units.Add(Parse(RepoSnapshot.ReadAllText(file)));
        }

        return Readers(units, HelperTypes(units, runners: false), HelperTypes(units, runners: true));
    }

    private static CompilationUnitSyntax Parse(string source) => (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source).GetRoot();

    /// <summary>
    ///     Top-level types of files without a test whose own code reaches the repo root (not only a
    ///     fixture folder): source helpers that wait on nothing, or with <paramref name="runners" />
    ///     the ones that wait or start a process.
    /// </summary>
    private static HashSet<string> HelperTypes(IEnumerable<CompilationUnitSyntax> units, bool runners)
    {
        var testNames = units.SelectMany(u => u.DescendantNodes().OfType<ClassDeclarationSyntax>()).Where(IsTestClass).Select(c => c.Identifier.Text).ToHashSet(StringComparer.Ordinal);
        var helpers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var unit in units)
        {
            if (unit.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(IsTestMethod) || !CallsRepoRoot(unit) || Waits(unit) != runners) continue;
            var topLevel = unit.Members.SelectMany(m => m is BaseNamespaceDeclarationSyntax ns ? ns.Members : [m]).OfType<BaseTypeDeclarationSyntax>();
            foreach (var type in topLevel)
            {
                var name = type.Identifier.Text;
                if (name != "TestPaths" && !testNames.Contains(name)) helpers.Add(name);
            }
        }

        return helpers;
    }

    private static HashSet<string> Readers(IEnumerable<CompilationUnitSyntax> units, HashSet<string> helpers, HashSet<string> runners)
    {
        var readers = new HashSet<string>(StringComparer.Ordinal);
        var byName = new Dictionary<string, List<ClassDeclarationSyntax>>(StringComparer.Ordinal);
        foreach (var cls in units.SelectMany(u => u.DescendantNodes().OfType<ClassDeclarationSyntax>()))
        {
            var full = FullName(cls);
            if (!byName.TryGetValue(full, out var parts)) byName[full] = parts = [];
            parts.Add(cls);
        }

        foreach (var (full, parts) in byName)
        {
            if (!parts.Any(IsTestClass) || parts.Any(p => Waits(p) || Uses(p, runners))) continue;
            if (parts.Any(p => CallsRepoRoot(p) || Uses(p, helpers))) readers.Add(full);
        }

        return readers;
    }

    private static bool IsTestClass(ClassDeclarationSyntax cls) =>
        cls.Modifiers.Any(m => m.Text == "public") && !cls.Modifiers.Any(m => m.Text is "abstract" or "static")
        && cls.Members.OfType<MethodDeclarationSyntax>().Any(IsTestMethod);

    private static bool IsTestMethod(MethodDeclarationSyntax method) =>
        method.AttributeLists.SelectMany(l => l.Attributes).Any(a =>
        {
            var name = a.Name.ToString();
            name = name[(name.LastIndexOf('.') + 1)..];
            return name.EndsWith("Fact", StringComparison.Ordinal) || name.EndsWith("Theory", StringComparison.Ordinal)
                || name.EndsWith("FactAttribute", StringComparison.Ordinal) || name.EndsWith("TheoryAttribute", StringComparison.Ordinal);
        });

    private static bool Uses(SyntaxNode node, HashSet<string> types) =>
        node.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => types.Contains(i.Identifier.Text));

    /// <summary>A repo-root call, unless the statement it sits in names a fixture folder.</summary>
    private static bool CallsRepoRoot(SyntaxNode node) => node.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression switch
    {
        MemberAccessExpressionSyntax { Name.Identifier.Text: "RepoRoot" } m => m.Expression.ToString().EndsWith("TestPaths", StringComparison.Ordinal),
        IdentifierNameSyntax { Identifier.Text: "FindRepoRoot" } => true,
        MemberAccessExpressionSyntax { Name.Identifier.Text: "FindRepoRoot" } => true,
        _ => false,
    } && !NamesFixtureFolder(i));

    private static bool NamesFixtureFolder(SyntaxNode call)
    {
        var scope = call.AncestorsAndSelf().FirstOrDefault(a => a is StatementSyntax or MemberDeclarationSyntax) ?? call;
        return scope.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken))
            .Any(t => t.ValueText.Split('/', '\\').Any(segment => segment is "Fixtures" or "TestData"));
    }

    /// <summary>Waits on a thread, an event, a clock or a process.</summary>
    private static bool Waits(SyntaxNode node) => node.DescendantNodes().Any(n => n switch
    {
        SimpleNameSyntax name when WaitTypes.Contains(name.Identifier.Text) => true,
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } => (m.Expression.ToString(), m.Name.Identifier.Text) switch
        {
            (_, "Wait" or "WaitAsync") => true,
            ("Thread", "Sleep") or ("Process", "Start") => true,
            ("Task", "Delay" or "Run" or "WhenAll" or "WhenAny") => true,
            _ => false,
        },
        ObjectCreationExpressionSyntax { Type: IdentifierNameSyntax { Identifier.Text: "Thread" } } => true,
        _ => false,
    });

    private static string FullName(ClassDeclarationSyntax cls)
    {
        var name = cls.Identifier.Text;
        for (var parent = cls.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is TypeDeclarationSyntax outer) name = outer.Identifier.Text + "+" + name;
            else if (parent is BaseNamespaceDeclarationSyntax ns) name = ns.Name + "." + name;
        }

        return name;
    }
}
