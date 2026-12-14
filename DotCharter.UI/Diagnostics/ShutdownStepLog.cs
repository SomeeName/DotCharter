using System.Globalization;
using System.Text;

namespace DotCharter.UI.Diagnostics;

/// <summary>
///     Times each step of the clean shutdown and writes one line per step with its duration, so
///     the log of a shutdown that hangs shows which step it hung in. A closed DotCharter once
///     stayed alive with nothing in its log after the project session closed; with these lines the
///     next report names the step. <see cref="Summary" /> also covers a step that is still running,
///     for the exit watchdog's warning. The clock is injected so tests need no real time.
/// </summary>
internal sealed class ShutdownStepLog(Func<long> nowMs, Action<string>? write)
{
    private readonly object _gate = new();
    private readonly List<(string Step, long Ms)> _done = [];
    private (string Step, long StartedMs)? _running;

    /// <summary>Runs one step, times it and writes its line. A throwing step is written with
    /// its error and never stops the next step.</summary>
    public void Run(string step, Action action)
    {
        Begin(step);
        string? error = null;
        try { action(); }
        catch (Exception ex) { error = $"{ex.GetType().Name}: {ex.Message}"; }
        var ms = Finish();
        var line = error is null
            ? $"Shutdown step '{step}' took {ms} ms."
            : $"Shutdown step '{step}' failed after {ms} ms: {error}";
        write?.Invoke(line);
    }

    /// <summary>Marks a step as started without running it here. Used for the last step, whose
    /// own teardown takes the logger with it, so its line could not be written afterwards.</summary>
    public void Begin(string step)
    {
        lock (_gate) _running = (step, nowMs());
    }

    /// <summary>Ends the running step without writing its line; returns its time.</summary>
    public long Finish()
    {
        lock (_gate)
        {
            if (_running is not { } running) return 0;
            var ms = nowMs() - running.StartedMs;
            _done.Add((running.Step, ms));
            _running = null;
            return ms;
        }
    }

    /// <summary>Every finished step with its time, then the step still running, if any.</summary>
    public string Summary()
    {
        lock (_gate)
        {
            var text = new StringBuilder();
            foreach (var (step, ms) in _done)
                Append(text, string.Create(CultureInfo.InvariantCulture, $"{step} {ms} ms"));
            if (_running is { } running)
            {
                Append(text, string.Create(CultureInfo.InvariantCulture,
                    $"{running.Step} still running after {nowMs() - running.StartedMs} ms"));
            }
            return text.Length == 0 ? "no step started" : text.ToString();
        }
    }

    private static void Append(StringBuilder text, string part)
    {
        if (text.Length > 0) text.Append(", ");
        text.Append(part);
    }
}
