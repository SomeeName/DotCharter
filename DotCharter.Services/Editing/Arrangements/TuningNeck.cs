namespace DotCharter.Services.Editing.Arrangements;

/// <summary>
///     One side of a tuning conversion: the strings an arrangement has, what each open string sounds and where a
///     pitch can be played, with the same capo rule as <see cref="SoundingPitch" /> (fret 0 is the capo'd open string,
///     a fret behind the capo is no fret). Only the arrangement's own strings count, never the six a short neck is
///     priced as.
/// </summary>
internal sealed class TuningNeck
{
    private readonly int _capo;
    private readonly int[] _open;

    public TuningNeck(Arrangement arrangement)
    {
        _capo = Math.Max(0, arrangement.Capo);
        var count = Math.Clamp(arrangement.StringCount, 1, StandardOpenStrings.MaxStringCount);
        _open = new int[count];
        for (var s = 0; s < count; s++) _open[s] = SoundingPitch.OpenStringMidi(arrangement, s) ?? 0;
    }

    public int StringCount => _open.Length;

    /// <summary>The lowest pitch the neck plays: its lowest open string, or the capo over it.</summary>
    public int Lowest => _open.Min() + _capo;

    /// <summary>The open pitch of <paramref name="stringIndex" />, or null for a string the neck does not have.</summary>
    public int? OpenPitch(int stringIndex) => stringIndex >= 0 && stringIndex < _open.Length ? _open[stringIndex] : null;

    /// <summary>The pitch (string, fret) sounds, or null for a string the neck does not have or a fret behind the capo.</summary>
    public int? MidiFor(int stringIndex, int fret)
    {
        if (OpenPitch(stringIndex) is not { } open || fret < 0 || fret > FretLimits.MaxFret) return null;
        if (fret > 0 && fret < _capo) return null;
        return open + Math.Max(fret, _capo);
    }

    /// <summary>The fret that plays <paramref name="midi" /> on <paramref name="stringIndex" />, or null when it cannot.</summary>
    public int? FretFor(int stringIndex, int midi)
    {
        if (OpenPitch(stringIndex) is not { } open) return null;
        var fret = midi - open;
        if (fret < _capo || fret > FretLimits.MaxFret) return null;
        return _capo > 0 && fret == _capo ? 0 : fret;
    }

    /// <summary>True when some string can play <paramref name="midi" />.</summary>
    public bool CanPlay(int midi)
    {
        for (var s = 0; s < _open.Length; s++)
            if (FretFor(s, midi) != null) return true;
        return false;
    }

    /// <summary>True when every pitch can be played (each on some string; a chord's strings are placed later).</summary>
    public bool CanPlayAll(IEnumerable<int> pitches) => pitches.All(CanPlay);

    /// <summary>
    ///     The string of this neck whose open note sounds like <paramref name="stringIndex" /> of <paramref name="from" />
    ///     (the A string of a five-string bass is string 1 of a four-string one), or -1 when none does or the capos differ.
    /// </summary>
    public int KeepString(TuningNeck from, int stringIndex)
    {
        if (from.OpenPitch(stringIndex) is not { } open || from._capo != _capo) return -1;
        return Array.IndexOf(_open, open);
    }

    /// <summary>
    ///     True when <paramref name="stringIndex" /> sounds the same on both necks, so a note there keeps its string and
    ///     fret.
    /// </summary>
    public bool SameString(TuningNeck other, int stringIndex) =>
        OpenPitch(stringIndex) is { } open && other.OpenPitch(stringIndex) == open && _capo == other._capo;
}
