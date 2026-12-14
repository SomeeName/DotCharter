// Projects the windowed event points (with the section/phrase stickies), the proposed markers, tones, lyrics and the HUD's active tone into a FrameSnapshot.
using DotCharter.Rendering.Data.Render;
using DotCharter.Core.Domain.Vocals;

namespace DotCharter.Rendering.Data;

/// <summary>Fills the event, tone and lyric arrays of a <see cref="FrameSnapshot" /> for one frame;
/// owns the sticky-prefix cache and the active-tone change tick. One instance per snapshot.</summary>
internal sealed class SnapshotEventProjector
{
    private readonly SnapshotPositionCache _positions;
    private readonly SnapshotSelectionSets _selection;

    internal SnapshotEventProjector(SnapshotPositionCache positions, SnapshotSelectionSets selection)
    {
        _positions = positions;
        _selection = selection;
    }

    // Sticky-prefix cache for event points. Pinned badges (EventLayer.
    // DrawPinnedLabels) and the 3D HUD walk the projected events BACKWARDS
    // for the latest SECTION-carrying and the latest PHRASE-carrying entry —
    // each can sit arbitrarily far before the visible window (sections are
    // sparse; phrases dense). The backward scan early-exits once both are
    // found, but a chart missing one kind entirely would rescan its whole
    // prefix every frame, so results are cached per (collection identity,
    // count, window start) with the same 250 ms staleness bound the ghost
    // buffers use — in-place text edits change neither instance nor count.
    internal const long StickyRefreshIntervalMs = 250;

    private object? _stickyEventsRef;
    private int _stickyEventsCount;
    private int _stickyEventsWindowStart = -1;
    private long _stickyEventsTick;
    private int _stickySectionIdx = -1;
    private int _stickyPhraseIdx = -1;

    // The 3D HUD previews the next lyric line up to 5 s past the playhead
    // (HudComponent.RenderLyrics: StartTime <= TimeMs+5000),
    // which reaches beyond the 3D camera window (+4 s look-ahead) — the lyric
    // window is extended to cover it.
    private const double LyricLookaheadMs = 5000.0;

    private string _activeTonePrev = "";

