using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>
///     Keeps a bend curve drawn in the curve editor in the pending edits, so it stages like every other field: the
///     footer counts and lists it, its × or Undo (and Esc) drops the curve, and Apply writes it with the rest. Each
///     played string has a <see cref="PendingFields.Bend" /> key, 1 while the source holds a staged curve on it.
/// </summary>
public sealed class SoundBendStaging(IInspectorSoundSource source, PendingSoundEdits edits, ILocalizationService loc)
{
    private bool _quiet;

    public static PendingKey Key(int stringIndex) => new(PendingFields.Bend, stringIndex);

    /// <summary>The bend keys of a new sound: one per string of a note or chord, nothing staged.</summary>
    public static IEnumerable<KeyValuePair<PendingKey, int?>> Load(SoundSnapshot sound) =>
        sound.Kind is SoundKind.Note or SoundKind.Chord
            ? Enumerable.Range(0, sound.Strings.Count).Select(i => new KeyValuePair<PendingKey, int?>(Key(i), 0))
            : [];

    /// <summary>The curve editor staged or dropped a curve: the bend keys follow what the source holds.</summary>
    public void Pull(int strings)
    {
        if (_quiet) return;
        var on = source.StagedBendStrings;
        edits.Set([.. Enumerable.Range(0, strings).Select(i => (Key(i), (int?)(on.Contains(i) ? 1 : 0)))]);
    }

    /// <summary>A bend key went back to 0 (its ×, Undo or Esc): the source drops that string's curve.</summary>
    public void Push()
    {
        if (_quiet) return;
        _quiet = true;
        try
        {
            foreach (var i in source.StagedBendStrings.ToList())
            {
                if (edits.Value(Key(i)) != 1) source.DiscardBend(i);
            }
        }
        finally
        {
            _quiet = false;
        }
    }

    /// <summary>Runs an Apply without the keys and the curves chasing each other while the source writes and drops them.</summary>
    public void Quietly(Action write)
    {
        _quiet = true;
        try
        {
            write();
        }
        finally
        {
            _quiet = false;
        }
    }

    /// <summary>The Bends section's summary: "Bend" and the strings that bend (in the chart or staged), else "none set".</summary>
    public string Summary(SoundSnapshot sound)
    {
        var bent = Bent(sound);
        return bent.Count == 0 ? loc["InspectorV2_NoneSet"]
            : loc.Format("InspectorV3_Bends_On", string.Join(" ", bent.Select(i => sound.Strings[i].Label)));
    }

    /// <summary>No string bends and none is staged: the section counts as empty and closes when the panel is short.</summary>
    public bool IsEmpty(SoundSnapshot sound) => Bent(sound).Count == 0;

    private List<int> Bent(SoundSnapshot sound) =>
        [.. Enumerable.Range(0, sound.Strings.Count).Where(i => edits.Value(Key(i)) == 1 || sound.Strings[i] is { Fret: not null, Techniques.Bend: true })];
}
