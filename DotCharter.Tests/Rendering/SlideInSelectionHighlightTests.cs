using DotCharter.Rendering.Data;
using DotCharter.Rendering.Data.Render;
using DotCharter.UI.Controls;

namespace DotCharter.Tests.Rendering;

/// <summary>
///     #1423: the 3D preview draws a slide-in as copies (a start note and the moved note or chord, see
///     <see cref="RocksmithSlideIns.Sounding" />). Selecting the chart's own note, chord or hand shape must still
///     highlight what is drawn for it, the same way <see cref="Preview3DRenderDriver" /> hands the selection to the
///     frame snapshot, and a chart edit that rebuilds the copies must not drop the highlight.
/// </summary>
public sealed class SlideInSelectionHighlightTests
{
    private static readonly List<BeatMarker> Beats =
        [.. Enumerable.Range(0, 32).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    private sealed class Chart
    {
        public readonly GuitarNote Marked = new()
        {
            Position = new FractionalPosition(2), Fret = 5, StringIndex = 1, Sustain = new FractionalPosition(1),
            SlideIn = SlideInDirection.FromBelow
        };

        public readonly GuitarNote Plain = new() { Position = new FractionalPosition(8), Fret = 3, StringIndex = 2 };
        public readonly Chord Chord = new() { Position = new FractionalPosition(4), TemplateId = 0 };
        public readonly HandShape Shape = new() { Position = new FractionalPosition(4), EndPosition = new FractionalPosition(6), TemplateId = 0 };
        public readonly List<GuitarNote> Notes;
        public readonly List<Chord> Chords;
        public readonly List<HandShape> Shapes;

        public Chart()
        {
            Chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 7, Sustain = new FractionalPosition(1), SlideIn = SlideInDirection.FromAbove });
            Chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 7, Sustain = new FractionalPosition(1) });
            (Notes, Chords, Shapes) = ([Marked, Plain], [Chord], [Shape]);
        }
    }

    private static FrameSnapshot Draw(Chart chart, SoundingLevelCache cache, long revision, long selectionVersion)
    {
        var level = cache.Get(chart.Notes, chart.Chords, chart.Shapes, capo: 0, revision);
        var selected = cache.Selection([chart.Marked], [chart.Chord], [chart.Shape], selectionVersion);
        var ctx = new SnapshotUpdateContext
        {
            ActiveBeats = Beats,
            ActiveNotes = level.Notes, NoteStart = 0, NoteEnd = level.Notes.Count - 1,
            ActiveChords = level.Chords, ChordStart = 0, ChordEnd = level.Chords.Count - 1,
            ActiveHandShapes = level.HandShapes, HandShapeStart = 0, HandShapeEnd = level.HandShapes.Count - 1,
            SelectedNotes = selected.Notes,
            SelectedChords = selected.Chords,
            SelectedHandShapes = selected.HandShapes,
            SelectionVersion = selected.Version
        };
        var snapshot = new FrameSnapshot();
        FrameSnapshot.BuildSnapshot(0, 10_000, 0, snapshot, ctx, []);
        return snapshot;
    }

    private static void AssertHighlighted(FrameSnapshot s)
    {
        // Drawn: the note's start note and moved note, the chord's start note on string 0, and the plain note.
        Assert.Equal(4, s.NoteCount);
        for (var i = 0; i < s.NoteCount; i++)
        {
            var plain = s.Notes[i].StringIndex == 2;
            Assert.Equal(!plain, (s.Notes[i].Flags & NoteFlags.IsSelected) != 0);
        }

        Assert.Equal(1, s.ChordCount);
        Assert.True((s.Chords[0].Flags & ChordFlags.IsSelected) != 0, "the moved chord is not highlighted");
        Assert.True(s.HandShapeCount > 0);
        Assert.All(s.HandShapes.Take(s.HandShapeCount), h => Assert.True(h.IsSelected, "the moved hand shape is not highlighted"));
    }

    [Fact]
    public void SelectedSlideIns_AreHighlightedInTheirDrawnForm()
    {
        var chart = new Chart();

        AssertHighlighted(Draw(chart, new SoundingLevelCache(), revision: 1, selectionVersion: 3));

        Assert.Equal(SlideInDirection.FromBelow, chart.Marked.SlideIn);
        Assert.Equal(new FractionalPosition(2), chart.Marked.Position);
        Assert.Equal(new FractionalPosition(4), chart.Chord.Position);
    }

    [Fact]
    public void AChartEdit_RebuildsTheCopies_AndKeepsTheHighlight()
    {
        var chart = new Chart();
        var cache = new SoundingLevelCache();
        var first = cache.Get(chart.Notes, chart.Chords, chart.Shapes, capo: 0, revision: 1);
        var before = cache.Selection([chart.Marked], [chart.Chord], [chart.Shape], selectionVersion: 3);

        // Same selection version, new history revision: new copies, so the snapshot must see a new version.
        var second = cache.Get(chart.Notes, chart.Chords, chart.Shapes, capo: 0, revision: 2);
        var after = cache.Selection([chart.Marked], [chart.Chord], [chart.Shape], selectionVersion: 3);

        Assert.NotSame(first, second);
        Assert.NotEqual(before.Version, after.Version);
        Assert.Contains(second.Chords[0], after.Chords);
        AssertHighlighted(Draw(chart, cache, revision: 3, selectionVersion: 3));
    }
}
