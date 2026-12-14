using DotCharter.UI.Diagnostics;

namespace DotCharter.UI.Platform;

/// <summary>
///     The process side of <see cref="ExitWatchdog" />: starts it for one shutdown and, when it
///     fires, writes the warning (to the log, and to <c>exit-watchdog.log</c> beside it because the
///     container may already have closed the log) and terminates this process. Here because the
///     composition root's platform code is what may read the process and write files.
/// </summary>
internal static class ExitWatchdogHost
{
    /// <summary>The exit code of a process the exit watchdog ended, so a parent can tell it apart.</summary>
    private const uint ExitWatchdogExitCode = 0xDC0E;

    public static ExitWatchdogPolicy Start(IAppLogger? logger, ShutdownStepLog steps)
    {
        var policy = new ExitWatchdogPolicy(Environment.TickCount64,
            (long)ExitWatchdog.ShutdownBudget.TotalMilliseconds, (long)ExitWatchdog.ExitGrace.TotalMilliseconds);
        ExitWatchdog.Start(policy, verdict => ForceExit(logger, verdict, steps));
        return policy;
    }

    private static void ForceExit(IAppLogger? logger, ExitWatchdogVerdict verdict, ShutdownStepLog steps)
    {
        var text = ExitWatchdog.Describe(verdict, steps.Summary(), ReadThreads());
        try
        {
            logger?.Warning(AppLogCategory.Application, text);
            logger?.Flush();
        }
        catch (ObjectDisposedException)
        {
            // The logger is gone; the file below still gets the line.
        }
        try
        {
            File.AppendAllText(Path.Combine(Tone.Infrastructure.Storage.WritablePaths.LogRoot, "exit-watchdog.log"),
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [WARN] {text}{Environment.NewLine}");
        }
        catch (IOException)
        {
            // Nothing left to write it to; ending the process matters more.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: the process still has to go.
        }
        TerminateProcess(GetCurrentProcess(), ExitWatchdogExitCode);
    }

    private static List<ExitWatchdogThread> ReadThreads()
    {
        var threads = new List<ExitWatchdogThread>();
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            foreach (System.Diagnostics.ProcessThread t in process.Threads)
            {
                try
                {
                    var state = t.ThreadState;
                    threads.Add(new ExitWatchdogThread(t.Id, state.ToString(),
                        state == System.Diagnostics.ThreadState.Wait ? t.WaitReason.ToString() : null,
                        (long)t.TotalProcessorTime.TotalMilliseconds));
                }
                catch (InvalidOperationException)
                {
                    // The thread ended while it was being read.
                }
            }
        }
        catch (InvalidOperationException)
        {
            // The list could not be read; the warning goes out without it.
        }
        return threads;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
