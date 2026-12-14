using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The show-light, audio-check and song-metadata steps (#1260). Each is held, changes nothing until Apply, applies as
///     one undo step that one undo takes back, and is refused with a reason when it cannot run.
/// </summary>
public sealed class MetadataStepProposalTests
{
    private const double SongMs = 16000;

    private sealed class Rig
    {
        public Rig()
        {
            F.Project.Chart.SongName = "Title";
            F.Project.Chart.Artist = "The Artist";
            F.Project.Chart.ArtistSort = "The Artist";
            F.Project.Chart.AlbumName = "Album";
            F.Arrangement.AudioCheckSpots = [new AudioCheckSpot(At(9), AudioCheckReason.TempoFromTab), new AudioCheckSpot(At(5), AudioCheckReason.TempoFromTab)];
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public static ChartArrangementTarget Lead => new(0, "Lead");

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        public void HoldApplyUndo(Func<string> state, string expected, params ChartOperationStep[] steps)
        {
            var before = state();
            var verdict = Propose(steps);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, state());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            Assert.Equal(expected, state());

            History.Undo();
            Assert.Equal(before, state());
            History.Redo();
            Assert.Equal(expected, state());
        }

        public void Refused(string code, string reasonPart, params ChartOperationStep[] steps)
        {
            var verdict = Propose(steps);
            Assert.False(verdict.IsHeld, "the proposal was held");
            var rejection = verdict.Rejections.Single();
            Assert.Equal(code, rejection.Code);
            Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
        }

        public string Meta() => string.Join("|", F.Project.Chart.SongName, F.Project.Chart.Artist, F.Project.Chart.ArtistSort, F.Project.Chart.AlbumName,
            F.Project.Chart.AlbumYear, F.Project.Chart.Charter, F.Project.Chart.Genre, F.Project.Chart.Version, F.Project.Chart.PreviewStartMs);

        public string Spots() => string.Join(";", F.Arrangement.AudioCheckSpots.Select(s => s.Position));

        public string Lights() => F.Project.Showlights.Count > 0 ? "lights" : "none";
    }

    [Fact]
    public void GenerateShowlights_StoresTheGeneratedSet_AsOneUndoStep()
    {
        var r = new Rig();
        r.HoldApplyUndo(r.Lights, "lights", new GenerateShowlightsStep(SongMs));
    }

    [Fact]
    public void GenerateShowlights_IsRefused_WhenTheProjectAlreadyHasThem()
    {
        var r = new Rig();
        r.F.Project.Showlights = [new Showlight()];
        r.Refused(Codes.Conflict, "already has show lights", new GenerateShowlightsStep(SongMs));
    }

    [Fact]
    public void GenerateShowlights_WithOverwrite_ReplacesTheSetTheProjectHas()
    {
        var r = new Rig();
        r.F.Project.Showlights = [new Showlight { Type = "FOG_RED" }];
        r.HoldApplyUndo(() => string.Join(",", r.F.Project.Showlights.Select(l => l.Type).Distinct().Order()).Contains("FOG_RED", StringComparison.Ordinal)
                ? "kept" : "replaced", "replaced", new GenerateShowlightsStep(SongMs, Overwrite: true));
    }

    [Fact]
    public void ShowlightSteps_AddMoveAndRemoveOneLight_EachAsOneUndoStep()
    {
        var beatMs = new Rig().F.Project.Beats[4].Time;
        var add = new Rig();
        add.F.Project.Showlights = [new Showlight { Type = "FOG_RED", Note = 32 }];
        add.HoldApplyUndo(() => Describe(add), "FOG_RED@0;BEAMS_BLUE@4", new AddShowlightStep("beams_blue", beatMs));

        var move = new Rig();
        move.F.Project.Showlights = [new Showlight { Type = "FOG_RED", Note = 32 }, new Showlight { Type = "BEAMS_OFF", Note = 42 }];
        move.HoldApplyUndo(() => Describe(move), "FOG_RED@0;BEAMS_OFF@4", new MoveShowlightStep(1, beatMs));

        var remove = new Rig();
        remove.F.Project.Showlights =
            [new Showlight { Type = "FOG_RED", Note = 32 }, new Showlight { Type = "BEAMS_OFF", Note = 42 }, new Showlight { Type = "BEAMS_BLUE", Note = 52 }];
        remove.HoldApplyUndo(() => Describe(remove), "FOG_RED@0;BEAMS_OFF@0", new RemoveShowlightStep(2));
    }

    [Fact]
    public void ShowlightSteps_RefuseAnUnknownTypeOrIndex()
    {
        var r = new Rig();
        r.F.Project.Showlights = [new Showlight { Type = "FOG_RED", Note = 32 }];
        r.Refused(Codes.Malformed, "no show-light type", new AddShowlightStep("FOG_PLAID", 0));
        r.Refused(Codes.Malformed, "there is no show light 3", new MoveShowlightStep(3, 0));
        r.Refused(Codes.Malformed, "there is no show light 1", new RemoveShowlightStep(1));
        r.Refused(Codes.NoChange, "already there", new MoveShowlightStep(0, 0));
    }

    private static string Describe(Rig rig) =>
        string.Join(";", rig.F.Project.Showlights.Select(l => $"{l.Type}@{l.Position.BeatId}"));

    [Fact]
    public void SetAudioCheckSpots_MarksTheFirstOrAllChecked()
    {
        var first = new Rig();
        first.HoldApplyUndo(first.Spots, At(9).ToString(), new SetAudioCheckSpotsStep(Rig.Lead, AudioCheckMark.First));
        var all = new Rig();
        all.HoldApplyUndo(all.Spots, "", new SetAudioCheckSpotsStep(Rig.Lead, AudioCheckMark.All));
    }

    [Fact]
    public void SetAudioCheckSpots_IsRefused_ForAMissingArrangement_AndWhenThereIsNothingToCheck()
    {
        var r = new Rig();
        r.Refused(Codes.UnknownArrangement, "Rhythm", new SetAudioCheckSpotsStep(new ChartArrangementTarget(0, "Rhythm"), AudioCheckMark.All));
        r.F.Arrangement.AudioCheckSpots = [];
        r.Refused(Codes.NoChange, "no audio check spots", new SetAudioCheckSpotsStep(Rig.Lead, AudioCheckMark.First));
    }

    [Fact]
    public void SetSongMetadata_SetsTheNamedFields_AndLeavesTheRest()
    {
        var r = new Rig();
        r.HoldApplyUndo(r.Meta, "New|Other|Other|Album|1999|Me|Rock|2|75500",
            new SetSongMetadataStep(new SongMetadataChange("New", "Other", null, "1999", "1:15.5", "Me", "Rock", "2"), SongMs * 10));
        var blank = new Rig();
        blank.HoldApplyUndo(blank.Meta, "Title|The Artist|The Artist|Album||||1|75500", new SetSongMetadataStep(new SongMetadataChange(PreviewStart: "1:15.5"), 0));
    }

    [Fact]
    public void SetSongMetadata_IsRefused_ForNothingToSet_BadValues_APreviewPastTheEnd_AndNoChange()
    {
        var r = new Rig();
        r.Refused(Codes.Malformed, "sets no field", new SetSongMetadataStep(new SongMetadataChange(), SongMs));
        r.Refused(Codes.Malformed, "four digits", new SetSongMetadataStep(new SongMetadataChange(Year: "99"), SongMs));
        r.Refused(Codes.Malformed, "control characters", new SetSongMetadataStep(new SongMetadataChange(Title: "a\nb"), SongMs));
        r.Refused(Codes.Malformed, "previewStart", new SetSongMetadataStep(new SongMetadataChange(PreviewStart: "soon"), SongMs));
        r.Refused(Codes.OutsideSong, "after the song's end", new SetSongMetadataStep(new SongMetadataChange(PreviewStart: "0:20"), SongMs));
        r.Refused(Codes.NoChange, "already", new SetSongMetadataStep(new SongMetadataChange(Title: "Title"), SongMs));
    }
}
