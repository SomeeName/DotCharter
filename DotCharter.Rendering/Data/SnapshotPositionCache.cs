// The per-frame FractionalPosition -> ms cache every FrameSnapshot projector shares.
using BeatMarker = DotCharter.Core.Domain.Events.BeatMarker;

namespace DotCharter.Rendering.Data;

/// <summary>
///     Converts chart positions to milliseconds once per frame. Shared by every projector of one
///     <see cref="FrameSnapshot" /> and cleared at the start of each <see cref="FrameSnapshot.Update" />, so
///     dragging the beat map moves the notes on the very next frame. <see cref="Clear" /> keeps the buckets,
///     so a steady frame allocates nothing.
/// </summary>
internal sealed class SnapshotPositionCache
{
    private readonly Dictionary<FractionalPosition, double> _positionCache = [];

    /// <summary>Forgets every cached position; the cache is only valid for one frame.</summary>
    internal void Clear() => _positionCache.Clear();

    /// <summary>The time of <paramref name="pos" /> in ms against <paramref name="beats" />, cached for the frame.</summary>
    internal double Ms(FractionalPosition pos, IList<BeatMarker> beats)
    {
        if (_positionCache.TryGetValue(pos, out var cachedValue)) return cachedValue;
        var computed = pos.GetPositionMs(beats);
        _positionCache[pos] = computed;
        return computed;
    }
}
