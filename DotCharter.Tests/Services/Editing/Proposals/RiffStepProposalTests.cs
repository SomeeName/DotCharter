using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Catalog;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Targets;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Editing.ChordShapes;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1289: the riff library steps. captureRiff is the Riff library's Capture over a range, pasteRiff its Paste and
///     paste by name, renameRiff and deleteRiff its Rename and Delete. Each is held and writes nothing (chart or
///     library) while it waits, applies as one undo step that one undo takes back, and is refused with its own code
///     when it cannot run. Every library lives in its own temp folder. The Lead is made clean first, so its notes at beats
///     20 to 23 (frets 3 to 6 on string 3, under the anchor at 16) can be pasted again at beat 28 with no new finding.
/// </summary>
public sealed class RiffStepProposalTests : IDisposable
{
    private readonly List<string> _folders = [];

    private static ChartArrangementTarget Lead => new(0, "Lead");

    public void Dispose()
    {
        foreach (var folder in _folders)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    private sealed class Rig
    {
        public Rig(RiffStepProposalTests owner)
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            Folder = Path.Combine(Path.GetTempPath(), "dotcharter-riff-steps", Guid.NewGuid().ToString("N"));
            owner._folders.Add(Folder);
            Library = new PhraseCatalogService(FixedChordNamingPolicy.Default, Folder, new RscpChartSerializer(), new FakeAppLogger());
            State = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(State));
        }

        public ChartProposalFixture F { get; } = new();
        public string Folder { get; }
        public PhraseCatalogService Library { get; }
        public ProjectState State { get; }
        public HistoryService History { get; }

        /// <summary>The fixture's snapshot plus the notes, which a paste adds to.</summary>
        public string Snapshot() => F.Snapshot() + "|" + string.Join(";",
            F.Level.Notes.OrderBy(n => n.Position).ThenBy(n => n.StringIndex).Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}"));

        /// <summary>What the library holds, read back from its folder by a fresh service.</summary>
        public string OnDisk() => string.Join(";", new PhraseCatalogService(FixedChordNamingPolicy.Default, Folder, new RscpChartSerializer()).Entries
            .OrderBy(e => e.Id, StringComparer.Ordinal)
            .Select(e => $"{e.Id}:{e.Name}:{string.Join(",", e.Payload.Notes.Select(n => $"{n.Position.BeatId}/{n.StringIndex}/{n.Fret}"))}:{e.AnchorCount}"));

