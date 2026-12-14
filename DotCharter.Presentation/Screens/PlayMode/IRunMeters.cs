// The rock and crowd meters a Play Mode run arms and disarms; implemented by the UI's LivePlayMetersViewModel.

namespace DotCharter.Presentation.Screens.PlayMode;

public interface IRunMeters
{
    event Action? RockMeterFailed;

    void ArmRockMeter();

    void DisarmRockMeter();

    void ArmCrowdMeter();

    void DisarmCrowdMeter();

    void MarkRunFailed();
}
