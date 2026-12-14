namespace DotCharter.Tests.Infrastructure;

/// <summary>The merge train's native-required switch: a missing DLL fails, it does not skip.</summary>
public sealed class NativeRequirementTests
{
    [Theory]
    [InlineData(false, null, NativeRequirement.Outcome.Run)]
    [InlineData(false, "1", NativeRequirement.Outcome.Run)]
    [InlineData(true, null, NativeRequirement.Outcome.Skip)]
    [InlineData(true, "", NativeRequirement.Outcome.Skip)]
    [InlineData(true, "1", NativeRequirement.Outcome.Fail)]
    public void Decide_FollowsTheSwitch(bool unavailable, string? required, NativeRequirement.Outcome expected) =>
        Assert.Equal(expected, NativeRequirement.Decide(unavailable, required));

    [Fact]
    public void TheMergeTrainSetsTheSwitch()
    {
        var text = RepoSnapshot.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "tools", "agent", "Merge-Train.ps1"));
        Assert.Contains("$env:" + NativeRequirement.EnvironmentVariable + " = '1'", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NoTestSkipsOnACatalogueThatIsNotLoadable_ExceptThroughTheHelper()
    {
        var offenders = RepoSnapshot.EnumerateFiles(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => RepoSnapshot.ReadAllText(f).Contains("Assert.Skip" + "When(catalogue.Count == 0", StringComparison.Ordinal))
            .ToList();
        Assert.True(offenders.Count == 0, "use NativeRequirement.SkipWhenUnavailable: " + string.Join(", ", offenders));
    }
}
