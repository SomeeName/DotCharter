using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Events;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1517, the v3 Song area's verbs: add at the playhead, Starts at and To playhead, Delete place, Delete change,
///     Switch to and Set up tone. Each edit is ONE undo step, lands on the grid, and leaves the line it made current.
/// </summary>
public sealed class SongPlacesVerbTests
{
    [Fact]
    public void AddSection_AtThePlayhead_IsOneStep_AndBecomesTheCurrentLine()
    {
        var rig = new Rig { PlayheadMs = 6000 };

        rig.Places.AddCommand.Execute(null);

        Assert.Equal(("section", 6000.0), (rig.Places.Current!.Name, rig.Places.Current.TimeMs));
        Assert.All(rig.Project.Arrangements, a => Assert.Contains(a.EventPoints, e => e.Section == "section"));
        rig.UndoesToBefore();
    }

    [Fact]
    public void StartsAt_Typed_MovesTheSection_AndToPlayheadMovesItAgain()
    {
        var rig = new Rig { PlayheadMs = 5000 };
        rig.Places.Current = rig.Places.Rows.Single(r => r.Name == "chorus");

        rig.Places.StartsAtText = "0:03.0";
        rig.Places.MoveToTypedCommand.Execute(null);
        Assert.Equal(("chorus", 3000.0), (rig.Places.Current!.Name, rig.Places.Current.TimeMs));
        rig.UndoesToBefore();

        rig.Places.Current = rig.Places.Rows.Single(r => r.Name == "chorus");
        rig.Places.MoveToPlayheadCommand.Execute(null);
        Assert.Equal(5000.0, rig.Places.Current!.TimeMs);
        rig.UndoesToBefore();

        rig.Places.StartsAtText = "later";
        rig.Places.MoveToTypedCommand.Execute(null);
        Assert.True(rig.Places.StartsAtInvalid);
        Assert.False(rig.History.CanUndo);
    }

    [Fact]
    public void DeletePlace_RemovesOnlyTheCurrentPlace()
    {
        var rig = new Rig();
        rig.Places.Current = rig.Places.Rows.Last(r => r.Name == "verse");

        rig.Places.DeletePlaceCommand.Execute(null);

        Assert.Single(rig.Places.Rows, r => r.Name == "verse");
        rig.UndoesToBefore();
    }

    [Fact]
    public void ToneChange_SwitchesTo_Deletes_AndAddsTheToneNotPlaying()
    {
        var rig = new Rig { PlayheadMs = 7000 };
        rig.Places.Tab = 1;
        rig.Places.Current = rig.Places.Rows.Single(r => r is { Name: "lead", IsStart: false });
        Assert.True(rig.Places.CanDeleteChange);

        rig.Places.SwitchToneCommand.Execute("clean");
        Assert.Equal("clean", rig.Lead.ToneChanges.Single().ToneName);
        Assert.Equal(("clean", 4000.0), (rig.Places.Current!.Name, rig.Places.Current.TimeMs));
        rig.UndoesToBefore();

        rig.Places.Current = rig.Places.Rows.Single(r => r is { Name: "lead", IsStart: false });
        rig.Places.DeleteChangeCommand.Execute(null);
        Assert.Empty(rig.Lead.ToneChanges);
        rig.UndoesToBefore();

        // At 7 s "lead" plays (the change at 4 s), so the new change goes to the other set-up tone.
        rig.Places.AddCommand.Execute(null);
        Assert.Equal("clean", rig.Lead.ToneChanges.Single(c => SongPlaceEdits.IsAt(c.Position, rig.Project.Beats, 7000)).ToneName);
        rig.UndoesToBefore();
    }

    [Fact]
    public void SetUpTone_OpensTheToneSetup_ForAToneTheProjectNeverSetsUp()
    {
        var rig = new Rig();
        rig.Lead.ToneChanges.Add(new ToneChange { Position = TimelineMath.PositionFromMs(8000, rig.Project.Beats), ToneName = "fuzz" });
        rig.Overview.Refresh();
        rig.Places.Tab = 1;
        rig.Places.Current = rig.Places.Rows.Single(r => r.Name == "fuzz");
        Assert.True(rig.Places.Current.HasWarning);

        rig.Places.SetUpToneCommand.Execute(null);

        Assert.Equal(["fuzz"], rig.SetUp);
    }

    private sealed class Rig
    {
        public Rig()
        {
            Project = NewProject();
            State.ActiveProject = Project;
            State.ActiveArrangement = Lead;
            Overview = new SongOverviewViewModel(State, History, new FakeAppLogger(), FakeLocalization.English(),
                DotCharter.Tests.Presentation.Dialogs.RecordingProxy.Create<IChartEditorSurface>().Proxy,
                DotCharter.Tests.Presentation.Dialogs.RecordingProxy.Create<DotCharter.Presentation.Dialogs.IDialogs>().Proxy);
            Places = new SongPlacesViewModel(Overview.SectionsPanel, Overview.TonesPanel, () => State.ActiveProject, FakeLocalization.English(),
                new SongPlaceHost(History, () => PlayheadMs, ms => TimelineMath.PositionFromMs(ms, Project.Beats), () => State.ActiveArrangement,
                    Overview.StartingTone, SetUp.Add));
            Places.Rebuild();
            Before = ChartProjectCloner.Clone(Project);
        }

        public ProjectState State { get; } = new();
        public HistoryService History { get; } = new(new FakeAppLogger());
        public ChartProject Project { get; }
        public Arrangement Lead => Project.Arrangements[0];
        public SongOverviewViewModel Overview { get; }
        public SongPlacesViewModel Places { get; }
        public ChartProject Before { get; }
        public double PlayheadMs { get; init; }
        public List<string> SetUp { get; } = [];

        public void UndoesToBefore()
        {
            History.Undo();
            Assert.False(History.CanUndo, "the edit must be ONE undo step");
            Assert.Empty(DeepCompare.Diff("project", Before, Project, new HashSet<string>()));
        }

        private static ChartProject NewProject()
        {
            var project = new ChartProject();
            for (var i = 0; i < 24; i++)
                project.Beats.Add(new BeatMarker { Time = i * 500.0, IsMeasure = i % 4 == 0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4 });
            foreach (var key in new[] { "lead", "clean" })
                project.ToneDefinitions.Add(new ToneDefinition { Key = key, Name = key });
            foreach (var name in new[] { "Lead", "Rhythm" })
            {
                var arrangement = new Arrangement { Name = name, ToneBase = "clean", StartingTone = "clean" };
                arrangement.ToneNames.Add("clean");
                arrangement.ToneNames.Add("lead");
                arrangement.EventPoints.Add(new EventPoint { Position = TimelineMath.PositionFromMs(1000, project.Beats), Section = "verse" });
                arrangement.EventPoints.Add(new EventPoint { Position = TimelineMath.PositionFromMs(2000, project.Beats), Section = "chorus" });
                arrangement.EventPoints.Add(new EventPoint { Position = TimelineMath.PositionFromMs(4000, project.Beats), Section = "verse" });
                project.Arrangements.Add(arrangement);
            }

            project.Arrangements[0].ToneChanges.Add(new ToneChange { Position = TimelineMath.PositionFromMs(4000, project.Beats), ToneName = "lead" });
            return project;
        }
    }
}
