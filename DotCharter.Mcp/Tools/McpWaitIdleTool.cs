using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>wait_idle</c>: waits until the charter has left the chart alone for a short moment, so a proposal read
///     and sent right after is not stale at once. It looks at the same two things <c>ping</c> does, the project's
///     revision and the app state (<see cref="McpAppState" />): quiet means the revision did not move and the app was idle
///     for the whole quiet time. The wait is bounded; at the end it reports where things stand either way.
/// </summary>
internal sealed class McpWaitIdleTool(IUiDispatcher ui, IMcpOpenChart chart, TimeProvider? time = null)
{
    public const int DefaultQuietMs = 1000;
    public const int MinQuietMs = 200;
    public const int MaxQuietMs = 10_000;
    public const int DefaultTimeoutMs = 15_000;
    public const int MaxTimeoutMs = 60_000;

    /// <summary>How often the revision and the state are looked at.</summary>
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<object> WaitAsync(WaitIdleArgs a)
    {
        var quiet = TimeSpan.FromMilliseconds(Math.Clamp(a.QuietMs ?? DefaultQuietMs, MinQuietMs, MaxQuietMs));
        var timeout = TimeSpan.FromMilliseconds(Math.Clamp(a.TimeoutMs ?? DefaultTimeoutMs, 0, MaxTimeoutMs));
        var start = _time.GetTimestamp();
        var quietSince = TimeSpan.Zero;
        long? seen = null;
        var first = true;
        while (true)
        {
            var waited = _time.GetElapsedTime(start);
            // A UI thread held by a long command counts as busy; the read is left to finish on its own.
            var (revision, state, answered) = await ReadAsync(timeout - waited);
            waited = _time.GetElapsedTime(start);
            if (first || revision != seen || state != McpAppState.Idle || !answered) quietSince = waited;
            first = false;
            seen = revision;
            if (answered && state == McpAppState.Idle && waited - quietSince >= quiet) return Result(true, waited, revision, state);
            if (waited >= timeout) return Result(false, waited, revision, answered ? state : McpAppState.Busy);
            await Task.Delay(Poll, _time);
        }
    }

    private async Task<(long? Revision, McpAppState State, bool Answered)> ReadAsync(TimeSpan left)
    {
        var read = ui.InvokeAsync(() => (chart.Project?.GetRevision(), chart.State));
        try
        {
            var (revision, state) = await read.WaitAsync(left > Poll ? left : Poll, _time);
            return (revision, state, true);
        }
        catch (TimeoutException)
        {
            return (null, McpAppState.Busy, false);
        }
    }

    private static object Result(bool idle, TimeSpan waited, long? revision, McpAppState state) => new
    {
        idle,
        waitedMs = (long)waited.TotalMilliseconds,
        projectRevision = revision,
        state = state switch
        {
            McpAppState.Busy => "busy",
            McpAppState.Dialog => "dialog",
            _ => "idle"
        }
    };
}
