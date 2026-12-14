// The transport verbs a Play Mode run drives; implemented by the UI's TransportViewModel.

using CommunityToolkit.Mvvm.Input;

namespace DotCharter.Presentation.Screens.PlayMode;

public interface IRunPlayback
{
    double Bpm { get; }

    double PlaybackSpeed { get; }

    event Action? PlaybackStarted;

    void SeekTo(double timeMs);

    IRelayCommand PlayCommand { get; }

    IRelayCommand PauseCommand { get; }

    IRelayCommand StopCommand { get; }

    void PlayMetronomeClick(bool accent);
}
