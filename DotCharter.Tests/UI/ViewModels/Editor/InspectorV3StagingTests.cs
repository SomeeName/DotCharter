using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     Inspector v3 over the real staged engine: a bend curve drawn in its Bends section stages like every other field
///     (the footer counts it, Esc or its × drops it, Apply writes it with the rest as one undo step), and a chord's
///     Apply reaches this chord alone or, with "All N uses", every use of its shape, whatever the Classic Inspector last
///     chose.
/// </summary>
public sealed class InspectorV3StagingTests
{
    [Fact]
    public void ANoteBendPreset_Stages_AndApplyWritesItWithTheRestAsOneUndoStep()
    {
        var (f, panel, pages, note) = NoteSetup();
        var editor = pages.Bends.BuildEditor(note, null, () => note.Position, () => note.EndPosition);

        editor.PresetBendCommand.Execute(null);

        Assert.Empty(note.BendValues);
        Assert.Empty(f.History.GetUndoSteps());
        Assert.NotEmpty(pages.Engine.BendStrings);
        Assert.True(panel.Sound.HasPending);
        Assert.Contains(panel.Sound.PendingItems, i => i.Text.Contains("new curve", StringComparison.Ordinal));
        Assert.StartsWith("Bend ", panel.Sound.Shape.BendsSummary, StringComparison.Ordinal);
        Assert.False(panel.Sound.Shape.IsBendsEmpty);

        panel.Sound.Edits.Set(new PendingKey(PendingFields.Mute, note.StringIndex), (int)MuteType.Palm);
        panel.Sound.ApplyCommand.Execute(null);

        Assert.Contains(note.BendValues, v => v.Step > 0);
        Assert.Equal(MuteType.Palm, note.Mute);
        Assert.Single(f.History.GetUndoSteps());
    }

    [Fact]
    public void Escape_DropsAStagedBend_AndNothingIsWritten()
    {
        var (f, panel, pages, note) = NoteSetup();
        var editor = pages.Bends.BuildEditor(note, null, () => note.Position, () => note.EndPosition);
        editor.PresetBendCommand.Execute(null);
        Assert.True(panel.Sound.HasPending);

        Assert.True(panel.Sound.HandleKey(SoundKey.Escape));

        Assert.False(panel.Sound.HasPending);
        Assert.Empty(pages.Engine.BendStrings);
        Assert.Empty(pages.Bends.Editor!.Points);
        panel.Sound.ApplyStayCommand.Execute(null);
        Assert.Empty(note.BendValues);
        Assert.Empty(f.History.GetUndoSteps());
    }

    [Fact]
    public void ApplyOnAChord_WritesThisChordAlone_EvenWhenClassicLastChoseEveryUse()
    {
        var f = new ChordLadderFixture();
        f.Choose(ChordApplyRung.EveryUse);
        var (panel, _) = ChordPanel(f);
        var played = f.First.ChordNotes[0].StringIndex;

        panel.Sound.Edits.Set(new PendingKey(PendingFields.Mute, played), (int)MuteType.Palm);
        panel.Sound.ApplyStayCommand.Execute(null);

        Assert.Equal(MuteType.Palm, f.First.ChordNotes[0].Mute);
        Assert.Equal(MuteType.None, f.Second.ChordNotes[0].Mute);
        Assert.Equal(ChordApplyRung.EveryUse, f.Panel.ApplyRung);
    }

    [Fact]
    public void AllUses_WritesEveryUseOfTheShape_AndShiftEnterDoesTheSame()
    {
        var f = new ChordLadderFixture();
        f.Choose(ChordApplyRung.ThisChord);
        var (panel, _) = ChordPanel(f);
        var played = f.First.ChordNotes[0].StringIndex;
        Assert.True(panel.Sound.Footer.ShowsAllUses);

        panel.Sound.Edits.Set(new PendingKey(PendingFields.Mute, played), (int)MuteType.Palm);
        Assert.True(panel.Sound.HandleKey(SoundKey.Enter, shift: true));

        Assert.Equal(MuteType.Palm, f.First.ChordNotes[0].Mute);
        Assert.Equal(MuteType.Palm, f.Second.ChordNotes[0].Mute);
        Assert.Single(f.History.GetUndoSteps());
        Assert.Equal(ChordApplyRung.ThisChord, f.Panel.ApplyRung);
    }

    [Fact]
    public void AChordBend_IsDrawnOnTheStringTheInspectorPicked()
    {
        var f = new ChordLadderFixture();
        var (panel, pages) = ChordPanel(f);
        var top = f.First.ChordNotes.MaxBy(n => n.StringIndex)!;
        top.Sustain = new FractionalPosition(1);

        panel.Sound.SelectStringCommand.Execute(top.StringIndex);
        pages.Bends.Editor!.PresetBendCommand.Execute(null);

        Assert.Equal([top.StringIndex], pages.Engine.BendStrings);
        panel.Sound.ApplyStayCommand.Execute(null);
        Assert.Contains(top.BendValues, v => v.Step > 0);
        Assert.All(f.First.ChordNotes.Where(n => n != top), n => Assert.Empty(n.BendValues));
    }

    private static (ChordLadderFixture F, InspectorSoundV2Panel Panel, InspectorStagedPages Pages, GuitarNote Note) NoteSetup()
    {
        var f = new ChordLadderFixture();
        var note = InspectorStagedEditsTests.AddNote(f, 20, 5);
        note.Sustain = new FractionalPosition(1);
        var (panel, pages) = Panel(f);
        f.Selection.SelectedChords.Clear();
        f.Selection.SelectedNotes.Add(note);
        return (f, panel, pages, note);
    }

    private static (InspectorSoundV2Panel Panel, InspectorStagedPages Pages) ChordPanel(ChordLadderFixture f)
    {
        f.Selection.SelectedChords.Remove(f.Second);
        var result = Panel(f);
        Assert.True(result.Panel.Sound.IsChord);
        if (result.Pages.Bends.Editor is null)
        {
            var target = f.First.ChordNotes[0];
            result.Pages.Bends.BuildEditor(f.First, target.StringIndex, () => f.First.Position, () => f.First.Position + target.Sustain);
        }
        return result;
    }

    /// <summary>The Inspector's wiring with a v3 layout on the bottom dock: one engine under the pages and the v3 source.</summary>
    private static (InspectorSoundV2Panel Panel, InspectorStagedPages Pages) Panel(ChordLadderFixture f)
    {
        var sections = InspectorStagedPagesTests.ChordTechniqueSections();
        var queue = new SoundQueueViewModel(() => f.Arrangement, () => f.Arrangement.Levels[0], () => [], () => [],
            f.Selection, _ => { }, FakeLocalization.English(), _ => (ChordNamingOptions.Default, DoubleStopNameOptions.Default));
        // These cases are about the staged path: the editor setting "Stage Inspector edits until Apply" is on.
        var engine = InspectorStagedEditsTests.Engine(f, applyStep: true);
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
