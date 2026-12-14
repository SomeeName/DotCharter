using DotCharter.Core.Fretboard;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Presentation.Fakes.Editor.InspectorV2;

/// <summary>
///     A sound source with no chart behind it, for the gallery and the tests. Apply records the edits and
///     makes them the sound's values; Step counts.
/// </summary>
public sealed class FakeInspectorSoundSource(SoundSnapshot current) : IInspectorSoundSource
{
    private static readonly string[] Guitar6 = ["E", "A", "D", "G", "B", "E"];

    public SoundSnapshot Current { get; private set; } = current;

    public List<IReadOnlyList<PendingEdit>> Applied { get; } = [];

    public int Steps { get; private set; }

    public event Action? Changed;

    /// <summary>Edits wait for Apply, as the gallery has always shown them; a test turns it off to see each edit written at once.</summary>
    public bool StagesEdits { get; set; } = true;

    /// <summary>Every state the gallery shows, for 6/7/8-string guitar and 4/5-string bass.</summary>
    public static IReadOnlyList<FakeVariant<FakeInspectorSoundSource>> Variants { get; } =
    [
        new("Chord", Chord),
        new("Note", Note),
        new("Finding", Finding),
        new("SevenString", () => Shape(["B", .. Guitar6], [null, 3, 2, 0, 0, 0, 3], [null, 2, 1, null, null, null, 3], "G", 1)),
        new("EightString", () => Shape(["F#", "B", .. Guitar6], [2, 4, 4, null, null, null, null, null], [1, 3, 4, null, null, null, null, null], "F#5", 2)),
        new("Bass4", () => Single(["E", "A", "D", "G"], 1, 5, "D3")),
        new("Bass5", () => Single(["B", "E", "A", "D", "G"], 0, 2, "C#1")),
        new("Multi", () => new FakeInspectorSoundSource(new SoundSnapshot(SoundKind.Multi, [], StringColorLayout.Standard(6))
        {
            Count = 12, Selection = new SoundSelection(10, 2, 6, 0, "0:00.00", 0) { Findings = 2 }
        })),
        new(FakeVariantNames.Empty, () => new FakeInspectorSoundSource(SoundSnapshot.Nothing))
    ];

    /// <summary>An A minor chord on a 6-string guitar, anchored at fret 1, its top string with vibrato and its root palm-muted.</summary>
    public static FakeInspectorSoundSource Chord()
    {
        var chord = Shape(Guitar6, [null, 0, 2, 2, 1, 0], [null, null, 2, 3, 1, null], "Am", 1);
        var strings = chord.Current.Strings.ToList();
        strings[1] = strings[1] with { Mute = 1 };
        strings[5] = strings[5] with { More = new SoundTechniques { Vibrato = true } };
        chord.Current = chord.Current with { Strings = strings };
        return chord;
    }

    /// <summary>A single note on the G string, fret 3.</summary>
    public static FakeInspectorSoundSource Note() => Single(Guitar6, 3, 3, "A#3");

    /// <summary>A chord whose top fret lies outside the anchor (L05), with its index finger off the anchor fret (E04).</summary>
    public static FakeInspectorSoundSource Finding() => Shape(Guitar6, [null, 3, 5, 5, 5, 8], [null, 1, 3, 3, 3, 4], "C", 5);

    public bool Apply(IReadOnlyList<PendingEdit> edits)
    {
        Applied.Add(edits);
        var strings = Current.Strings.ToList();
        foreach (var edit in edits.Where(e => e.Key.StringIndex is not null))
        {
            var i = edit.Key.StringIndex!.Value;
            strings[i] = edit.Key.Field switch
            {
                PendingFields.Fret => strings[i] with { Fret = edit.Value },
                PendingFields.Finger => strings[i] with { Finger = edit.Value },
                PendingFields.Mute => strings[i] with { Mute = edit.Value ?? 0 },
                PendingFields.Legato => strings[i] with { Legato = edit.Value ?? 0 },
                PendingFields.Harmonic => strings[i] with { More = strings[i].Techniques with { Harmonic = edit.Value ?? 0 } },
                PendingFields.PopSlap => strings[i] with { More = strings[i].Techniques with { PopSlap = edit.Value ?? 0 } },
                PendingFields.Accent => strings[i] with { More = strings[i].Techniques with { Accent = edit.Value == 1 } },
                PendingFields.Tremolo => strings[i] with { More = strings[i].Techniques with { Tremolo = edit.Value == 1 } },
                PendingFields.Vibrato => strings[i] with { More = strings[i].Techniques with { Vibrato = edit.Value == 1 } },
                PendingFields.Ghost => strings[i] with { Ghost = edit.Value == 1 },
                _ => strings[i] with { More = strings[i].Techniques with { LinkNext = edit.Value == 1 } }
            };
        }
        Current = Current with { Strings = strings };
        return true;
    }

    public void Step(int delta) => Steps += delta;

    /// <summary>The edits "All N uses" wrote, each list one Apply.</summary>
    public List<IReadOnlyList<PendingEdit>> AppliedToEveryUse { get; } = [];

    public bool ApplyToEveryUse(IReadOnlyList<PendingEdit> edits)
    {
        AppliedToEveryUse.Add(edits);
        return true;
    }

    private readonly List<int> _bends = [];

    public event Action? BendsStaged;

    public IReadOnlyList<int> StagedBendStrings => _bends;

    /// <summary>Stages a bend curve on a string, as the curve editor would.</summary>
    public void StageBend(int stringIndex)
    {
        _bends.Add(stringIndex);
        BendsStaged?.Invoke();
    }

    public void DiscardBend(int stringIndex) => _bends.Remove(stringIndex);

    /// <summary>How often a finding's Details asked for the Issues area.</summary>
    public int DetailsShown { get; private set; }

    public string? StagedName { get; private set; }

    public void ShowDetails() => DetailsShown++;

    public void StageName(string name) => StagedName = name;

    /// <summary>An A minor chord anchored at fret 2, so its index finger on fret 1 lies outside the anchor (L05 with E04).</summary>
    public static FakeInspectorSoundSource OffAnchor() => Shape(Guitar6, [null, 0, 2, 2, 1, 0], [null, null, 2, 3, 1, null], "Am", 2);

    /// <summary>Shows another sound, as a timeline click would.</summary>
    public void Show(SoundSnapshot sound)
    {
        Current = sound;
        Changed?.Invoke();
    }

    private static FakeInspectorSoundSource Shape(string[] labels, int?[] frets, int?[] fingers, string name, int anchor) =>
        new(new SoundSnapshot(SoundKind.Chord,
            labels.Select((l, i) => new SoundString(l, frets[i], fingers[i])).ToList(),
            StringColorLayout.Standard(labels.Length))
        {
            Name = name,
            Time = "0:12.50",
            Position = "10 / 240",
            AnchorFret = anchor
        });

    private static FakeInspectorSoundSource Single(string[] labels, int stringIndex, int fret, string pitch) =>
        new(new SoundSnapshot(SoundKind.Note,
            labels.Select((l, i) => new SoundString(l, i == stringIndex ? fret : null)).ToList(),
            labels.Length <= 5 ? StringColorLayout.FromTuning(labels.Length, true, labels.Length == 5 ? -5 : 0) : StringColorLayout.Standard(labels.Length))
        {
            Name = pitch,
            Time = "0:04.00",
            Position = "4 / 240",
            AnchorFret = Math.Max(1, fret - 1),
            IsBass = labels.Length <= 5
        });
}
