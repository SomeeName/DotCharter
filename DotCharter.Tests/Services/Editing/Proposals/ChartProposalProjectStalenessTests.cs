using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.Rocksmith;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1551 item 8: a held proposal with whole-project steps (tempo, show lights, song details, bookmarks) goes stale only
///     when an applied change touches a part of the project its steps declare. Two that do not overlap both stay
///     current; two that do overlap leave the second stale; a step kind with no declared footprint is stale after any
///     change.
/// </summary>
public sealed class ChartProposalProjectStalenessTests
{
    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            for (var beat = F.Project.Beats.Count; beat <= 200; beat++)
                F.Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
            F.Level.Notes.Add(new GuitarNote { Position = At(4 * 39), StringIndex = 2, Fret = 5 });
            foreach (var light in RsDefaultShowlights.For(F.Project.Beats)) F.Project.Showlights.Add(light);
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        public ChartProposal Hold(params ChartOperationStep[] steps)
        {
            var verdict = F.Host.Propose(F.Project,
                new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            return verdict.Proposal!;
        }

        public void Apply(ChartProposal proposal) => Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));

        public string? OutOfDate(ChartProposal proposal) => F.Host.OutOfDateReason(proposal.Id, F.Project);
    }

    // Measure 40 holds one note inside the fret-3 anchor, far from the start the tempo steps change.
    private static ShiftNotesStep NoteEditInMeasure40 =>
        new(new ChordStepSpan(new ChartArrangementTarget(0, "Lead"), null, At(4 * 39), At(4 * 40 - 1)), NoteShift.FretDown);

    private static double LightMs(Rig r, int index) => TimelineMath.CalculateTimeMs(r.F.Project.Showlights[index].Position, r.F.Project.Beats);

    private static SetSongMetadataStep Title(string title) => new(new SongMetadataChange(Title: title), 16000);

    [Fact]
    public void AShowLightProposal_StaysCurrent_AfterABookmarkProposalIsApplied()
    {
        var r = new Rig();
        var lights = r.Hold(new MoveShowlightStep(1, LightMs(r, 1) + 10));
        r.Apply(r.Hold(new SetBookmarkStep(1, 2000)));
        r.Apply(r.Hold(NoteEditInMeasure40));

        Assert.Null(r.OutOfDate(lights));
        r.Apply(lights);
    }

    [Fact]
    public void ATempoProposal_StaysCurrent_AfterTheSongDetailsChange()
    {
        var r = new Rig();
        var tempo = r.Hold(new SetMeasureTempoStep(2, 3, 90));
        r.Apply(r.Hold(Title("Another title")));

        Assert.Null(r.OutOfDate(tempo));
        r.Apply(tempo);
    }

    [Fact]
    public void TwoShowLightProposals_Overlap_SoTheSecondGoesStale()
    {
        var r = new Rig();
        var first = r.Hold(new MoveShowlightStep(1, LightMs(r, 1) + 10));
        var second = r.Hold(new MoveShowlightStep(2, LightMs(r, 2) + 10));
        r.Apply(first);

        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.OutOfDate(second));
        Assert.Equal(ChartProposalApplyResult.Stale, r.F.Host.Apply(second.Id, r.F.Project, r.History));
    }

    [Fact]
    public void ATempoProposal_GoesStale_AfterANoteEdit()
    {
        var r = new Rig();
        var tempo = r.Hold(new SetMeasureTempoStep(2, 3, 90));
        r.Apply(r.Hold(NoteEditInMeasure40));

        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.OutOfDate(tempo));
    }

    [Fact]
    public void AStepKindWithNoDeclaredFootprint_GoesStale_AfterAnyChange()
    {
        var unknown = new UnknownStep();
        Assert.Null(ChartProjectPartsFootprint.PartsOf(unknown));
        Assert.Null(ChartProjectPartsFootprint.Of(new ChartProject(), [new SetBookmarkStep(1, 0), unknown]));

        // A real kind left undeclared: the default start silence, stale after an unrelated bookmark.
        var r = new Rig();
        var silence = r.Hold(new SetDefaultStartSilenceStep(2, new FakeConfigurationService()));
        r.Apply(r.Hold(new SetBookmarkStep(1, 2000)));
        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.OutOfDate(silence));
    }

    private sealed record UnknownStep : ChartOperationStep
    {
        public override string Op => "unknown-step";
    }
}
