// Projects the windowed anchors (live, proposed, preview), beats with measure numbers and hand shapes (live, suggested, preview) into a FrameSnapshot.
using DotCharter.Rendering.Data.Render;
using DotCharter.Core.Graphics;

namespace DotCharter.Rendering.Data;

/// <summary>Fills the anchor, beat and hand-shape arrays of a <see cref="FrameSnapshot" /> for one
/// frame; owns the measure-number prefix cache. One instance per snapshot.</summary>
internal sealed class SnapshotTimelineProjector
{
    private readonly SnapshotPositionCache _positions;
    private readonly SnapshotSelectionSets _selection;

    internal SnapshotTimelineProjector(SnapshotPositionCache positions, SnapshotSelectionSets selection)
    {
        _positions = positions;
        _selection = selection;
    }

    // Per-snapshot measure prefix; revisions cover in-place edits.
    private object? _measurePrefixBeatsRef;
    private int _measurePrefixBeatCount = -1;
    private int _measurePrefixBeatStart = -1;
    private int _measurePrefixCount;
    private long _measurePrefixVersion = -1;

    internal void UpdateCoreTimeline(FrameSnapshot snap, SnapshotUpdateContext ctx)
    {
        snap.AnchorCount = ctx.AnchorEnd >= ctx.AnchorStart && ctx.AnchorEnd >= 0 ? ctx.AnchorEnd - ctx.AnchorStart + 1 : 0;
        FrameSnapshot.EnsureCapacity(ref snap.Anchors, snap.AnchorCount);
        for (var i = 0; i < snap.AnchorCount; i++)
        {
            var a = ctx.ActiveAnchors[ctx.AnchorStart + i];
            var timeMs = _positions.Ms(a.Position, ctx.ActiveBeats);

            var nextA = ctx.AnchorStart + i + 1 < ctx.ActiveAnchors.Count
                ? ctx.ActiveAnchors[ctx.AnchorStart + i + 1]
                : null;
            var endMs = AnchorSpan.EndTimeMs(timeMs,
                nextA != null ? _positions.Ms(nextA.Position, ctx.ActiveBeats) : null, ctx.CurrentTimeMs);

            snap.Anchors[i] = new RenderAnchor
            {
                Time = timeMs,
                EndTime = endMs,
                Fret = (byte)a.Fret,
                Width = (byte)a.Width,
                IsSelected = _selection.Anchors.Contains(a),
                IsHovered = ctx.HoveredAnchor == a,
                IsEditTarget = ctx.EditTargetAnchors.Count > 0 && ctx.EditTargetAnchors.Contains(a)
            };
        }

        UpdateProposedAnchors(snap, ctx);

        snap.BeatCount = ctx.BeatEnd >= ctx.BeatStart && ctx.BeatEnd >= 0 ? ctx.BeatEnd - ctx.BeatStart + 1 : 0;
        FrameSnapshot.EnsureCapacity(ref snap.Beats, snap.BeatCount);

        // Count measure starts before the window. Cache by content revision
        // during playback; unversioned callers recount to catch in-place edits
        // and undo without an O(all preceding beats) walk in versioned frames.
        var beatsList = ctx.ActiveBeats;
        if (ctx.BeatsVersion < 0 || ctx.BeatsVersion != _measurePrefixVersion ||
            !ReferenceEquals(beatsList, _measurePrefixBeatsRef) ||
            beatsList.Count != _measurePrefixBeatCount ||
            ctx.BeatStart != _measurePrefixBeatStart)
        {
            var prefix = 0;
            for (var i = 0; i < ctx.BeatStart; i++)
            {
                if (beatsList[i].IsMeasure)
                    prefix++;
            }

            _measurePrefixBeatsRef = beatsList;
            _measurePrefixBeatCount = beatsList.Count;
            _measurePrefixBeatStart = ctx.BeatStart;
            _measurePrefixCount = prefix;
            _measurePrefixVersion = ctx.BeatsVersion;
        }

        var measureCounter = _measurePrefixCount;
        for (var i = ctx.BeatStart; i <= ctx.BeatEnd; i++)
        {
            var b = beatsList[i];
            if (b.IsMeasure) measureCounter++;

            snap.Beats[i - ctx.BeatStart] = new RenderBeat
            {
                Time = b.Time, IsMeasure = b.IsMeasure, IsAnchor = b.IsAnchor, HasFermata = b.HasFermata,
                Bpm = b.Bpm, BeatsInMeasure = b.BeatsInMeasure, NoteDenominator = b.NoteDenominator,
                MeasureNumber = measureCounter
            };
        }

        snap.HandShapeCount = ctx.HandShapeEnd >= ctx.HandShapeStart && ctx.HandShapeEnd >= 0
            ? ctx.HandShapeEnd - ctx.HandShapeStart + 1
            : 0;
        FrameSnapshot.EnsureCapacity(ref snap.HandShapes, snap.HandShapeCount);
        for (var i = 0; i < snap.HandShapeCount; i++)
        {
            var hs = ctx.ActiveHandShapes[ctx.HandShapeStart + i];
            // A committed bar prints its TEMPLATE's name (HandShape.Name is the
            // preview gesture's scratch label and goes stale on a committed bar).
            var template = ChordTemplateProjector.FindTemplate(ctx.ActiveTemplates, hs.TemplateId);
            snap.HandShapes[i] = new RenderHandShape
            {
                Time = _positions.Ms(hs.Position, ctx.ActiveBeats),
                EndTime = _positions.Ms(hs.EndPosition, ctx.ActiveBeats),
                TemplateId = hs.TemplateId,
                Label = template?.Name,
                IsArpeggio = template?.IsArpeggio ?? false,
                IsSelected = _selection.HandShapes.Contains(hs),
                IsHovered = ctx.HoveredHandShape == hs,
                HasFinding = ctx.HandShapeFindings.Contains(hs),
                IsEditTarget = ctx.EditTargetHandShapes.Contains(hs)
            };
            if (template == null) continue;
            var ghosts = HandShapeGhostGems.Shown(template, hs, ctx.ActiveNotes, ctx.ActiveChords);
            if (ghosts != 0)
                HandShapeGhostGems.Fill(ref snap.HandShapes[i], template, ghosts, hs.Position, ctx.ActiveNotes, ctx.ActiveChords);
        }
    }

