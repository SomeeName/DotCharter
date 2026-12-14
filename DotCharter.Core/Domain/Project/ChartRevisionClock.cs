namespace DotCharter.Core.Domain.Project;

/// <summary>
///     Hands out every project and arrangement revision (<see cref="ChartProject.GetRevision" />,
///     <see cref="Arrangement.GetRevision" />). One counter for the whole app run, so no two projects, and no project
///     reopened later in the same run, ever share a revision. The counter starts at the launch time (milliseconds since
///     1970 times <see cref="PerMillisecond" />), so a new run starts above every revision an earlier run handed out, as long
///     as that run used fewer than <see cref="PerMillisecond" /> revisions for every millisecond it lasted (it uses a few per
///     edit) and the clock was not set back. An AI app that quotes a revision below <see cref="RunStart" /> read it before
///     DotCharter restarted (<see cref="IsFromEarlierRun" />). The numbers stay under 2^53 until the year 2255, so a JSON
///     reader that keeps numbers as doubles quotes them back exactly. Nothing saves them.
/// </summary>
public static class ChartRevisionClock
{
    /// <summary>How many revisions each millisecond of a run may use before the next run could hand one out again.</summary>
    public const long PerMillisecond = 1000;

    // Declared before _last: static fields start in the order they are written.
    private static long _runStart = StartOf(DateTimeOffset.UtcNow);
    private static long _last = _runStart;

    /// <summary>The first revision of this run: every revision handed out in this run is above it.</summary>
    public static long RunStart => Volatile.Read(ref _runStart);

    /// <summary>True when <paramref name="revision" /> cannot be from this run: it is below <see cref="RunStart" />.</summary>
    public static bool IsFromEarlierRun(long revision) => revision < RunStart;

    /// <summary>A revision never handed out before.</summary>
    internal static long Next() => Interlocked.Increment(ref _last);

    /// <summary>
    ///     Starts a new run as a launch at <paramref name="launch" /> would. Tests use it to stand in for an app restart; it
    ///     refuses a start that is not above the last revision handed out, so no revision is ever handed out twice.
    /// </summary>
    internal static void StartRun(DateTimeOffset launch)
    {
        var start = StartOf(launch);
        if (start <= Volatile.Read(ref _last))
            throw new ArgumentOutOfRangeException(nameof(launch), "a new run must start above the last revision handed out");
        Volatile.Write(ref _runStart, start);
        Volatile.Write(ref _last, start);
    }

    private static long StartOf(DateTimeOffset launch) => launch.ToUnixTimeMilliseconds() * PerMillisecond;
}
