using System.Text.RegularExpressions;
using DotCharter.Services.Editing.HandShapes;

namespace DotCharter.Tests.Core;

/// <summary>
///     The fretting hand's numbers live in one place, <see cref="HandModel" /> (#1668). The FHP and fingering evals are
///     tuned against these values, so a change here has to be a deliberate retune: these tests pin each value, check
///     that the grip checks really read them, and fail when a product file declares its own copy again.
/// </summary>
public sealed class HandModelTests
{
    private const string TheModel = "DotCharter.Core/Fretboard/HandModel.cs";

    // The names the old private copies had (#1668): a new declaration under one of them is a second hand model.
    private static readonly Regex Copy = new(
        @"\bconst\s+int\s+(HandWidth|HandSpan|BaseAnchorWidth|MaxStretch|MaxFretSpan|WidestSpan|WidestGrip|WidestFittingGrip|HeldNoteStretch)\s*=",
        RegexOptions.Compiled);

    [Fact]
    public void TheValues_StayWhereTheEvalsWereTuned()
    {
        Assert.Equal(4, HandModel.HandWidth);
        Assert.Equal(6, HandModel.WidestGrip);
        Assert.Equal(5, HandModel.WidestFittingGrip);
        Assert.Equal(4, HandModel.HeldNoteStretch);
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(6, 4)]
    [InlineData(7, 5)]
    [InlineData(12, 5)]
    [InlineData(13, 6)]
    [InlineData(17, 6)]
    [InlineData(18, 7)]
    [InlineData(24, 7)]
    public void Reach_OpensWiderUpTheNeck(int baseFret, int reach) => Assert.Equal(reach, HandModel.Reach(baseFret));

    [Fact]
    public void TheGripCheck_AllowsTheWidestGripAndNoMore()
    {
        // High up the neck the frets are small, so only the fret count decides.
        Assert.False(GripPlayability.TooWide(20, 20 + HandModel.WidestGrip));
        Assert.True(GripPlayability.TooWide(20, 20 + HandModel.WidestGrip + 1));
    }

    [Fact]
    public void TheHandShapeFit_AllowsTheWidestFittingGripAndNoMore()
    {
        var grip = new Dictionary<int, int> { [0] = 3 };
        Assert.NotNull(HandShapeGripFit.Grow(grip, [(1, 3 + HandModel.WidestFittingGrip)]));
        Assert.Null(HandShapeGripFit.Grow(grip, [(1, 3 + HandModel.WidestFittingGrip + 1)]));
    }

    [Theory]
    [InlineData("private const int HandWidth = 4;")]
    [InlineData("    internal const int BaseAnchorWidth=4;")]
    [InlineData("public const int MaxFretSpan = 5;")]
    public void ThePattern_CatchesTheOldCopies(string copy) => Assert.Matches(Copy, copy);

    [Fact]
    public void NoProductFile_KeepsItsOwnHandWidth()
    {
        var offenders = new List<string>();
        var scanned = 0;
        foreach (var source in RepoSnapshot.ProductSources)
        {
            var relative = source.Replace('\\', '/');
            if (relative.StartsWith("DotCharter.Tests/", StringComparison.Ordinal) || relative == TheModel) continue;
            var raw = RepoSnapshot.Text(relative);
            if (raw is null) continue;
            scanned++;
            var text = SourceText.StripCommentsKeepingLines(raw);
            foreach (Match match in Copy.Matches(text))
                offenders.Add($"{relative}:{SourceText.LineAt(text, match.Index)}: '{match.Value}'");
        }

        Assert.True(scanned > 1000, $"only scanned {scanned} product files, so the search is broken");
        Assert.Matches(Copy, RepoSnapshot.Text(TheModel) ?? "");
        Assert.True(offenders.Count == 0, LintReport.Of(
            "A product file declares its own hand width or grip limit (#1668): the generator, the checks and the score " +
            "then judge the same passage by different hands.",
            offenders,
            $"read the value from HandModel ({TheModel}), adding a named member there if the reason is new.",
            "docs/agents/core/guitar-and-tuning.md (HandModel)"));
    }
}
