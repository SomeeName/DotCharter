using DotCharter.Core.Fretboard;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>A click on the board: <paramref name="Edit" /> is Shift+click (place or change the fret); a plain click selects.</summary>
public readonly record struct InspectorBoardPick(int StringIndex, int Fret, bool Edit);

/// <summary>One fretted string on the board; Finger is the dot's label, IsFinding rings it, IsGhost draws it hollow.</summary>
public sealed record InspectorBoardDot(int StringIndex, int Fret, string Finger, int Mute, bool IsStaged, bool IsFinding, bool IsGhost = false);

/// <summary>What the board draws (a new state is a repaint); FocusString -1 = all strings, AnchorFrom set while a finding concerns it.</summary>
public sealed record InspectorBoardState(IReadOnlyList<string> Labels, StringColorLayout Colors)
{
    public IReadOnlyList<int?> Frets { get; init; } = [];
    public IReadOnlyList<InspectorBoardDot> Dots { get; init; } = [];
    public int FirstFret { get; init; } = 1;
    public int FocusString { get; init; } = -1;
    public int FocusFret { get; init; } = -1;
    public int? AnchorFrom { get; init; }
    public int AnchorWidth { get; init; } = 4;
    public bool IsNote { get; init; }

    public static InspectorBoardState Empty { get; } = new([], StringColorLayout.Standard(6));

    public int StringCount => Labels.Count;
}

/// <summary>Which frets the lying board shows: the shape's window, moved by the ‹ › pager.</summary>
public static class InspectorBoardWindow
{
    /// <summary>How many frets a board <paramref name="width" /> wide shows at <paramref name="perFret" /> px a fret (4 to 12).</summary>
    public static int Count(double width, double perFret) => Math.Clamp((int)Math.Floor((width - 50) / perFret), 4, 12);

    /// <summary>The first fret the shape fits from, before paging.</summary>
    public static int Fitted(InspectorBoardState state, int count)
    {
        var highest = state.Dots.Count > 0 ? state.Dots.Max(d => d.Fret) : 0;
        return Math.Max(1, Math.Max(Math.Min(state.FirstFret, highest > 0 ? highest : state.FirstFret), highest - count + 1));
    }

    /// <summary>The first fret shown after <paramref name="page" /> pager steps.</summary>
    public static int First(InspectorBoardState state, int count, int page) =>
        Math.Clamp(Fitted(state, count) + page, 1, 25 - count);
}
