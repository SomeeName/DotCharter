namespace DotCharter.UI.Input.Tools;

/// <summary>
///     Which syllables the lyric row's clicks pick: Ctrl+click adds or drops one, Shift+click takes every
///     syllable from the last click to this one (across lines), a box drag takes every syllable it touches,
///     and a whole line can be taken at once. Like a plain lyric click
///     (<see cref="EventInteractionTool.SelectLyricAlone" />), picking lyrics drops any note-lane selection.
///     <see cref="ISelectionService.SelectedLyric" /> stays the syllable clicked last, so a following
///     Shift+click ranges from it.
/// </summary>
public static class LyricRowSelection
{
    /// <summary>Ctrl+click: adds <paramref name="lyric" /> to the lyric selection, or takes it out when it is in.</summary>
    public static void Toggle(ISelectionService editorSelection, ISelectionService trackSelection, LyricEvent lyric)
    {
        var lyrics = editorSelection.SelectedLyrics.ToList();
        if (lyrics.Remove(lyric))
        {
            var primary = ReferenceEquals(editorSelection.SelectedLyric, lyric) ? null : editorSelection.SelectedLyric;
            Replace(editorSelection, trackSelection, lyrics, primary);
            return;
        }

        lyrics.Add(lyric);
        Replace(editorSelection, trackSelection, lyrics, lyric);
    }

    /// <summary>
    ///     Shift+click: every syllable between the last clicked one and <paramref name="lyric" />, both
    ///     included, in track order and across lines. The last clicked syllable stays the anchor. With
    ///     nothing clicked before, it selects <paramref name="lyric" /> alone.
    /// </summary>
    public static void SelectRange(ISelectionService editorSelection, ISelectionService trackSelection,
        IList<LyricPhrase> phrases, LyricEvent lyric)
    {
        var anchor = editorSelection.SelectedLyric;
        var flat = Flatten(phrases);
        var from = anchor == null ? -1 : flat.FindIndex(l => ReferenceEquals(l, anchor));
        var to = flat.FindIndex(l => ReferenceEquals(l, lyric));
        if (to < 0) return;
        if (from < 0)
        {
            Replace(editorSelection, trackSelection, [lyric], lyric);
            return;
        }

        var (low, high) = from <= to ? (from, to) : (to, from);
        Replace(editorSelection, trackSelection, flat.GetRange(low, high - low + 1), anchor);
    }

    /// <summary>Every syllable of <paramref name="phrase" />; with <paramref name="additive" /> added to what is selected.</summary>
    public static void SelectPhrase(ISelectionService editorSelection, ISelectionService trackSelection,
        LyricPhrase phrase, bool additive)
    {
        if (phrase.Lyrics.Count == 0) return;
        var lyrics = additive ? editorSelection.SelectedLyrics.ToList() : [];
        foreach (var lyric in phrase.Lyrics)
            if (!lyrics.Contains(lyric)) lyrics.Add(lyric);
        Replace(editorSelection, trackSelection, lyrics, phrase.Lyrics[0]);
    }

    /// <summary>
    ///     A box drag from <paramref name="fromMs" /> to <paramref name="toMs" />: every syllable whose
    ///     start-to-end span touches it, added to <paramref name="kept" /> (what was selected before an
    ///     additive drag; empty for a plain one).
    /// </summary>
    public static void SelectSpan(ISelectionService editorSelection, ISelectionService trackSelection,
        IList<LyricPhrase> phrases, IList<BeatMarker> beats, double fromMs, double toMs, IReadOnlyList<LyricEvent> kept)
    {
        var (low, high) = fromMs <= toMs ? (fromMs, toMs) : (toMs, fromMs);
        var lyrics = kept.ToList();
        foreach (var lyric in Flatten(phrases))
        {
            var start = lyric.Position.GetPositionMs(beats);
            var end = Math.Max(start, lyric.EndPosition.GetPositionMs(beats));
            if (end >= low && start <= high && !lyrics.Contains(lyric)) lyrics.Add(lyric);
        }

        Replace(editorSelection, trackSelection, lyrics, kept.Count > 0 ? editorSelection.SelectedLyric : null);
    }

    /// <summary>The line whose first syllable's start to last syllable's end holds <paramref name="ms" />, or null.</summary>
    public static LyricPhrase? PhraseAt(IList<LyricPhrase> phrases, IList<BeatMarker> beats, double ms)
    {
        foreach (var phrase in phrases)
        {
            if (phrase.Lyrics.Count == 0) continue;
            var start = phrase.Lyrics[0].Position.GetPositionMs(beats);
            var end = Math.Max(start, phrase.Lyrics[^1].EndPosition.GetPositionMs(beats));
            if (ms >= start && ms <= end) return phrase;
        }

        return null;
    }

    /// <summary>The line that holds <paramref name="lyric" />, or null.</summary>
    public static LyricPhrase? PhraseOf(IList<LyricPhrase> phrases, LyricEvent lyric) =>
        phrases.FirstOrDefault(p => p.Lyrics.Any(l => ReferenceEquals(l, lyric)));

    /// <summary>
    ///     Makes <paramref name="lyrics" /> the selection, dropping everything else. The scalar becomes
    ///     <paramref name="primary" /> when it is among them, else the last of them.
    /// </summary>
    public static void Replace(ISelectionService editorSelection, ISelectionService trackSelection,
        IReadOnlyList<LyricEvent> lyrics, LyricEvent? primary)
    {
        editorSelection.ClearSelections();
        if (!ReferenceEquals(trackSelection, editorSelection)) trackSelection.ClearSelections();
        SelectionBulkOps.ReplaceWith(editorSelection.SelectedLyrics, lyrics);

        if (primary != null && lyrics.Contains(primary)) editorSelection.SelectedLyric = primary;
    }

    private static List<LyricEvent> Flatten(IList<LyricPhrase> phrases)
    {
        var flat = new List<LyricEvent>();
        foreach (var phrase in phrases) flat.AddRange(phrase.Lyrics);
        return flat;
    }
}
