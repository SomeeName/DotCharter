using System.Runtime.CompilerServices;

namespace DotCharter.Services.Editing.Validation.Harmony;

/// <summary>
///     The song's harmony, read once per validation pass and shared by the harmony checks (D132, D133): the chord the
///     guitar plays when (<see cref="GuitarChords" />, off the reference guitar part's hardest level), the chords of each
///     bar, which beats are weak, and the key (<see cref="KeyEstimator" />) for the song and for each section that
///     clearly sits in another key.
///     <para>
///         Everything a per-note question needs is indexed here (binary searches and per-beat arrays), because
///         <c>Validate()</c> runs on the 150 ms editor debounce over every level.
///     </para>
/// </summary>
public sealed class SongHarmony
{
    /// <summary>Fewer notes than this across the song and no key is guessed: there is too little to tell.</summary>
    public const int MinNotesForKey = 24;

    /// <summary>A key fit below this correlation is too weak to judge notes against.</summary>
    public const double MinKeyScore = 0.6;

    private const int MinNotesForSectionKey = 16;
    private const double SectionKeyMargin = 0.15;
    private const double MinNoteBeats = 0.25;
    private const double MaxNoteBeats = 4;

    private static readonly ConditionalWeakTable<ArrangementValidationContext, SongHarmony> Cache = [];

    private readonly GuitarChord[] _chords;
    private readonly double[] _chordStarts;
    private readonly int[] _barOfBeat;
    private readonly int[] _beatInBar;
    private readonly bool[] _compound;
    private readonly int[] _barTones;
    private readonly double[] _sectionStarts;
    private readonly MusicalKey?[] _sectionKeys;

    private SongHarmony(GuitarChord[] chords, IList<BeatMarker> beats, MusicalKey? songKey, double[] sectionStarts,
        MusicalKey?[] sectionKeys)
    {
        _chords = chords;
        _chordStarts = [.. chords.Select(c => c.Start)];
        SongKey = songKey;
        _sectionStarts = sectionStarts;
        _sectionKeys = sectionKeys;
        (_barOfBeat, _beatInBar) = Bars(beats);
        _compound = [.. beats.Select(b => b.NoteDenominator == 8 && b.BeatsInMeasure % 3 == 0 && b.BeatsInMeasure >= 6)];
        _barTones = new int[_barOfBeat.Length == 0 ? 0 : _barOfBeat[^1] + 1];
        foreach (var chord in chords)
        {
            var last = Math.Min(_barOfBeat.Length - 1, (int)Math.Ceiling(chord.End) - 1);
            for (var beat = Math.Max(0, (int)Math.Floor(chord.Start)); beat <= last; beat++)
                _barTones[_barOfBeat[beat]] |= chord.Tones;
        }
    }

    /// <summary>The song's key, or null when the notes do not name one clearly.</summary>
    public MusicalKey? SongKey { get; }

    /// <summary>True when the guitar part gives any chord to judge against.</summary>
    public bool HasChords => _chords.Length > 0;

    /// <summary>The harmony of <paramref name="context" />'s project, built once per pass; null without a project.</summary>
    public static SongHarmony? For(ArrangementValidationContext context) =>
        context.Project is null ? null : Cache.GetValue(context, c => Build(c.Project!, c.Arrangement, c.Beats));

    public static SongHarmony Build(ChartProject project, Arrangement sectionsFrom, IList<BeatMarker> beats)
    {
        var guitar = ReferenceGuitar(project);
        var chords = guitar is null || ChartLevels.Hardest(guitar) is not { } level ? [] : GuitarChords.Read(guitar, level);
        var notes = KeyNotes(project);
        var songKey = Fit(notes.Count, Profile(notes, 0, notes.Count), MinNotesForKey);
        var sections = sectionsFrom.EventPoints.Where(e => !string.IsNullOrEmpty(e.Section))
            .Select(e => e.Position.DoubleValue).Distinct().Order().ToArray();
        return new SongHarmony(chords, beats, songKey, sections, SectionKeys(notes, sections, songKey));
    }

    /// <summary>The chord the guitar plays at <paramref name="beat" />, or null.</summary>
    public GuitarChord? ChordAt(double beat)
    {
        var index = Array.BinarySearch(_chordStarts, beat);
        index = index < 0 ? ~index - 1 : LastAt(index);
        return index >= 0 && _chords[index].End > beat ? _chords[index] : null;
    }

    /// <summary>Every pitch class the guitar's chords hold in the bar around <paramref name="position" />.</summary>
    public int BarTones(FractionalPosition position) =>
        position.BeatId >= 0 && position.BeatId < _barOfBeat.Length ? _barTones[_barOfBeat[position.BeatId]] : 0;

    /// <summary>The key in force at <paramref name="beat" />: its section's own key, else the song's.</summary>
    public MusicalKey? KeyAt(double beat)
    {
        var index = Array.BinarySearch(_sectionStarts, beat);
        index = index < 0 ? ~index - 1 : index;
        return index >= 0 && _sectionKeys[index] is { } own ? own : SongKey;
    }

