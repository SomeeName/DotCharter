using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1651: a hand shape selected on its own is shown like a chord (named in the head, its grip editable), never as
///     "Nothing selected"; and the Chord library lists identical grips once.
/// </summary>
public sealed class InspectorHandShapeSelectionTests
{
    private static InspectorSoundSource Source(ChordLadderFixture f)
    {
        f.Selection.ClearSelections();
        f.Selection.SelectedHandShapes.Add(f.Bar);
        var sections = InspectorStagedPagesTests.ChordTechniqueSections();
        var queue = new SoundQueueViewModel(() => f.Arrangement, () => f.Arrangement.Levels[0], () => [], () => [],
            f.Selection, _ => { }, FakeLocalization.English(), _ => (ChordNamingOptions.Default, DoubleStopNameOptions.Default));
        var grip = new GripInspectorViewModel(f.Editor, f.State, f.History, FakeLocalization.English(), sections, f.Panel);
        return new InspectorSoundSource(f.Editor, f.History, InspectorStagedEditsTests.Engine(f), grip, queue);
    }

    [Fact]
    public void AHandShapeAlone_IsShownAsAGrip_NamedInTheHead()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        var sound = source.Current;

        Assert.Equal(SoundKind.Chord, sound.Kind);
        Assert.True(sound.IsHandShape);
        var template = f.Arrangement.FindChordTemplate(f.Bar.TemplateId)!;
        Assert.Equal(template.Name, sound.Name);
        foreach (var (index, fret) in template.Frets) Assert.Equal(fret, sound.Strings[index].Fret);
        Assert.Equal("Hand shape", SoundHeadText.Title(sound, FakeLocalization.English()));
    }

    [Fact]
    public void AGhostSetOnASelectedHandShape_IsWritten()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        var template = f.Arrangement.FindChordTemplate(f.Bar.TemplateId)!;
        var played = template.Frets.Keys.First();

        var wrote = source.Apply([new PendingEdit(new PendingKey(PendingFields.Ghost, played), 0, 1)]);

        Assert.True(wrote);
        Assert.True(source.Current.Strings[played].Ghost);
    }

    [Fact]
    public void ThreeIdenticalTemplates_AreOneLibraryRow()
    {
        var f = new ChordLadderFixture();
        var sections = new SoundSectionsViewModel();
        var queue = new SoundQueueViewModel(() => f.Arrangement, () => f.Arrangement.Levels[0], () => [], () => [],
            f.Selection, _ => { }, FakeLocalization.English(), _ => (ChordNamingOptions.Default, DoubleStopNameOptions.Default));
        using var library = new ChordLibraryViewModel(f.Editor, f.Panel, sections, queue, f.History, FakeLocalization.English(), () => 0) { Post = a => a() };
        library.Refresh();
        var before = library.Entries.Count;
        var source = f.Arrangement.ChordTemplates.First(t => t.Name == "A5");
        var next = f.Arrangement.ChordTemplates.Max(t => t.Id) + 1;
        for (var i = 0; i < 2; i++)
        {
            var copy = source.Clone();
            copy.Id = next + i;
            f.Arrangement.ChordTemplates.Add(copy);
        }

        library.Refresh();

        Assert.Equal(before, library.Entries.Count);
        Assert.Equal(3, library.Entries.Single(e => e.Name == "A5").Members.Count);
    }
}
