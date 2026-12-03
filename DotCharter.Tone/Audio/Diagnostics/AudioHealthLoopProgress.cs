// AudioHealthLoopProgress: where the audio health monitor's loop is right now, so a stop that times out can say where it got stuck.
using System.Diagnostics;

namespace DotCharter.Tone.Audio.Diagnostics;

/// <summary>The step the health monitor's loop is in.</summary>
internal enum HealthLoopStep
{
    NotStarted,
    Waiting,
    Polling,
    ClosedDeviceCheck,
    Heartbeat,
    XrunReport,
    Exited
}

/// <summary>
///     The loop writes its current step and when that step began; <c>Stop</c>
///     reads them when its join times out. Two volatile writes per step and no
///     lock, so the loop pays almost nothing for it.
///     <para>
///         A stop that times out while the step is <see cref="HealthLoopStep.Exited" />
///         means the loop body had already returned and the join was waiting on
///         the OS to finish the thread exit (the loader lock or scheduling case),
///         not on anything in the loop. The two fields are written separately, so
///         a read can pair a step with the previous step's start time; for a
///         diagnostic line that is good enough.
///     </para>
/// </summary>
internal sealed class AudioHealthLoopProgress
{
    private int _step = (int)HealthLoopStep.NotStarted;
    private long _stepStartTicks = Stopwatch.GetTimestamp();

    public HealthLoopStep Step => (HealthLoopStep)Volatile.Read(ref _step);

    public void Enter(HealthLoopStep step)
    {
        Volatile.Write(ref _stepStartTicks, Stopwatch.GetTimestamp());
        Volatile.Write(ref _step, (int)step);
    }

    /// <summary>How long the loop has been in its current step.</summary>
    public TimeSpan TimeInStep(long nowTicks) =>
        Stopwatch.GetElapsedTime(Volatile.Read(ref _stepStartTicks), nowTicks);

    public static string Name(HealthLoopStep step) => step switch
    {
        HealthLoopStep.NotStarted => "not started",
        HealthLoopStep.Waiting => "waiting",
        HealthLoopStep.Polling => "polling",
        HealthLoopStep.ClosedDeviceCheck => "closed-device check",
        HealthLoopStep.Heartbeat => "heartbeat",
        HealthLoopStep.XrunReport => "xrun report",
        HealthLoopStep.Exited => "loop exited",
        _ => step.ToString()
    };

    /// <summary>The warning for a join that timed out: the step, how long the
    /// loop had been in it, and whether the loop body had already returned.</summary>
    public string DescribeTimedOutStop(TimeSpan joinTimeout, long nowTicks)
    {
        var step = Step;
        var inStepMs = TimeInStep(nowTicks).TotalMilliseconds;
        var where = step == HealthLoopStep.Exited
            ? $"loop exited {inStepMs:F0} ms ago, so the join was waiting on the OS to finish " +
              "the thread exit (loader lock or scheduling), not on the loop"
            : $"the loop was in step '{Name(step)}' for {inStepMs:F0} ms";
        return $"Audio health monitor did not stop within {joinTimeout.TotalSeconds:0.##} s ({where}); " +
               "leaking its wait handle rather than disposing it under the still-running loop.";
    }
}