    internal void UpdateEventsAndLyrics(FrameSnapshot snap, SnapshotUpdateContext ctx)
    {
        var eventPoints = ctx.EventPoints;
        var previewEvents = ctx.PreviewEventPoints;
        var lyricPhrases = ctx.LyricPhrases;
        var tones = ctx.Tones;
        var beats = ctx.ActiveBeats;

        // Events/tones/lyrics are projected from the visible window, not the FULL collection per frame —
        // a full projection would be an O(total chart) rebuild. GetVisibleRange's window
        // already includes the nearest item at-or-before the buffered left
        // edge, which is exactly the one-item lookback the pinned badge /
        // active-tone walks need for everything except the section/phrase
        // stickies handled below.
        TimelineMath.GetVisibleRange(eventPoints, ctx.ViewStartMs, ctx.ViewEndMs, beats,
            ctx.VisibleRangeBufferMs, out var epStart, out var epEnd);

        var now = Environment.TickCount64;
        if (!ReferenceEquals(eventPoints, _stickyEventsRef) ||
            eventPoints.Count != _stickyEventsCount ||
            epStart != _stickyEventsWindowStart ||
            now - _stickyEventsTick >= StickyRefreshIntervalMs)
        {
            _stickySectionIdx = -1;
            _stickyPhraseIdx = -1;
            for (var i = epStart - 1; i >= 0 && (_stickySectionIdx < 0 || _stickyPhraseIdx < 0); i--)
            {
                var ep = eventPoints[i];
                if (_stickySectionIdx < 0 && !string.IsNullOrEmpty(ep.Section)) _stickySectionIdx = i;
                if (_stickyPhraseIdx < 0 && !string.IsNullOrEmpty(ep.Phrase)) _stickyPhraseIdx = i;
            }

            _stickyEventsRef = eventPoints;
            _stickyEventsCount = eventPoints.Count;
            _stickyEventsWindowStart = epStart;
            _stickyEventsTick = now;
        }

        // Prepend the sticky entries in index (= time) order, deduplicated,
        // then the windowed range: backward walks over the projected array
        // then land on exactly the items the full projection produced.
        var stickyLo = Math.Min(_stickySectionIdx, _stickyPhraseIdx);
        var stickyHi = Math.Max(_stickySectionIdx, _stickyPhraseIdx);
        var epWindowCount = epEnd >= epStart && epEnd >= 0 ? epEnd - epStart + 1 : 0;
        FrameSnapshot.EnsureCapacity(ref snap.EventPoints, epWindowCount + 2);
        snap.EventPointCount = 0;
        if (stickyLo >= 0 && stickyLo != stickyHi) ProjectEventPoint(snap, eventPoints, stickyLo, ctx, beats);
        if (stickyHi >= 0) ProjectEventPoint(snap, eventPoints, stickyHi, ctx, beats);
        for (var i = epStart; i <= epEnd; i++) ProjectEventPoint(snap, eventPoints, i, ctx, beats);

        // Preview events are in-flight edit artifacts — a handful at most,
        // and not guaranteed sorted. Keep the full projection.
        snap.PreviewEventPointCount = previewEvents.Count;
        FrameSnapshot.EnsureCapacity(ref snap.PreviewEventPoints, snap.PreviewEventPointCount);
        for (var i = 0; i < snap.PreviewEventPointCount; i++)
        {
            snap.PreviewEventPoints[i] = new RenderEventPoint
            {
                Time = _positions.Ms(previewEvents[i].Position, beats),
                Phrase = previewEvents[i].Phrase,
                Section = previewEvents[i].Section,
                Events = previewEvents[i].Events,
                IsSelected = false,
                IsHovered = false
            };
        }

        UpdateProposedEventPoints(snap, ctx, beats);

        // Tones need no extra sticky handling: the pinned tone badge and the
        // HUD's active tone want the latest tone before the viewport / the
        // playhead, and the window's inclusive left edge is exactly that item.
        TimelineMath.GetVisibleRange(tones, ctx.ViewStartMs, ctx.ViewEndMs, beats,
            ctx.VisibleRangeBufferMs, out var tStart, out var tEnd);
        snap.ToneCount = tEnd >= tStart && tEnd >= 0 ? tEnd - tStart + 1 : 0;
        FrameSnapshot.EnsureCapacity(ref snap.Tones, snap.ToneCount);
        for (var i = 0; i < snap.ToneCount; i++)
        {
            var t = tones[tStart + i];
            snap.Tones[i] = new RenderToneChange
            {
                Time = _positions.Ms(t.Position, beats),
                ToneName = t.ToneName,
                IsSelected = _selection.Tones.Contains(t),
                IsHovered = ctx.HoveredTone == t
            };
        }

        ResolveActiveTone(snap, ctx);

        // Lyric phrases window by START time; the inclusive left edge keeps
        // the phrase still running across the window start. One extra phrase
        // of lookback absorbs mild overlap the same way AnchorStart-1 does.
        var lyricViewEnd = Math.Max(ctx.ViewEndMs, ctx.CurrentTimeMs + LyricLookaheadMs);
        TimelineMath.GetVisibleRange(lyricPhrases, ctx.ViewStartMs, lyricViewEnd, beats,
            ctx.VisibleRangeBufferMs, out var lpStart, out var lpEnd);
        lpStart = Math.Max(0, lpStart - 1);

        snap.LyricPhraseCount = lpEnd >= lpStart && lpEnd >= 0 ? lpEnd - lpStart + 1 : 0;
        FrameSnapshot.EnsureCapacity(ref snap.LyricPhrases, snap.LyricPhraseCount);
        var totalWords = 0;
        // Indexed — a foreach through the IList interface boxes one enumerator
        // per snapshot per frame.
        for (var i = 0; i < snap.LyricPhraseCount; i++) totalWords += lyricPhrases[lpStart + i].Lyrics.Count;
        FrameSnapshot.EnsureCapacity(ref snap.LyricWords, totalWords);
        snap.LyricWordCount = 0;
        for (var i = 0; i < snap.LyricPhraseCount; i++)
        {
            var lp = lyricPhrases[lpStart + i];
            var wordOffset = snap.LyricWordCount;
            var wordCount = lp.Lyrics.Count;
            for (var j = 0; j < wordCount; j++)
            {
                snap.LyricWords[snap.LyricWordCount++] = new RenderLyricWord
                {
                    Text = lp.Lyrics[j].Text,
                    Time = _positions.Ms(lp.Lyrics[j].Position, beats),
                    EndTime = _positions.Ms(lp.Lyrics[j].EndPosition, beats),
                    IsWordPart = lp.Lyrics[j].IsWordPart,
                    NeedsReview = lp.Lyrics[j].ReviewReasons != LyricReviewReason.None,
                    IsUnplaced = (lp.Lyrics[j].ReviewReasons & LyricReviewReason.Unplaced) != 0,
                    IsHovered = ReferenceEquals(ctx.HoveredLyric, lp.Lyrics[j]),
                    IsSelected = ReferenceEquals(ctx.SelectedLyric, lp.Lyrics[j]) ||
                                 _selection.Lyrics.Contains(lp.Lyrics[j])
                };
            }
            // The phrase's rendered bounds are its SYLLABLES' bounds — first
            // start to last end. The container's own Position/EndPosition are
            // stored fields nothing updates when auto-sync or a drag moves the
            // syllables, so brackets drawn from them detach from the pills.
            // Syllables are kept ascending
            // (the drag clamp forbids crossing), so first/last are the
            // extremes; the container bounds remain the fallback for a phrase
            // with no syllables.
            snap.LyricPhrases[i] = new RenderLyricPhrase
            {
                StartTime = wordCount > 0
                    ? snap.LyricWords[wordOffset].Time
                    : _positions.Ms(lp.Position, beats),
                EndTime = wordCount > 0
                    ? snap.LyricWords[snap.LyricWordCount - 1].EndTime
                    : _positions.Ms(lp.EndPosition, beats),
                WordOffset = wordOffset, WordCount = wordCount
            };
        }
    }

