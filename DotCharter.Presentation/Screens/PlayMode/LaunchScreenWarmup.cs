// The launch screen's deferred first refresh: the figures that need no library land first, the library count after the scan.

using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>When the launch screen (the boot surface) refreshes its figures: the
/// first entry posts one background pass (refresh, library scan, refresh); later
/// entries just refresh. A failed scan is logged and still counts as finished.</summary>
public sealed class LaunchScreenWarmup(Func<Task> ensureLibrary, Action refresh, Action<Action> postBackground, IAppLogger logger)
{
    private bool _warmupStarted;

    /// <summary>True once the first library scan finished, whether or not it found songs.</summary>
    public bool ScanCompleted { get; private set; }

    /// <summary>The launch screen became current.</summary>
    public void Enter()
    {
        if (_warmupStarted)
        {
            refresh();
            return;
        }

        _warmupStarted = true;
        postBackground(() => _ = WarmAsync());
    }

    /// <summary>The first entry's pass; public so a test can await it.</summary>
    public async Task WarmAsync()
    {
        refresh();
        try
        {
            await ensureLibrary();
        }
        catch (Exception ex)
        {
            logger.Warning(AppLogCategory.Application, "Launch-screen library warm-up failed", ex);
        }
        finally
        {
            ScanCompleted = true;
            refresh();
        }
    }
}
