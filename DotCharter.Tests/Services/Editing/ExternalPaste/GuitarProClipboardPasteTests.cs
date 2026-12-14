using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.ExternalPaste;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Targets;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.ExternalPaste;

/// <summary>
///     #1203: Ctrl+V of a Guitar Pro copy. Guitar Pro puts a temporary <c>.mid</c> on
///     the clipboard; its notes are placed by beats on the chart's own grid from the
///     cursor, with strings and frets chosen near the chart's hand position, as one
///     undo step. The chart's own clipboard keeps priority until the system
///     clipboard changes, and a Guitar Pro FILE goes to the tab import.
/// </summary>
public sealed class GuitarProClipboardPasteTests : IDisposable
{
    private const int Q = SyntheticMidiClip.TicksPerQuarter;

    // Beats 0-7 at 120 BPM (500 ms), from beat 8 on at 240 BPM (250 ms).
    private const double CursorMs = 3000; // beat 6

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-tests-1203-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task NotesLandOnTheChartsBeats_AcrossATempoChange()
    {
        var h = new Harness(_dir);
        h.Files.Paths = [h.WriteClip(new SyntheticMidiClip()
            .Note(45, 0, Q)
            .Note(50, Q, Q)
            .Note(52, 2 * Q, Q).Note(57, 2 * Q, Q)
            .Note(59, 2 * Q + Q / 2, Q / 2)
            .Note(60, 4 * Q, Q))];

        var result = await h.Paste.TryPasteAsync(CursorMs, 4);

        Assert.Equal(ClipboardPasteKind.PastedMidi, result.Kind);
        var onsets = h.Level.Notes.Select(n => n.Position)
            .Concat(h.Level.Chords.Select(c => c.Position))
            .OrderBy(p => p)
            .Select(p => p.GetPositionMs(h.Beats))
            .ToList();
        // Beat 6, 7, 8 (the chord), 8.5 and 10: the clip's quarters are the chart's
        // beats, so the notes after beat 8 follow the faster tempo.
        Assert.Equal([3000.0, 3500.0, 4000.0, 4125.0, 4500.0], onsets);
        Assert.Single(h.Level.Chords);
        Assert.Equal(2, h.Level.Chords[0].ChordNotes.Count);
    }

    [Fact]
    public async Task EveryPastedNoteIsPlayable_AndSoundsTheClipsPitch()
    {
        var h = new Harness(_dir);
        int[] pitches = [40, 52, 64, 67, 76, 47];
        var clip = new SyntheticMidiClip();
        for (var i = 0; i < pitches.Length; i++) clip.Note(pitches[i], i * Q, Q);
        clip.Note(43, 6 * Q, Q).Note(47, 6 * Q, Q).Note(50, 6 * Q, Q).Note(55, 6 * Q, Q);
        h.Files.Paths = [h.WriteClip(clip)];

        await h.Paste.TryPasteAsync(CursorMs, 4);

        var sounded = h.Level.Notes.Select(n => (n.StringIndex, n.Fret))
            .Concat(h.Level.Chords.SelectMany(c => c.ChordNotes).Select(n => (n.StringIndex, n.Fret)))
            .ToList();
        Assert.Equal(10, sounded.Count);
        Assert.All(sounded, n => Assert.InRange(n.Fret, 0, FretLimits.MaxFret));
        Assert.All(sounded, n => Assert.InRange(n.StringIndex, 0, 5));
        Assert.Equal([40, 43, 47, 47, 50, 52, 55, 64, 67, 76],
            sounded.Select(n => SoundingPitch.MidiFor(h.Arrangement, n.StringIndex, n.Fret)!.Value).Order().ToList());
        Assert.Equal(4, h.Level.Chords.Single().ChordNotes.Select(n => n.StringIndex).Distinct().Count());
    }

    [Fact]
    public async Task OneUndoRestoresTheChart()
    {
        var h = new Harness(_dir);
        h.Files.Paths = [h.WriteClip(new SyntheticMidiClip().Note(45, 0, Q).Note(50, Q, Q).Note(52, Q, Q))];
        var before = h.History.CurrentNodeId;

        await h.Paste.TryPasteAsync(CursorMs, 4);
        Assert.NotEmpty(h.Level.Notes);
        h.History.Undo();

        Assert.Equal(before, h.History.CurrentNodeId);
        Assert.Empty(h.Level.Notes);
        Assert.Empty(h.Level.Chords);
    }

    [Fact]
    public async Task ChartClipboardKeepsPriority_UntilTheSystemClipboardChanges()
    {
        var h = new Harness(_dir);
        h.Files.Paths = [h.WriteClip(new SyntheticMidiClip().Note(45, 0, Q))];
        h.Files.ChangeStamp = 7;
        h.ChartClipboard.Copy([new GuitarNote { Position = new FractionalPosition(1), StringIndex = 0, Fret = 3 }],
            [], [], [], [], []);

        var ownCopyWins = await h.Paste.TryPasteAsync(CursorMs, 4);

        Assert.Equal(ClipboardPasteKind.None, ownCopyWins.Kind);
        Assert.Empty(h.Level.Notes);

        h.Files.ChangeStamp = 8; // copied again in Guitar Pro
        var clipWins = await h.Paste.TryPasteAsync(CursorMs, 4);

        Assert.Equal(ClipboardPasteKind.PastedMidi, clipWins.Kind);
        Assert.Single(h.Level.Notes);
    }

