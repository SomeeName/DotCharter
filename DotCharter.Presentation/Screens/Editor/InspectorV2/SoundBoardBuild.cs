namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>The Sound panel's fretboard picture: a dot per fretted string with its finger, mute, staged mark, finding
///     ring and ghost, starting at the lowest fret played or the anchor.</summary>
internal static class SoundBoardBuild
{
    public static InspectorBoardState For(SoundSnapshot sound, int?[] frets, int?[] fingers, Func<int, int> mute, Func<int, bool> staged,
        HashSet<int> ringed, Func<int, bool> ghost, int? anchorFrom, int focusString, int focusFret, bool isNote)
    {
        var dots = Enumerable.Range(0, frets.Length).Where(i => frets[i] is > 0)
            .Select(i => new InspectorBoardDot(i, frets[i]!.Value, PendingEditText.Finger(fingers[i]), mute(i), staged(i), ringed.Contains(i), ghost(i)))
            .ToList();
        var played = frets.Where(f => f is > 0).Select(f => f!.Value).ToList();
        return new InspectorBoardState(sound.Strings.Select(s => s.Label).ToList(), sound.Colors)
        {
            Frets = frets,
            Dots = dots,
            FirstFret = played.Count > 0 ? Math.Min(played.Min(), sound.AnchorFret ?? played.Min()) : sound.AnchorFret ?? 1,
            FocusString = focusString,
            FocusFret = focusFret,
            AnchorFrom = anchorFrom,
            AnchorWidth = sound.AnchorWidth,
            IsNote = isNote
        };
    }
}
