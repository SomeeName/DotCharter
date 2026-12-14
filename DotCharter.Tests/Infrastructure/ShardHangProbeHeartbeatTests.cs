using System.Diagnostics;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     Runs beside <see cref="ShardHangProbeTests" /> in a probe shard (#1218). The MTP hang dump timer starts when the
///     test host connects and restarts only when a case finishes, not when one starts. On a loaded box the test host can
///     spend the whole timeout starting up, so the dump fired before the probe case began and named no test. This case
///     is its own class, so it runs at the same time as the probe: it waits until a probe case has started (the marker
///     file) and then passes, which restarts the timer at that moment, however long the start-up took. In a normal run
///     it returns at once.
/// </summary>
public sealed class ShardHangProbeHeartbeatTests
{
    [Fact]
    public void Beat()
    {
        var mode = Environment.GetEnvironmentVariable(ShardHangProbeTests.Variable);
        var marker = Environment.GetEnvironmentVariable(ShardHangProbeTests.MarkerVariable);
        if (mode is not ("hang" or "slow") || string.IsNullOrEmpty(marker)) return;
        var waited = Stopwatch.StartNew();
        while (!File.Exists(marker) && waited.Elapsed < ShardHangProbeTests.HangFor) Thread.Sleep(100);
    }
}
