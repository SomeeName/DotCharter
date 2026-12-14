using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     Apply in a v2 layout writes every staged field whichever Classic section was last picked.
///     The chord's frets, fingers and ghosts go through the Shape page's grip, which idles while another
///     section shows; Apply used to find it idle and drop those edits without a word.
/// </summary>
public sealed class InspectorV2ApplyAnySectionTests
{
    public static TheoryData<InspectorDock, SoundSection> DocksAndSections()
    {
        var data = new TheoryData<InspectorDock, SoundSection>();
        foreach (var dock in new[] { InspectorDock.Bottom, InspectorDock.Side })
        {
            foreach (var section in new[] { SoundSection.Technique, SoundSection.Bends, SoundSection.Findings })
                data.Add(dock, section);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(DocksAndSections))]
    public void AChordFret_IsWritten_WhicheverClassicSectionWasPicked(InspectorDock dock, SoundSection section)
    {
        var f = new ChordLadderFixture();
        using var panel = Panel(f, dock, section);
        var played = f.First.ChordNotes[1].StringIndex;
        var fret = f.First.ChordNotes[1].Fret + 1;

        Apply(panel, new PendingKey(PendingFields.Fret, played), fret);

        Assert.Equal(fret, f.First.ChordNotes.Single(n => n.StringIndex == played).Fret);
        Assert.Single(f.History.GetUndoSteps());
    }

    [Theory]
    [MemberData(nameof(DocksAndSections))]
    public void AChordFinger_IsWritten_WhicheverClassicSectionWasPicked(InspectorDock dock, SoundSection section)
    {
        var f = new ChordLadderFixture();
        using var panel = Panel(f, dock, section);
        var played = f.First.ChordNotes[2].StringIndex;
        var finger = f.Arrangement.FindChordTemplate(f.First.TemplateId)!.GetFinger(played) == 4 ? 3 : 4;

        Apply(panel, new PendingKey(PendingFields.Finger, played), finger);

        Assert.Equal(finger, f.Arrangement.FindChordTemplate(f.First.TemplateId)!.GetFinger(played));
        Assert.Single(f.History.GetUndoSteps());
    }

    [Theory]
    [MemberData(nameof(DocksAndSections))]
    public void AChordGhost_IsWritten_WhicheverClassicSectionWasPicked(InspectorDock dock, SoundSection section)
    {
        var f = new ChordLadderFixture();
        using var panel = Panel(f, dock, section);
        var played = f.First.ChordNotes.First(n => n.Fret > 0).StringIndex;
        Assert.False(Ghost(f, played));

        Apply(panel, new PendingKey(PendingFields.Ghost, played), 1);

        Assert.True(Ghost(f, played));
        Assert.Single(f.History.GetUndoSteps());
    }

    [Theory]
    [MemberData(nameof(DocksAndSections))]
    public void AChordTechnique_IsWritten_WhicheverClassicSectionWasPicked(InspectorDock dock, SoundSection section)
    {
        var f = new ChordLadderFixture();
        f.Choose(ChordApplyRung.ThisChord);
        using var panel = Panel(f, dock, section);
        var played = f.First.ChordNotes[0].StringIndex;

        Apply(panel, new PendingKey(PendingFields.Mute, played), (int)MuteType.Palm);

        Assert.Equal(MuteType.Palm, f.First.ChordNotes[0].Mute);
        Assert.Single(f.History.GetUndoSteps());
    }

    [Theory]
    [MemberData(nameof(DocksAndSections))]
    public void ANotesFretFingerAndTechnique_AreWritten_WhicheverClassicSectionWasPicked(InspectorDock dock, SoundSection section)
    {
        var f = new ChordLadderFixture();
        var note = InspectorStagedEditsTests.AddNote(f, 20, 5);
        using var panel = Panel(f, dock, section);
        f.Selection.SelectedChords.Clear();
        f.Selection.SelectedNotes.Add(note);

        Apply(panel, (new PendingKey(PendingFields.Fret, note.StringIndex), 7), (new PendingKey(PendingFields.Finger, note.StringIndex), 2),
            (new PendingKey(PendingFields.Mute, note.StringIndex), (int)MuteType.Palm));

        Assert.Equal(7, note.Fret);
        Assert.Equal(2, note.LeftHandFinger);
        Assert.Equal(MuteType.Palm, note.Mute);
        Assert.Single(f.History.GetUndoSteps());
    }

    public static TheoryData<InspectorDock, SoundSection> DocksAndEverySection()
    {
        var data = DocksAndSections();
        data.Add(InspectorDock.Bottom, SoundSection.Shape);
        data.Add(InspectorDock.Side, SoundSection.Shape);
        return data;
    }

