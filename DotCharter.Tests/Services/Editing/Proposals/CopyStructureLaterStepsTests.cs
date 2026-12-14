using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The steps of one proposal run in order, so a step after <see cref="CopyStructureStep" /> can edit the markers
///     the copy made. The copy used to make new markers every time it ran, so the later steps, planned on the markers of
///     the first run, edited markers that were no longer on the chart once the proposal ran again (the rules check and
///     Apply both run it again).
/// </summary>
public sealed class CopyStructureLaterStepsTests
{
    private readonly ChartProposalFixture _f = new();
    private readonly Arrangement _bass = new() { Name = "Bass", Tuning = ["E", "A", "D", "G"] };
    private readonly HistoryService _history;

    public CopyStructureLaterStepsTests()
    {
        var level = new ChartLevel();
        for (var beat = 16; beat < 32; beat += 2)
            level.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = 0, Fret = 3 });
        level.Anchors.Add(new FretAnchor(At(0), 1, 4));
        level.Anchors.Add(new FretAnchor(At(16), 1, 4));
        _bass.Levels.Add(level);
        _f.Project.Arrangements.Add(_bass);
        _f.Arrangement.EventPoints.Single(e => e.Position == At(0)).Section = "intro";
        _f.Arrangement.EventPoints.Single(e => e.Position == At(16)).Section = "chorus";
        var state = new ProjectState { ActiveProject = _f.Project, ActiveArrangement = _f.Arrangement, ActiveLevel = _f.Level };
        _history = new HistoryService(new FakeAppLogger(), new EditingScope(state));
    }

    private static ChartArrangementTarget Lead => new(0, "Lead");

    private static ChartArrangementTarget Bass => new(1, "Bass");

    private ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
        _f.Host.Propose(_f.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", _f.Project.GetRevision())
        {
            Operations = steps
        });

    private string BassMarkers() => string.Join(";", _bass.EventPoints.OrderBy(e => e.Position)
        .Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}"));

    private void ApplyHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        Assert.Equal(ChartProposalApplyResult.Applied, _f.Host.Apply(verdict.Proposal!.Id, _f.Project, _history));
    }

    [Fact]
    public void ASectionTheCopyMade_IsReplacedByALaterStep()
    {
        // The case the issue reports: the copied "noguitar" turned into "transition" because the bass plays there.
        _f.Arrangement.EventPoints.Single(e => e.Position == At(16)).Section = "noguitar";
        ApplyHeld(Propose(
            new CopyStructureStep(Lead, Bass),
            new RemoveSectionStep(Bass, At(16), "noguitar"),
            new AddSectionStep(Bass, At(16), "transition")));

        Assert.Equal("0:intro:intro;16:transition:verse", BassMarkers());
        var applied = BassMarkers();
        _history.Undo();
        Assert.Empty(_bass.EventPoints);
        _history.Redo();
        Assert.Equal(applied, BassMarkers());
    }

    [Fact]
    public void APhraseTheCopyMade_IsReplacedByALaterStep()
    {
        ApplyHeld(Propose(
            new CopyStructureStep(Lead, Bass),
            new RemovePhraseStep(Bass, At(16), "verse"),
            new AddPhraseStep(Bass, At(16), "bassverse")));

        Assert.Equal("0:intro:intro;16:chorus:bassverse", BassMarkers());
    }
}
