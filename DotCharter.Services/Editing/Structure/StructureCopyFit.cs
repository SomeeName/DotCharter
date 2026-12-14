using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Services.Editing.Structure;

/// <summary>
///     "Fit to target" for a structure copy: before the markers of the source are merged into the target they are
///     adjusted to the notes the target plays, so the copy does not bring in findings of its own.
///     <list type="bullet">
///         <item>A marker that would cut a note or chord still ringing moves to the first bar line after the ring.</item>
///         <item>
///             A copied noguitar section or phrase that lies over notes of the target is renamed to the section or
///             phrase before it, or <c>transition</c> when there is none.
///         </item>
///     </list>
///     It works on the copies of the source's markers, so a second run asks the same questions and gets the same
///     answers: the markers the first run wrote are already there and nothing changes.
/// </summary>
internal static class StructureCopyFit
{
    /// <summary>The name a copied noguitar marker gets when no playable section or phrase comes before it.</summary>
    public const string Transition = "transition";

    private const int MaxMoves = 256;

    /// <summary>
    ///     Adjusts <paramref name="markers" /> (copies of the source's markers) to <paramref name="target" />; returns one line per change.
    ///     The new position of each phrase marker that moved is added to <paramref name="movedPhrases" />, for the hand shapes it now falls inside.
    /// </summary>
    public static List<string> Fit(List<EventPoint> markers, Arrangement target, IList<BeatMarker> beats, List<FractionalPosition>? movedPhrases = null)
    {
        var report = new List<string>();
        markers.Sort((a, b) => a.Position.CompareTo(b.Position));
        var rings = Rings(target);
        var starts = Starts(target);
        for (var i = 0; i < markers.Count; i++)
            Move(markers, i, rings, target, beats, report, movedPhrases);

        Rename(markers, target, starts, beats, report);
        return report;
    }

    /// <summary>
    ///     The menu's fitted copy of <paramref name="source" /> onto <paramref name="target" /> (both in <paramref name="project" />, a clone the caller may change):
    ///     the markers fitted, merged, and a hand shape held across a moved phrase marker split at its new place. Returns how many markers were written.
    /// </summary>
    public static int CopyFitted(IChordNamingPolicy policy, ChartProject project, Arrangement source, Arrangement target, AppConfig config, List<string> report)
    {
        var markers = StructureMarkerMerge.StructureMarkers(source);
        var moved = new List<FractionalPosition>();
        report.AddRange(Fit(markers, target, project.Beats, moved));
        var written = StructureMarkerMerge.MergeInto(markers, source.PhraseInfos, target);
        if (moved.Count > 0) Proposals.PhraseStartHandShapeSplits.Splits(policy, project, target, moved.ToHashSet(), config, []);
        return written;
    }

    private static void Move(List<EventPoint> markers, int index, List<(FractionalPosition Start, FractionalPosition End, bool Linked)> rings,
        Arrangement target, IList<BeatMarker> beats, List<string> report, List<FractionalPosition>? movedPhrases)
    {
        var marker = markers[index];
        var position = marker.Position;
        var limit = index + 1 < markers.Count ? markers[index + 1].Position : (FractionalPosition?)null;
        if (CutBy(rings, position) is null) return;

        for (var moves = 0; moves < MaxMoves; moves++)
        {
            if (CutBy(rings, position) is not { } end) break;
            var next = NextBarLine(beats, position, end);
            if (next is not { } line || (limit is { } l && line >= l))
            {
                report.Add($"kept \"{Label(marker)}\" at bar {Bar(beats, marker.Position)}: it cuts a ringing note and no bar line is free after it");
                return;
            }

            position = line;
        }

        if (CutBy(rings, position) is not null) return;
        var existing = target.EventPoints.FirstOrDefault(e => e.Position == position);
        var from = marker.Position;
        if (existing is not null && !Compatible(existing, marker))
        {
            report.Add($"kept \"{Label(marker)}\" at bar {Bar(beats, from)}: it cuts a ringing note and bar {Bar(beats, position)} already has a different marker");
            return;
        }

        marker.Position = position;
        if (!string.IsNullOrWhiteSpace(marker.Phrase)) movedPhrases?.Add(position);
        if (existing is null)
        {
            report.Add($"moved \"{Label(marker)}\" from bar {Bar(beats, from)} to bar {Bar(beats, position)}: a note was still ringing at the first");
        }
    }

