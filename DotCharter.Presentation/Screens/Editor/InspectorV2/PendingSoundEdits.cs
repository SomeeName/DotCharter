namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>The field names a pending edit is keyed by.</summary>
public static class PendingFields
{
    /// <summary>A string's fret: null is not played, 0 open.</summary>
    public const string Fret = "fret";

    /// <summary>A string's finger: null none, 0 thumb, 1–4.</summary>
    public const string Finger = "finger";

    /// <summary>A string's mute, as <c>MuteType</c>.</summary>
    public const string Mute = "mute";

    /// <summary>A string's hammer-on / pull-off / tap, as <c>HopoType</c>.</summary>
    public const string Legato = "legato";

    /// <summary>A chord string held by the hand shape but not struck: 1 ghost, 0 played.</summary>
    public const string Ghost = "ghost";

    /// <summary>The dense table's techniques: harmonic and pop / slap as their enums, the four flags 1 on and 0 off.</summary>
    public const string Harmonic = "harmonic";

    public const string PopSlap = "popSlap";

    public const string Accent = "accent";

    public const string Tremolo = "tremolo";

    public const string Vibrato = "vibrato";

    public const string LinkNext = "linkNext";

    /// <summary>The fret a string slides to: null is no slide.</summary>
    public const string SlideTo = "slideTo";

    public const string Slide = "slide";

    /// <summary>Pass other notes: on a chord it belongs to the whole chord, so every string shows the chord's value.</summary>
    public const string PassOther = "passOther";

    public const string Ignore = "ignore";

    public const string Pick = "pick";

    /// <summary>A string's bend curve, drawn in the curve editor: 1 while a new curve is staged on it, 0 otherwise.</summary>
    public const string Bend = "bend";

    /// <summary>A note's length in grid steps (on no string); its pick direction is 0 not stated, 1 down, 2 up.</summary>
    public const string Length = "length";

    /// <summary>Several sounds' staged Move steps and Set on all values (on no string); a missing value is Keep.</summary>
    public const string MoveFret = "moveFret";
    public const string MoveString = "moveString";
    public const string MoveLength = "moveLength";
    public const string AllTarget = "allTarget";
    public const string AllMute = "allMute";
    public const string AllStrum = "allStrum";
    public const string AllLegato = "allLegato";
    public const string AllHarmonic = "allHarmonic";
    public const string AllSlide = "allSlide";
    public const string AllAccent = "allAccent";
    public const string AllTremolo = "allTremolo";
    public const string AllVibrato = "allVibrato";
    public const string AllLinkNext = "allLinkNext";
    public const string AllPassOther = "allPassOther";
    public const string AllIgnore = "allIgnore";

    /// <summary>The fret of the anchor in force at the sound (on no string): a finding's "Move anchor" fix stages it.</summary>
    public const string Anchor = "anchor";

    /// <summary>A chord's shape options (on no string): 1 on, 0 off.</summary>
    public const string Arpeggio = "arpeggio";

    public const string DoubleStop = "doubleStop";

    /// <summary>A chord's name (on no string): 1 when a new name is staged; the text is the view model's.</summary>
    public const string Name = "name";
}

/// <summary>One value of the sound being edited: a field, on one string or on the whole sound.</summary>
public readonly record struct PendingKey(string Field, int? StringIndex = null);

/// <summary>A staged change: the applied value and the value the Inspector shows.</summary>
public sealed record PendingEdit(PendingKey Key, int? Base, int? Value);

/// <summary>The pending edits of one sound, shared by every Inspector v2 layout. Each key holds the value the sound has
///     (its base) and the value the Inspector shows; when they differ the edit is staged. Nothing here writes the
///     chart: Apply hands <see cref="Staged" /> to the source and then calls <see cref="Commit" />.</summary>
public sealed class PendingSoundEdits
{
    private readonly Dictionary<PendingKey, int?> _base = [];
    private readonly Dictionary<PendingKey, int?> _values = [];
    private readonly List<PendingKey> _order = [];

    public event Action? Changed;

    /// <summary>How many values are staged.</summary>
    public int Count => _order.Count;

    /// <summary>The staged edits, in the order they were made.</summary>
    public IReadOnlyList<PendingEdit> Staged => _order.Select(k => new PendingEdit(k, Base(k), Value(k))).ToList();

    /// <summary>Starts over on a new sound: every value is its base, nothing is staged.</summary>
    public void Load(IEnumerable<KeyValuePair<PendingKey, int?>> baseline)
    {
        _base.Clear();
        _values.Clear();
        _order.Clear();
        foreach (var (key, value) in baseline)
        {
            _base[key] = value;
            _values[key] = value;
        }
        Changed?.Invoke();
    }

    public int? Value(PendingKey key) => _values.GetValueOrDefault(key);

    public int? Base(PendingKey key) => _base.GetValueOrDefault(key);

    public bool IsStaged(PendingKey key) => _order.Contains(key);

    public void Set(PendingKey key, int? value) => Set((key, value));

    /// <summary>Sets several values as one change.</summary>
    public void Set(params (PendingKey Key, int? Value)[] values)
    {
        foreach (var (key, value) in values) Put(key, value);
        Changed?.Invoke();
    }

    /// <summary>Undoes one staged value; a fret takes the finger staged with it back too.</summary>
    public void Revert(PendingKey key)
    {
        Put(key, Base(key));
        if (key.Field == PendingFields.Fret)
        {
            var finger = key with { Field = PendingFields.Finger };
            Put(finger, Base(finger));
        }
        Changed?.Invoke();
    }

    /// <summary>Undoes every staged value.</summary>
    public void RevertAll()
    {
        foreach (var key in _order.ToList()) Put(key, Base(key));
        Changed?.Invoke();
    }

    /// <summary>Makes the shown values the applied ones, after the source wrote them.</summary>
    public void Commit()
    {
        foreach (var key in _order) _base[key] = Value(key);
        _order.Clear();
        Changed?.Invoke();
    }

    private void Put(PendingKey key, int? value)
    {
        _values[key] = value;
        var staged = value != Base(key);
        if (staged && !_order.Contains(key)) _order.Add(key);
        else if (!staged) _order.Remove(key);
    }
}

/// <summary>The finger a newly placed fret gets: one finger per fret from the anchor (index on the anchor fret), moving up
///     past a finger another fret already uses.</summary>
public static class ChordFingerSuggestion
{
    public static int? For(IReadOnlyList<int?> frets, IReadOnlyList<int?> fingers, int stringIndex, int anchor)
    {
        var fret = frets[stringIndex];
        if (fret is not > 0) return null;
        var taken = new HashSet<int>();
        for (var j = 0; j < frets.Count; j++)
        {
            if (j != stringIndex && frets[j] is > 0 && frets[j] != fret && fingers[j] is >= 1 and var f)
                taken.Add(f);
        }
        var finger = Math.Clamp(fret.Value - anchor + 1, 1, 4);
        while (taken.Contains(finger) && finger < 4) finger++;
        return finger;
    }
}
