// Projects the windowed showlights (with the per-lane stickies) and the editor's show-light chip into a FrameSnapshot.
using DotCharter.Rendering.Data.Render;

namespace DotCharter.Rendering.Data;

/// <summary>Fills the showlight array and chip text of a <see cref="FrameSnapshot" /> for one frame;
/// owns the per-lane sticky cache. One instance per snapshot.</summary>
internal sealed class ShowlightProjector
{
    private readonly SnapshotPositionCache _positions;

    internal ShowlightProjector(SnapshotPositionCache positions) => _positions = positions;

    // Sticky-prefix cache for showlights, same idea as the event one above:
    // ShowlightsRenderComponent keeps the LAST fog/beam/laser entry at or
    // before the playhead — stage-light state is set once and held for
    // minutes, so the setting entry usually sits far before the visible
    // window. The latest pre-window entry PER LANE is prepended to the
    // windowed projection; replaying the (windowed) array then lands on the
    // identical per-lane state as replaying the whole chart did.
    private object? _stickyShowlightsRef;
    private int _stickyShowlightsCount;
    private int _stickyShowlightsWindowStart = -1;
    private long _stickyShowlightsTick;
    private int _stickyFogIdx = -1;
    private int _stickyBeamIdx = -1;
    private int _stickyLaserIdx = -1;

    internal void UpdateShowlights(FrameSnapshot snap, SnapshotUpdateContext ctx)
    {
        var beats = ctx.ActiveBeats;
        var src = ctx.Showlights;

        TimelineMath.GetVisibleRange(src, ctx.ViewStartMs, ctx.ViewEndMs, beats,
            ctx.VisibleRangeBufferMs, out var slStart, out var slEnd);

        var now = Environment.TickCount64;
        if (!ReferenceEquals(src, _stickyShowlightsRef) ||
            src.Count != _stickyShowlightsCount ||
            slStart != _stickyShowlightsWindowStart ||
            now - _stickyShowlightsTick >= SnapshotEventProjector.StickyRefreshIntervalMs)
        {
            _stickyFogIdx = -1;
            _stickyBeamIdx = -1;
            _stickyLaserIdx = -1;
            for (var i = slStart - 1;
                 i >= 0 && (_stickyFogIdx < 0 || _stickyBeamIdx < 0 || _stickyLaserIdx < 0);
                 i--)
            {
                // Lane resolution mirrors the projection below exactly:
                // Fog/Beams map 1:1, everything else lands on Lasers.
                ShowlightCatalog.TryGetDefinition(src[i].Type, src[i].Note, out var def);
                switch (def.Lane)
                {
                    case ShowlightLane.Fog:
                        if (_stickyFogIdx < 0) _stickyFogIdx = i;
                        break;
                    case ShowlightLane.Beams:
                        if (_stickyBeamIdx < 0) _stickyBeamIdx = i;
                        break;
                    default:
                        if (_stickyLaserIdx < 0) _stickyLaserIdx = i;
                        break;
                }
            }

            _stickyShowlightsRef = src;
            _stickyShowlightsCount = src.Count;
            _stickyShowlightsWindowStart = slStart;
            _stickyShowlightsTick = now;
        }

        // Prepend the (distinct) sticky entries in ascending index order so
        // the projected array stays time-sorted, then the windowed range.
        var a = _stickyFogIdx;
        var b = _stickyBeamIdx;
        var c = _stickyLaserIdx;
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);

        var slWindowCount = slEnd >= slStart && slEnd >= 0 ? slEnd - slStart + 1 : 0;
        FrameSnapshot.EnsureCapacity(ref snap.Showlights, slWindowCount + 3);
        snap.ShowlightCount = 0;
        if (a >= 0) ProjectShowlight(snap, src, a, beats);
        if (b >= 0) ProjectShowlight(snap, src, b, beats);
        if (c >= 0) ProjectShowlight(snap, src, c, beats);
        for (var i = slStart; i <= slEnd; i++) ProjectShowlight(snap, src, i, beats);

        UpdateShowlightChip(snap, ctx.ShowlightChipLabels, ctx.ShowlightEditorOpen);
    }

    private readonly ShowlightChipState _chip = new();

    private void UpdateShowlightChip(FrameSnapshot snap, ShowlightChipLabels? labels, bool editorOpen)
    {
        if (labels is null)
        {
            snap.ShowlightChipText = _chip.Clear();
            return;
        }

        var fog = StageLights.ResolveLane(snap.Showlights, snap.ShowlightCount, RenderShowlightLane.Fog, snap.CurrentTimeMs).Current;
        var beam = StageLights.ResolveLane(snap.Showlights, snap.ShowlightCount, RenderShowlightLane.Beams, snap.CurrentTimeMs).Current;
        var laser = StageLights.ResolveLane(snap.Showlights, snap.ShowlightCount, RenderShowlightLane.Lasers, snap.CurrentTimeMs).Current;
        snap.ShowlightChipText = _chip.Update(labels, editorOpen, fog?.Note, beam?.Note, laser?.Note);
    }

    private void ProjectShowlight(FrameSnapshot snap, IList<Showlight> src, int i, IList<BeatMarker> beats)
    {
        var sl = src[i];
        ShowlightCatalog.TryGetDefinition(sl.Type, sl.Note, out var def);
        var lane = def.Lane;
        var note = sl.Note != 0 ? sl.Note : def.Note;
        var color = ShowlightPalette.ColorFromNote(note);

        snap.Showlights[snap.ShowlightCount++] = new RenderShowlight
        {
            Time = _positions.Ms(sl.Position, beats),
            Note = note,
            Lane = lane switch
            {
                ShowlightLane.Fog => RenderShowlightLane.Fog,
                ShowlightLane.Beams => RenderShowlightLane.Beams,
                _ => RenderShowlightLane.Lasers
            },
            R = color.R,
            G = color.G,
            B = color.B
        };
    }
}
