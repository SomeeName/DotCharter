using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1532 point 7: in the v3 layouts every Inspector edit is written the moment it is made, as its own undo step, over
///     the real staged engine and the app's sound source: each control (fret, finger, ghost, every technique, a bend, the
///     chord's name and its Frets code) changes the chart at once and adds exactly one undo step; typing a two-digit
///     fret is one step; and the editor setting "Stage Inspector edits until Apply" brings the staged bar back.
/// </summary>
public sealed class InspectorV3ImmediateEditTests
{
    public static TheoryData<string> ChordControls() =>
    [
        "fret", "finger", "ghost", "mute", "legato", "harmonic", "accent", "tremolo", "vibrato", "linkNext", "slideTo",
        "slide", "passOther", "ignore", "bend", "name", "frets"
    ];

    [Theory]
    [MemberData(nameof(ChordControls))]
    public void EachChordControl_ChangesTheChartAtOnce_AsExactlyOneUndoStep(string control)
    {
        var f = new ChordLadderFixture();
        var (panel, pages) = ChordPanel(f, stages: false);
        var sound = panel.Sound;
        var played = f.First.ChordNotes.MaxBy(n => n.StringIndex)!.StringIndex;
        var before = Dump(f, f.First);

        Act(sound, pages, f, control, played);

        Assert.False(sound.HasPending, $"{control}: the edit is still staged");
        Assert.False(sound.ShowsStagedBar);
        Assert.NotEqual(before, Dump(f, f.First));
        Assert.Single(f.History.GetUndoSteps());
    }

    [Fact]
    public void ANoteFretFingerAndTechnique_AreEachTheirOwnUndoStep()
    {
        var (f, panel, _, note) = NoteSetup(stages: false);
        var sound = panel.Sound;

        sound.SetCellCommand.Execute(new SoundCellPick(PendingFields.Fret, note.StringIndex, 1));
        Assert.Equal(6, note.Fret);
        Assert.Single(f.History.GetUndoSteps());

        sound.SetMuteCommand.Execute((int)MuteType.Palm);
        Assert.Equal(MuteType.Palm, note.Mute);
        Assert.Equal(2, f.History.GetUndoSteps().Count);

        sound.SetCellCommand.Execute(new SoundCellPick(PendingFields.Vibrato, note.StringIndex, 1));
        Assert.True(note.Vibrato);
        Assert.Equal(3, f.History.GetUndoSteps().Count);
    }

    [Fact]
    public void TypingATwoDigitFret_IsOneUndoStep()
    {
        var (f, panel, _, note) = NoteSetup(stages: false);
        var sound = panel.Sound;
        sound.SelectStringCommand.Execute(note.StringIndex);

        Assert.True(sound.HandleKey(SoundKey.Digit, 1));
        Assert.Empty(f.History.GetUndoSteps());
        Assert.True(sound.HandleKey(SoundKey.Digit, 2));

        Assert.Equal(12, note.Fret);
        Assert.Single(f.History.GetUndoSteps());
    }

    [Fact]
    public void TheStagingSetting_BringsTheStagedBarBack_AndNothingIsWrittenUntilApply()
    {
        var f = new ChordLadderFixture();
        var (panel, _) = ChordPanel(f, stages: true);
        var sound = panel.Sound;
        var played = f.First.ChordNotes[0].StringIndex;
        Assert.True(sound.StagesEdits);

        sound.SetCellCommand.Execute(new SoundCellPick(PendingFields.Accent, played, 1));

        Assert.True(sound.ShowsStagedBar);
        Assert.False(f.First.Accent);
        Assert.Empty(f.History.GetUndoSteps());
        sound.ApplyStayCommand.Execute(null);
        Assert.True(f.First.Accent);
        Assert.Single(f.History.GetUndoSteps());

        // Switched off, the next edit goes straight into the chart.
        f.State.InspectorApplyStep = false;
        Assert.False(sound.StagesEdits);
        sound.SetCellCommand.Execute(new SoundCellPick(PendingFields.Tremolo, played, 1));
        Assert.True(f.First.ChordNotes[0].Tremolo);
        Assert.Equal(2, f.History.GetUndoSteps().Count);
    }

    [Fact]
    public void AllUses_IsASwitchForTheNextEdits()
    {
        var f = new ChordLadderFixture();
        f.Choose(ChordApplyRung.ThisChord);
        var (panel, _) = ChordPanel(f, stages: false);
        var sound = panel.Sound;
        sound.SelectStringCommand.Execute(f.First.ChordNotes[0].StringIndex);
        Assert.True(sound.Footer.ShowsAllUses);

        sound.Footer.ToggleAllUsesCommand.Execute(null);
        sound.SetMuteCommand.Execute((int)MuteType.Palm);

        Assert.Equal(MuteType.Palm, f.First.ChordNotes[0].Mute);
        Assert.Equal(MuteType.Palm, f.Second.ChordNotes[0].Mute);
        Assert.Single(f.History.GetUndoSteps());
        Assert.True(sound.Footer.AllUsesOn);
    }

