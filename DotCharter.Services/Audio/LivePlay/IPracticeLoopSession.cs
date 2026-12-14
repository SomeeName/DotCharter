// IPracticeLoopSession: the part of the Live Play session the practice loop drives.

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>What the practice loop asks of the session: set, clear and find a loop, and arm a resume rewind.</summary>
public interface IPracticeLoopSession
{
    bool IsActive { get; }
    LivePlayLoop? Loop { get; }

    double? SetLoop(double startMs, double endMs);

    double? SetLoop(LivePlaySection section);

    void ClearLoop();

    LivePlaySection? SectionAt(double timeMs);

    double? BeginResumeRewind(double pausedAtMs, double leadInMs);
}
