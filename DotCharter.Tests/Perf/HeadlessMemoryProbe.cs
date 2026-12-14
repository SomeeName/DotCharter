using System.Diagnostics;
using System.Globalization;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Per-case memory of a headless testhost, for finding what keeps memory alive
///     across classes (#1656: idle headless testhosts sat at 4-9 GB). Off unless
///     <c>DOTCHARTER_HEADLESS_MEMLOG</c> names a file (the headless lane of
///     <c>Invoke-Gate.ps1</c> sets it per testhost and prints the classes whose
///     retained heap grew most, #1697; <c>HeadlessShards.psm1</c>
///     <c>Get-HeadlessMemoryGrowth</c> reads the file); then every released app
///     appends one tab-separated line: test class, test method, working set (MB)
///     and the managed heap after a full collection (MB). A heap that keeps growing
///     from class to class is a leak; a working set that grows while the heap
///     stays flat is native memory (renderers, bitmaps) or an untrimmed GC.
///     <para>
///         <b>When it measures (#1721).</b> Not while the case's app is being
///         released: until the NEXT dispatch boots its own app, Avalonia's
///         last-app statics (<c>Application.Current</c>, the locator) still reach
///         the released app, so a measurement there counted every case's whole
///         editor shell (340-600 MB) as "retained" although the next collection
///         freed all of it. <see cref="MarkReleased" /> only remembers the case;
///         <see cref="RecordReleased" /> measures it at the start of the next
///         dispatch, before that dispatch's body runs, so the line holds what the
///         case really left behind plus one freshly booted app (the same for
///         every line, so it cancels out of the growth). The last case of a host
///         is never measured: nothing dispatches after it.
///     </para>
/// </summary>
internal static class HeadlessMemoryProbe
{
    /// <summary>The log file; a test may point it elsewhere and must restore it.</summary>
    internal static string? LogPath { get; set; } = Environment.GetEnvironmentVariable("DOTCHARTER_HEADLESS_MEMLOG");

    private static (string Class, string Method)? _released;

    /// <summary>Remembers the case whose app was just released, for <see cref="RecordReleased" />.</summary>
    internal static void MarkReleased()
    {
        if (string.IsNullOrEmpty(LogPath)) return;
        var test = TestContext.Current.Test;
        _released = (test?.TestCase.TestClassName ?? "?", test?.TestCase.TestMethodName ?? "?");
    }

    /// <summary>
    ///     Writes the line of the case <see cref="MarkReleased" /> remembered, if any.
    ///     Call at the start of a dispatch, once the released app is no longer
    ///     Avalonia's current one.
    /// </summary>
    internal static void RecordReleased()
    {
        if (_released is not { } released || string.IsNullOrEmpty(LogPath)) return;
        _released = null;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
        using var self = Process.GetCurrentProcess();
        var workingSetMb = self.WorkingSet64 / (1024.0 * 1024.0);
        var line = string.Join('\t',
            released.Class,
            released.Method,
            workingSetMb.ToString("0", CultureInfo.InvariantCulture),
            heapMb.ToString("0.0", CultureInfo.InvariantCulture));
        File.AppendAllText(LogPath, line + "\n");
    }
}