    // Resolve the single tone name the HUD shows this frame. Priority:
    //   1. HUD disabled (config toggle) ⇒ nothing.
    //   2. The rig-applied preset, when the in-game-tone coordinator is driving
    //      (GameplayToneHud.Rig set) — this is the tone actually on the rig.
    //   3. The arrangement's own tone: the latest ToneChange at/before the
    //      playhead, else the base/starting tone.
    // The change tick is bumped whenever the resolved name changes, so the HUD
    // can flash a brief emphasis on a switch.
    private void ResolveActiveTone(FrameSnapshot snap, SnapshotUpdateContext ctx)
    {
        var name = "";
        var approx = false;
        var fromRig = false;

        if (GameplayToneHud.Enabled)
        {
            if (GameplayToneHud.Rig is { } rig)
            {
                name = rig.Name;
                approx = rig.Approximated;
                fromRig = true;
            }
            else
            {
                name = ResolveArrangementTone(ctx);
            }
        }

        snap.ActiveToneName = name;
        snap.ActiveToneApproximated = approx;
        snap.ActiveToneFromRig = fromRig;
        if (!string.Equals(name, _activeTonePrev, StringComparison.Ordinal))
        {
            snap.ActiveToneChangedTick = Environment.TickCount64;
            _activeTonePrev = name;
        }
    }

    // The chart's own current tone: the latest tone change at or before the
    // playhead wins; before the first change (or a song with none) the base
    // tone plays. ctx.Tones is the FULL, possibly-unsorted change list, so this
    // takes the max-time entry ≤ playhead rather than trusting order.
    private string ResolveArrangementTone(SnapshotUpdateContext ctx)
    {
        var tones = ctx.Tones;
        var beats = ctx.ActiveBeats;
        var latest = "";
        var latestTime = double.NegativeInfinity;
        for (var i = 0; i < tones.Count; i++)
        {
            var t = tones[i];
            var timeMs = _positions.Ms(t.Position, beats);
            if (timeMs <= ctx.CurrentTimeMs && timeMs >= latestTime)
            {
                latestTime = timeMs;
                latest = t.ToneName;
            }
        }

        if (!string.IsNullOrEmpty(latest)) return latest;

        var arr = ctx.Arrangement;
        if (arr is null) return "";
        if (!string.IsNullOrWhiteSpace(arr.StartingTone)) return arr.StartingTone;
        return arr.ToneBase ?? "";
    }

    private void ProjectEventPoint(FrameSnapshot snap, IList<EventPoint> src, int i, SnapshotUpdateContext ctx,
        IList<BeatMarker> beats)
    {
        var ep = src[i];
        snap.EventPoints[snap.EventPointCount++] = new RenderEventPoint
        {
            Time = _positions.Ms(ep.Position, beats),
            Phrase = ep.Phrase,
            Section = ep.Section,
            IsSelected = _selection.Events.Contains(ep),
            IsHovered = ctx.HoveredEventPoint == ep,
            SectionIsEditTarget = ctx.EditTargetSections.Count > 0 && ctx.EditTargetSections.Contains(ep),
            PhraseIsEditTarget = ctx.EditTargetPhrases.Count > 0 && ctx.EditTargetPhrases.Contains(ep)
        };
    }

    /// <summary>The markers a pending change would add that fall in the buffered view.
    /// A handful at most, sorted by position; nothing is allocated once the array has grown.</summary>
    private void UpdateProposedEventPoints(FrameSnapshot snap, SnapshotUpdateContext ctx, IList<BeatMarker> beats)
    {
        var proposed = ctx.ProposedEventPoints;
        snap.ProposedEventPointCount = 0;
        if (proposed.Count == 0) return;
        FrameSnapshot.EnsureCapacity(ref snap.ProposedEventPoints, proposed.Count);
        var fromMs = ctx.ViewStartMs - ctx.VisibleRangeBufferMs;
        var toMs = ctx.ViewEndMs + ctx.VisibleRangeBufferMs;
        for (var i = 0; i < proposed.Count; i++)
        {
            var ep = proposed[i];
            var timeMs = _positions.Ms(ep.Position, beats);
            if (timeMs < fromMs || timeMs > toMs) continue;
            snap.ProposedEventPoints[snap.ProposedEventPointCount++] = new RenderEventPoint
            {
                Time = timeMs,
                Phrase = ep.Phrase,
                Section = ep.Section,
                SectionIsEditTarget = ep.Section.Length > 0,
                PhraseIsEditTarget = ep.Phrase.Length > 0
            };
        }
    }
}
