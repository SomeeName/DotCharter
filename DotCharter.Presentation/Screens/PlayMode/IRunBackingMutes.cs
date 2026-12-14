// The run-scoped backing-stem mutes: silence the recorded player of your part, then give the stems back; implemented by RunBackingMix.

using DotCharter.Core.Domain.Project;

namespace DotCharter.Presentation.Screens.PlayMode;

public interface IRunBackingMutes
{
    void ApplyMutes(bool muteMyInstrument, Arrangement? arrangement);

    void RestoreMutes();
}
