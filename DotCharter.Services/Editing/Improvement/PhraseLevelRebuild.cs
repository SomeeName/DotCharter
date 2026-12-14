using DotCharter.Services.Editing.Fingering;

namespace DotCharter.Services.Editing.Improvement;

/// <summary>
///     Makes an arrangement's easier levels again from its hardest one, but only in the phrases a range touches, as a
///     copy of edits over a few measures needs: the charter's easier levels in every other phrase stay exactly as they
///     are. Dynamic difficulty works per phrase, so a phrase is the smallest piece that can be made again on its own.
///     The generator ranks the sounds of the whole song, so it runs on a copy of the arrangement and only the touched
///     phrases are taken from that copy.
/// </summary>
public static class PhraseLevelRebuild
{
    /// <summary>
    ///     The phrases that overlap [<paramref name="start" />, <paramref name="end" />) as one span: from the phrase the
    ///     range starts in to the first phrase at or after its end (null = the start or the end of the song). An
    ///     arrangement with no phrases gets the range itself.
    /// </summary>
    public static (FractionalPosition? Start, FractionalPosition? End) Span(Arrangement arrangement,
        FractionalPosition? start, FractionalPosition? end)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var markers = PhraseMarkers.All(arrangement).Select(m => m.Position).ToList();
        // No phrases yet: the range itself, so nothing outside it changes.
        if (markers.Count == 0) return (start, end);
        FractionalPosition? spanStart = null, spanEnd = null;
        foreach (var p in markers)
        {
            if (start is { } s && p <= s) spanStart = p;
            if (end is { } e && p >= e && spanEnd is null) spanEnd = p;
        }

        return (spanStart, spanEnd);
    }

    /// <summary>
    ///     Makes the <paramref name="levelCount" /> levels again from the hardest one (as
    ///     <see cref="ILevelGenerationService.TryGenerate" />), but writes the easier levels only inside the phrases that
    ///     overlap [<paramref name="start" />, <paramref name="end" />). Without a range that is the whole arrangement.
    ///     False, with the arrangement untouched, when the generator refuses.
    /// </summary>
    public static bool TryRebuild(ILevelGenerationService generator, Arrangement arrangement, int levelCount,
        IList<BeatMarker> beats, ArrangementFingeringStyle? songStyle, FractionalPosition? start, FractionalPosition? end)
    {
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(arrangement);
        if (start is null && end is null)
            return generator.TryGenerate(arrangement, levelCount, beats, songStyle: songStyle);

        // The copy keeps identities: its notes and chords move into the live arrangement, whose undo snapshot must
        // still reattach them.
        var made = ChartProjectCloner.CloneArrangement(arrangement, retainIdentities: true);
        if (!generator.TryGenerate(made, levelCount, beats, songStyle: songStyle)) return false;
        if (made.Levels.Count != arrangement.Levels.Count) return false;

        var (spanStart, spanEnd) = Span(arrangement, start, end);
        bool Inside(FractionalPosition p) => (spanStart is not { } s || p >= s) && (spanEnd is not { } e || p < e);

        var hardest = ChartLevels.Hardest(arrangement);
        var ours = arrangement.Levels.OrderBy(l => l.DifficultyIndex).ToList();
        var theirs = made.Levels.OrderBy(l => l.DifficultyIndex).ToList();
        var templateIds = new HashSet<int>();
        for (var i = 0; i < ours.Count; i++)
        {
            // The sync already wrote the hardest level; the generator's top level is a copy of it.
            if (ReferenceEquals(ours[i], hardest)) continue;
            Splice(ours[i].Notes, theirs[i].Notes, n => n.Position, Inside);
            Splice(ours[i].Chords, theirs[i].Chords, c => c.Position, Inside);
            Splice(ours[i].Anchors, theirs[i].Anchors, a => a.Position, Inside);
            Splice(ours[i].HandShapes, theirs[i].HandShapes, h => h.Position, Inside);
            Splice(ours[i].FretHandMutes, theirs[i].FretHandMutes, f => f.Position, Inside);
            templateIds.UnionWith(ours[i].Chords.Select(c => c.TemplateId));
            templateIds.UnionWith(ours[i].HandShapes.Select(h => h.TemplateId));
        }

        // Reduced grips the generator minted for the spliced chords and hand shapes (ids past every existing one).
        var known = arrangement.ChordTemplates.Select(t => t.Id).ToHashSet();
        foreach (var template in made.ChordTemplates)
        {
            if (!known.Contains(template.Id) && templateIds.Contains(template.Id)) arrangement.ChordTemplates.Add(template);
        }

        foreach (var marker in PhraseMarkers.All(made))
        {
            if (!Inside(marker.Position) || !made.PhraseInfos.TryGetValue(marker.Name, out var info)) continue;
            if (arrangement.PhraseInfos.TryGetValue(marker.Name, out var own)) own.MaxDifficulty = info.MaxDifficulty;
            else arrangement.PhraseInfos[marker.Name] = new PhraseInfo(info.MaxDifficulty, info.Solo);
        }

        return true;
    }

    // Replaces the items of ours that start inside the span with those of theirs, in position order.
    private static void Splice<T>(IList<T> ours, IList<T> theirs, Func<T, FractionalPosition> position,
        Func<FractionalPosition, bool> inside)
    {
        var kept = ours.Where(x => !inside(position(x))).Concat(theirs.Where(x => inside(position(x))))
            .OrderBy(position).ToList();
        ours.Clear();
        foreach (var item in kept) ours.Add(item);
    }
}
