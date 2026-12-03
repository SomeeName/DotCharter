using System.Globalization;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>One chord's checked change: where it was, the shape it had, and the fingers and name it gets.</summary>
public sealed record ChartChordChange(
    int ChordIndex,
    FractionalPosition Position,
    string FretSignature,
    int OldTemplateId,
    IReadOnlyDictionary<int, int> Fingers,
    string Name);

/// <summary>A chord the plan depends on staying as it was (the anchor kind's free fingerings follow).</summary>
public sealed record ChartChordGuard(int ChordIndex, FractionalPosition Position, string FretSignature, int TemplateId);

/// <summary>
///     A checked anchor, fingering or chord-name proposal, ready to write. It refers to the chart
///     by position and index only, so it can be checked on a copy and applied to the live chart;
///     the guards (<see cref="SeenNotes" />, <see cref="SeenAnchors" />, <see cref="Guards" />, each
///     chord's signature) say whether the live chart is still the one that was checked.
/// </summary>
public sealed record ChartSoundPlan(
    FractionalPosition Start,
    FractionalPosition? End,
    IReadOnlyList<ProposalAnchor>? Anchors,
    IReadOnlyList<ChartChordChange> Chords,
    IReadOnlyList<ProposalNote>? SeenNotes = null,
    bool FingersFollowAnchors = false,
    IReadOnlyList<ChartChordGuard>? Guards = null,
    IReadOnlyList<ProposalAnchor>? SeenAnchors = null)
{
    /// <summary>Whether a position lies in the span (start inclusive, end exclusive).</summary>
    public bool Contains(FractionalPosition position) => position >= Start && (End is not { } end || position < end);

    /// <summary>How many things the plan changes.</summary>
    public int ChangeCount => (Anchors?.Count ?? 0) + Chords.Count;
}

/// <summary>The chart facts the echo check compares against, spelled one way.</summary>
public static class ChartSoundFacts
{
    /// <summary>A template's frets as <c>string:fret</c> pairs, the identity a guard compares.</summary>
    public static string Signature(ChordTemplate template)
        => string.Join(",", template.Frets.OrderBy(kv => kv.Key)
            .Select(kv => string.Create(CultureInfo.InvariantCulture, $"{kv.Key}:{kv.Value}")));

    /// <summary>The template's frets, one per string, −1 for an unused string.</summary>
    public static int[] FretArray(ChordTemplate template, int strings)
    {
        var frets = new int[strings];
        for (var s = 0; s < strings; s++) frets[s] = template.Frets.TryGetValue(s, out var f) && f >= 0 ? f : -1;
        return frets;
    }

    /// <summary>The template's fingers, one per string, −1 for none.</summary>
    public static int[] FingerArray(ChordTemplate template, int strings)
    {
        var fingers = new int[strings];
        for (var s = 0; s < strings; s++) fingers[s] = template.Fingers.TryGetValue(s, out var f) && f >= 0 ? f : -1;
        return fingers;
    }

    /// <summary>The arrangement's string count: the tuning's length, else the stored count.</summary>
    public static int StringCount(Arrangement arrangement)
        => arrangement.Tuning.Length > 0 ? arrangement.Tuning.Length : arrangement.StringCount;

    /// <summary>The notes in a span, in the order the echo is compared.</summary>
    public static List<ProposalNote> NotesIn(ChartLevel level, ChartSoundPlan span) =>
        [.. level.Notes.Where(n => span.Contains(n.Position)).OrderBy(n => n.Position).ThenBy(n => n.StringIndex)
            .Select(n => new ProposalNote(n.Position, n.StringIndex, n.Fret))];

    /// <summary>The anchors in a span, sorted (a level's anchors are not sorted mid-session).</summary>
    public static List<ProposalAnchor> AnchorsIn(ChartLevel level, ChartSoundPlan span) =>
        [.. level.Anchors.Where(a => span.Contains(a.Position)).OrderBy(a => a.Position)
            .Select(a => new ProposalAnchor(a.Position, a.Fret, a.Width))];
}
