// Crash and unhandled-exception handling: the AppDomain, TaskScheduler and process-exit hooks the startup installs.
using DotCharter.Services.Diagnostics;
using DotCharter.Services.Infrastructure.CrashReporting;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI;

/// <summary>
///     Makes every crash path produce a log entry that is flushed before the process exits, and
///     marks a graceful exit so a missing marker means a native fault.
/// </summary>
internal sealed class AppCrashHandlers(IAppLogger logger, CrashReportService crashReporter, Func<IServiceProvider?> services)
{
    /// <summary>The handlers for the running app: the crash bundle reads the live config, the exit tally reads the container App currently publishes.</summary>
    internal static AppCrashHandlers Create(
        IConfigurationService configService, IAppLogger logger, Func<IServiceProvider?> currentServices) =>
        // Opt-in local crash bundle (redacted; never auto-uploaded). Built next
        // to the unhandled-exception logging below so the flushed log tail is
        // captured; a no-op unless AppConfig.CrashReportOptIn is on.
        new(logger, new CrashReportService(() => configService.LoadAppConfig(), logger), currentServices);

    /// <summary>
    ///     Global unhandled-exception catchers — ensure that every crash path
    ///     produces a log entry that is flushed before the process exits.
    /// </summary>
    internal void Install(ICollection<Action> unhooks)
    {
        // These three, the theme hook and the console router are
        // PROCESS-wide: each one roots this App's logger (and through its
        // subscribers the whole graph) until it is removed. Each is recorded in
        // the unhooks so App.ReleaseForIsolatedTeardown can undo it.
        UnhandledExceptionEventHandler onUnhandled = (_, e) => OnUnhandled(e.ExceptionObject);
        AppDomain.CurrentDomain.UnhandledException += onUnhandled;
        unhooks.Add(() => AppDomain.CurrentDomain.UnhandledException -= onUnhandled);
        EventHandler<UnobservedTaskExceptionEventArgs> onUnobserved = (_, e) => OnUnobserved(e);
        TaskScheduler.UnobservedTaskException += onUnobserved;
        unhooks.Add(() => TaskScheduler.UnobservedTaskException -= onUnobserved);
        // Emit a marker on every process exit so we can distinguish a graceful
        // shutdown (logged here) from a hard native crash (no marker, just
        // "exit code -1" in the IDE / parent terminal). Native access
        // violations in third-party VST or audio libraries do NOT raise the
        // managed AppDomain.UnhandledException event, so the absence of any
        // crash log combined with absence of this marker == native fault.
        EventHandler onProcessExit = (_, _) => OnProcessExit();
        AppDomain.CurrentDomain.ProcessExit += onProcessExit;
        unhooks.Add(() => AppDomain.CurrentDomain.ProcessExit -= onProcessExit);
    }

    /// <summary>An exception nobody caught on any thread.</summary>
    internal void OnUnhandled(object exceptionObject)
    {
        var ex = exceptionObject as Exception
                 ?? new Exception(exceptionObject.ToString() ?? "Unknown non-Exception throwable");
        logger.LogUnhandledException("AppDomain", ex);
        crashReporter.TryCapture("AppDomain", ex);
    }

    /// <summary>A faulted task nobody observed; marked observed after it is logged.</summary>
    internal void OnUnobserved(UnobservedTaskExceptionEventArgs e)
    {
        logger.LogUnhandledException("TaskScheduler", e.Exception);
        crashReporter.TryCapture("TaskScheduler", e.Exception);
        e.SetObserved();
    }

    /// <summary>The graceful-exit marker, after the session tally.</summary>
    internal void OnProcessExit()
    {
        try
        {
            // The session tally goes FIRST: it is the line most likely to be
            // read, and the exit path below can still fail on a native
            // teardown. See ChartingSessionLog for why counts are the
            // summary and the per-event lines are the evidence.
            logger.Info(AppLogCategory.Application,
                services()?.GetService<ChartingSessionLog>()?.Summarize()
                ?? "ChartingSession: unavailable.");
            logger.Info(AppLogCategory.Application,
                $"Process exit handler invoked. ManagedThreadId={Environment.CurrentManagedThreadId}, hasShutdownStarted={Environment.HasShutdownStarted}.");
            if (logger is IDisposable d) d.Dispose();
        }
        catch
        {
            // Never throw from ProcessExit.
        }
    }
}
