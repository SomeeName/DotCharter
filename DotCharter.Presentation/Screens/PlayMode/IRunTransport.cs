// The transport settings a Play Mode run changes and later puts back; implemented by the UI's TransportViewModel.

namespace DotCharter.Presentation.Screens.PlayMode;

public interface IRunTransport
{
    int InputPitchShiftSemis { get; set; }

    double PitchShift { get; set; }

    double PlaybackSpeed { get; set; }

    bool GameplayMetronomeActive { get; set; }

    bool GameplayClapsActive { get; set; }
}
