using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Structure;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     Copy structure with "fit to target". A lead structure with a noguitar span (beats 8-15) and a chorus on
///     beat 24 is copied onto a bass that plays inside the span (beats 8 and 10) and holds a note over beat 24 (22 to 26).
///     Copied as it is, that makes I28 and D17; fitted, it makes neither.
/// </summary>
public sealed class CopyStructureFitTests
{
    /// <summary>The lead's structure and the bass of the class remarks, added to <paramref name="fixture" />.</summary>
    internal static Arrangement AddBass(ChartProposalFixture fixture)
    {
        fixture.Arrangement.EventPoints.Clear();
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = At(0), Section = "intro", Phrase = "intro" });
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Section = "noguitar", Phrase = "noguitar" });
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = At(16), Section = "verse", Phrase = "verse" });
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = At(24), Section = "chorus", Phrase = "chorus" });
        var bass = new Arrangement { Name = "Bass", Tuning = ["E", "A", "D", "G"] };
        var level = new ChartLevel();
        bass.Levels.Add(level);
        foreach (var beat in new[] { 8, 10, 16, 18, 20 }) level.Notes.Add(Note(beat, 0));
        level.Notes.Add(Note(22, 4));
        level.Notes.Add(Note(28, 0));
        foreach (var beat in new[] { 0, 8, 16, 24, 28 }) level.Anchors.Add(new FretAnchor(At(beat), 1, 4));
        fixture.Project.Arrangements.Add(bass);
        return bass;
    }

    private static GuitarNote Note(int beat, int sustainBeats) =>
        new() { Position = At(beat), StringIndex = 0, Fret = 3, Sustain = new FractionalPosition(sustainBeats) };

    private sealed class Rig
    {
        public Rig()
        {
            Bass = AddBass(F);
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public Arrangement Bass { get; }
        public HistoryService History { get; }

        public ChartProposalVerdict Propose(bool fit, AppConfig? split = null) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = [new CopyStructureStep(new ChartArrangementTarget(0, "Lead"), new ChartArrangementTarget(1, "Bass")) { FitToTarget = fit, SplitHandShapes = split }]
            });

        public string Structure() => string.Join(";", Bass.EventPoints.OrderBy(e => e.Position)
            .Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}"));
    }

    [Fact]
    public void WithoutTheOption_TheCopyBringsInNoguitarOverNotesAndACutNote()
    {
        var r = new Rig();

        var verdict = r.Propose(fit: false);

        Assert.False(verdict.IsHeld);
        var reasons = string.Join(" ", verdict.Rejections.Select(x => x.Reason));
        Assert.Contains("I28", reasons, StringComparison.Ordinal);
        Assert.Contains("D17", reasons, StringComparison.Ordinal);
        Assert.Empty(verdict.Notes);
    }

    [Fact]
    public void WithTheOption_TheCopyIsHeldWithNoI28OrD17_AndEveryChangeIsReported()
    {
        var r = new Rig();

        var verdict = r.Propose(fit: true);

        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => x.Reason)));
        Assert.Contains(verdict.Notes, n => n.Contains("renamed section \"noguitar\"", StringComparison.Ordinal) && n.Contains("\"intro\"", StringComparison.Ordinal));
        Assert.Contains(verdict.Notes, n => n.Contains("renamed phrase \"noguitar\"", StringComparison.Ordinal));
        Assert.Contains(verdict.Notes, n => n.Contains("moved \"chorus\" from bar 7 to bar 8", StringComparison.Ordinal));
        Assert.Equal(3, verdict.Notes.Count);
        Assert.Equal("", r.Structure());

        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(verdict.Proposal!.Id, r.F.Project, r.History));
        Assert.Equal("0:intro:intro;8:intro:intro;16:verse:verse;28:chorus:chorus", r.Structure());
        var applied = r.Structure();
        r.History.Undo();
        Assert.Equal("", r.Structure());
        r.History.Redo();
        Assert.Equal(applied, r.Structure());
    }

    [Fact]
    public void AHandShapeHeldAcrossAMovedPhrase_IsSplitAtItsNewPlace_AndNoHandShapeFindingComes()
    {
        var r = new Rig();
        var level = r.Bass.Levels[0];
        r.Bass.ChordTemplates.Add(new ChordTemplate { Id = 0, Name = "x", Frets = new Dictionary<int, int> { [0] = 3 }, Fingers = new Dictionary<int, int> { [0] = 3 } });
        level.HandShapes.Add(new HandShape { Position = At(22), EndPosition = At(30), TemplateId = 0 });

        // Held without the split setting, the moved chorus (beat 24 to 28) lands inside the hand shape and that is a finding.
        var without = r.Propose(fit: true);
        Assert.False(without.IsHeld);
        Assert.Contains(without.Rejections, x => x.Reason.Contains("D18", StringComparison.Ordinal));

        var verdict = r.Propose(fit: true, new AppConfig());
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => x.Reason)));
        Assert.DoesNotContain(verdict.Rejections, x => x.Reason.Contains("D18", StringComparison.Ordinal));
        Assert.Single(level.HandShapes);

        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(verdict.Proposal!.Id, r.F.Project, r.History));
        Assert.Contains(level.HandShapes, h => h.Position == At(22) && h.EndPosition <= At(28));
        Assert.Contains(level.HandShapes, h => h.Position == At(28));
        Assert.Single(r.History.GetUndoSteps());
        r.History.Undo();
        Assert.Equal([(22, 30)], level.HandShapes.Select(h => (h.Position.BeatId, h.EndPosition.BeatId)));
    }

    [Fact]
    public void ARerun_ChangesNothing_AndReportsNothing()
    {
        var r = new Rig();
        var first = r.Propose(fit: true);
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(first.Proposal!.Id, r.F.Project, r.History));

        var again = r.Propose(fit: true);

        Assert.False(again.IsHeld);
        Assert.Equal(Codes.NoChange, again.Rejections.Single().Code);
        Assert.Empty(again.Notes);
    }

    [Fact]
    public void ANoguitarMarkerWithNothingPlayableBeforeIt_BecomesTransition()
    {
        var target = new Arrangement();
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = At(2) });
        target.Levels.Add(level);
        List<EventPoint> markers = [new() { Position = At(0), Section = "noguitar", Phrase = "noguitar" }];
        List<BeatMarker> beats = [.. Enumerable.Range(0, 8).Select(i => new BeatMarker { IsMeasure = i % 4 == 0 })];

        var report = StructureCopyFit.Fit(markers, target, beats);

        Assert.Equal(2, report.Count);
        Assert.Equal(("transition", "transition"), (markers[0].Section, markers[0].Phrase));
    }

    [Fact]
    public void ANoguitarMarkerOverSilence_AndAMarkerCuttingNothing_AreLeftAlone()
    {
        var target = new Arrangement();
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = At(6), Sustain = new FractionalPosition(1) });
        target.Levels.Add(level);
        List<EventPoint> markers = [new() { Position = At(0), Phrase = "noguitar" }, new() { Position = At(4), Phrase = "verse" }];
        List<BeatMarker> beats = [.. Enumerable.Range(0, 8).Select(i => new BeatMarker { IsMeasure = i % 4 == 0 })];

        var report = StructureCopyFit.Fit(markers, target, beats);

        Assert.Empty(report);
        Assert.Equal(["noguitar", "verse"], markers.Select(m => m.Phrase));
        Assert.Equal([0, 4], markers.Select(m => m.Position.BeatId));
    }
}
