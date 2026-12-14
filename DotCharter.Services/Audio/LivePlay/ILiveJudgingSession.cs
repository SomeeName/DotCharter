// ILiveJudgingSession: the part of the Live Play session the worker tick judges with.

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>What <see cref="LivePlayTickWorker" /> asks of the session on each tick: offer an attack,
/// advance the clock, settle the song end, and read the stats and the loop pass it composes.</summary>
public interface ILiveJudgingSession
{
    bool IsActive { get; }
    LivePlayStats? Stats { get; }
    LiveNoteMatcher? Matcher { get; }
    LivePlayLoop? Loop { get; }
    int PassCount { get; }
    IReadOnlyList<LivePlayMissInfo> LastPassMisses { get; }
    int SectionsVersion { get; }

    LivePlayTickResult HandleCapturedTick(double playheadMs, bool isPlaying, LivePlayTickResult result,
        bool externalSeek, bool settlingSongEnd = false);

    LivePlayEvent? Offer(ReadOnlySpan<LivePitch> pitches, ReadOnlySpan<float> chroma,
        double timeMs, LiveTechniqueFlags techniques, float centroidHz,
        List<LivePlayEvent>? alsoJudged = null, List<LivePlayGrade>? graded = null,
        ulong? detectorSamplePosition = null);

    void OfferOnsetNotice(in LiveOnsetNotice notice, double timeMs, List<LivePlayGrade>? graded = null);

    LivePlayTickResult CompleteAt(double endMs);

    void CommitLoopPass(LivePlayTickResult result);

    int CountInBeatsRemaining(double playheadMs);
}
