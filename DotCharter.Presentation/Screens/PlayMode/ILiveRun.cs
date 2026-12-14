// The judging session a Play Mode run starts, pauses and ends; implemented by the UI's LivePlayViewModel.

using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.Gameplay;

namespace DotCharter.Presentation.Screens.PlayMode;

public interface ILiveRun
{
    bool IsActive { get; set; }

    string StatusHint { get; }

    double AccuracyPercent { get; }

    int Streak { get; }

    long Score { get; }

    IReadOnlyList<LivePlaySection> Sections { get; }

    event Action<LivePlaySessionReport>? SessionCompleted;

    void ArmFirstNoteCountIn(FirstNoteCountInPlan.Click[] clicks);

    void CompleteSong(double endMs);

    void ArmSongEnd(double endMs);

    void RearmCompletion();

    double? BeginResumeRewind(double leadInMs);
}
