// ILiveRunArchive: what a Live Play run leaves on disk besides its record - the take and the replay.

using DotCharter.Services.Audio.LivePlay.Replays;
using DotCharter.Services.Audio.LivePlay.Takes;

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>
///     The take and replay persistence a run drives at its start and stop. Implemented by the
///     app's run archive, which also raises the event listen-back waits for.
/// </summary>
public interface ILiveRunArchive
{
    /// <summary>True when finished runs keep a replay.</summary>
    bool KeepsReplays { get; }

    /// <summary>A fresh identity for the run that is starting.</summary>
    PracticeRunIdentity BeginRun();

    /// <summary>Starts this run's take tee, or null when takes are off.</summary>
    LiveTakeRecorder? TryStartTake(int sampleRate);

    void FinalizeTakeAsync(LiveTakeRecorder recorder, bool attach, string songKey, string arrangement,
        PracticeRunIdentity run);

    void SaveReplayAsync(RunReplay replay, PracticeRunIdentity run);
}
