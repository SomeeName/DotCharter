// One dismissible layer over a Play Mode screen. Esc closes the topmost open one first; TryClose is false when nothing was open.

namespace DotCharter.Presentation.Screens.PlayMode;

public interface IPlayModeOverlay
{
    bool IsOpen { get; }

    bool TryClose();
}
