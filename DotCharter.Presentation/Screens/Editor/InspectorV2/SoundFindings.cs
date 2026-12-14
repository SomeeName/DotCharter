using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>What a finding's fix does: move the anchor to <c>Fret</c>, re-finger the chord from its anchor, or show the
///     finding in the Issues area.</summary>
public enum SoundFixKind
{
    Anchor,
    Refinger,
    Details
}

/// <summary>One fix a finding offers; <c>Primary</c> is the one the design fills.</summary>
public sealed record SoundFix(SoundFixKind Kind, string Label, bool Primary, int Fret = 0);

/// <summary>A finding on the sound being edited, worked out from the values the Inspector shows. <c>Codes</c>: The rule
///     codes, e.g. "L05", or "L05" and "E04" for one shared cause. <c>Blocks</c>: True when the export would refuse
///     it. <c>Strings</c>: The strings whose dots the board rings. <c>Fixes</c>: What the card offers, in order.</summary>
public sealed record SoundFinding(string Code, IReadOnlyList<string> Codes, bool Blocks, string Text, string Also, IReadOnlyList<int> Strings)
{
    public string CodesText => string.Join(" ", Codes);
    public bool HasAlso => Also.Length > 0;
    public IReadOnlyList<SoundFix> Fixes { get; init; } = [];
}

/// <summary>The anchor findings of one chord, live while it is edited: a fret outside the anchor's range (L05) and an index
///     finger off the anchor fret (E04). The two with one cause come back as one finding.</summary>
public static class SoundFindings
{
    public static IReadOnlyList<SoundFinding> For(IReadOnlyList<int?> frets, IReadOnlyList<int?> fingers, int? anchor,
        int width, ILocalizationService loc)
    {
        if (anchor is not { } from) return [];
        var last = from + width - 1;
        var outside = Enumerable.Range(0, frets.Count).Where(i => frets[i] is > 0 and var f && (f < from || f > last)).ToList();
        var indexString = Enumerable.Range(0, frets.Count).FirstOrDefault(i => fingers[i] == 1 && frets[i] is > 0, -1);
        var e04 = indexString >= 0 && frets[indexString] != from;
        var played = frets.Where(f => f is > 0).Select(f => f!.Value).ToList();
        var lowest = played.Count > 0 ? played.Min() : 0;
        var fitsAnchor = played.Count > 0 && played.Max() - lowest + 1 <= width;
        var details = new SoundFix(SoundFixKind.Details, loc["InspectorV2_Details"], false);
        var found = new List<SoundFinding>();
        if (outside.Count > 0)
        {
            var merged = e04 && outside.Contains(indexString);
            found.Add(new SoundFinding("L05", merged ? ["L05", "E04"] : ["L05"], true,
                loc.Format("InspectorV2_Finding_L05", outside.Min(i => frets[i]!.Value), from, last),
                merged ? loc["InspectorV2_Finding_L05Also"] : "", outside)
            {
                Fixes = fitsAnchor ? [Anchor(lowest, true, loc), details] : [details]
            });
        }
        if (e04 && !outside.Contains(indexString))
        {
            var indexFret = frets[indexString]!.Value;
            found.Add(new SoundFinding("E04", ["E04"], false, loc.Format("InspectorV2_Finding_E04", indexFret, from), "", [indexString])
            {
                Fixes = indexFret == lowest && fitsAnchor
                    ? [new SoundFix(SoundFixKind.Refinger, loc["InspectorV2_Refinger"], true), Anchor(indexFret, false, loc), details]
                    : [new SoundFix(SoundFixKind.Refinger, loc["InspectorV2_Refinger"], true), details]
            });
        }
        return found;
    }

    /// <summary>The fingers a chord gets from its anchor: each fretted string the finger over its fret (1 on the anchor
    ///     fret, up to 4), moved up when that finger is taken; open and unplayed strings get none.</summary>
    public static IReadOnlyList<int?> Refinger(IReadOnlyList<int?> frets, int anchor)
    {
        var used = new HashSet<int>();
        var fingers = new int?[frets.Count];
        for (var i = 0; i < frets.Count; i++)
        {
            if (frets[i] is not > 0) continue;
            var finger = Math.Clamp(frets[i]!.Value - anchor + 1, 1, 4);
            while (used.Contains(finger) && finger < 4) finger++;
            used.Add(finger);
            fingers[i] = finger;
        }
        return fingers;
    }

    /// <summary>The pending edits <paramref name="fix" /> stages; null for Details, which edits nothing.</summary>
    public static (PendingKey Key, int? Value)[]? EditsOf(SoundFix fix, IReadOnlyList<int?> frets, int anchor) => fix.Kind switch
    {
        SoundFixKind.Anchor => [(new PendingKey(PendingFields.Anchor, null), fix.Fret)],
        SoundFixKind.Refinger => Refinger(frets, anchor).Select((f, i) => (new PendingKey(PendingFields.Finger, i), f)).ToArray(),
        _ => null
    };

    private static SoundFix Anchor(int fret, bool primary, ILocalizationService loc) =>
        new(SoundFixKind.Anchor, loc.Format("InspectorV2_MoveAnchor", fret), primary, fret);
}
