namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     A case that hangs on purpose, but only when <c>DOTCHARTER_SHARD_HANG_PROBE</c> asks for it:
///     <c>ShardHangDiagnosticsTests</c> runs it in a real shard to prove a hung shard names its test (#1127).
///     In a normal run it returns at once. <c>slow</c> sleeps 15 s in each of six cases instead, to show the hang dump
///     timer restarts with each case. Both create the marker file when a case starts (<see cref="ShardHangProbeHeartbeatTests" />).
/// </summary>
public sealed class ShardHangProbeTests
{
    internal const string Variable = "DOTCHARTER_SHARD_HANG_PROBE";

    /// <summary>A file path: the hanging case creates it the moment it starts to block, so a test can wait for that instead of a clock.</summary>
    internal const string MarkerVariable = "DOTCHARTER_SHARD_HANG_MARKER";

    /// <summary>How long the hanging case blocks: no probe shard can outlive it.</summary>
    internal static readonly TimeSpan HangFor = TimeSpan.FromMinutes(10);

    [Fact]
    public void Hangs() => Block();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Slow(int run) => Pause(run);

    private static void Block()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "hang") return;
        MarkStarted();
        Thread.Sleep(HangFor);
    }

    private static void Pause(int run)
    {
        if (Environment.GetEnvironmentVariable(Variable) != "slow" || run < 1) return;
        MarkStarted();
        Thread.Sleep(TimeSpan.FromSeconds(15));
    }

    private static void MarkStarted()
    {
        var marker = Environment.GetEnvironmentVariable(MarkerVariable);
        if (!string.IsNullOrEmpty(marker)) File.WriteAllText(marker, "started");
    }
}
