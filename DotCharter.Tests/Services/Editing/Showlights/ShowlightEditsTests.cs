using System.Collections.ObjectModel;
using DotCharter.Services.Editing.Showlights;

namespace DotCharter.Tests.Services.Editing.Showlights;

/// <summary>
///     The SHOWLIGHTS row's edits (#1065): add, delete, change colour and move, each one undo step
///     through the history on the project's own showlight list (the list the Showlights dialog edits),
///     redone by Redo, and keeping the list in time order for the 3D preview.
/// </summary>
public sealed class ShowlightEditsTests
{
    private static (ChartProject Project, HistoryService History) NewProject()
    {
        var project = new ChartProject();
        for (var i = 0; i < 32; i++) project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120 });
        return (project, new HistoryService(new FakeAppLogger()));
    }

    private static Showlight Cue(int beat, string type) =>
        ShowlightEdits.Create(new FractionalPosition(beat), type)!;

    [Fact]
    public void Add_PutsTheCueInTimeOrder_AndUndoRedoTakesItOutAndBack()
    {
        var (project, history) = NewProject();
        project.Showlights.Add(Cue(0, "FOG_GREEN"));
        project.Showlights.Add(Cue(8, "FOG_RED"));

        Assert.True(history.Do(ShowlightEdits.Add(project, new FractionalPosition(4), "BEAMS_BLUE", null)!));

        Assert.Equal(["FOG_GREEN", "BEAMS_BLUE", "FOG_RED"], project.Showlights.Select(s => s.Type));
        Assert.Equal(52, project.Showlights[1].Note);
        history.Undo();
        Assert.Equal(["FOG_GREEN", "FOG_RED"], project.Showlights.Select(s => s.Type));
        history.Redo();
        Assert.Equal(["FOG_GREEN", "BEAMS_BLUE", "FOG_RED"], project.Showlights.Select(s => s.Type));
    }

    [Fact]
    public void Add_ReplacesTheCueOfTheSameLaneAtThatPosition_InOneStep()
    {
        var (project, history) = NewProject();
        var fog = Cue(4, "FOG_GREEN");
        var beam = Cue(4, "BEAMS_BLUE");
        project.Showlights.Add(fog);
        project.Showlights.Add(beam);

        Assert.True(history.Do(ShowlightEdits.Add(project, new FractionalPosition(4), "FOG_PINK", null)!));

        Assert.Equal(2, project.Showlights.Count);
        Assert.DoesNotContain(fog, project.Showlights);
        Assert.Contains(project.Showlights, s => s.Type == "FOG_PINK");
        history.Undo();
        Assert.Equal(2, project.Showlights.Count);
        Assert.Contains(fog, project.Showlights);
        Assert.Null(ShowlightEdits.Add(project, new FractionalPosition(4), "FOG_GREEN", null));
        Assert.Null(ShowlightEdits.Add(project, new FractionalPosition(4), "NOT_A_CUE", null));
    }

    [Fact]
    public void Remove_DropsTheCuesAndTheirSelection_AndUndoBringsBothBack()
    {
        var (project, history) = NewProject();
        var a = Cue(0, "FOG_GREEN");
        var b = Cue(4, "LASERS_ON");
        project.Showlights.Add(a);
        project.Showlights.Add(b);
        var selection = new ObservableCollection<Showlight> { b };

        Assert.True(history.Do(ShowlightEdits.Remove(project, [b], selection, null)!));

        Assert.Equal([a], project.Showlights);
        Assert.Empty(selection);
        history.Undo();
        Assert.Equal([a, b], project.Showlights);
        Assert.Equal([b], selection);
        Assert.Null(ShowlightEdits.Remove(project, [Cue(2, "FOG_RED")], null, null));
    }

    [Fact]
    public void SetType_ChangesOnlyCuesOfThatLane_AndUndoPutsTheColourBack()
    {
        var (project, history) = NewProject();
        var fog = Cue(0, "FOG_GREEN");
        var beam = Cue(0, "BEAMS_BLUE");
        project.Showlights.Add(fog);
        project.Showlights.Add(beam);

        Assert.True(history.Do(ShowlightEdits.SetType(project, [fog, beam], "FOG_RED", null)!));

        Assert.Equal(("FOG_RED", 32), (fog.Type, fog.Note));
        Assert.Equal(("BEAMS_BLUE", 52), (beam.Type, beam.Note));
        history.Undo();
        Assert.Equal(("FOG_GREEN", 24), (fog.Type, fog.Note));
        history.Redo();
        Assert.Equal("FOG_RED", fog.Type);
        Assert.Null(ShowlightEdits.SetType(project, [fog], "FOG_RED", null));
    }

    [Fact]
    public void Drag_MovesTheCarriedCues_AsOneStep_KeepingTimeOrder()
    {
        var (project, history) = NewProject();
        var a = Cue(0, "FOG_GREEN");
        var b = Cue(4, "BEAMS_BLUE");
        var c = Cue(8, "FOG_RED");
        foreach (var cue in new[] { a, b, c }) project.Showlights.Add(cue);

        var drag = new ShowlightDrag(project.Showlights, [a]);
        drag.Preview(new FractionalPosition(6));
        Assert.Equal(new FractionalPosition(0), a.Position); // nothing changes before the drop
        Assert.True(history.Do(drag.Commit(project.Showlights, null)!));

        Assert.Equal([b, a, c], project.Showlights);
        Assert.Equal(new FractionalPosition(6), a.Position);
        history.Undo();
        Assert.Equal([a, b, c], project.Showlights);
        Assert.Equal(new FractionalPosition(0), a.Position);
        history.Redo();
        Assert.Equal(new FractionalPosition(6), a.Position);
    }

    [Fact]
    public void Drag_IsClampedAtZero_AndRefusesToStackTwoCuesOfOneLane()
    {
        var (project, _) = NewProject();
        var a = Cue(2, "FOG_GREEN");
        var b = Cue(6, "FOG_RED");
        var beam = Cue(4, "BEAMS_BLUE");
        foreach (var cue in new[] { a, beam, b }) project.Showlights.Add(cue);

        var drag = new ShowlightDrag(project.Showlights, [a]);
        Assert.Equal(new FractionalPosition(-2), drag.Preview(new FractionalPosition(-5)));
        Assert.Equal(new FractionalPosition(2), drag.Preview(new FractionalPosition(2))); // onto a beam: fine
        Assert.Equal(new FractionalPosition(2), drag.Preview(new FractionalPosition(4))); // onto the other fog: refused
        Assert.Null(new ShowlightDrag(project.Showlights, [a]).Commit(project.Showlights, null));
    }
}