    /// <summary>
    ///     Off the beat, or on a weak beat of the bar: the 2 and the 4 of a 4/4 bar, or any beat of a compound bar (6/8,
    ///     9/8, 12/8) that is not the first of its group of three.
    /// </summary>
    public bool IsWeak(FractionalPosition position)
    {
        if (position.Fraction.DoubleValue != 0) return true;
        if (position.BeatId < 0 || position.BeatId >= _beatInBar.Length) return false;
        return _compound[position.BeatId] ? _beatInBar[position.BeatId] % 3 != 0 : _beatInBar[position.BeatId] % 2 == 1;
    }

    private int LastAt(int index)
    {
        while (index + 1 < _chordStarts.Length && _chordStarts[index + 1] == _chordStarts[index]) index++;
        return index;
    }

    private static (int[] BarOfBeat, int[] BeatInBar) Bars(IList<BeatMarker> beats)
    {
        var barOf = new int[beats.Count];
        var inBar = new int[beats.Count];
        var bar = 0;
        var step = 0;
        for (var i = 0; i < beats.Count; i++)
        {
            if (i > 0 && beats[i].IsMeasure)
            {
                bar++;
                step = 0;
            }

            barOf[i] = bar;
            inBar[i] = step++;
        }

        return (barOf, inBar);
    }

    /// <summary>The guitar part to read chords from: a rhythm part first, then a combo, then a lead; main before bonus.</summary>
    public static Arrangement? ReferenceGuitar(ChartProject project) =>
        project.Arrangements
            .Where(a => a.ArrangementType is ArrangementType.Rhythm or ArrangementType.Combo or ArrangementType.Lead)
            .Where(a => ChartLevels.Hardest(a) is { } l && (l.Chords.Count > 0 || l.Notes.Count > 0 || l.HandShapes.Count > 0))
            .OrderBy(a => a.ArrangementType switch { ArrangementType.Rhythm => 0, ArrangementType.Combo => 1, _ => 2 })
            .ThenBy(a => a.Subtype == ArrangementSubtype.Main ? 0 : 1)
            .FirstOrDefault();

    /// <summary>Every pitched note of every part's hardest level, sorted by time, weighted by how long it sounds.</summary>
    private static List<(double Beat, int PitchClass, double Weight)> KeyNotes(ChartProject project)
    {
        var notes = new List<(double, int, double)>();
        foreach (var arrangement in project.Arrangements)
        {
            if (arrangement.ArrangementType == ArrangementType.Vocal || ChartLevels.Hardest(arrangement) is not { } level) continue;
            foreach (var note in level.Notes)
            {
                if (note.Mute != MuteType.Full && note.Harmonic == HarmonicType.None)
                    AddKeyNote(notes, arrangement, note.StringIndex, note.Fret, note.Position, note.Sustain);
            }

            foreach (var chord in level.Chords)
            {
                foreach (var cn in chord.ChordNotes)
                {
                    if (cn.Mute != MuteType.Full && cn.Harmonic == HarmonicType.None)
                        AddKeyNote(notes, arrangement, cn.StringIndex, cn.Fret, chord.Position, cn.Sustain);
                }
            }
        }

        notes.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return notes;
    }

    private static void AddKeyNote(List<(double, int, double)> notes, Arrangement arrangement, int stringIndex, int fret,
        FractionalPosition at, FractionalPosition sustain)
    {
        if (SoundingPitch.MidiFor(arrangement, stringIndex, fret) is { } midi)
            notes.Add((at.DoubleValue, PitchClasses.Of(midi), Math.Clamp(sustain.DoubleValue, MinNoteBeats, MaxNoteBeats)));
    }

    private static double[] Profile(List<(double Beat, int PitchClass, double Weight)> notes, int from, int to)
    {
        var profile = new double[12];
        for (var i = from; i < to; i++) profile[notes[i].PitchClass] += notes[i].Weight;
        return profile;
    }

    private static MusicalKey? Fit(int count, double[] profile, int minNotes) =>
        count >= minNotes && KeyEstimator.Best(profile) is { Score: >= MinKeyScore } key ? key : null;

    /// <summary>
    ///     A section's own key where its notes clearly sit in another one than the song's: enough notes, a good fit, and
    ///     a better fit than the song's key by a margin. Null keeps the song's key.
    /// </summary>
    private static MusicalKey?[] SectionKeys(List<(double Beat, int PitchClass, double Weight)> notes, double[] starts,
        MusicalKey? songKey)
    {
        var keys = new MusicalKey?[starts.Length];
        var from = 0;
        for (var s = 0; s < starts.Length; s++)
        {
            while (from < notes.Count && notes[from].Beat < starts[s]) from++;
            var to = from;
            var end = s + 1 < starts.Length ? starts[s + 1] : double.MaxValue;
            while (to < notes.Count && notes[to].Beat < end) to++;
            var profile = Profile(notes, from, to);
            if (Fit(to - from, profile, MinNotesForSectionKey) is { } own
                && (songKey is not { } song || (!own.SameKey(song)
                    && own.Score - KeyEstimator.Score(profile, song.Tonic, song.Minor) >= SectionKeyMargin)))
            {
                keys[s] = own;
            }

            from = to;
        }

        return keys;
    }
}
