// ILiveRunSession: the part of the Live Play session a run starts, stops and records.

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>What <see cref="LivePlayRun" /> asks of the session: start it on a chart, stop it, and read
/// what the record and the highway need (sections, ladders, the last run's outcomes).</summary>
public interface ILiveRunSession
{
    bool IsActive { get; }
    LiveNoteMatcher? Matcher { get; }
    IReadOnlyList<LivePlaySection> Sections { get; }
    SpeedLadder? Ladder { get; }
    DynamicDifficultyEngine? Difficulty { get; }
    IReadOnlyList<PhraseMasteryOutcome> LastPhraseOutcomes { get; }
    IReadOnlyList<TechniqueResult> LastTechniqueTallies { get; }

    void Start(Arrangement arrangement, ChartLevel? fixedLevel, IList<BeatMarker> beats, LivePlaySessionOptions options);

    void SyncTo(double playheadMs);

    bool StartLadderOverAtBottom(double playheadMs);

    LivePlaySessionResult Stop(double transportSpeed);
}
