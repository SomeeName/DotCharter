using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The stem note check on synthetic stems: plucked notes (four partials) and sines at known pitches, read against a
///     chart with one wrong pitch and one wrong octave. Exactly those two are flagged, each with the note the stem plays.
/// </summary>
public sealed class StemNoteCheckTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;
    private const double Gap = 0.5;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A bass line from E1 up to G3, one note every half second.
    private static readonly int[] Played = [28, 33, 38, 40, 43, 45, 48, 50, 52, 55];

    [Fact]
    public void A_wrong_pitch_and_a_wrong_octave_are_the_only_flags_and_name_the_played_note()
    {
        var track = StemPitchTrack.Analyze(Plucks(Played), Rate, ct: Ct);
        var chart = Played.ToArray();
        chart[3] = 42; // the stem plays E2, the chart says F#2
        chart[5] = 33; // the stem plays A2, the chart says A1

        var readings = chart.Select((midi, i) => StemNoteCheck.Check(track, At(i), midi)).ToList();

        var flagged = readings.Select((r, i) => (r, i)).Where(x => x.r.Verdict != StemNoteVerdict.Ok).ToList();
        Assert.Equal([3, 5], flagged.Select(x => x.i));
        Assert.Equal(StemNoteVerdict.Pitch, readings[3].Verdict);
        Assert.Equal(40, readings[3].HeardMidi);
        Assert.Equal(StemNoteVerdict.Octave, readings[5].Verdict);
        Assert.Equal(45, readings[5].HeardMidi);
    }

    [Fact]
    public void A_note_charted_an_octave_too_high_reads_as_the_lower_octave()
    {
        var track = StemPitchTrack.Analyze(Plucks(Played), Rate, ct: Ct);

        var reading = StemNoteCheck.Check(track, At(4), 55); // the stem plays G2

        Assert.Equal(StemNoteVerdict.Octave, reading.Verdict);
        Assert.Equal(43, reading.HeardMidi);
        Assert.True(reading.OctaveDownDb > reading.OwnDb, $"{reading}");
    }

    [Fact]
    public void Pure_sines_are_read_the_same_way()
    {
        var audio = new float[(int)((Played.Length * Gap + 1) * Rate)];
        for (var i = 0; i < Played.Length; i++) AddSine(audio, At(i) / 1000, At(i) / 1000 + 0.4, StemPitchTrack.Hz(Played[i]));
        var track = StemPitchTrack.Analyze(audio, Rate, ct: Ct);

        Assert.All(Played.Select((midi, i) => StemNoteCheck.Check(track, At(i), midi)), r => Assert.Equal(StemNoteVerdict.Ok, r.Verdict));
        Assert.Equal(StemNoteVerdict.Octave, StemNoteCheck.Check(track, At(6), 36).Verdict);
        Assert.Equal(StemNoteVerdict.Pitch, StemNoteCheck.Check(track, At(6), 47).Verdict);
    }

    [Fact]
    public void A_power_chord_fifth_is_no_octave_error_and_silence_says_silent()
    {
        var audio = new float[3 * Rate];
        AnalysisTestSignals.AddPluck(audio, 0.5, StemPitchTrack.Hz(40), 0.6);
        AnalysisTestSignals.AddPluck(audio, 0.5, StemPitchTrack.Hz(47), 0.6);
        var track = StemPitchTrack.Analyze(audio, Rate, ct: Ct);

        Assert.Equal(StemNoteVerdict.Ok, StemNoteCheck.Check(track, 500, 40, [47]).Verdict);
        Assert.Equal(StemNoteVerdict.Ok, StemNoteCheck.Check(track, 500, 47, [40]).Verdict);
        Assert.Equal(StemNoteVerdict.Silent, StemNoteCheck.Check(track, 2500, 40).Verdict);
    }

    /// <summary>One pluck per note, <see cref="Gap" /> apart from 0.25 s.</summary>
    internal static float[] Plucks(IReadOnlyList<int> notes)
    {
        var audio = new float[(int)((notes.Count * Gap + 1) * Rate)];
        for (var i = 0; i < notes.Count; i++) AnalysisTestSignals.AddPluck(audio, At(i) / 1000, StemPitchTrack.Hz(notes[i]), 0.45);
        return audio;
    }

    /// <summary>The attack of note <paramref name="i" /> in ms.</summary>
    internal static double At(int i) => (0.25 + i * Gap) * 1000;

    private static void AddSine(float[] buffer, double from, double to, double hz)
    {
        for (var i = (int)(from * Rate); i < Math.Min(buffer.Length, (int)(to * Rate)); i++)
            buffer[i] += 0.3f * MathF.Sin((float)(2 * Math.PI * hz * i / Rate));
    }
}
