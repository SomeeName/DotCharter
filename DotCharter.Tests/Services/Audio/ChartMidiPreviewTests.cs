using DotCharter.Tone.Audio.Abstractions;
using DotCharter.Tone.Audio.Midi;
using DotCharter.Tests.Services.Tempo;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The chart MIDI preview lifted out of <c>JuceAudioPlaybackService</c>: which
///     notes a tick sends, at what pitch, velocity and channel, and that a flush releases them.
///     A plain (non-engine) MIDI device and no render anchor, so every event goes out at once.
/// </summary>
public sealed class ChartMidiPreviewTests
{
    private const double Bpm = 120.0;

    private static ChartMidiPreview Preview(bool ample = false) => new(() => null, () => false, () => ample);

    private static Arrangement Guitar() => new() { ArrangementType = ArrangementType.Lead };

    private static GuitarNote NoteAt(int stringIndex, int fret, int beat, bool accent = false) => new()
    {
        StringIndex = stringIndex,
        Fret = fret,
        Position = new FractionalPosition(beat),
        Sustain = FractionalPosition.Zero,
        Accent = accent,
    };

    // Runs ticks at the given times over the same chart; the first tick opens the window.
    private static void Run(ChartMidiPreview preview, RecordingMidiOutput output, Arrangement arrangement,
        IList<GuitarNote> notes, IList<BeatMarker> beats, params double[] ticksMs)
    {
        IList<Chord> chords = [];
        foreach (var t in ticksMs)
        {
            var legato = preview.PrepareScan(notes, chords, arrangement, beats);
            preview.Tick(output, t, 1.0, anchor: null, notes, chords, arrangement.Capo, Bpm, beats, null, legato);
        }
    }

    [Fact]
    public void ADueNote_GoesOutOnce_AtItsPitch_OnChannelZero()
    {
        var beats = BeatGridFixtures.Even(8, Bpm);
        var arrangement = Guitar();
        var note = NoteAt(0, 3, 1);
        var atMs = note.GetTimeMs(beats);
        var pitches = new MidiStringPitches();
        pitches.Refresh(arrangement);
        var output = new RecordingMidiOutput();

        Run(Preview(), output, arrangement, [note], beats, atMs - 5, atMs + 1, atMs + 5);

        var on = Assert.Single(output.NoteOns);
        Assert.Equal((0, pitches.MidiFor(0, 3, 0), 100), on);
    }

    [Fact]
    public void AnAccentedNote_IsPlayedHarder()
    {
        var beats = BeatGridFixtures.Even(8, Bpm);
        var note = NoteAt(1, 5, 1, accent: true);
        var atMs = note.GetTimeMs(beats);
        var output = new RecordingMidiOutput();

        Run(Preview(), output, Guitar(), [note], beats, atMs - 5, atMs + 1);

        Assert.Equal(120, Assert.Single(output.NoteOns).Velocity);
    }

    [Fact]
    public void ANoteBeforeTheWindow_IsNotSent()
    {
        var beats = BeatGridFixtures.Even(8, Bpm);
        var note = NoteAt(2, 0, 1);
        var atMs = note.GetTimeMs(beats);
        var output = new RecordingMidiOutput();

        Run(Preview(), output, Guitar(), [note], beats, atMs + 1, atMs + 10);

        Assert.Empty(output.NoteOns);
    }

    [Fact]
    public void Flush_ReleasesTheSoundingNote()
    {
        var beats = BeatGridFixtures.Even(8, Bpm);
        var note = NoteAt(0, 3, 1);
        var atMs = note.GetTimeMs(beats);
        var output = new RecordingMidiOutput();
        var preview = Preview();
        Run(preview, output, Guitar(), [note], beats, atMs - 5, atMs + 1);
        var on = Assert.Single(output.NoteOns);
        Assert.Empty(output.NoteOffs);

        preview.Flush(output);

        Assert.Contains((on.Channel, on.Note), output.NoteOffs);
    }

    [Theory]
    [InlineData(MuteType.None, HarmonicType.None, 24, 100)]
    [InlineData(MuteType.Palm, HarmonicType.None, 26, 64)]
    [InlineData(MuteType.Full, HarmonicType.None, 26, 1)]
    [InlineData(MuteType.Palm, HarmonicType.Pinch, 23, 100)]
    [InlineData(MuteType.None, HarmonicType.Normal, 25, 100)]
    public void AmpleKeyswitch_FollowsTheManualsMap(MuteType mute, HarmonicType harmonic, int note, int velocity)
    {
        var ks = ChartMidiPreview.AmpleArticulationKeyswitch(mute, harmonic);

        Assert.Equal(new MidiKeyswitch(15, (byte)note, (byte)velocity, 23, 30), ks);
    }

    private sealed class RecordingMidiOutput : IMidiOutput
    {
        public List<(int Channel, int Note, int Velocity)> NoteOns { get; } = [];
        public List<(int Channel, int Note)> NoteOffs { get; } = [];
        public bool IsOpen => true;
        public void Open() { }
        public void Close() { }
        public void NoteOn(int channel, int note, int velocity) => NoteOns.Add((channel, note, velocity));
        public void NoteOff(int channel, int note) => NoteOffs.Add((channel, note));
        public void ProgramChange(int channel, int program) { }
        public void ChannelVolume(int channel, int level) { }
        public void AllSoundOff(int channel) { }
        public void Dispose() { }
    }
}
