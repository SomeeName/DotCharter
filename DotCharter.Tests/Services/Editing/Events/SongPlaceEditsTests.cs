using DotCharter.Services.Editing.Events;

namespace DotCharter.Tests.Services.Editing.Events;

/// <summary>
///     #1517, the v3 Song area's place edits: a section or tone change is a moment of the song, so an edit reaches every
///     arrangement with that name at that time; each is ONE undo step that undoes cleanly.
/// </summary>
public sealed class SongPlaceEditsTests
{
    [Fact]
    public void AddSection_StampsEveryArrangement_KeepingAPhraseAlreadyThere_AndUndoesInOneStep()
    {
        var project = Project();
        var before = ChartProjectCloner.Clone(project);
        var at = At(project, 6000);
        project.Arrangements[1].EventPoints.Add(new EventPoint { Position = at, Phrase = "riff" });
        before = ChartProjectCloner.Clone(project);

        var name = SongPlaceEdits.NewSectionName(project);
        var history = Do(SongPlaceEdits.AddSection(project, at, name));

        Assert.Equal("section", name);
        Assert.All(project.Arrangements, a => Assert.Contains(a.EventPoints, e => e.Position.Equals(at) && e.Section == "section"));
        Assert.Equal("riff", project.Arrangements[1].EventPoints.Single(e => e.Position.Equals(at)).Phrase);
        Assert.Equal("section2", SongPlaceEdits.NewSectionName(project));
        UndoesToBefore(history, before, project);
    }

    [Fact]
    public void MoveSection_LeavesThePhraseBehind_AndLandsOnTheTarget_InEveryArrangement()
    {
        var project = Project();
        var before = ChartProjectCloner.Clone(project);
        var to = At(project, 3000);

        var history = Do(SongPlaceEdits.MoveSection(project, "chorus", 2000, to));

        foreach (var arrangement in project.Arrangements)
        {
            Assert.DoesNotContain(arrangement.EventPoints, e => e.Section == "chorus" && SongPlaceEdits.IsAt(e.Position, project.Beats, 2000));
            Assert.Equal("chorus", arrangement.EventPoints.Single(e => e.Position.Equals(to)).Section);
            Assert.Equal("chorus", arrangement.EventPoints.Single(e => SongPlaceEdits.IsAt(e.Position, project.Beats, 2000)).Phrase);
        }

        UndoesToBefore(history, before, project);
    }

    [Fact]
    public void DeleteSectionPlace_TakesOffOnlyThatPlace()
    {
        var project = Project();
        var before = ChartProjectCloner.Clone(project);

        var history = Do(SongPlaceEdits.DeleteSectionPlace(project, "verse", 4000));

        foreach (var arrangement in project.Arrangements)
        {
            Assert.Single(arrangement.EventPoints, e => e.Section == "verse");
            Assert.DoesNotContain(arrangement.EventPoints, e => SongPlaceEdits.IsAt(e.Position, project.Beats, 4000));
        }

        UndoesToBefore(history, before, project);
    }

    [Fact]
    public void ToneChange_Moves_Switches_AndDeletes_AsOneStepEach()
    {
        var project = Project();
        var before = ChartProjectCloner.Clone(project);
        var lead = project.Arrangements[0];

        var move = Do(SongPlaceEdits.MoveToneChange(project, "lead", 4000, At(project, 5000)));
        Assert.True(SongPlaceEdits.IsAt(lead.ToneChanges.Single().Position, project.Beats, 5000));
        UndoesToBefore(move, before, project);

        var change = Do(SongPlaceEdits.SwitchToneChange(project, "lead", 4000, "clean"));
        Assert.Equal("clean", lead.ToneChanges.Single().ToneName);
        UndoesToBefore(change, before, project);

        var delete = Do(SongPlaceEdits.DeleteToneChange(project, "lead", 4000));
        Assert.Empty(lead.ToneChanges);
        UndoesToBefore(delete, before, project);

        Assert.Null(SongPlaceEdits.AddToneChange(lead, lead.ToneChanges[0].Position, "clean"));
        var add = Do(SongPlaceEdits.AddToneChange(lead, At(project, 7000), "clean"));
        Assert.Equal(2, lead.ToneChanges.Count);
        UndoesToBefore(add, before, project);
    }

    [Fact]
    public void MovePhrase_MovesTheMarker_AndAnImportedIteration_KeepingTheListInOrder()
    {
        var project = Project();
        var lead = project.Arrangements[0];
        lead.Phrases.Add("solo");
        lead.PhraseIterations.Add(new PhraseIteration(At(project, 1000), 0));
        lead.PhraseIterations.Add(new PhraseIteration(At(project, 2500), 0));
        var before = ChartProjectCloner.Clone(project);

        var history = Do(SongPlaceEdits.MovePhrase(lead, project.Beats, "solo", 1000, At(project, 3500)));
        Assert.Equal([2500.0, 3500.0], lead.PhraseIterations.Select(i => i.Position.GetPositionMs(project.Beats)));
        UndoesToBefore(history, before, project);

        var marker = Do(SongPlaceEdits.MovePhrase(lead, project.Beats, "chorus", 2000, At(project, 2500)));
        Assert.Equal("chorus", lead.EventPoints.Single(e => SongPlaceEdits.IsAt(e.Position, project.Beats, 2500)).Phrase);
        Assert.Equal("", lead.EventPoints.Single(e => SongPlaceEdits.IsAt(e.Position, project.Beats, 2000)).Phrase);
        UndoesToBefore(marker, before, project);
    }

    private static HistoryService Do(IChartAction? action)
    {
        Assert.NotNull(action);
        var history = new HistoryService(new FakeAppLogger());
        Assert.True(history.Do(action));
        return history;
    }

    private static void UndoesToBefore(HistoryService history, ChartProject before, ChartProject project)
    {
        history.Undo();
        Assert.False(history.CanUndo, "the edit must be ONE undo step");
        Assert.Empty(DeepCompare.Diff("project", before, project, new HashSet<string>()));
    }

    private static FractionalPosition At(ChartProject project, double ms) => TimelineMath.PositionFromMs(ms, project.Beats);

    /// <summary>Two arrangements with verse (1 s, 4 s) and chorus (2 s, section and phrase on one marker), and a change to "lead" at 4 s.</summary>
    private static ChartProject Project()
    {
        var project = new ChartProject();
        for (var i = 0; i < 24; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500.0, IsMeasure = i % 4 == 0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4 });
        foreach (var name in new[] { "Lead", "Rhythm" })
        {
            var arrangement = new Arrangement { Name = name };
            arrangement.EventPoints.Add(new EventPoint { Position = At(project, 1000), Section = "verse" });
            arrangement.EventPoints.Add(new EventPoint { Position = At(project, 2000), Section = "chorus", Phrase = "chorus" });
            arrangement.EventPoints.Add(new EventPoint { Position = At(project, 4000), Section = "verse" });
            project.Arrangements.Add(arrangement);
        }

        project.Arrangements[0].ToneChanges.Add(new ToneChange { Position = At(project, 4000), ToneName = "lead" });
        return project;
    }
}
