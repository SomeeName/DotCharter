using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>The per-phrase fingering summary, one phrase with a wide stretch among easy ones.</summary>
public sealed class ChartFingeringSummaryTests
{
    [Fact]
    public void TheWideStretchPhrase_ScoresHighest_WithItsFretRangeStretchAndNoShift()
    {
        var f = new ChartProposalFixture();
        PhraseAnchorFixtures.OneWidePhrase(f);

        var rows = ChartFingeringSummary.Read(f.Arrangement, 0, f.Project.Beats);

        Assert.Equal(["intro", "verse"], rows.Select(r => r.Name));
        var (intro, verse) = (rows[0], rows[1]);
        Assert.Equal((5, 6), (intro.LowFret, intro.HighFret));
        Assert.Equal((3, 10), (verse.LowFret, verse.HighFret));
        Assert.Equal(8, verse.WidestStretch);
        Assert.Equal(At(16), verse.WidestStretchAt);
        Assert.True(verse.OverStretch > 0);
        Assert.Equal(0, intro.OverStretch);
        Assert.True(verse.Score > intro.Score);
        Assert.Equal(1, verse.Shifts);
    }

    [Fact]
    public void HandShifts_AreCountedWithTheBiggestOne_AndTheBusiestMeasureIsNamed()
    {
        var f = new ChartProposalFixture();
        PhraseAnchorFixtures.OneWidePhrase(f);
        f.Level.Anchors.Add(new FretAnchor(At(2), 9, 4));
        f.Level.Anchors.Add(new FretAnchor(At(3), 7, 4));

        var intro = ChartFingeringSummary.Read(f.Arrangement, 0, f.Project.Beats)[0];

        Assert.Equal(2, intro.Shifts);
        Assert.Equal(4, intro.BiggestShift);
        Assert.Equal(At(2), intro.BiggestShiftAt);
        Assert.Equal(At(0), Assert.Single(intro.Busiest).At);
    }
}
