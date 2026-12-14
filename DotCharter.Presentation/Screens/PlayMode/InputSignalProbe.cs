// Get Ready's input-signal probe: polls the input peak on a 200 ms UI tick and flags a dead input after about three seconds of silence.

using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>"0 %" all run long almost always means the app never heard the guitar
/// (another app holding the ASIO input, wrong channel, unplugged interface), so the
/// level is shown before the run. <c>schedulePeriodic</c> returns a stopper.</summary>
public sealed partial class InputSignalProbe(Func<float> readPeak, Func<TimeSpan, Action, IDisposable> schedulePeriodic)
    : ObservableObject
{
    private const int SilentTicksBeforeMissing = 15;
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(200);

    private IDisposable? _timer;
    private int _silentTicks;

    [ObservableProperty] private double _inputSignalLevel;
    [ObservableProperty] private bool _isInputSignalMissing;

    public bool IsRunning => _timer != null;

    public void Start()
    {
        if (_timer != null) return;
        _silentTicks = 0;
        _timer = schedulePeriodic(Period, Tick);
    }

    public void Stop()
    {
        if (_timer == null) return;
        _timer.Dispose();
        _timer = null;
        IsInputSignalMissing = false;
    }

    private void Tick()
    {
        var peak = readPeak();
        // sqrt maps the (mostly quiet) guitar range onto a readable bar.
        InputSignalLevel = Math.Sqrt(Math.Clamp(peak * 4, 0, 1));
        _silentTicks = peak > 1e-6f ? 0 : _silentTicks + 1;
        IsInputSignalMissing = _silentTicks > SilentTicksBeforeMissing;
    }
}
