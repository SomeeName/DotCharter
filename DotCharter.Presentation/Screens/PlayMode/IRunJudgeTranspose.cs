// The judging session's tuning-match transpose a run sets; implemented by the UI's LivePlayViewModel.

namespace DotCharter.Presentation.Screens.PlayMode;

public interface IRunJudgeTranspose
{
    int TransposeSemitones { get; set; }
}