    [Theory]
    [MemberData(nameof(DocksAndEverySection))]
    public void TechniquesWithAFretFingerAndGhost_AreOneUndoStep_AndOneUndoRestoresThemAll(InspectorDock dock, SoundSection section)
    {
        var f = new ChordLadderFixture();
        f.Choose(ChordApplyRung.ThisChord);
        using var panel = Panel(f, dock, section);
        var muted = f.First.ChordNotes[0];
        var moved = f.First.ChordNotes[1];
        var fingered = f.First.ChordNotes[2].StringIndex;
        var fret = moved.Fret + 1;
        var template = f.Arrangement.FindChordTemplate(f.First.TemplateId)!;
        var finger = template.GetFinger(fingered) == 4 ? 3 : 4;
        var before = f.Fingerprints();
        var templatesBefore = f.TemplateSnapshot();
        var shapesBefore = f.Arrangement.Levels[0].HandShapes.Select(h => h.Clone()).ToList();

        Apply(panel, (new PendingKey(PendingFields.Mute, muted.StringIndex), (int)MuteType.Palm),
            (new PendingKey(PendingFields.Vibrato, moved.StringIndex), 1),
            (new PendingKey(PendingFields.Fret, moved.StringIndex), fret),
            (new PendingKey(PendingFields.Finger, fingered), finger),
            (new PendingKey(PendingFields.Ghost, muted.StringIndex), 1));

        Assert.Equal(MuteType.Palm, muted.Mute);
        Assert.True(moved.Vibrato);
        Assert.Equal(fret, moved.Fret);
        Assert.Equal(finger, f.Arrangement.FindChordTemplate(f.First.TemplateId)!.GetFinger(fingered));
        Assert.True(Ghost(f, muted.StringIndex));
        Assert.Single(f.History.GetUndoSteps());

        f.History.Undo();

        Assert.Empty(f.History.GetUndoSteps());
        Assert.Empty(f.ChangedSince(before));
        Assert.Equal(MuteType.None, muted.Mute);
        Assert.False(moved.Vibrato);
        Assert.False(Ghost(f, muted.StringIndex));
        f.AssertNoTemplateChanged(templatesBefore);
        Assert.Equal(shapesBefore.Select(h => (h.TemplateId, h.GhostMask)), f.Arrangement.Levels[0].HandShapes.Select(h => (h.TemplateId, h.GhostMask)));
    }

    private static void Apply(InspectorSoundV2Panel panel, PendingKey key, int value) => Apply(panel, (key, value));

    /// <summary>Stages edits the way a v2 layout does and presses its Apply.</summary>
    private static void Apply(InspectorSoundV2Panel panel, params (PendingKey Key, int? Value)[] edits)
    {
        panel.Sound.Edits.Set(edits);
        Assert.Equal(edits.Length, panel.Sound.Edits.Count);
        panel.Sound.ApplyCommand.Execute(null);
        Assert.Equal(0, panel.Sound.Edits.Count);
    }

    private static bool Ghost(ChordLadderFixture f, int index)
    {
        var shape = f.Arrangement.Levels[0].HandShapes.First(h => h.Covers(f.First.Position));
        return shape.IsGhost(f.Arrangement.FindChordTemplate(shape.TemplateId)!, index);
    }

    /// <summary>
    ///     The Inspector's wiring around one selected chord, with <paramref name="section" /> the Classic section last
    ///     picked and a v2 layout on <paramref name="dock" />.
    /// </summary>
    private static InspectorSoundV2Panel Panel(ChordLadderFixture f, InspectorDock dock, SoundSection section)
    {
        f.Selection.SelectedChords.Remove(f.Second);
        var sections = InspectorStagedPagesTests.ChordTechniqueSections();
        sections.ChooseCommand.Execute(section);
        Assert.Equal(section, sections.Section);
        var queue = new SoundQueueViewModel(() => f.Arrangement, () => f.Arrangement.Levels[0], () => [], () => [],
            f.Selection, _ => { }, FakeLocalization.English(), _ => (ChordNamingOptions.Default, DoubleStopNameOptions.Default));
        var grip = new GripInspectorViewModel(f.Editor, f.State, f.History, FakeLocalization.English(), sections, f.Panel);
        var source = new InspectorSoundSource(f.Editor, f.History, InspectorStagedEditsTests.Engine(f), grip, queue);
        var config = new FakeConfigurationService();
        config.AppConfig.InspectorAtSide = dock == InspectorDock.Side;
        config.AppConfig.InspectorBottomLayout = "A";
        config.AppConfig.InspectorSideLayout = "A";
        var panel = new InspectorSoundV2Panel(source, config, FakeLocalization.English(), new ProjectState());
        panel.FollowDock(new SideInspectorViewModel(() => config.AppConfig, () => { }));
        Assert.Equal(dock, panel.Layouts.Dock);
        Assert.True(panel.Layouts.IsV2);
        return panel;
    }
}
