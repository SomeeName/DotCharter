using System.Globalization;
using System.Text;

namespace DotCharter.UI.Diagnostics;

/// <summary>What the exit watchdog decided on one check.</summary>
internal enum ExitWatchdogVerdict
{
    /// <summary>Nothing to do yet.</summary>
    Wait,

    /// <summary>The shutdown itself has run longer than its whole budget.</summary>
    ShutdownOverran,

    /// <summary>The shutdown finished, but the process is still here after the grace.</summary>
    ExitDidNotFollow,
}

/// <summary>One OS thread of this process, as the watchdog's warning lists it.</summary>
internal readonly record struct ExitWatchdogThread(int Id, string State, string? WaitReason, long CpuMs);

/// <summary>
///     When a closing DotCharter must be ended by force. Pure: every time is a number the caller
///     passes in, so tests need no real time. The shutdown gets a whole budget (the slowest
///     legitimate step, the audio teardown, may wait for a wedged driver for over a minute);
///     once it has finished, the process gets only a short grace to leave on its own.
/// </summary>
internal sealed class ExitWatchdogPolicy(long shutdownStartedMs, long shutdownBudgetMs, long exitGraceMs)
{
    private long? _finishedMs;
    private volatile bool _cancelled;

    /// <summary>The shutdown steps are done; from here only the grace is left.</summary>
    public void MarkShutdownFinished(long nowMs) => _finishedMs ??= nowMs;

    /// <summary>Stops the watchdog without ending anything (a host that keeps the process).</summary>
    public void Cancel() => _cancelled = true;

    public bool IsCancelled => _cancelled;

    public ExitWatchdogVerdict Decide(long nowMs)
    {
        if (_cancelled) return ExitWatchdogVerdict.Wait;
        if (_finishedMs is { } finished && nowMs - finished >= exitGraceMs) return ExitWatchdogVerdict.ExitDidNotFollow;
        if (nowMs - shutdownStartedMs < shutdownBudgetMs) return ExitWatchdogVerdict.Wait;
        return _finishedMs is null ? ExitWatchdogVerdict.ShutdownOverran : ExitWatchdogVerdict.ExitDidNotFollow;
    }
}

/// <summary>
///     Ends a DotCharter that does not exit after its clean shutdown. A closed window once left a
///     process behind that held the AI apps pipe and grew native memory to 80 GB. The watchdog
///     runs on a background thread from the first shutdown step; when
///     <see cref="ExitWatchdogPolicy" /> says so, it hands the verdict to the caller, which logs
///     one warning with <see cref="Describe" /> and terminates the process.
/// </summary>
internal static class ExitWatchdog
{
    /// <summary>How often the background thread asks the policy.</summary>
    public const int PollMs = 250;

    /// <summary>The whole shutdown's budget, and the grace after it finished.</summary>
    public static readonly TimeSpan ShutdownBudget = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(10);

    /// <summary>Starts the watchdog thread. It is a background thread, so it never keeps the
    /// process alive itself.</summary>
    public static void Start(ExitWatchdogPolicy policy, Action<ExitWatchdogVerdict> forceExit)
    {
        var thread = new Thread(() => RunLoop(policy, () => Environment.TickCount64, Thread.Sleep, forceExit))
        {
            IsBackground = true,
            Name = "Exit watchdog",
        };
        thread.Start();
    }

    /// <summary>Asks the policy every <see cref="PollMs" /> until it says end (then calls
    /// <paramref name="forceExit" /> once) or is cancelled.</summary>
    internal static void RunLoop(
        ExitWatchdogPolicy policy, Func<long> nowMs, Action<int> sleep, Action<ExitWatchdogVerdict> forceExit)
    {
        while (!policy.IsCancelled)
        {
            var verdict = policy.Decide(nowMs());
            if (verdict != ExitWatchdogVerdict.Wait)
            {
                forceExit(verdict);
                return;
            }
            sleep(PollMs);
        }
    }

    /// <summary>The warning's text: why, the shutdown steps with their times, and the process's
    /// threads busiest first. .NET has no public way to list managed threads with their names,
    /// so the OS threads stand in; a native thread that keeps spinning shows at the front.</summary>
    internal static string Describe(
        ExitWatchdogVerdict verdict, string stepSummary, IReadOnlyCollection<ExitWatchdogThread> threads)
    {
        var why = verdict == ExitWatchdogVerdict.ShutdownOverran
            ? $"the shutdown did not finish within {ShutdownBudget.TotalSeconds:0} s"
            : $"the shutdown finished but the process was still running {ExitGrace.TotalSeconds:0} s later";
        var text = new StringBuilder($"Exit watchdog: {why}; ending the process now. Steps: {stepSummary}. ");
        text.Append(CultureInfo.InvariantCulture, $"{threads.Count} thread(s), busiest first:");
        foreach (var t in threads.OrderByDescending(t => t.CpuMs).Take(12))
        {
            text.Append(CultureInfo.InvariantCulture, $" #{t.Id} {t.State}");
            if (t.WaitReason is { } reason) text.Append(CultureInfo.InvariantCulture, $"/{reason}");
            text.Append(CultureInfo.InvariantCulture, $" {t.CpuMs} ms;");
        }
        return text.ToString();
    }
}
