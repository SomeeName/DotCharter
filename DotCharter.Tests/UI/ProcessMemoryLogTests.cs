using DotCharter.UI.Diagnostics;

namespace DotCharter.Tests.UI;

/// <summary>
///     The periodic memory line: once per report interval on an injected clock,
///     with the GC heap, the private bytes and the per-minute growth of each side.
/// </summary>
public sealed class ProcessMemoryLogTests
{
    private const long Mib = 1024 * 1024;

    private sealed class Rig
    {
        public long NowMs;
        public ProcessMemoryReading Reading = new(100 * Mib, 200 * Mib, 1000 * Mib, 900 * Mib);
        public int Reads;
        public readonly FakeAppLogger Logger = new();
        public readonly ProcessMemoryLog Log;

        public Rig() => Log = new ProcessMemoryLog(Logger, () => NowMs, () =>
        {
            Reads++;
            return Reading;
        });

        public List<string> Lines => Logger.Entries.Where(e => e.Level == "INFO").Select(e => e.Message).ToList();
    }

    [Fact]
    public void FirstPoll_WritesOneLineWithManagedAndNativeSizes()
    {
        var rig = new Rig { NowMs = 5_000 };

        Assert.True(rig.Log.Poll());

        var line = Assert.Single(rig.Lines);
        Assert.Contains("gcHeap=100 MiB", line);
        Assert.Contains("gcCommitted=200 MiB", line);
        Assert.Contains("private=1000 MiB", line);
        Assert.Contains("nativeApprox=800 MiB", line);
        Assert.DoesNotContain("per minute", line);
    }

    [Fact]
    public void PollsInsideTheInterval_WriteNothingAndReadNothing()
    {
        var rig = new Rig();
        rig.Log.Poll();
        var interval = (long)ProcessMemoryLog.ReportInterval.TotalMilliseconds;

        for (var t = 1; t < 10; t++)
        {
            rig.NowMs = t * (interval / 10);
            Assert.False(rig.Log.Poll());
        }

        Assert.Single(rig.Lines);
        Assert.Equal(1, rig.Reads);
    }

    [Fact]
    public void EachInterval_WritesOneMoreLine_WithGrowthPerMinute()
    {
        var rig = new Rig();
        rig.Log.Poll();
        var interval = (long)ProcessMemoryLog.ReportInterval.TotalMilliseconds;
        var minutes = ProcessMemoryLog.ReportInterval.TotalMinutes;

        // Native grows by 10 MiB a minute, the GC heap by 1 MiB a minute.
        rig.Reading = rig.Reading with
        {
            GcHeap = rig.Reading.GcHeap + (long)(1 * Mib * minutes),
            PrivateBytes = rig.Reading.PrivateBytes + (long)(10 * Mib * minutes)
        };
        rig.NowMs = interval;
        Assert.True(rig.Log.Poll());

        rig.NowMs = interval * 2;
        Assert.True(rig.Log.Poll());

        Assert.Equal(3, rig.Lines.Count);
        Assert.Contains("gcHeap +1.0 MiB", rig.Lines[1]);
        Assert.Contains("private +10.0 MiB", rig.Lines[1]);
        Assert.Contains("nativeApprox +10.0 MiB", rig.Lines[1]);
        Assert.Contains("private 0 MiB", rig.Lines[2]);
    }

    [Fact]
    public void AFailedRead_IsAWarningAndWaitsForTheNextInterval()
    {
        var logger = new FakeAppLogger();
        long now = 0;
        var log = new ProcessMemoryLog(logger, () => now, () => throw new InvalidOperationException("no access"));

        Assert.False(log.Poll());
        now = 1;
        Assert.False(log.Poll());

        var warning = Assert.Single(logger.Entries);
        Assert.Equal("WARN", warning.Level);
    }

    [Fact]
    public void TheRealReader_ReportsNonZeroSizes()
    {
        var logger = new FakeAppLogger();
        using var log = new ProcessMemoryLog(logger, () => 0, DotCharter.UI.AppStartupSequence.ReadProcessMemory);

        Assert.True(log.Poll());

        var line = Assert.Single(logger.Entries).Message;
        Assert.Matches(@"gcHeap=[1-9]\d* MiB", line);
        Assert.Matches(@"private=[1-9]\d* MiB", line);
    }
}
