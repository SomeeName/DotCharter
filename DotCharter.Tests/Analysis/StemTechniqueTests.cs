using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The technique hints over synthetic stems: a slide glide, a legato start without an attack, a bend, vibrato and a
///     slide in each reported at their note and nothing at a plain note (#1578); one loud and one soft attack reported as
///     accent and ghost, and a louder phrase not (#1579); bright, sharp attacks told apart from finger plucks as a slap on a
///     low string and a pop on a high one (#1580).
/// </summary>
public sealed class StemTechniqueTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    [Fact]
    public void Each_pitch_technique_is_reported_at_its_note_and_a_plain_note_gets_none()
    {
        var audio = new float[10 * Rate];
        AddTone(audio, 0.5, 1.5, t => t < 0.85 ? 45 : t < 1.0 ? 45 + 2 * (t - 0.85) / 0.15 : 47); // 0 glides into 1 with no attack
        AddTone(audio, 2.5, 1.0, t => t < 0.5 ? 45 : 48); // 3 is a hammer-on: a step with no attack
        AddTone(audio, 4.0, 1.0, t => t < 0.2 ? 45 : t < 0.3 ? 45 + (t - 0.2) / 0.1 : 46); // 4 bends up a half step
        AddTone(audio, 5.5, 1.2, t => t < 0.15 ? 45 : 45 + 0.3 * Math.Sin(2 * Math.PI * 6 * (t - 0.15))); // 5 vibrato at 6 Hz
        AddTone(audio, 7.2, 0.6, t => t < 0.12 ? 43 + 2 * t / 0.12 : 45); // 6 slides in from G2
        AddTone(audio, 8.2, 0.6, _ => 45); // 7 plain
        StemTechniqueNote[] notes =
        [
            new(500, 1000, 45, 1), new(1500, 2000, 47, 1), new(2500, 2500, 45, 1), new(3000, 3500, 48, 1),
            new(4000, 5000, 45, 1), new(5500, 6700, 45, 1), new(7200, 7800, 45, 1), new(8200, 8800, 45, 1)
        ];

        var hints = StemPitchTechniques.Find(StemAnalysis.Analyze(audio, Rate, ct: TestContext.Current.CancellationToken), notes);

        Assert.Equal([(0, StemTechniqueKind.Slide, "to"), (3, StemTechniqueKind.Legato, "hammer-on"), (4, StemTechniqueKind.Bend, "bend"),
            (5, StemTechniqueKind.Vibrato, ""), (6, StemTechniqueKind.Slide, "from-below")], hints.Select(h => (h.Note, h.Kind, h.Detail)).Order());
        Assert.Equal(1, hints.Single(h => h.Note == 0).Target);
        Assert.InRange(hints.Single(h => h.Kind == StemTechniqueKind.Bend).Evidence["peakCents"], 80, 120);
        Assert.InRange(hints.Single(h => h.Kind == StemTechniqueKind.Vibrato).Evidence["rateHz"], 5, 7);
        Assert.All(hints, h => Assert.InRange(h.Confidence, 0.4, 1));
    }

    [Fact]
    public void One_loud_and_one_soft_attack_are_the_accent_and_the_ghost_and_a_louder_phrase_is_neither()
    {
        var audio = new float[12 * Rate];
        var notes = new List<StemTechniqueNote>();
        for (var k = 0; k < 20; k++)
        {
            var phrase = k < 12 ? 0 : 1;
            var amplitude = k == 4 ? 0.9f : k == 8 ? 0.05f : phrase == 1 ? 0.9f : 0.3f;
            AddTone(audio, 0.5 + k * 0.5, 0.45, _ => 45, amplitude, 0.1);
            notes.Add(new StemTechniqueNote(500 + k * 500, 500 + k * 500, 45, 1, Phrase: phrase));
        }

        var hints = StemAttackTechniques.Dynamics(StemAnalysis.Analyze(audio, Rate, ct: TestContext.Current.CancellationToken), notes);

        Assert.Equal([(4, StemTechniqueKind.Accent), (8, StemTechniqueKind.Ghost)], hints.Select(h => (h.Note, h.Kind)).Order());
        Assert.InRange(hints[0].Evidence["deltaDb"], 7, 12);
        Assert.InRange(hints[1].Evidence["deltaDb"], -20, -12);
    }

    [Fact]
    public void Bright_sharp_attacks_are_a_slap_on_a_low_string_and_a_pop_on_a_high_one_and_finger_plucks_neither()
    {
        // A four-string bass: finger plucks on every string, a slap on string 0 and a pop on string 3.
        (int String, int Midi, bool Bright)[] played = [(0, 28, false), (0, 28, true), (1, 33, false), (2, 38, false), (3, 43, false), (3, 43, true)];
        var audio = new float[6 * Rate];
        var notes = new List<StemTechniqueNote>();
        for (var k = 0; k < played.Length; k++)
        {
            var (s, midi, bright) = played[k];
            var start = 0.5 + k * 0.8;
            AddTone(audio, start, 0.7, _ => midi, decay: 0.6);
            if (bright) AddSlap(audio, start);
            notes.Add(new StemTechniqueNote(start * 1000, start * 1000, midi, s));
        }

        var hints = StemAttackTechniques.SlapPop(StemAnalysis.Analyze(audio, Rate, ct: TestContext.Current.CancellationToken), notes, 4);

        Assert.Equal([(1, StemTechniqueKind.Slap), (5, StemTechniqueKind.Pop)], hints.Select(h => (h.Note, h.Kind)));
        Assert.All(hints, h => Assert.True(h.Evidence["brightnessHz"] >= 700 && h.Evidence["sharpnessDb"] >= 6, string.Join(", ", h.Evidence)));
    }

    /// <summary>
    ///     A plucked tone (four partials, 2 ms attack, exponential decay, 5 ms release) whose pitch follows
    ///     <paramref name="midiAt" /> (seconds from its start) with a continuous phase, so a pitch change has no attack.
    /// </summary>
    internal static void AddTone(float[] buffer, double startSeconds, double seconds, Func<double, double> midiAt, float amplitude = 0.3f, double decay = 1.5)
    {
        double[] partials = [1.0, 0.45, 0.28, 0.15];
        var start = (int)(startSeconds * Rate);
        var length = Math.Min((int)(seconds * Rate), buffer.Length - start);
        var phase = 0.0;
        for (var n = 0; n < length; n++)
        {
            var t = (double)n / Rate;
            phase += 2 * Math.PI * DotCharter.Analysis.Features.StemPitchTrack.Hz(midiAt(t)) / Rate;
            var envelope = Math.Exp(-t / decay) * Math.Min(1, t / 0.002) * Math.Min(1, (length - n) / (0.005 * Rate));
            var sample = 0.0;
            for (var h = 0; h < partials.Length; h++) sample += partials[h] * Math.Sin((h + 1) * phase);
            buffer[start + n] += (float)(amplitude * envelope * sample);
        }
    }

    /// <summary>A slap or pop's attack: a bright click (2.5 and 3.7 kHz, 8 ms decay) over a burst of low partials that dies in 20 ms.</summary>
    internal static void AddSlap(float[] buffer, double startSeconds)
    {
        var start = (int)(startSeconds * Rate);
        for (var n = 0; n < (int)(0.1 * Rate) && start + n < buffer.Length; n++)
        {
            var t = (double)n / Rate;
            var click = Math.Exp(-t / 0.008) * (Math.Sin(2 * Math.PI * 2500 * t) + 0.7 * Math.Sin(2 * Math.PI * 3700 * t));
            var thump = Math.Exp(-t / 0.02) * Math.Sin(2 * Math.PI * 180 * t);
            buffer[start + n] += (float)(1.2 * click + 0.8 * thump);
        }
    }
}
