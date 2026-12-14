using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     Inspector v2's view of a real chart: the selected chord reads back as a snapshot, and Apply writes
///     through the Inspector's own staged edit path as one undo step.
/// </summary>
public sealed class InspectorSoundSourceTests
{
    private static InspectorSoundSource Source(ChordLadderFixture f, SoundSection section = SoundSection.Technique,
        IReadOnlyList<ArrangementIssue>? issues = null)
    {
        f.Selection.SelectedChords.Remove(f.Second);
        var sections = InspectorStagedPagesTests.ChordTechniqueSections();
        sections.ChooseCommand.Execute(section);
        var queue = new SoundQueueViewModel(() => f.Arrangement, () => f.Arrangement.Levels[0], () => [], () => issues ?? [],
            f.Selection, _ => { }, FakeLocalization.English(), _ => (ChordNamingOptions.Default, DoubleStopNameOptions.Default));
        var grip = new GripInspectorViewModel(f.Editor, f.State, f.History, FakeLocalization.English(), sections, f.Panel);
        return new InspectorSoundSource(f.Editor, f.History, InspectorStagedEditsTests.Engine(f), grip, queue);
    }

    [Fact]
    public void TheSelectedChord_ReadsBack_StringByString()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        var sound = source.Current;
        Assert.Equal(SoundKind.Chord, sound.Kind);
        Assert.Equal(f.Arrangement.Tuning.Length, sound.Strings.Count);
        foreach (var note in f.First.ChordNotes) Assert.Equal(note.Fret, sound.Strings[note.StringIndex].Fret);
    }

    [Fact]
    public void ApplyingAMute_WritesItOnTheChord_AsOneUndoStep()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        f.Choose(ChordApplyRung.ThisChord);
        var played = f.First.ChordNotes[0].StringIndex;

        var wrote = source.Apply([new PendingEdit(new PendingKey(PendingFields.Mute, played), 0, (int)MuteType.Palm)]);

        Assert.True(wrote);
        Assert.Equal(MuteType.Palm, f.First.ChordNotes[0].Mute);
        Assert.Single(f.History.GetUndoSteps());
        Assert.Equal((int)MuteType.Palm, source.Current.Strings[played].Mute);
    }

    [Fact]
    public void AStagedAnchorMove_MovesTheAnchorInForce_WithTheTechniques_AsOneUndoStep()
    {
        var f = new ChordLadderFixture();
        var anchor = new FretAnchor(FractionalPosition.Zero, 3);
        f.Arrangement.Levels[0].Anchors.Add(anchor);
        using var source = Source(f);
        f.Choose(ChordApplyRung.ThisChord);
        Assert.Equal(3, source.Current.AnchorFret);
        var played = f.First.ChordNotes[0].StringIndex;

        var wrote = source.Apply([
            new PendingEdit(new PendingKey(PendingFields.Anchor, null), 3, 1),
            new PendingEdit(new PendingKey(PendingFields.Mute, played), 0, (int)MuteType.Palm)
        ]);

        Assert.True(wrote);
        Assert.Equal(1, anchor.Fret);
        Assert.Equal(MuteType.Palm, f.First.ChordNotes[0].Mute);
        Assert.Single(f.History.GetUndoSteps());
        f.History.Undo();
        Assert.Equal(3, anchor.Fret);
        Assert.Equal(MuteType.None, f.First.ChordNotes[0].Mute);
    }

    [Fact]
    public void TheDenseTablesTechniques_ReadBack_AndApplyAsOneUndoStep()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        f.Choose(ChordApplyRung.ThisChord);
        var note = f.First.ChordNotes[0];
        note.Tremolo = true;
        Assert.True(Source(f).Current.Strings[note.StringIndex].Techniques.Tremolo);

        var wrote = source.Apply([
            new PendingEdit(new PendingKey(PendingFields.Harmonic, note.StringIndex), 0, (int)HarmonicType.Pinch),
            new PendingEdit(new PendingKey(PendingFields.Vibrato, note.StringIndex), 0, 1)
        ]);

        Assert.True(wrote);
        Assert.Equal(HarmonicType.Pinch, note.Harmonic);
        Assert.True(note.Vibrato);
        Assert.Single(f.History.GetUndoSteps());
        Assert.Equal((int)HarmonicType.Pinch, source.Current.Strings[note.StringIndex].Techniques.Harmonic);
    }

    [Fact]
    public void TheSlideTargetSlideIgnoreAndPassOther_ReadBack_AndApplyAsOneUndoStep()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        f.Choose(ChordApplyRung.ThisChord);
        var note = f.First.ChordNotes[0];
        var at = note.StringIndex;
        var slideTo = note.Fret + 2;

        var wrote = source.Apply([
            new PendingEdit(new PendingKey(PendingFields.SlideTo, at), null, slideTo),
            new PendingEdit(new PendingKey(PendingFields.Slide, at), 0, 1),
            new PendingEdit(new PendingKey(PendingFields.Ignore, at), 0, 1),
            new PendingEdit(new PendingKey(PendingFields.PassOther, at), 0, 1)
        ]);

        Assert.True(wrote);
        Assert.Equal(slideTo, note.SlideTo);
        Assert.True(note.UnpitchedSlide);
        Assert.True(note.Ignore);
        // Pass other belongs to the whole chord.
        Assert.True(f.First.PassOtherNotes);
        Assert.Single(f.History.GetUndoSteps());
        var read = source.Current.Strings[at].Techniques;
        Assert.Equal((slideTo, true, true, true), (read.SlideTo, read.Slide, read.Ignore, read.PassOther));
    }

    [Fact]
    public void ANotesPickAndLength_ReadBack_AndApplyAsOneUndoStep()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        var note = new GuitarNote { Position = new FractionalPosition(20), StringIndex = 1, Fret = 5 };
        f.Arrangement.Levels[0].Notes.Add(note);
        f.Selection.SelectedChords.Clear();
        f.Selection.SelectedNotes.Add(note);
        Assert.Equal(0, source.Current.Length);

        var wrote = source.Apply([
            new PendingEdit(new PendingKey(PendingFields.Pick, 1), 0, (int)PickDirectionType.Up),
            new PendingEdit(new PendingKey(PendingFields.Length), 0, 6)
        ]);

        Assert.True(wrote);
        Assert.Equal(PickDirectionType.Up, note.PickDirection);
        // Six steps of a quarter-beat grid (the engine's divisor) are a beat and a half.
        Assert.Equal(new FractionalPosition(new Fraction(3, 2)), note.Sustain);
        Assert.Single(f.History.GetUndoSteps());
        Assert.Equal((int)PickDirectionType.Up, source.Current.Strings[1].Techniques.Pick);
        Assert.Equal(6, source.Current.Length);
    }

    [Fact]
    public void SeveralSounds_ReadTheirSelection_AndApplyMovesAndSetOnAll()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        var note = new GuitarNote { Position = new FractionalPosition(20), StringIndex = 1, Fret = 5 };
        f.Arrangement.Levels[0].Notes.Add(note);
        f.Selection.SelectedNotes.Add(note);
        var fretBefore = f.First.ChordNotes.Select(n => n.Fret).ToList();
        Assert.Equal(new SoundSelection(1, 1, f.Arrangement.Tuning.Length - f.First.ChordNotes.Min(n => n.StringIndex),
            f.First.ChordNotes.MinBy(n => n.StringIndex)!.Fret, source.Current.Selection!.FirstTime, 0), source.Current.Selection);

        var wrote = source.Apply([
            new PendingEdit(new PendingKey(PendingFields.MoveFret), 0, 1),
            new PendingEdit(new PendingKey(PendingFields.AllMute), null, (int)MuteType.Palm),
            new PendingEdit(new PendingKey(PendingFields.AllAccent), null, 1)
        ]);

        Assert.True(wrote);
        Assert.Equal(6, note.Fret);
        Assert.Equal(fretBefore.Select(fr => fr + 1), f.First.ChordNotes.Select(n => n.Fret));
        Assert.Equal(MuteType.Palm, note.Mute);
        Assert.True(note.Accent);
        Assert.True(f.First.Accent);
    }

    /// <summary>The design's Slide row over several sounds: Unpitched and Pitched set the kind of the slides already there
    /// (a sound without one passes it by), Off removes them; the Selection section counts the selection's findings.</summary>
    [Fact]
    public void SeveralSounds_SetTheSlideKind_RemoveSlides_AndCountTheirFindings()
    {
        var f = new ChordLadderFixture();
        var sliding = new GuitarNote { Position = new FractionalPosition(20), StringIndex = 1, Fret = 5, SlideTo = 7 };
        var still = new GuitarNote { Position = new FractionalPosition(24), StringIndex = 2, Fret = 5 };
        var finding = new ArrangementIssue(ArrangementIssueType.ToneChangeOnNote, "I30", 0, Note: sliding);
        using var source = Source(f, issues: [finding, finding with { Note = new GuitarNote() }]);
        f.Arrangement.Levels[0].Notes.Add(sliding);
        f.Arrangement.Levels[0].Notes.Add(still);
        f.Selection.SelectedChords.Clear();
        f.Selection.SelectedNotes.Add(sliding);
        f.Selection.SelectedNotes.Add(still);
        Assert.Equal(1, source.Current.Selection!.Findings);

        Assert.True(source.Apply([new PendingEdit(new PendingKey(PendingFields.AllSlide), null, 2)]));
        Assert.True(sliding.UnpitchedSlide);
        Assert.Equal(7, sliding.SlideTo);
        Assert.False(still.UnpitchedSlide);

        Assert.True(source.Apply([new PendingEdit(new PendingKey(PendingFields.AllSlide), null, 0)]));
        Assert.Null(sliding.SlideTo);
    }

    [Fact]
    public void ASettingsSave_MovesTheInspector_AndShowsTheSavedLayout()
    {
        var f = new ChordLadderFixture();
        var config = new FakeConfigurationService();
        var state = new ProjectState();
        using var panel = new InspectorSoundV2Panel(Source(f), config, FakeLocalization.English(), state);
        var side = new SideInspectorViewModel(() => config.AppConfig, () => { });
        panel.FollowDock(side);
        Assert.False(panel.Layouts.IsV2);

        config.AppConfig.InspectorAtSide = true;
        config.AppConfig.InspectorSideLayout = "A";
        state.InspectorLayoutRevision++;

        Assert.True(side.IsAtSide);
        Assert.Equal(InspectorDock.Side, panel.Layouts.Dock);
        Assert.Equal("A", panel.Layouts.Selected.Key);
    }

    [Fact]
    public void ApplyingAGhost_WritesItOnTheHandShape_AndReadsBack()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f, SoundSection.Shape);
        var played = f.First.ChordNotes.First(n => n.Fret > 0).StringIndex;
        Assert.False(source.Current.Strings[played].Ghost);

        var wrote = source.Apply([new PendingEdit(new PendingKey(PendingFields.Ghost, played), 0, 1)]);

        Assert.True(wrote);
        Assert.True(source.Current.Strings[played].Ghost);
        Assert.Single(f.History.GetUndoSteps());
    }

    [Fact]
    public void AnotherSelection_RaisesChanged_AndReadsAsSeveralSounds()
    {
        var f = new ChordLadderFixture();
        using var source = Source(f);
        var raised = 0;
        source.Changed += () => raised++;
        f.Selection.SelectedChords.Add(f.Second);
        Assert.True(raised > 0);
        Assert.Equal(SoundKind.Multi, source.Current.Kind);
    }
}
