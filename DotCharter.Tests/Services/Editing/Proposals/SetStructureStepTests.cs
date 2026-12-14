using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.ChordShapes;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The <see cref="SetStructureStep" />: one step that lays out a whole structure, the same as the pair of
///     <see cref="AddPhraseStep" /> and <see cref="AddSectionStep" /> for every row.
/// </summary>
public sealed class SetStructureStepTests
{
    private static readonly string[] Names = ["verse", "chorus", "riff", "bridge", "solo"];

    private static ChartArrangementTarget Lead => new(0, "Lead");

    private static ChartProposalFixture Fresh(bool clearMarkers)
    {
        var f = new ChartProposalFixture();
        f.Level.Notes.Clear();
        f.Level.Chords.Clear();
        f.Level.HandShapes.Clear();
        f.Level.Anchors.Clear();
        f.Level.Anchors.Add(new FretAnchor(new FractionalPosition(16), 3, 4));
        for (var beat = 16; beat < 100; beat++)
            f.Level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), StringIndex = 2, Fret = 3 + beat % 3 });
        for (var beat = 33; beat <= 130; beat++)
            f.Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        if (clearMarkers) f.Arrangement.EventPoints.Clear();
        return f;
    }

    private static HistoryService HistoryOf(ChartProposalFixture f) => new(new FakeAppLogger(),
        new EditingScope(new ProjectState { ActiveProject = f.Project, ActiveArrangement = f.Arrangement, ActiveLevel = f.Level }));

    private static ChartProposalVerdict Propose(ChartProposalFixture f, params ChartOperationStep[] steps) =>
        f.Host.Propose(f.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision()) { Operations = steps });

    private static void Apply(ChartProposalFixture f, HistoryService history, ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(verdict.Proposal!.Id, f.Project, history));
    }

    private static string Markers(ChartProposalFixture f) => string.Join(";", f.Arrangement.EventPoints.OrderBy(e => e.Position)
        .Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}")) + "|" + string.Join(";", f.Level.Anchors.OrderBy(a => a.Position)
        .Select(a => $"{a.Position.BeatId}:{a.Fret}:{a.Width}"));

    private static string Why(ChartProposalVerdict v) => string.Join("; ", v.Rejections.Select(x => $"{x.Code}: {x.Reason}"));

    private static List<StructureRow> Rows() => [.. Enumerable.Range(1, 30)
        .Select(i => new StructureRow(new FractionalPosition(i * 4), Names[i % Names.Length], i % 10 == 0))];

    [Fact]
    public void ThirtySpots_EqualThePairsOfAddSteps()
    {
        var one = Fresh(true);
        var pairs = Fresh(true);
        var rows = Rows();
        var setPlan = new SetStructureStepPlanner(FixedChordNamingPolicy.Default).Plan(one.Project, new SetStructureStep(Lead, rows, false));
        Assert.True(setPlan.Rejection is null, setPlan.Rejection?.Reason);
        Assert.Empty(one.Arrangement.EventPoints);

        var markers = new StructureMarkerStepPlanner(typeof(StructureMarkerStep), FixedChordNamingPolicy.Default);
        foreach (var r in rows)
        {
            var add = markers.Plan(pairs.Project, new AddPhraseStep(Lead, r.At, r.Name));
            add.Action!.Execute();
            if (r.PhraseOnly) continue;
            markers.Plan(pairs.Project, new AddSectionStep(Lead, r.At, r.Name)).Action!.Execute();
        }

        setPlan.Action!.Execute();
        Assert.Equal(30, one.Arrangement.EventPoints.Count(e => e.Phrase.Length > 0));
        Assert.Equal(27, one.Arrangement.EventPoints.Count(e => e.Section.Length > 0));
        Assert.Equal(Markers(pairs), Markers(one));

        setPlan.Action.Undo();
        Assert.Empty(one.Arrangement.EventPoints);
        Assert.Single(one.Level.Anchors);
    }

    [Fact]
    public void Replace_ClearsTheMarkersTheArrangementHad()
    {
        var f = Fresh(false);
        var history = HistoryOf(f);
        Apply(f, history, Propose(f, new SetStructureStep(Lead, [new(new(0), "COUNT", true), new(new(16), "verse"), new(new(32), "chorus"), new(new(48), "END", true)], true)));

        Assert.Equal("0::COUNT;16:verse:verse;32:chorus:chorus;48::END", string.Join(";", f.Arrangement.EventPoints.OrderBy(e => e.Position)
            .Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}")));
        history.Undo();
        Assert.Equal("0::intro;16::verse", string.Join(";", f.Arrangement.EventPoints.OrderBy(e => e.Position)
            .Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}")));
    }

    [Fact]
    public void WithoutReplace_ASpotTheChartAlreadyHasIsRefused()
    {
        var f = Fresh(false);
        var verdict = Propose(f, new SetStructureStep(Lead, [new(new(16), "chorus")], false));

        Assert.False(verdict.IsHeld);
        Assert.True(verdict.Rejections.Any(r => r.Code == ChartProposalRejectionCodes.Conflict && r.Reason.Contains("row 1:", StringComparison.Ordinal)), Why(verdict));
    }

    [Fact]
    public void ARowOffTheBarLine_IsRefusedWithItsRow()
    {
        var f = Fresh(true);
        var verdict = Propose(f, new SetStructureStep(Lead, [new(new(4), "verse"), new(new(9), "chorus")], false));

        Assert.False(verdict.IsHeld);
        Assert.True(verdict.Rejections.Any(r => r.Code == ChartProposalRejectionCodes.OffGrid && r.Reason.Contains("row 2:", StringComparison.Ordinal)), Why(verdict));
    }

    [Fact]
    public void ALaterStep_EditsAMarkerTheStepMade_AndARerunAndRedoKeepIt()
    {
        var f = Fresh(true);
        var history = HistoryOf(f);
        ChartOperationStep[] steps =
        [
            new SetStructureStep(Lead, [new(new(0), "COUNT", true), new(new(16), "verse"), new(new(32), "chorus"), new(new(48), "END", true)], false),
            new RemoveSectionStep(Lead, new(32), "chorus"),
            new AddSectionStep(Lead, new(32), "bridge")
        ];

        // The rules check ran the steps once; Apply runs them again.
        var check = Propose(f, steps);
        Assert.True(check.IsHeld, Why(check));
        Apply(f, history, Propose(f, steps));
        Assert.Equal("0::COUNT;16:verse:verse;32:bridge:chorus;48::END", string.Join(";", f.Arrangement.EventPoints.OrderBy(e => e.Position)
            .Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}")));

        var before = f.Arrangement.EventPoints.ToList();
        history.Undo();
        history.Redo();
        Assert.Equal(before.Count, f.Arrangement.EventPoints.Count);
        Assert.All(before, e => Assert.Contains(f.Arrangement.EventPoints, x => ReferenceEquals(x, e)));
    }
}
