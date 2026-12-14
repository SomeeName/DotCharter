using System.Text.RegularExpressions;

namespace DotCharter.Tests.UI;

/// <summary>
///     #1097: the legacy button and toggle themes (<c>SegToggle</c>, <c>SubtleButton</c>,
///     <c>PrimaryButton</c>, <c>SecondaryButton</c>) are retired. Every button wears the Fire
///     family now (<c>docs/agents/ui/fire-design-system.md</c>), so none of them may be named
///     by markup or defined again. A view that needs an old size uses its Fire twin
///     (<c>FireButtonMigrationUiPerfSmokeTests.SizeTwins</c>).
/// </summary>
public sealed partial class LegacyButtonThemeRatchetTests
{
    private static readonly string[] Retired = ["SegToggle", "SubtleButton", "PrimaryButton", "SecondaryButton"];

    private static readonly string[] MarkupRoots =
        ["DotCharter.UI", "DotCharter.Tone.UI", "DotCharter.RigLab", "DotCharter.UI.Gallery"];

    private static readonly Lazy<Dictionary<string, List<string>>> Uses = new(Scan);

    [Fact]
    public void ARetiredThemeStaysGone()
    {
        var back = Retired
            .SelectMany(key => Uses.Value[key].Select(where => $"{key} at {where}")
                .Concat(DefinedIn(key).Select(where => $"{key} defined again in {where}")))
            .ToList();
        Assert.True(back.Count == 0, "A retired legacy theme came back:\n  " + string.Join("\n  ", back));
    }

    [Fact]
    public void TheScanSeesTheMarkup() =>
        Assert.True(MarkupFiles().Count() > 250, "the markup walk found too few .axaml files; the roots moved");

    private static Dictionary<string, List<string>> Scan()
    {
        var uses = Retired.ToDictionary(k => k, _ => new List<string>(), StringComparer.Ordinal);
        var root = TestPaths.RepoRoot();
        foreach (var file in MarkupFiles())
        {
            var text = Comment().Replace(RepoSnapshot.ReadAllText(file), "");
            foreach (Match m in Reference().Matches(text))
            {
                if (uses.TryGetValue(m.Groups["key"].Value, out var list))
                    list.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
            }
        }

        return uses;
    }

    private static IEnumerable<string> DefinedIn(string key) =>
        MarkupFiles()
            .Where(f => Comment().Replace(RepoSnapshot.ReadAllText(f), "").Contains($"x:Key=\"{key}\"", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(TestPaths.RepoRoot(), f).Replace('\\', '/'));

    private static IEnumerable<string> MarkupFiles()
    {
        var root = TestPaths.RepoRoot();
        return MarkupRoots
            .Select(r => Path.Combine(root, r))
            .Where(Directory.Exists)
            .SelectMany(d => RepoSnapshot.EnumerateFiles(d, "*.axaml", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"\{(?:Static|Dynamic)Resource\s+(?<key>[A-Za-z0-9_]+)\}")]
    private static partial Regex Reference();
}