        /// <summary>The Lead's notes at beats 20 to 23, stored as the riff <paramref name="name" />.</summary>
        public PhraseCatalogEntry Store(string name) =>
            Library.Add(name, F.Arrangement, F.Level.Notes.Where(n => n.Position >= At(20) && n.Position < At(24)), [], [], [])!;

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>
        ///     Held, nothing written (chart or library, not even for a moment) while it waits, applied as ONE undo step; undo restores both,
        ///     redo writes them again. Returns the chart and the library as applied.
        /// </summary>
        public (string Chart, string Library) HoldApplyUndo(params ChartOperationStep[] steps)
        {
            var before = (Snapshot(), OnDisk());
            // Checking a proposal only tries the plan: the library is never written, not even written and taken back.
            var touched = 0;
            void Count() => touched++;
            Library.CatalogChanged += Count;
            var verdict = Propose(steps);
            Library.CatalogChanged -= Count;
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, (Snapshot(), OnDisk()));
            Assert.Equal(0, touched);

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            var applied = (Snapshot(), OnDisk());
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, (Snapshot(), OnDisk()));
            History.Redo();
            Assert.Equal(applied, (Snapshot(), OnDisk()));
            return applied;
        }

        public string Refusal(params ChartOperationStep[] steps)
        {
            var verdict = Propose(steps);
            Assert.False(verdict.IsHeld);
            return verdict.Rejections[0].Code;
        }
    }

    [Fact]
    public void CaptureRiff_StoresWhatTheEditorsCaptureStores_AndOnlyTheLibraryChanges()
    {
        // The editor: the notes of beats 20 to 23 selected and captured through the clipboard coordinator.
        var editor = new Rig(this);
        var selection = new SelectionService();
        foreach (var note in editor.F.Level.Notes.Where(n => n.Position >= At(20) && n.Position < At(24))) selection.SelectedNotes.Add(note);
        var track = new TrackEditorContext(editor.F.Arrangement, selection) { Project = editor.F.Project, Level = editor.F.Level };
        var promoted = new EditingClipboardCoordinator(new ClipboardService(new FakeAppLogger()), new FakeConfigurationService(), null!, selection,
            new TempoService(new FakeAppLogger()), new FakeAppLogger()).CollectHighwayContent(track, EditorFocusArea.NoteHighway);
        editor.Library.Add("Run", editor.F.Arrangement, promoted.Notes, promoted.Chords, promoted.HandShapes, promoted.Anchors);

        var r = new Rig(this);
        var chart = r.Snapshot();
        var (appliedChart, appliedLibrary) = r.HoldApplyUndo(new CaptureRiffStep(new ChordStepSpan(Lead, null, At(20), At(24)), " Run ", r.Library));

        Assert.Equal(chart, appliedChart);
        var stored = Assert.Single(r.Library.Entries);
        Assert.Equal("Run", stored.Name);
        // Same id rule, same content: the riff is what the editor's capture stores, the clamped anchor included.
        Assert.Equal(editor.OnDisk(), appliedLibrary);
        Assert.Equal(1, stored.AnchorCount);
    }

    [Fact]
    public void PasteRiff_WritesWhatTheEditorsPasteWrites_ByIdOrByName()
    {
        var editor = new Rig(this);
        var editorRiff = editor.Store("Run");
        var selection = new SelectionService();
        var scope = new EditingScope(editor.State);
        var config = new FakeConfigurationService();
        var highway = new HighwayEditingService(editor.State, selection, editor.History, new StrictCollisionService(), config, scope,
            new EditTargetService(selection, scope, config), new FakeAppLogger(), FixedChordNamingPolicy.Default);
        var clipboard = new EditingClipboardCoordinator(new ClipboardService(new FakeAppLogger()), config, highway, selection,
            new TempoService(new FakeAppLogger()), new FakeAppLogger());
        var track = new TrackEditorContext(editor.F.Arrangement, selection) { Project = editor.F.Project, Level = editor.F.Level };
        Assert.True(clipboard.PastePhrase(track, editorRiff, 28 * 500.0, 4).Pasted);

        var r = new Rig(this);
        var riff = r.Store("Run");
        var (byId, _) = r.HoldApplyUndo(new PasteRiffStep(Lead, null, At(28), riff.Id, null, r.Library));
        Assert.Equal(editor.Snapshot(), byId);
        Assert.Equal([3, 4, 5, 6], r.F.Level.Notes.Where(n => n.Position >= At(28)).OrderBy(n => n.Position).Select(n => n.Fret));

        var byName = new Rig(this);
        byName.Store("Run");
        Assert.Equal(byId, byName.HoldApplyUndo(new PasteRiffStep(Lead, null, At(28), null, "run", byName.Library)).Chart);
    }

    [Fact]
    public void RenameRiff_RenamesTheLibraryFile_AndOneUndoPutsTheOldNameBack()
    {
        var r = new Rig(this);
        var riff = r.Store("Run");
        var chart = r.Snapshot();

        var (appliedChart, appliedLibrary) = r.HoldApplyUndo(new RenameRiffStep(riff.Id, "Bridge run", r.Library));

        Assert.Equal(chart, appliedChart);
        Assert.StartsWith($"{riff.Id}:Bridge run:", appliedLibrary, StringComparison.Ordinal);
        Assert.Equal("Bridge run", Assert.Single(r.Library.Entries).Name);
    }

    [Fact]
    public void DeleteRiff_RemovesTheLibraryFile_AndOneUndoWritesItBack()
    {
        var r = new Rig(this);
        var riff = r.Store("Run");
        var before = r.OnDisk();

        var (_, appliedLibrary) = r.HoldApplyUndo(new DeleteRiffStep(riff.Id, r.Library));

        Assert.Equal("", appliedLibrary);
        Assert.Empty(r.Library.Entries);
        r.History.Undo();
        Assert.Equal(before, r.OnDisk());
        Assert.Equal(riff.Id, Assert.Single(r.Library.Entries).Id);
    }

    [Fact]
    public void RiffSteps_AreRefused_WithTheirOwnCodes()
    {
        var r = new Rig(this);
        var riff = r.Store("Run");
        r.Store("Twin");
        r.Store("twin");
        var wide = new Arrangement { Name = "Seven", StringCount = 7, Tuning = ["B", "E", "A", "D", "G", "B", "e"] };
        var low = r.Library.Add("Low B", wide, [new GuitarNote { Position = At(0), StringIndex = 6, Fret = 2 }], [], [], [])!;
        var span = new ChordStepSpan(Lead, null, At(20), At(24));

        Assert.Equal(Codes.NameInvalid, r.Refusal(new CaptureRiffStep(span, "  ", r.Library)));
        Assert.Equal(Codes.NoChange, r.Refusal(new CaptureRiffStep(new ChordStepSpan(Lead, null, At(28), At(32)), "Empty", r.Library)));
        Assert.Equal(Codes.StepFailed, r.Refusal(new CaptureRiffStep(span, "Run 2")));
        Assert.Equal(Codes.UnknownArrangement, r.Refusal(new CaptureRiffStep(span with { Arrangement = new(0, "Bass") }, "Run 2", r.Library)));
        r.F.Arrangement.Provenance = ChartProvenance.PlayOnly;
        Assert.Equal(Codes.PlayOnly, r.Refusal(new CaptureRiffStep(span, "Run 2", r.Library)));
        r.F.Arrangement.Provenance = ChartProvenance.Unrestricted;

        Assert.Equal(Codes.UnknownRiff, r.Refusal(new PasteRiffStep(Lead, null, At(28), "nope", null, r.Library)));
        Assert.Equal(Codes.UnknownRiff, r.Refusal(new PasteRiffStep(Lead, null, At(28), null, "Nope", r.Library)));
        Assert.Equal(Codes.RiffAmbiguous, r.Refusal(new PasteRiffStep(Lead, null, At(28), null, "TWIN", r.Library)));
        Assert.Equal(Codes.Malformed, r.Refusal(new PasteRiffStep(Lead, null, At(28), null, null, r.Library)));
        Assert.Equal(Codes.RiffDoesNotFit, r.Refusal(new PasteRiffStep(Lead, null, At(28), low.Id, null, r.Library)));
        Assert.Equal(Codes.StepFailed, r.Refusal(new PasteRiffStep(Lead, null, At(28), riff.Id, null)));

        Assert.Equal(Codes.UnknownRiff, r.Refusal(new RenameRiffStep("nope", "X", r.Library)));
        Assert.Equal(Codes.NameInvalid, r.Refusal(new RenameRiffStep(riff.Id, " ", r.Library)));
        Assert.Equal(Codes.NoChange, r.Refusal(new RenameRiffStep(riff.Id, "Run", r.Library)));
        Assert.Equal(Codes.UnknownRiff, r.Refusal(new DeleteRiffStep("nope", r.Library)));
        Assert.Equal(Codes.StepFailed, r.Refusal(new DeleteRiffStep(riff.Id)));
    }
}
