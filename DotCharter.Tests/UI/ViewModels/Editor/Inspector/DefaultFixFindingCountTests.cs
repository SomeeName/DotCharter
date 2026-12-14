using DotCharter.Tests.Services.Editing.Validation;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.UI.ViewModels.Editor.Inspector;

/// <summary>
///     Guard for #1067: every default fix the Findings panel offers, applied alone to a fixture chart
///     (repeated identical chords over several levels, a chord held up to the next shape), must not
///     raise the total finding count, and no note or chord may leave the hand shape it sat in.
/// </summary>
public sealed class DefaultFixFindingCountTests
{
    public static TheoryData<string> Fixtures => ["RepeatedChords", "HeldChord"];

    private static ChartProject Build(string fixture) => fixture == "RepeatedChords"
        ? HandShapeGapFixTests.RepeatedChords()
        : HandShapeGapFixTests.HeldChord();

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryDefaultFix_NeverRaisesTheFindingCount_NorLeavesASoundOutsideItsShape(string fixture)
    {
        var issueCount = HandShapeGapFixTests.Validate(Build(fixture)).Count;
        var applied = 0;
        for (var i = 0; i < issueCount; i++)
        {
            // A fresh chart per fix: each is judged alone, against the chart it was offered on.
            var project = Build(fixture);
            var before = HandShapeGapFixTests.Validate(project);
            var covered = HandShapeGapFixTests.Covered(project);
            var issue = before[i];
            var arr = project.Arrangements[0];
            var fix = arr.Levels.Select(l => IssueFixViewModel.DefaultFix(FixedChordNamingPolicy.Default, issue, arr, l, project.Beats, project))
                .FirstOrDefault(f => f != null);
            if (fix == null) continue;

            fix.Execute();
            applied++;

            var after = HandShapeGapFixTests.Validate(project);
            Assert.True(after.Count <= before.Count,
                $"fixing {issue.Type} raised the findings from {before.Count} to {after.Count}");
            Assert.Subset(HandShapeGapFixTests.Covered(project), covered);
        }

        Assert.True(applied > 0, "no finding offered a default fix: the guard checked nothing");
    }
}