    [Fact]
    public async Task AGuitarProFileOnTheClipboard_OpensTheTabImportOnACopy()
    {
        var h = new Harness(_dir);
        Directory.CreateDirectory(_dir);
        var tab = Path.Combine(_dir, "clip.gp5");
        await File.WriteAllBytesAsync(tab, [1, 2, 3], TestContext.Current.CancellationToken);
        h.Files.Paths = [tab];

        var result = await h.Paste.TryPasteAsync(CursorMs, 4);

        Assert.Equal(ClipboardPasteKind.OpenTabImport, result.Kind);
        Assert.NotEqual(tab, result.TabFilePath);
        File.Delete(tab); // Guitar Pro deletes its temporary file
        Assert.True(File.Exists(result.TabFilePath));
        Assert.Empty(h.Level.Notes);
    }

    [Fact]
    public async Task AClipInAnotherMeter_IsPlacedByBeats_WithAStatusNote_AndTheGridUntouched()
    {
        var h = new Harness(_dir);
        var gridBefore = h.Beats.Select(b => (b.Time, b.Bpm, b.BeatsInMeasure)).ToList();
        h.Files.Paths = [h.WriteClip(new SyntheticMidiClip().WithConductor(3, 4, 190).Note(45, 0, Q).Note(50, Q, Q))];

        await h.Paste.TryPasteAsync(CursorMs, 4);

        Assert.Equal(StatusSeverity.Warning, h.State.MainDisplaySeverity);
        Assert.Contains("3/4, 190 BPM", h.State.MainDisplayMessage, StringComparison.Ordinal);
        Assert.Contains("4/4, 120 BPM", h.State.MainDisplayMessage, StringComparison.Ordinal);
        Assert.Equal(gridBefore, h.Beats.Select(b => (b.Time, b.Bpm, b.BeatsInMeasure)).ToList());
        Assert.Equal([3000.0, 3500.0], h.Level.Notes.Select(n => n.Position.GetPositionMs(h.Beats)).Order().ToList());
    }

    [Fact]
    public async Task APitchBendBecomesABend()
    {
        var h = new Harness(_dir);
        h.Files.Paths = [h.WriteClip(new SyntheticMidiClip()
            .Note(57, 0, 2 * Q).Bend(Q, 1.0).Bend(2 * Q, 0))];

        await h.Paste.TryPasteAsync(CursorMs, 4);

        var note = Assert.Single(h.Level.Notes);
        Assert.Equal([(7.0, 1.0)], note.BendValues.Select(b => (b.Position.DoubleValue, b.Step)).ToList());
        Assert.Equal(2.0, note.Sustain.DoubleValue);
    }

    [Theory]
    [InlineData(null, 5)]
    [InlineData(12, 10)]
    public async Task FretsStayNearTheChartsHandPosition(int? anchorFret, int expectedFret)
    {
        var h = new Harness(_dir);
        if (anchorFret is { } fret) h.Level.Anchors.Add(new FretAnchor(new FractionalPosition(4), fret));
        h.Files.Paths = [h.WriteClip(new SyntheticMidiClip().Note(69, 0, Q))];

        await h.Paste.TryPasteAsync(CursorMs, 4);

        Assert.Equal(expectedFret, Assert.Single(h.Level.Notes).Fret);
    }

    private sealed class Harness
    {
        private readonly string _dir;

        public Harness(string dir)
        {
            _dir = dir;
            var logger = new FakeAppLogger();
            History = new HistoryService(logger);
            var config = new FakeConfigurationService();
            var scope = new EditingScope(State);
            var highway = new HighwayEditingService(State, Selection, History, new StrictCollisionService(),
                config, scope, new EditTargetService(Selection, scope, config), logger, FixedChordNamingPolicy.Default);

            var project = new ChartProject();
            for (var i = 0; i < 32; i++)
            {
                project.Beats.Add(i < 8
                    ? new BeatMarker { Time = i * 500, Bpm = 120, IsMeasure = i % 4 == 0 }
                    : new BeatMarker { Time = 4000 + (i - 8) * 250, Bpm = 240, IsMeasure = i % 4 == 0 });
            }

            Arrangement = new Arrangement { Name = "Lead", StringCount = 6 };
            for (var s = 0; s < 6; s++) Arrangement.TuningPitches.Add(new TuningOffset(0));
            Arrangement.Levels.Add(new ChartLevel());
            project.Arrangements.Add(Arrangement);
            State.ActiveProject = project;
            State.ActiveArrangement = Arrangement;
            State.ActiveLevel = Arrangement.Levels[0];
            Beats = project.Beats;

            ChartClipboard = new ClipboardService(logger);
            Paste = new GuitarProClipboardPaste(Files, ChartClipboard, State,
                new TrackContextRegistry(State, Selection), new TempoService(logger), highway,
                FakeLocalization.English(), logger, Path.Combine(dir, "scratch"));
        }

        public ProjectState State { get; } = new();
        public SelectionService Selection { get; } = new();
        public HistoryService History { get; }
        public Arrangement Arrangement { get; }
        public ChartLevel Level => Arrangement.Levels[0];
        public IList<BeatMarker> Beats { get; }
        public FakeFileSource Files { get; } = new();
        public ClipboardService ChartClipboard { get; }
        public GuitarProClipboardPaste Paste { get; }

        public string WriteClip(SyntheticMidiClip clip)
        {
            Directory.CreateDirectory(_dir);
            var path = Path.Combine(_dir, "Song - 2026-12-03 10-00-00.mid");
            File.WriteAllBytes(path, clip.Build());
            return path;
        }
    }

    private sealed class FakeFileSource : IClipboardFileSource
    {
        public IReadOnlyList<string> Paths { get; set; } = [];
        public long? ChangeStamp { get; set; }

        public Task<IReadOnlyList<string>> GetFilePathsAsync() => Task.FromResult(Paths);
    }
}