    private static void Rename(List<EventPoint> markers, Arrangement target, List<FractionalPosition> starts, IList<BeatMarker> beats,
        List<string> report)
    {
        var combined = target.EventPoints.Where(e => !markers.Any(m => m.Position == e.Position)).Concat(markers)
            .OrderBy(e => e.Position).ToList();
        foreach (var marker in markers)
        {
            var at = target.EventPoints.FirstOrDefault(e => e.Position == marker.Position);
            if (IsNoguitarSection(marker.Section))
            {
                var end = combined.FirstOrDefault(e => e.Position > marker.Position && !string.IsNullOrWhiteSpace(e.Section))?.Position;
                if (Plays(starts, marker.Position, end))
                {
                    var was = marker.Section;
                    marker.Section = Before(combined, marker.Position, e => e.Section, IsNoguitarSection);
                    if (at is null || at.Section != marker.Section)
                        report.Add($"renamed section \"{was}\" at bar {Bar(beats, marker.Position)} to \"{marker.Section}\": the arrangement plays notes there");
                }
            }

            if (IsNoguitarPhrase(marker.Phrase))
            {
                var end = combined.FirstOrDefault(e => e.Position > marker.Position && !string.IsNullOrWhiteSpace(e.Phrase))?.Position;
                if (Plays(starts, marker.Position, end))
                {
                    var was = marker.Phrase;
                    marker.Phrase = Before(combined, marker.Position, e => e.Phrase, IsNoguitarPhrase);
                    if (at is null || at.Phrase != marker.Phrase)
                        report.Add($"renamed phrase \"{was}\" at bar {Bar(beats, marker.Position)} to \"{marker.Phrase}\": the arrangement plays notes there");
                }
            }
        }
    }

    // The name before the position that is something to play: not empty, not noguitar, COUNT or END.
    private static string Before(List<EventPoint> combined, FractionalPosition position, Func<EventPoint, string> name, Func<string, bool> isNoguitar)
    {
        for (var i = combined.Count - 1; i >= 0; i--)
        {
            if (combined[i].Position >= position) continue;
            var candidate = name(combined[i]).Trim();
            if (candidate.Length == 0 || isNoguitar(candidate) ||
                candidate.Equals("COUNT", StringComparison.OrdinalIgnoreCase) || candidate.Equals("END", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return candidate;
        }

        return Transition;
    }

    private static bool IsNoguitarSection(string name) => name.StartsWith(StructureCopyExtras.NoGuitar, StringComparison.OrdinalIgnoreCase);

    private static bool IsNoguitarPhrase(string name) =>
        name.StartsWith(StructureCopyExtras.NoGuitar, StringComparison.OrdinalIgnoreCase) || name.Equals("ng", StringComparison.OrdinalIgnoreCase);

    // The marker the target has where this one would land is what an earlier run wrote (or says nothing different): a
    // noguitar name here may already be renamed there.
    private static bool Compatible(EventPoint existing, EventPoint marker) =>
        Agrees(existing.Section, marker.Section, IsNoguitarSection) && Agrees(existing.Phrase, marker.Phrase, IsNoguitarPhrase);

    private static bool Agrees(string there, string ours, Func<string, bool> isNoguitar) =>
        string.IsNullOrWhiteSpace(there) || there == ours || isNoguitar(ours);

    private static string Label(EventPoint marker) =>
        !string.IsNullOrWhiteSpace(marker.Section) ? marker.Section : !string.IsNullOrWhiteSpace(marker.Phrase) ? marker.Phrase : "marker";

    // Every note and chord that holds a sound past its start, on any level.
    private static List<(FractionalPosition Start, FractionalPosition End, bool Linked)> Rings(Arrangement arrangement)
    {
        var rings = new List<(FractionalPosition, FractionalPosition, bool)>();
        foreach (var level in arrangement.Levels)
        {
            foreach (var note in level.Notes)
            {
                if (note.Sustain != FractionalPosition.Zero || note.LinkNext) rings.Add((note.Position, note.EndPosition, note.LinkNext));
            }

            foreach (var chord in level.Chords)
            {
                if (chord.ChordNotes.Count > 0) rings.Add((chord.Position, chord.EndPosition, chord.HasLinkNext()));
            }
        }

        return rings;
    }

    private static List<FractionalPosition> Starts(Arrangement arrangement) =>
        [.. arrangement.Levels.SelectMany(l => l.Notes.Select(n => n.Position).Concat(l.Chords.Select(c => c.Position)))];

    // The end of the longest ring a marker at the position would cut, like the D17 check: strictly inside, or on the end of a linked sound.
    private static FractionalPosition? CutBy(List<(FractionalPosition Start, FractionalPosition End, bool Linked)> rings, FractionalPosition position)
    {
        FractionalPosition? end = null;
        foreach (var ring in rings)
        {
            if (ring.Start >= position || position > ring.End || (position == ring.End && !ring.Linked)) continue;
            if (end is not { } best || ring.End > best) end = ring.End;
        }

        return end;
    }

    private static bool Plays(List<FractionalPosition> starts, FractionalPosition from, FractionalPosition? to) =>
        starts.Any(s => s >= from && (to is not { } end || s < end));

    // The first bar line after the position that is not before the end of the ring.
    private static FractionalPosition? NextBarLine(IList<BeatMarker> beats, FractionalPosition position, FractionalPosition ringEnd)
    {
        for (var i = Math.Max(0, position.BeatId); i < beats.Count; i++)
        {
            if (!beats[i].IsMeasure) continue;
            var line = new FractionalPosition(i);
            if (line > position && line >= ringEnd) return line;
        }

        return null;
    }

    private static int Bar(IList<BeatMarker> beats, FractionalPosition position)
    {
        var bar = 0;
        for (var i = 0; i < beats.Count && i <= position.BeatId; i++)
        {
            if (beats[i].IsMeasure) bar++;
        }

        return Math.Max(1, bar);
    }
}