    private static void Act(InspectorSoundViewModel sound, InspectorStagedPages pages, ChordLadderFixture f, string control, int s)
    {
        switch (control)
        {
            case "fret":
                sound.SetCellCommand.Execute(new SoundCellPick(PendingFields.Fret, s, 1));
                break;
            case "finger":
                sound.SetCellCommand.Execute(new SoundCellPick(PendingFields.Finger, s, 4));
                break;
            case "ghost":
                sound.ToggleGhostCommand.Execute(s);
                break;
            case "mute":
                sound.SelectStringCommand.Execute(s);
                sound.SetMuteCommand.Execute((int)MuteType.Palm);
                break;
            case "legato":
                sound.SelectStringCommand.Execute(s);
                sound.SetLegatoCommand.Execute((int)HopoType.HammerOn);
                break;
            case "harmonic":
                sound.SetCellCommand.Execute(new SoundCellPick(PendingFields.Harmonic, s, (int)HarmonicType.Normal));
                break;
            case "slideTo":
                sound.SetCellCommand.Execute(new SoundCellPick(PendingFields.SlideTo, s, 1));
                break;
            case "bend":
                var top = f.First.ChordNotes.Single(n => n.StringIndex == s);
                top.Sustain = new FractionalPosition(1);
                sound.SelectStringCommand.Execute(s);
                pages.Bends.Editor!.PresetBendCommand.Execute(null);
                break;
            case "name":
                sound.Options.SetNameCommand.Execute("A5 power");
                break;
            case "frets":
                var frets = Enumerable.Range(0, 6).Select(i => f.First.ChordNotes.FirstOrDefault(n => n.StringIndex == i)?.Fret).ToList();
                frets[s] = (frets[s] ?? 0) + 2;
                sound.Shape.TypeFretsCommand.Execute(InspectorSoundShape.CodeOf(frets));
                break;
            default:
                sound.SetCellCommand.Execute(new SoundCellPick(control, s, 1));
                break;
        }
    }

    /// <summary>What the chart holds for <paramref name="chord" />: its template's name, frets, fingers and ghosts, the hand
    ///     shape's ghosts, and every string's techniques and bend.</summary>
    private static string Dump(ChordLadderFixture f, Chord chord)
    {
        var template = f.Arrangement.ChordTemplates.FirstOrDefault(t => t.Id == chord.TemplateId);
        var shape = template is null ? "-" : $"{template.Name}|{string.Join(",", template.Frets.OrderBy(p => p.Key))}|" +
                                             $"{string.Join(",", template.Fingers.OrderBy(p => p.Key))}|{template.GhostMask}";
        return $"{chord.TemplateId}|{shape}|{f.Bar.GhostMask}|{chord.Accent}{chord.PassOtherNotes}{chord.Ignore}|" + string.Join(";", chord.ChordNotes.OrderBy(n => n.StringIndex)
            .Select(n => $"{n.StringIndex}:{n.Fret}:{n.Mute}:{n.Hopo}:{n.Harmonic}:{n.Accent}{n.Tremolo}{n.Vibrato}{n.LinkNext}" +
                         $"{n.UnpitchedSlide}{n.Ignore}:{n.SlideTo}:{n.BendValues.Count}"));
    }

    private static (ChordLadderFixture F, InspectorSoundV2Panel Panel, InspectorStagedPages Pages, GuitarNote Note) NoteSetup(bool stages)
    {
        var f = new ChordLadderFixture();
        var note = InspectorStagedEditsTests.AddNote(f, 20, 5);
        note.Sustain = new FractionalPosition(1);
        var (panel, pages) = Panel(f, stages);
        f.Selection.SelectedChords.Clear();
        f.Selection.SelectedNotes.Add(note);
        return (f, panel, pages, note);
    }

    private static (InspectorSoundV2Panel Panel, InspectorStagedPages Pages) ChordPanel(ChordLadderFixture f, bool stages)
    {
        f.Selection.SelectedChords.Remove(f.Second);
        var result = Panel(f, stages);
        Assert.True(result.Panel.Sound.IsChord);
        if (result.Pages.Bends.Editor is null)
        {
            var target = f.First.ChordNotes[0];
            result.Pages.Bends.BuildEditor(f.First, target.StringIndex, () => f.First.Position, () => f.First.Position + target.Sustain);
        }
        return result;
    }

    /// <summary>The Inspector's wiring with a v3 layout on the bottom dock: one engine under the pages and the v3 source.</summary>
    private static (InspectorSoundV2Panel Panel, InspectorStagedPages Pages) Panel(ChordLadderFixture f, bool stages)
    {
        var sections = InspectorStagedPagesTests.ChordTechniqueSections();
        var queue = new SoundQueueViewModel(() => f.Arrangement, () => f.Arrangement.Levels[0], () => [], () => [],
            f.Selection, _ => { }, FakeLocalization.English(), _ => (ChordNamingOptions.Default, DoubleStopNameOptions.Default));
        var engine = InspectorStagedEditsTests.Engine(f, applyStep: stages);
        var pages = new InspectorStagedPages(engine, f.Editor, f.History, f.State, FakeLocalization.English(), sections, queue, () => 4, f.Panel);
        var grip = new GripInspectorViewModel(f.Editor, f.State, f.History, FakeLocalization.English(), sections, f.Panel);
        var source = new InspectorSoundSource(f.Editor, f.History, engine, grip, queue);
        var config = new FakeConfigurationService();
        config.AppConfig.InspectorBottomLayout = "A";
        var panel = new InspectorSoundV2Panel(source, config, FakeLocalization.English(), new ProjectState());
        panel.FollowDock(new SideInspectorViewModel(() => config.AppConfig, () => { }));
        Assert.True(panel.Layouts.IsV2);
        return (panel, pages);
    }
}
