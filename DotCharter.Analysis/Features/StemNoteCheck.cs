using DotCharter.Core.Signal;

namespace DotCharter.Analysis.Features;

/// <summary>What the stem says about one charted note.</summary>
public enum StemNoteVerdict
{
    /// <summary>The stem plays the charted note.</summary>
    Ok,

    /// <summary>The stem plays the same note an octave (or more) away.</summary>
    Octave,

    /// <summary>The stem plays another note.</summary>
    Pitch,

    /// <summary>The stem is silent there, or holds nothing pitched.</summary>
    Silent
}

/// <summary>
///     How a note is checked: <see cref="DelayMs" /> after the attack the frame is read; a semitone counts as heard when
///     it is within <see cref="PresentDb" /> of the frame's strongest peak and no weaker than the semitones on either side;
///     a frame whose peak is <see cref="SilentDb" /> under the stem's loudest is silent.
/// </summary>
public sealed record StemNoteCheckOptions(double DelayMs = 40, double PresentDb = -20, double SilentDb = -45)
{
    public static StemNoteCheckOptions Default { get; } = new();
}

/// <summary>
///     One charted note against the stem: the verdict, the note the stem plays (null when silent), and the levels of the
///     note, an octave up and an octave down, in dB under the strongest peak there (null outside the track).
/// </summary>
public sealed record StemNoteReading(int ChartMidi, StemNoteVerdict Verdict, int? HeardMidi, double? OwnDb, double? OctaveUpDb, double? OctaveDownDb,
    double ReadAtMs);

/// <summary>
///     Checks charted notes against a <see cref="StemPitchTrack" />, the way a bass player checks a tab by ear: is the
///     note there, or is it the octave, or something else. A note's root is the lowest of the note, an octave down and an
///     octave up that is heard ITSELF (its fundamental), or, for a weak fundamental, through both its second and third
///     partials. The third partial is what tells an octave apart: a note an octave down has a partial at 1.5 times the
///     charted pitch, which the charted note does not. Other notes of the same chord, and their partials, are never taken
///     as evidence for a candidate, so a power chord's fifth does not read as an octave error. When none of the three is
///     the root, the stem's strongest semitone, moved down an octave while the lower one is a root, is the note heard.
///     Pure: every stem check reads the same track.
/// </summary>
public static class StemNoteCheck
{
    /// <summary>Checks the note <paramref name="midi" /> struck at <paramref name="attackMs" />, with any other notes struck with it.</summary>
    public static StemNoteReading Check(StemPitchTrack track, double attackMs, int midi, IReadOnlyCollection<int>? chordNotes = null,
        StemNoteCheckOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        options ??= StemNoteCheckOptions.Default;
        var frame = track.FrameAt(attackMs + options.DelayMs);
        var readAt = frame < 0 ? attackMs + options.DelayMs : track.FrameTimeMs(frame);
        var own = track.LevelDb(frame, midi);
        var up = track.LevelDb(frame, midi + 12);
        var down = track.LevelDb(frame, midi - 12);
        if (frame < 0 || IsSilent(track, frame, options))
            return new StemNoteReading(midi, StemNoteVerdict.Silent, null, own, up, down, readAt);

        var explained = Explained(chordNotes, midi);
        int? heard = null;
        foreach (var candidate in new[] { midi - 12, midi, midi + 12 })
        {
            if (candidate != midi && explained.Contains(candidate)) continue;
            if (!IsRoot(track, frame, candidate, explained, options)) continue;
            heard = candidate;
            break;
        }

        heard ??= Strongest(track, frame, explained, options);
        var verdict = heard is not { } h ? StemNoteVerdict.Silent
            : h == midi ? StemNoteVerdict.Ok
            : ((h - midi) % 12 + 12) % 12 == 0 ? StemNoteVerdict.Octave
            : StemNoteVerdict.Pitch;
        return new StemNoteReading(midi, verdict, heard, own, up, down, readAt);
    }

    /// <summary>
    ///     The note the stem plays <see cref="StemNoteCheckOptions.DelayMs" /> after <paramref name="attackMs" /> with no
    ///     chart note to test: the strongest semitone, moved down an octave while the lower one is a root; null when silent.
    /// </summary>
    public static int? Heard(StemPitchTrack track, double attackMs, StemNoteCheckOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        options ??= StemNoteCheckOptions.Default;
        var frame = track.FrameAt(attackMs + options.DelayMs);
        return frame < 0 || IsSilent(track, frame, options) ? null : Strongest(track, frame, [], options);
    }

    /// <summary>Whether a frame's strongest peak is far enough under the stem's loudest to count as silence.</summary>
    public static bool IsSilent(StemPitchTrack track, int frame, StemNoteCheckOptions options) =>
        track.Loudest <= 0 || track.Peak(frame) <= track.Loudest * DbMath.FromDb(options.SilentDb);

    /// <summary>Whether a semitone is heard in a frame: near the strongest peak and a local top among its neighbours.</summary>
    public static bool IsPresent(StemPitchTrack track, int frame, int midi, StemNoteCheckOptions options)
    {
        if (track.LevelDb(frame, midi) is not { } db || db < options.PresentDb) return false;
        var level = track.Level(frame, midi);
        return level >= track.Level(frame, midi - 1) && level >= track.Level(frame, midi + 1);
    }

    private static bool IsRoot(StemPitchTrack track, int frame, int candidate, HashSet<int> explained, StemNoteCheckOptions options)
    {
        if (candidate < track.Options.MinMidi || candidate > track.Options.MaxMidi) return false;
        if (IsPresent(track, frame, candidate, options)) return true;
        return !explained.Contains(candidate + 12) && !explained.Contains(candidate + 19)
                                                   && IsPresent(track, frame, candidate + 12, options) && IsPresent(track, frame, candidate + 19, options);
    }

    private static int? Strongest(StemPitchTrack track, int frame, HashSet<int> explained, StemNoteCheckOptions options)
    {
        var note = track.StrongestNote(frame);
        if (note < 0) return null;
        while (note - 12 >= track.Options.MinMidi && !explained.Contains(note - 12) && IsRoot(track, frame, note - 12, explained, options)) note -= 12;
        return note;
    }

    // The chord's other notes and their first partials (octave, twelfth, two octaves): not evidence for a candidate.
    private static HashSet<int> Explained(IReadOnlyCollection<int>? chordNotes, int midi)
    {
        var set = new HashSet<int>();
        if (chordNotes is null) return set;
        foreach (var other in chordNotes)
        {
            if (other == midi) continue;
            set.Add(other);
            set.Add(other + 12);
            set.Add(other + 19);
            set.Add(other + 24);
        }

        return set;
    }
}