    /// <summary>The suggested bars that reach into the view. The list is sorted by start,
    /// so the walk stops at the first one starting past the window.</summary>
    internal void UpdateSuggestedHandShapes(FrameSnapshot snap, SnapshotUpdateContext ctx)
    {
        var beats = ctx.ActiveBeats;
        var suggested = ctx.SuggestedHandShapes;
        var from = ctx.ViewStartMs - ctx.VisibleRangeBufferMs;
        var to = ctx.ViewEndMs + ctx.VisibleRangeBufferMs;
        FrameSnapshot.EnsureCapacity(ref snap.SuggestedHandShapes, suggested.Count);
        snap.SuggestedHandShapeCount = 0;
        for (var i = 0; i < suggested.Count; i++)
        {
            var hs = suggested[i];
            var start = _positions.Ms(hs.Position, beats);
            if (start > to) break;
            var end = _positions.Ms(hs.EndPosition, beats);
            if (end < from) continue;
            snap.SuggestedHandShapes[snap.SuggestedHandShapeCount++] = new RenderHandShape
            {
                Time = start,
                EndTime = end,
                TemplateId = hs.TemplateId,
                Label = hs.Name,
                IsSuggested = true
            };
        }
    }

    /// <summary>
    ///     The anchors a pending change would add, windowed like the live ones: each
    ///     spans to the next proposed anchor (or, for the last, the anchor tail) and is kept
    ///     when that span reaches the view. Indexed over a position-sorted list; nothing is
    ///     allocated once the array has grown.
    /// </summary>
    private void UpdateProposedAnchors(FrameSnapshot snap, SnapshotUpdateContext ctx)
    {
        var proposed = ctx.ProposedAnchors;
        snap.ProposedAnchorCount = 0;
        if (proposed.Count == 0) return;
        FrameSnapshot.EnsureCapacity(ref snap.ProposedAnchors, proposed.Count);
        var fromMs = ctx.ViewStartMs - ctx.VisibleRangeBufferMs;
        var toMs = ctx.ViewEndMs + ctx.VisibleRangeBufferMs;
        for (var i = 0; i < proposed.Count; i++)
        {
            var a = proposed[i];
            var timeMs = _positions.Ms(a.Position, ctx.ActiveBeats);
            if (timeMs > toMs) break;
            var endMs = i + 1 < proposed.Count
                ? _positions.Ms(proposed[i + 1].Position, ctx.ActiveBeats)
                : timeMs + RenderingConstants.AnchorTailMaxMs;
            if (endMs < fromMs) continue;
            snap.ProposedAnchors[snap.ProposedAnchorCount++] = new RenderAnchor
            {
                Time = timeMs,
                EndTime = endMs,
                Fret = (byte)a.Fret,
                Width = (byte)a.Width,
                IsEditTarget = true
            };
        }
    }

    internal void UpdatePreviewHandShapesAndAnchors(FrameSnapshot snap, SnapshotUpdateContext ctx)
    {
        var beats = ctx.ActiveBeats;

        snap.PreviewHandShapeCount = ctx.PreviewHandShapes.Count;
        FrameSnapshot.EnsureCapacity(ref snap.PreviewHandShapes, snap.PreviewHandShapeCount);
        for (var i = 0; i < snap.PreviewHandShapeCount; i++)
        {
            var hs = ctx.PreviewHandShapes[i];
            snap.PreviewHandShapes[i] = new RenderHandShape
            {
                Time = _positions.Ms(hs.Position, beats),
                EndTime = _positions.Ms(hs.EndPosition, beats),
                TemplateId = hs.TemplateId,
                IsSelected = false,
                IsHovered = false,
                Label = hs.Name,
                IsArpeggio = ChordTemplateProjector.FindTemplate(ctx.ActiveTemplates, hs.TemplateId)?.IsArpeggio ?? false
            };
        }

        snap.PreviewAnchorCount = ctx.PreviewAnchors.Count;
        FrameSnapshot.EnsureCapacity(ref snap.PreviewAnchors, snap.PreviewAnchorCount);
        for (var i = 0; i < snap.PreviewAnchorCount; i++)
        {
            var a = ctx.PreviewAnchors[i];
            var timeMs = _positions.Ms(a.Position, beats);

            var endMs = Math.Max(ctx.CurrentTimeMs + HighwaySpeedPolicy.MaxHorizonMs,
                timeMs + RenderingConstants.AnchorTailMaxMs);
            // Indexed: ActiveAnchors is an IList<T> over an ObservableCollection,
            // so a foreach boxes an enumerator — here once per PREVIEW ANCHOR per
            // frame, and this runs on the 3D gameplay path too, not just the 2D
            // timeline.
            var activeAnchors = ctx.ActiveAnchors;
            for (var j = 0; j < activeAnchors.Count; j++)
            {
                var realA = activeAnchors[j];
                if (realA.Position > a.Position)
                {
                    endMs = _positions.Ms(realA.Position, beats);
                    break;
                }
            }

            snap.PreviewAnchors[i] = new RenderAnchor
            {
                Time = timeMs,
                EndTime = endMs,
                Fret = (byte)a.Fret,
                Width = (byte)a.Width,
                IsSelected = false,
                IsHovered = false
            };
        }
    }
}
