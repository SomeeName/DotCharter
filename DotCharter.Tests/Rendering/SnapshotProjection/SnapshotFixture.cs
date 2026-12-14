using DotCharter.Rendering.Data;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

/// <summary>Shared chart pieces for the FrameSnapshot collaborator tests: beat i sits at i * 500 ms.</summary>
internal static class SnapshotFixture
{
    public static List<BeatMarker> Beats(int count, int beatsPerMeasure = 4)
        => [.. Enumerable.Range(0, count).Select(i => new BeatMarker
        {
            Time = i * 500.0, Bpm = 120, IsMeasure = i % beatsPerMeasure == 0, BeatsInMeasure = beatsPerMeasure
        })];

    /// <summary>A context with every index range empty and the given view window.</summary>
    public static SnapshotUpdateContext Context(IList<BeatMarker> beats, double viewStartMs = 0, double viewEndMs = 1000)
        => new()
        {
            ActiveBeats = beats,
            ViewStartMs = viewStartMs,
            ViewEndMs = viewEndMs,
            VisibleRangeBufferMs = 0,
            NoteEnd = -1,
            ChordEnd = -1,
            AnchorEnd = -1,
            HandShapeEnd = -1,
            BeatEnd = -1,
            GhostNoteEnd = -1,
            GhostChordEnd = -1
        };
}
