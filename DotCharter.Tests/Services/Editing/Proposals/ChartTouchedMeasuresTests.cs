using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The measures a held proposal touches are found by running it on a copy and comparing the copy with the chart as it
///     stands. A small fingering proposal touches the one measure it names and nothing else, the live chart stays as it was,
///     and a long change is cut to the first measures of its stretch.
/// </summary>
public sealed class ChartTouchedMeasuresTests
{
    private static readonly int[] PowerCBarre = [-1, 1, 3, 3, -1, -1];

    [Fact]
    public void A_fingering_proposal_touches_only_the_measure_it_names_and_the_live_chart_stays_as_it_was()
    {
        var f = new ChartProposalFixture();
        var proposal = Held(f, f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] });
        var snapshot = f.Snapshot();

        var pair = f.Host.BuildAfter(f.Project, proposal.Id);

        Assert.NotNull(pair);
        Assert.Equal(snapshot, f.Snapshot());
        Assert.NotSame(f.Project, pair.Before);
        Assert.NotSame(pair.Before, pair.After);
        var regions = ChartTouchedMeasures.Of(pair.Before, pair.After, 0, out var touched);
        var region = Assert.Single(regions);
        Assert.Equal(("Lead", 0, 0, 3, 3, false), (region.ArrangementName, region.ArrangementIndex, region.LevelIndex, region.FirstMeasure, region.LastMeasure, region.Truncated));
        Assert.Equal(1, touched);
        // The copy the picture shows differs from the chart only at that chord: the same measures elsewhere read the same.
        Assert.NotEqual(pair.Before.Arrangements[0].Levels[0].Chords.First(c => c.Position == ChartProposalFixture.At(8)).TemplateId,
            pair.After.Arrangements[0].Levels[0].Chords.First(c => c.Position == ChartProposalFixture.At(8)).TemplateId);
        Assert.Empty(ChartTouchedMeasures.Of(pair.Before, ChartProjectCloner.Clone(pair.Before, retainIdentities: true), 0, out _));
    }

    [Fact]
    public void A_proposal_that_is_not_held_or_not_there_has_no_copy()
    {
        var f = new ChartProposalFixture();
        var proposal = Held(f, f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] });
        Assert.Null(f.Host.BuildAfter(f.Project, "p99-none"));

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(proposal.Id, f.Project, f.History));

        Assert.Null(f.Host.BuildAfter(f.Project, proposal.Id));
    }

    [Fact]
    public void A_long_change_keeps_the_first_measures_of_its_stretch_and_counts_them_all()
    {
        var f = new ChartProposalFixture();
        var after = ChartProjectCloner.Clone(f.Project, retainIdentities: true);
        foreach (var note in after.Arrangements[0].Levels[0].Notes.Where(n => n.Position.BeatId < 8)) note.Fret += 1;
        foreach (var chord in after.Arrangements[0].Levels[0].Chords.Where(c => c.Position.BeatId is >= 8 and < 24)) chord.ChordNotes[0].Fret += 1;

        var regions = ChartTouchedMeasures.Of(f.Project, after, 0, out var touched);

        var region = Assert.Single(regions);
        Assert.Equal((1, ChartTouchedMeasures.MaxMeasuresPerRegion, true), (region.FirstMeasure, region.LastMeasure, region.Truncated));
        Assert.Equal(5, touched);
    }

    [Fact]
    public void Two_separate_changes_are_two_stretches_and_a_level_that_did_not_change_is_not_picked()
    {
        var f = new ChartProposalFixture();
        var easy = new ChartLevel();
        f.Arrangement.Levels.Insert(0, easy);
        var after = ChartProjectCloner.Clone(f.Project, retainIdentities: true);
        var hard = after.Arrangements[0].Levels[1];
        hard.Notes.First(n => n.Position.BeatId == 0).Fret += 1;
        hard.Notes.First(n => n.Position.BeatId == 21).Fret += 1;

        var regions = ChartTouchedMeasures.Of(f.Project, after, 0, out _);

        Assert.Equal([(1, 1), (6, 6)], regions.Select(r => (r.FirstMeasure, r.LastMeasure)));
        Assert.All(regions, r => Assert.Equal(1, r.LevelIndex));
    }

    private static ChartProposal Held(ChartProposalFixture f, ChartProposalRequest request)
    {
        var verdict = f.Host.Propose(f.Project, request);
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(r => $"{r.Code}: {r.Reason}")));
        return verdict.Proposal!;
    }
}
