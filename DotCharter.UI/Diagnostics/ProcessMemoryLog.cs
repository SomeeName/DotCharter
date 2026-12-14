using System.Globalization;

namespace DotCharter.UI.Diagnostics;

/// <summary>One reading of where the process memory sits, in bytes.</summary>
/// <param name="GcHeap">Live managed objects after the last collection (<c>GC.GetTotalMemory(false)</c>).</param>
/// <param name="GcCommitted">Memory the GC has committed for its heap, free space included.</param>
/// <param name="PrivateBytes">The process's private bytes, managed and native together.</param>
/// <param name="WorkingSet">The process's working set.</param>
public readonly record struct ProcessMemoryReading(long GcHeap, long GcCommitted, long PrivateBytes, long WorkingSet);

/// <summary>
///     Writes one INFO line every few minutes with the managed heap and the process's private
///     bytes. A session once grew to 73 GB with nothing in the log to say whether the
///     GC heap or native memory held it; with this line the next log shows which side grows
///     and how fast. The difference between private bytes and the GC's committed bytes is
///     roughly the native side (audio engine, Vulkan, ONNX, drivers).
///     <para>
///         The clock and the reader are injected so the cadence and the wording are tested
///         without waiting minutes. <see cref="Start" /> drives it from a pool timer that
///         polls every <see cref="PollInterval" />; the line itself appears once per
///         <see cref="ReportInterval" />. Reading these numbers forces no collection.
///     </para>
/// </summary>
public sealed class ProcessMemoryLog : IDisposable
{
    public static readonly TimeSpan ReportInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    private const double Mib = 1024 * 1024;

    private readonly IAppLogger _logger;
    private readonly Func<long> _nowMs;
    private readonly Func<ProcessMemoryReading> _read;
    private readonly object _gate = new();
    private long? _lastReportMs;
    private ProcessMemoryReading _last;
    private Timer? _timer;

    public ProcessMemoryLog(IAppLogger logger, Func<long> nowMs, Func<ProcessMemoryReading> read)
    {
        _logger = logger;
        _nowMs = nowMs;
        _read = read;
    }

    /// <summary>Starts the pool timer; the first line is written on the first poll.</summary>
    public void Start()
    {
        lock (_gate) _timer ??= new Timer(_ => Poll(), null, PollInterval, PollInterval);
    }

    /// <summary>Writes the line when <see cref="ReportInterval" /> has passed since the last one
    /// (or none was written yet). Returns whether it wrote.</summary>
    public bool Poll()
    {
        lock (_gate)
        {
            var now = _nowMs();
            if (_lastReportMs is { } last && now - last < (long)ReportInterval.TotalMilliseconds) return false;

            ProcessMemoryReading reading;
            try
            {
                reading = _read();
            }
            catch (Exception ex)
            {
                _logger.Warning(AppLogCategory.Application, "Process memory could not be read.", ex);
                _lastReportMs = now;
                return false;
            }

            _logger.Info(AppLogCategory.Application, Describe(reading, _lastReportMs is { } prev ? (_last, now - prev) : null));
            _last = reading;
            _lastReportMs = now;
            return true;
        }
    }

    /// <summary>The log line. With a previous reading it also says how much each side grew per minute.</summary>
    public static string Describe(ProcessMemoryReading now, (ProcessMemoryReading Reading, long ElapsedMs)? previous)
    {
        var native = Math.Max(0, now.PrivateBytes - now.GcCommitted);
        var line = string.Create(CultureInfo.InvariantCulture, $"Process memory: gcHeap={now.GcHeap / Mib:0} MiB, gcCommitted={now.GcCommitted / Mib:0} MiB, " +
                   $"private={now.PrivateBytes / Mib:0} MiB, nativeApprox={native / Mib:0} MiB, " +
                   $"workingSet={now.WorkingSet / Mib:0} MiB");
        if (previous is not { ElapsedMs: > 0 } p) return line + ".";

        var minutes = p.ElapsedMs / 60000.0;
        var previousNative = Math.Max(0, p.Reading.PrivateBytes - p.Reading.GcCommitted);
        return line + string.Create(CultureInfo.InvariantCulture, $"; per minute since the last line: gcHeap {(now.GcHeap - p.Reading.GcHeap) / Mib / minutes:+0.0;-0.0;0} MiB, " +
               $"private {(now.PrivateBytes - p.Reading.PrivateBytes) / Mib / minutes:+0.0;-0.0;0} MiB, " +
               $"nativeApprox {(native - previousNative) / Mib / minutes:+0.0;-0.0;0} MiB.");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
