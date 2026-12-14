using Avalonia;
using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Tests.Analysis;
using DotCharter.UI.Editing.StemPitch;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.Tests.UI.StemPitch;

/// <summary>
///     #1640: the stem pitch lane without a GPU. The note lines (held notes, slides as ramps, slide-ins and slide-outs,
///     bends), where marks sit and which one a click hits, a click selecting the mark's chart note, the lane's stem
///     choice (a lossless stem by arrangement type; none or only Opus says why), and the lane's row in the ribbon.
/// </summary>
public sealed class StemPitchLaneTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    [Fact]
    public void A_held_note_is_a_flat_line_as_long_as_its_sustain_and_a_bare_note_a_short_dash()
    {
        var held = Lines(new StemPitchLineNote(1000, 400, 2, 45));
        Assert.Equal([new StemPitchSegment(1000, 45, 1400, 45, 2)], held);

        var bare = Assert.Single(Lines(new StemPitchLineNote(1000, 0, 2, 45)));
        Assert.Equal(1000 + StemPitchNoteLines.MinLengthMs, bare.Ms1);
    }

    [Fact]
    public void A_pitched_slide_is_one_ramp_from_start_to_end_pitch_never_a_jump()
    {
        var slide = Assert.Single(Lines(new StemPitchLineNote(1000, 500, 1, 45, SlideToMidi: 50)));
        Assert.Equal(new StemPitchSegment(1000, 45, 1500, 50, 1), slide);
    }

    [Fact]
    public void An_unpitched_slide_out_and_a_slide_in_are_short_ramps_at_the_ends()
    {
        var outward = Lines(new StemPitchLineNote(1000, 600, 0, 45, SlideToMidi: 40, UnpitchedSlide: true));
        Assert.Equal(2, outward.Count);
        Assert.Equal(new StemPitchSegment(1000, 45, 1600 - StemPitchNoteLines.ShortRampMs, 45, 0), outward[0]);
        Assert.Equal(new StemPitchSegment(1600 - StemPitchNoteLines.ShortRampMs, 45, 1600, 40, 0), outward[1]);

        var below = Lines(new StemPitchLineNote(1000, 600, 0, 45, SlideIn: SlideInDirection.FromBelow));
        Assert.Equal(new StemPitchSegment(1000, 43, 1000 + StemPitchNoteLines.ShortRampMs, 45, 0), below[0]);
        Assert.Equal(new StemPitchSegment(1000 + StemPitchNoteLines.ShortRampMs, 45, 1600, 45, 0), below[1]);

        var named = Lines(new StemPitchLineNote(1000, 600, 0, 45, SlideIn: SlideInDirection.FromAbove, SlideInMidi: 49));
        Assert.Equal(49, named[0].Pitch0);
    }

    [Fact]
    public void A_bend_follows_its_curve_and_holds_its_last_pitch()
    {
        var bend = Lines(new StemPitchLineNote(1000, 800, 3, 55, Bends: [(1000, 0), (1200, 2), (1400, 2), (1600, 0)]));

        Assert.Equal(new StemPitchSegment(1000, 55, 1200, 57, 3), bend[0]);
        Assert.Equal(new StemPitchSegment(1200, 57, 1400, 57, 3), bend[1]);
        Assert.Equal(new StemPitchSegment(1400, 57, 1600, 55, 3), bend[2]);
        Assert.Equal(new StemPitchSegment(1600, 55, 1800, 55, 3), bend[^1]);
    }

    [Fact]
    public void A_mark_sits_at_its_time_on_its_row_and_a_click_near_it_hits_it()
    {
        var g = new StemPitchLaneGeometry();
        g.Set(100, 120, 40, 63, 1000, 0.2); // 24 rows of 5 px
        StemPitchMark[] marks = [new(StemPitchMarkKind.WrongPitch, 2000, 45, 43, 0), new(StemPitchMarkKind.ExtraPluck, 2500, 50, 50, -1)];

        var centre = g.MarkCentre(marks[0]);
        Assert.Equal(200, centre.X, 3);
        Assert.Equal(100 + (63 + 0.5 - 45) * 5, centre.Y, 3);
        Assert.Equal(45, g.PitchAt(centre.Y), 6);
        Assert.Equal(2000, g.MsAt(centre.X), 6);

        Assert.Equal(0, g.MarkAt(marks, centre + new Point(4, -3)));
        Assert.Equal(1, g.MarkAt(marks, g.MarkCentre(marks[1])));
        Assert.Equal(-1, g.MarkAt(marks, centre + new Point(20, 0)));
    }

    [Fact]
    public async Task A_click_on_a_wrong_pitch_mark_selects_its_chart_note()
    {
        using var temp = new TempFolder();
        var (lane, project, arrangement, notes) = Song(temp, "guitar.wav", [40, 45, 44, 47]);
        var level = arrangement.Levels[0];

        lane.Update(project, arrangement, level, project.Beats, 1, temp.ProjectPath, "");
        await WaitForReads(lane);

        Assert.Equal(StemPitchLaneStatus.Ready, lane.Status);
        Assert.Equal("guitar", lane.StemName);
        Assert.NotNull(lane.Map);
        var mark = Assert.Single(lane.Marks, m => m.Kind == StemPitchMarkKind.WrongPitch);
        Assert.Equal(43, mark.HeardMidi);

        lane.Geometry.Set(100, 200, lane.Rows.Low, lane.Rows.High, 0, 0.2);
        var hit = lane.MarkAt(lane.Geometry.MarkCentre(mark));
        Assert.True(hit >= 0);
        var selection = new SelectionService();
        selection.SelectedNotes.Add(notes[0]);

        Assert.True(lane.SelectMark(hit, selection));
        Assert.Same(notes[2], Assert.Single(selection.SelectedNotes));
    }

    [Fact]
    public async Task Without_a_lossless_stem_the_lane_says_why()
    {
        using var temp = new TempFolder();
        var (lane, project, arrangement, _) = Song(temp, "guitar.opus", [40]);
        lane.Update(project, arrangement, arrangement.Levels[0], project.Beats, 1, temp.ProjectPath, "");
        await WaitForReads(lane);
        Assert.Equal(StemPitchLaneStatus.OpusOnly, lane.Status);
        Assert.Contains("guitar", lane.Message(FakeLocalization.English()));
        Assert.Null(lane.Map);

        var (none, noStems, noArrangement, _) = Song(temp, null, [40]);
        none.Update(noStems, noArrangement, noArrangement.Levels[0], noStems.Beats, 1, temp.ProjectPath, "");
        Assert.Equal(StemPitchLaneStatus.NoStem, none.Status);
        Assert.NotEmpty(none.Message(FakeLocalization.English()));
        Assert.Equal("bass", StemPitchLane.PreferredStem(ArrangementType.Bass));
        Assert.Equal("guitar", StemPitchLane.PreferredStem(ArrangementType.Rhythm));
    }

    [Fact]
    public void The_lane_is_its_own_row_under_the_tempo_lane_with_a_splitter_on_its_bottom_edge()
    {
        var off = new RibbonVisibility().BuildLayout();
        Assert.False(off.ShowStemPitch);

        var on = new RibbonVisibility { ShowStemPitch = true, StemPitchHeight = 200 }.BuildLayout();
        Assert.True(on.ShowStemPitch);
        Assert.Equal(on.TempoY + on.TempoHeight, on.StemPitchY);
        Assert.Equal(200, on.StemPitchHeight);
        Assert.Equal(off.TotalHeight + 200, on.TotalHeight, 3);
        Assert.True(on.IsInStemPitchLane(on.StemPitchY + 10));
        Assert.False(on.IsInTempoLane(on.StemPitchY + 10));
        Assert.True(on.IsOnStemPitchSplitter(on.StemPitchY + 199));
        Assert.False(on.IsOnStemPitchSplitter(on.StemPitchY + 100));

        Assert.Equal(RibbonLayout.MinStemPitchHeight, new RibbonVisibility { ShowStemPitch = true, StemPitchHeight = 5 }.BuildLayout().StemPitchHeight);
        Assert.Equal(180, StemPitchHeightDragGesture.HeightFor(140, 300, 340));
        Assert.Equal(RibbonLayout.MaxStemPitchHeight, StemPitchHeightDragGesture.HeightFor(140, 300, 3000));

        var stacked = RibbonLaneRules.Compose(new RibbonVisibility { ShowStemPitch = true }, new RibbonContent(1, true, true, false), isStacked: true);
        Assert.False(stacked.ShowStemPitch);
    }

    private static List<StemPitchSegment> Lines(StemPitchLineNote note)
    {
        var lines = new List<StemPitchSegment>();
        StemPitchNoteLines.Build(note, lines);
        return lines;
    }

    internal static async Task WaitForReads(StemPitchLane lane)
    {
        for (var i = 0; i < 4; i++) await lane.Idle;
    }

    // A guitar arrangement whose notes start where StemNoteCheckTests.Plucks plays [40, 45, 43, 47, ...], with the
    // stem file (decoded as those plucks) declared under the given name.
    internal static (StemPitchLane Lane, ChartProject Project, Arrangement Arrangement, List<GuitarNote> Notes) Song(TempFolder temp, string? stemFile,
        int[] chart, int[]? played = null, int stringIndex = 0)
    {
        var audio = StemNoteCheckTests.Plucks(played ?? [40, 45, 43, 47]);
        var lane = new StemPitchLane(new StemPitchTrackStore(_ => (audio, Rate)), action => action());
        var project = new ChartProject();
        for (var k = 0; k < 16; k++) project.Beats.Add(new BeatMarker { Time = StemNoteCheckTests.At(k), Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = k % 4 == 0 });
        if (stemFile is not null)
        {
            var path = Path.Combine(temp.Path, stemFile);
            File.WriteAllBytes(path, [1, 2, 3, 4]);
            project.Stems.Add(new Stem { Name = Path.GetFileNameWithoutExtension(stemFile), Path = path });
        }

        var arrangement = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);
        var notes = new List<GuitarNote>();
        for (var i = 0; i < chart.Length; i++)
        {
            var open = SoundingPitch.SoundingMidiFor(arrangement, stringIndex, 0)!.Value;
            var note = new GuitarNote { Position = new FractionalPosition(i), StringIndex = stringIndex, Fret = chart[i] - open, Sustain = new FractionalPosition(new Fraction(1, 2)) };
            notes.Add(note);
            level.Notes.Add(note);
        }

        return (lane, project, arrangement, notes);
    }

    internal sealed class TempFolder : IDisposable
    {
        public TempFolder() => Directory.CreateDirectory(Path);

        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dc-stem-pitch-lane-" + Guid.NewGuid().ToString("N"));

        public string ProjectPath => System.IO.Path.Combine(Path, "project.dcproj");

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, true);
            }
            catch (IOException)
            {
                // A test host still holding the file leaves the temp folder behind.
            }
        }
    }
}
