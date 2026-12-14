using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.UI.ViewModels.Editor;

/// <summary>Which list the v3 Song area shows.</summary>
public enum SongPlaceKind
{
    Section,
    Tone,
    Phrase
}

/// <summary>
///     One place on the v3 Song area's list and timeline strip: a section, a tone change or a phrase where it starts,
///     with the name's colour, which of the name's places it is ("#2") and how long it lasts (to the next place).
/// </summary>
public sealed partial class SongPlaceRow : ObservableObject
{
    public SongPlaceRow(SongPlaceKind kind, string name, double timeMs, double endMs, int ordinal, int colorIndex)
    {
        Kind = kind;
        Name = name;
        TimeMs = timeMs;
        EndMs = endMs;
        Ordinal = ordinal;
        ColorIndex = colorIndex;
    }

    public SongPlaceKind Kind { get; }
    public string Name { get; }
    public double TimeMs { get; }
    public double EndMs { get; }

    /// <summary>Which of the name's places this is, counted from 1.</summary>
    public int Ordinal { get; }

    /// <summary>The name's colour, a place in <c>InspectorV3SongPalette</c>: the names take the colours in the order they first sound.</summary>
    public int ColorIndex { get; }

    public string TimeText => ElapsedTimeLabel.Format(TimeMs, 1);

    /// <summary>The timeline block's time: minutes and seconds.</summary>
    public string BlockTimeText => ElapsedTimeLabel.Format(TimeMs);

    public string OrdinalText => "#" + Ordinal.ToString(CultureInfo.InvariantCulture);

    public string RangeText => TimeText + " – " + ElapsedTimeLabel.Format(EndMs, 1);

    /// <summary>The place's length in whole seconds ("16 s").</summary>
    public string LengthText { get; init; } = "";

    /// <summary>An arrangement's starting tone rather than a tone change: it has no time of its own to move or delete.</summary>
    public bool IsStart { get; init; }

    /// <summary>A tone change to a tone the project does not set up: the line's "not set up" tag and the detail's finding.</summary>
    public string Warning { get; init; } = "";

    public bool HasWarning => Warning.Length > 0;

    /// <summary>The code of a finding about this place ("I25" on the first phrase), shown as the line's tag; empty when none.</summary>
    public string Finding { get; init; } = "";

    public bool HasFinding => Finding.Length > 0;

    /// <summary>The section's or tone's name with its rename box, its delete and its places' jumps.</summary>
    public MarkerGroupRow? Group { get; init; }

    public MarkerOccurrenceRow? Occurrence { get; init; }

    /// <summary>The phrase with its rename box and delete.</summary>
    public PhraseGroupRow? Phrase { get; init; }

    public PhraseIterationRow? Iteration { get; init; }

    /// <summary>The line the detail shows.</summary>
    [ObservableProperty] private bool _isCurrent;

    /// <summary>Two places read the same when they are the same name at the same time with the same tags.</summary>
    public bool SameAs(SongPlaceRow other) =>
        Kind == other.Kind && Name == other.Name && TimeMs.Equals(other.TimeMs) && EndMs.Equals(other.EndMs) && Warning == other.Warning
        && Finding == other.Finding && IsStart == other.IsStart && ReferenceEquals(Group, other.Group) && ReferenceEquals(Phrase, other.Phrase);
}
