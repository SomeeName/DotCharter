namespace DotCharter.Presentation.Screens.Editor.Inspector;

/// <summary>A restartable one-shot timer, the seam a debounce is driven through (by hand in a test).</summary>
public interface IDebounceTimer
{
    bool IsPending { get; }

    event Action? Elapsed;

    void Restart();

    void Stop();
}
