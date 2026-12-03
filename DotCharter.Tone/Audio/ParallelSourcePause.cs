namespace DotCharter.Tone.Audio;

/// <summary>
/// Pauses every native source at the same time when the device is lost. A
/// JUCE transport's stop waits up to about a second for one more audio
/// callback, and after an unplug that callback never comes. Paused one after
/// another, the song and six stems held the watchdog for about seven seconds,
/// so it could not see the interface come back. Each pause gets its
/// own thread, so the whole step takes about one wait instead of one per source.
/// </summary>
internal static class ParallelSourcePause
{
    /// <summary>Runs every action at once and returns when all are done. A throwing action is ignored.</summary>
    internal static void Run(IReadOnlyList<Action> pauses)
    {
        if (pauses.Count == 0) return;
        if (pauses.Count == 1)
        {
            RunQuietly(pauses[0]);
            return;
        }
        var tasks = new Task[pauses.Count];
        for (var i = 0; i < pauses.Count; i++)
        {
            var pause = pauses[i];
            // LongRunning gives each pause its own thread: the waits block, and
            // a busy thread pool must not turn them back into a queue.
            tasks[i] = Task.Factory.StartNew(() => RunQuietly(pause), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        Task.WaitAll(tasks);
    }

    private static void RunQuietly(Action action)
    {
        try { action(); }
        catch { /* a source that is already gone has nothing to pause */ }
    }
}
