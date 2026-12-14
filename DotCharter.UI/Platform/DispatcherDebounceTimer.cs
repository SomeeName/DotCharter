using Avalonia.Threading;
using DotCharter.Presentation.Screens.Editor.Inspector;

namespace DotCharter.UI.Platform;

/// <summary>An <see cref="IDebounceTimer" /> on a <see cref="DispatcherTimer" /> at background priority: it ticks on the UI thread.</summary>
public sealed class DispatcherDebounceTimer : IDebounceTimer
{
    private readonly DispatcherTimer _timer;

    public DispatcherDebounceTimer(TimeSpan interval)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = interval };
        _timer.Tick += OnTick;
    }

    public bool IsPending => _timer.IsEnabled;

    public event Action? Elapsed;

    public void Restart()
    {
        _timer.Stop();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        Elapsed?.Invoke();
    }
}
