using DotCharter.Core.Fretboard;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>What the Inspector shows: nothing, one note, one chord, or several sounds.</summary>
public enum SoundKind
{
    None,
    Note,
    Chord,
    Multi
}

/// <summary>One string of the sound (index 0 lowest): fret null = not played; finger null = none, 0 = thumb; mute and legato as MuteType / HopoType; Ghost = a chord string the hand shape holds but does not strike; More = the dense table's techniques (none when null).</summary>
public sealed record SoundString(string Label, int? Fret, int? Finger = null, int Mute = 0, int Legato = 0, bool Ghost = false,
    SoundTechniques? More = null)
{
    public SoundTechniques Techniques => More ?? SoundTechniques.None;
}

/// <summary>A string's harmonic and pop / slap (as HarmonicType / BassPickingType), its slide target and its seven flags.</summary>
public sealed record SoundTechniques
{
    public static SoundTechniques None { get; } = new();

    public int Harmonic { get; init; }
    public int PopSlap { get; init; }
    public bool Accent { get; init; }
    public bool Tremolo { get; init; }
    public bool Vibrato { get; init; }
    public bool LinkNext { get; init; }
    public int? SlideTo { get; init; }
    public bool Slide { get; init; }
    public bool PassOther { get; init; }
    public bool Ignore { get; init; }
    public int Pick { get; init; }

    /// <summary>The string carries a bend curve that rises above its start.</summary>
    public bool Bend { get; init; }
}

/// <summary>The sound being edited, read from the chart; Count is the selection size, AnchorFret the fret-hand position.</summary>
public sealed record SoundSnapshot(SoundKind Kind, IReadOnlyList<SoundString> Strings, StringColorLayout Colors)
{
    public string Name { get; init; } = "";
    public string Time { get; init; } = "";
    public string Position { get; init; } = "";
    public int Count { get; init; }
    public int? AnchorFret { get; init; }
    public int AnchorWidth { get; init; } = 4;

    /// <summary>How many sounds use the chord's template, for "Template Am · 3 uses".</summary>
    public int Uses { get; init; }

    /// <summary>The note a string sounds at a fret ("A2"); null when the source cannot say.</summary>
    public Func<int, int, string>? Pitch { get; init; }

    /// <summary>A chord's template options.</summary>
    public bool Arpeggio { get; init; }
    public bool DoubleStop { get; init; }
    /// <summary>A bass arrangement: the dense table adds its pop / slap column.</summary>
    public bool IsBass { get; init; }

    public int? Length { get; init; }

    public bool IsHandShape { get; init; }

    public SoundSelection? Selection { get; init; }

    public static SoundSnapshot Nothing { get; } = new(SoundKind.None, [], StringColorLayout.Standard(6));
}

/// <summary>The seam to the chart: the app writes through its staged edit path; the gallery and tests use a fake.</summary>
public interface IInspectorSoundSource
{
    SoundSnapshot Current { get; }

    event Action? Changed;

    bool StagesEdits => true;

    /// <summary>Writes the staged edits onto this sound alone, never a chord's other uses, as one undo step.</summary>
    bool Apply(IReadOnlyList<PendingEdit> edits);

    /// <summary>The footer's "All N uses": a chord's staged edits written on every use of its shape, as one undo step.</summary>
    bool ApplyToEveryUse(IReadOnlyList<PendingEdit> edits) => Apply(edits);

    /// <summary>The strings that hold a bend curve staged in the curve editor (a note: its own string).</summary>
    IReadOnlyList<int> StagedBendStrings => [];

    /// <summary>A bend curve was staged or dropped in the curve editor.</summary>
    event Action? BendsStaged
    {
        add { }
        remove { }
    }

    /// <summary>Drops the bend curve staged on <paramref name="stringIndex" />: the footer's × or Undo took it back.</summary>
    void DiscardBend(int stringIndex)
    {
    }

    /// <summary>The string the Inspector picked: a chord's curve editor draws that string's bend.</summary>
    void PickString(int stringIndex)
    {
    }

    void Step(int delta);

    /// <summary>Shows the current sound's findings in full (the Issues area); nothing where there is none.</summary>
    void ShowDetails()
    {
    }

    /// <summary>The chord name the next <see cref="Apply" /> writes with a staged <see cref="PendingFields.Name" />.</summary>
    void StageName(string name)
    {
    }
}
