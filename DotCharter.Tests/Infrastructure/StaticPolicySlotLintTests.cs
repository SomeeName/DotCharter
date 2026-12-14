using System.Text.RegularExpressions;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     Settings reach Core and Services code by being passed in, not through a static slot the app fills at startup
///     (<c>static void Use(...)</c> or <c>Configure(...)</c>). A slot hides the dependency, lets a test leak its value into
///     the next one, and reads the fixed default wherever the app forgot to fill it (#1670). The slots that are left are
///     listed here and the list may only shrink. The chord-naming handover is gone: no code, product or test, may read
///     <c>NewChordNames.Policy</c> or call <c>NewChordNames.Use</c> again; take an <c>IChordNamingPolicy</c> instead.
/// </summary>
public sealed class StaticPolicySlotLintTests
{
    private static readonly Regex StaticSlot = new(@"\bstatic\s+void\s+(?:Use|Configure)\s*\(", RegexOptions.Singleline);

    private static readonly Regex Handover = new(@"\bNewChordNames\s*\.\s*(?:Policy\b|Use\s*\()");

    /// <summary>The static slots that remain; remove a line when its slot goes, never add one.</summary>
    private static readonly string[] KnownSlots =
    [
        "DotCharter.Services/Library/LibraryOrigin.cs",
        "DotCharter.Services/Plugins/IGameInstallReader.cs",
        "DotCharter.Services/Plugins/IPackageToneImporter.cs"
    ];

    private static readonly string[] SlotRoots = ["DotCharter.Core", "DotCharter.Services"];

    private static readonly string[] ProductRoots =
    [
        "DotCharter.Core", "DotCharter.Services", "DotCharter.UI", "DotCharter.Presentation", "DotCharter.Mcp", "DotCharter.Tone",
        "DotCharter.Analysis", "DotCharter.Tests"
    ];

    [Fact]
    public void CoreAndServices_AddNoStaticPolicySlot()
    {
        var sources = Sources(SlotRoots);
        Assert.True(sources.Count > 1000, $"only {sources.Count} sources were enumerated: the glob is broken.");

        var slots = sources
            .Where(f => StaticSlot.IsMatch(SourceText.StripCommentLines(RepoSnapshot.ReadAllText(f))))
            .Select(Relative)
            .ToList();

        var added = slots.Except(KnownSlots, StringComparer.Ordinal).ToList();
        Assert.True(added.Count == 0,
            "pass the setting in (constructor or parameter) instead of a static Use/Configure slot:" + Environment.NewLine +
            string.Join(Environment.NewLine, added));
        var gone = KnownSlots.Except(slots, StringComparer.Ordinal).ToList();
        Assert.True(gone.Count == 0, "these slots are gone; remove them from KnownSlots:" + Environment.NewLine + string.Join(Environment.NewLine, gone));
    }

    [Fact]
    public void NewChordNames_HandoverStaysGone()
    {
        var sources = Sources(ProductRoots).Where(f => !f.EndsWith(nameof(StaticPolicySlotLintTests) + ".cs", StringComparison.Ordinal));
        var uses = sources
            .Where(f => Handover.IsMatch(SourceText.StripCommentLines(RepoSnapshot.ReadAllText(f))))
            .Select(Relative)
            .ToList();
        Assert.True(uses.Count == 0,
            "NewChordNames.Policy / .Use( is gone: pass the IChordNamingPolicy in instead:" + Environment.NewLine +
            string.Join(Environment.NewLine, uses));
    }

    [Theory]
    [InlineData("var p = NewChordNames.Policy;")]
    [InlineData("NewChordNames.Use(policy);")]
    [InlineData("NewChordNames . Use (policy);")]
    public void TheLint_MatchesTheHandover(string code) => Assert.Matches(Handover, code);

    [Fact]
    public void TheLint_IgnoresThePolicyTakingHelpers()
    {
        Assert.DoesNotMatch(Handover, "NewChordNames.For(policy, arrangement, frets);");
        Assert.DoesNotMatch(Handover, "NewChordNames.NamingFor(policy, arrangement);");
    }

    [Theory]
    [InlineData("public static void Use(IChordNamingPolicy policy) => _policy = policy;")]
    [InlineData("internal static void Configure(\n    Func<string> text) => _text = text;")]
    public void TheLint_MatchesAStaticSlot(string code) => Assert.Matches(StaticSlot, code);

    [Fact]
    public void TheLint_IgnoresInstanceAndOtherNames()
    {
        Assert.DoesNotMatch(StaticSlot, "public void Use(IChordNamingPolicy policy) => _policy = policy;");
        Assert.DoesNotMatch(StaticSlot, "public static void UseDefaults(AppConfig config) { }");
    }

    private static string Relative(string path) => Path.GetRelativePath(TestPaths.RepoRoot(), path).Replace('\\', '/');

    private static List<string> Sources(string[] roots) =>
        roots
            .Select(r => Path.Combine(TestPaths.RepoRoot(), r))
            .Where(Directory.Exists)
            .SelectMany(r => RepoSnapshot.EnumerateFiles(r, "*.cs", SearchOption.AllDirectories))
            .Where(f => !Regex.IsMatch(f, @"[\/](obj|bin)[\/]"))
            .ToList();
}
