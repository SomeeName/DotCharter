using System.Text.RegularExpressions;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     One headless settle helper, <c>Perf/HeadlessSettle</c> (#1698). A test file that defines its own
///     <c>Settle(</c> or <c>SettleLayout(</c> method guesses a pass count of its own, and a fixed count is
///     the classic fail-first, pass-on-retry flake. New code calls <c>HeadlessSettle.Settle</c> or
///     <c>HeadlessSettle.Until</c>. No file is exempt: a new private settle helper fails the lint.
/// </summary>
public sealed class HeadlessSettleLintTests
{
    private static readonly string[] Unconverted = [];

    private static readonly Regex LocalSettle = new(
        @"^\s*((private|internal|public|static|async)\s+)*[\w<>?]+\s+(Settle|SettleLayout)\s*\(",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static IEnumerable<string> DefiningFiles()
    {
        var testRoot = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests");
        foreach (var file in RepoSnapshot.EnumerateFiles(testRoot, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(testRoot, file).Replace('\\', '/');
            if (relative.StartsWith("bin/", StringComparison.Ordinal) ||
                relative.StartsWith("obj/", StringComparison.Ordinal) ||
                relative is "Perf/HeadlessSettle.cs" or "Infrastructure/HeadlessSettleLintTests.cs")
            {
                continue;
            }

            if (LocalSettle.IsMatch(SourceText.StripComments(RepoSnapshot.ReadAllText(file)))) yield return relative;
        }
    }

    [Fact]
    public void NoNewLocalSettleMethods_outsideTheSharedHelper()
    {
        var offenders = DefiningFiles().Except(Unconverted, StringComparer.Ordinal).Order().ToArray();
        Assert.True(offenders.Length == 0,
            "These files define their own Settle/SettleLayout. Call HeadlessSettle.Settle(window) or " +
            "HeadlessSettle.Until(window, condition, what) from Perf/HeadlessSettle.cs instead:\n" +
            string.Join('\n', offenders));
    }

    [Fact]
    public void UnconvertedList_onlyShrinks()
    {
        var defining = DefiningFiles().ToHashSet(StringComparer.Ordinal);
        var stale = Unconverted.Where(f => !defining.Contains(f)).ToArray();
        Assert.True(stale.Length == 0,
            "These files no longer define a local Settle; delete them from HeadlessSettleLintTests.Unconverted:\n" +
            string.Join('\n', stale));
    }
}
