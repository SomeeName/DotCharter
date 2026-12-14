using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Tests.Audio.Tonelab;

/// <summary>
///     The game accepts a tone (<c>ok applied</c>) but never builds it, so the player hears its clean fallback. The session
///     follows each accepted tone until the game reports it active, shows the failure, and restarts a game it started once.
///     The session's load clock moves only through its injected delay, so no case waits for real seconds.
/// </summary>
public sealed class TonelabToneLoadTests : IDisposable
{
    private const string Tone = """{ "GearList": { "Amp": { "Key": "Amp_A" }, "Cabinet": { "Key": "Cab_A" } }, "Key": "Lead" }""";

    private readonly CancellationTokenSource _deadline = TonelabSessionTests.Bounded(TonelabSessionTests.CaseDeadline);
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-tonelab-load-").FullName;
    private DateTime _now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    private CancellationToken Ct => _deadline.Token;

    public void Dispose()
    {
        _deadline.Dispose();
        DotCharter.Tone.Infrastructure.Storage.BestEffortDelete.Directory(_dir);
    }

    [Fact]
    public async Task AToneNeverReportedActive_FailsAndStartsExactlyOneRecovery_ALaterActiveReportClearsIt()
    {
        using var game = new TonelabGameMock { ToneStateReply = key => "ok pending " + key + " 9000" };
        var launcher = new CountingLauncher(game.ProcessId);
        using var session = NewSession(launcher);
        Assert.Equal(TonelabSessionState.Ready, await session.LaunchAsync(Ct));

        Assert.True((await session.ApplyToneFileAsync(await WriteToneAsync(), Ct)).IsOk);
        await session.LoadWatch.WaitAsync(Ct);
        await session.Recovery.WaitAsync(Ct);

        Assert.True(session.ToneLoadFailed);
        Assert.Equal(1, session.LoadRecoveries);
        Assert.Equal(2, launcher.Launches);
        Assert.Contains("quit", game.Commands());
        Assert.Equal(TonelabSessionState.Ready, session.State);
        Assert.False(session.RecoveringToneLoad);

        // The restarted game stalls again within the rate limit: still shown, no second restart.
        Assert.True((await session.ApplyToneFileAsync(await WriteToneAsync(), Ct)).IsOk);
        await session.LoadWatch.WaitAsync(Ct);
        Assert.True(session.ToneLoadFailed);
        Assert.Equal(1, session.LoadRecoveries);
        Assert.Equal(2, launcher.Launches);

        game.ToneStateReply = key => "ok active " + key;
        Assert.True((await session.ApplyToneFileAsync(await WriteToneAsync(), Ct)).IsOk);
        await session.LoadWatch.WaitAsync(Ct);
        Assert.False(session.ToneLoadFailed);
    }

    [Fact]
    public async Task WhileTheGameWindowHasTheFocus_TheFailureShowsButNothingRestarts()
    {
        using var game = new TonelabGameMock { ToneStateReply = key => "ok failed " + key };
        var launcher = new CountingLauncher(game.ProcessId);
        using var session = NewSession(launcher, foreground: true);
        await session.LaunchAsync(Ct);

        await session.ApplyToneFileAsync(await WriteToneAsync(), Ct);
        await session.LoadWatch.WaitAsync(Ct);

        Assert.True(session.ToneLoadFailed);
        Assert.Equal(0, session.LoadRecoveries);
        Assert.Equal(1, launcher.Launches);
    }

    [Fact]
    public async Task Reconnect_RestartsTheGame_WhenATone_DidNotLoad()
    {
        using var game = new TonelabGameMock { ToneStateReply = key => "ok pending " + key + " 9000" };
        var launcher = new CountingLauncher(game.ProcessId);
        using var session = NewSession(launcher, foreground: true);
        await session.LaunchAsync(Ct);
        await session.ApplyToneFileAsync(await WriteToneAsync(), Ct);
        await session.LoadWatch.WaitAsync(Ct);
        Assert.Equal(1, launcher.Launches);

        Assert.Equal(TonelabSessionState.Ready, await session.ReconnectAsync(Ct));

        Assert.Equal(1, session.LoadRecoveries);
        Assert.Equal(2, launcher.Launches);
    }

    [Fact]
    public async Task AnOlderTonelab_WithoutToneState_ReadsItsLog_AndAGameThatSaysNothing_RaisesNoAlarm()
    {
        using var game = new TonelabGameMock { ToneStateReply = _ => "err unknown-command tone" };
        var launcher = new CountingLauncher(game.ProcessId);
        using var session = NewSession(launcher);
        await session.LaunchAsync(Ct);

        await session.ApplyToneFileAsync(await WriteToneAsync(), Ct);
        await session.LoadWatch.WaitAsync(Ct);

        Assert.False(session.ToneLoadFailed);
        Assert.Equal(0, session.LoadRecoveries);
    }

    [Fact]
    public void TheLog_TellsTheNewestToneLineOfThisGame()
    {
        const string log = """
            tonelab M2 loaded into pid 41
            tone: apply OK key=Clean slot=3 (waiting for the instance)
            tone: active key=Clean gears=5 ms=31
            tonelab M2 loaded into pid 4242
            tone: apply OK key=Lead slot=3 (waiting for the instance)
            tone: active key=Lead gears=5 ms=40
            tone: apply OK key=Overdrive slot=3 (waiting for the instance)
            tone: load pending > 2000 ms; cleared it and asked for slot 3 again (kick 3 of 3)
            """;

        Assert.Equal(new TonelabToneLoad(TonelabToneLoadState.Pending, "Overdrive"), TonelabToneLoadReports.FromLog(log, 4242));
        Assert.Equal(new TonelabToneLoad(TonelabToneLoadState.Failed, "Overdrive"),
            TonelabToneLoadReports.FromLog(log + "\ntone: load pending > 10000 ms key=Overdrive\n", 4242));
        Assert.Equal(TonelabToneLoad.Unknown, TonelabToneLoadReports.FromLog(log, 424));
        Assert.Equal(TonelabToneLoad.Unknown, TonelabToneLoadReports.FromLog(null, 4242));
    }

    [Fact]
    public async Task TheLastToneLoad_TellsAWaitingRender_ActiveOrFailed_AndAFailureHasItsRestartStartedFirst()
    {
        using var game = new TonelabGameMock();
        using var session = NewSession(new CountingLauncher(game.ProcessId));
        Assert.Equal(TonelabSessionState.Ready, await session.LaunchAsync(Ct));

        Assert.True((await session.ApplyToneFileAsync(await WriteToneAsync(), Ct)).IsOk);
        Assert.Equal(TonelabToneLoadState.Active, await session.LastToneLoadAsync().WaitAsync(Ct));

        game.ToneStateReply = key => "ok pending " + key + " 9000";
        Assert.True((await session.ApplyToneFileAsync(await WriteToneAsync(), Ct)).IsOk);
        Assert.Equal(TonelabToneLoadState.Failed, await session.LastToneLoadAsync().WaitAsync(Ct));
        // The restart was under way before the waiting render heard of the failure, so it can wait for the game.
        Assert.Equal(1, session.LoadRecoveries);
        await session.Recovery.WaitAsync(Ct);
    }

    [Fact]
    public async Task ALivePreview_IsPausedForARender_AndGetsItsToneAndRouteBack()
    {
        using var game = new TonelabGameMock();
        using var session = NewSession(new CountingLauncher(game.ProcessId));
        Assert.Equal(TonelabSessionState.Ready, await session.LaunchAsync(Ct));
        Assert.True((await session.ApplyToneFileAsync(await WriteToneAsync(), Ct)).IsOk);
        var preview = new object();
        session.RouteAudio(preview, true);
        Assert.Null(session.TryLeaseAudio());

        var lease = await session.TakeOverAudioAsync(Ct);

        Assert.NotNull(lease);
        Assert.False(session.IsRoutingAudio);
        var applied = game.AppliedBodies.Count;
        await lease.ResumeAsync();
        lease.Dispose();
        Assert.False(lease.Interrupted);
        Assert.Contains(game.Commands(), c => c.StartsWith("tone dump ", StringComparison.Ordinal));
        Assert.Equal(applied + 1, game.AppliedBodies.Count);
        Assert.Equal(Tone, game.AppliedBodies.Last());
        Assert.True(session.IsRoutingAudio);
    }

    [Theory]
    [InlineData("ok active Lead", TonelabToneLoadState.Active, "Lead")]
    [InlineData("ok pending Lead 2400", TonelabToneLoadState.Pending, "Lead")]
    [InlineData("ok failed Lead", TonelabToneLoadState.Failed, "Lead")]
    [InlineData("ok idle", TonelabToneLoadState.Idle, "")]
    [InlineData("ok", TonelabToneLoadState.Unknown, "")]
    [InlineData("err unknown-command tone", TonelabToneLoadState.Unknown, "")]
    public void TheToneStateReply_IsParsedStrictly(string line, TonelabToneLoadState state, string key) =>
        Assert.Equal(new TonelabToneLoad(state, key), TonelabToneLoadReports.ParseReply(TonelabProtocol.Parse(line)));

    private TonelabSession NewSession(IGameToneLauncher launcher, bool foreground = false) =>
        new(() => [], null, null, TonelabSessionTests.Quick, time: TonelabSessionTests.ReplyClock)
        {
            Launcher = launcher,
            WatchesToneLoad = true,
            IsGameForeground = _ => foreground,
            Clock = () => _now,
            Delay = (wait, _) =>
            {
                _now += wait;
                return Task.CompletedTask;
            }
        };

    private async Task<string> WriteToneAsync()
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(path, Tone, Ct);
        return path;
    }

    private sealed class CountingLauncher(int pid) : IGameToneLauncher
    {
        private int _launches;

        public int Launches => Volatile.Read(ref _launches);

        public Task<IGameToneLaunch?> LaunchAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _launches);
            return Task.FromResult<IGameToneLaunch?>(new Launch(pid));
        }
    }

    private sealed class Launch(int pid) : IGameToneLaunch
    {
        public int ProcessId => pid;

        public bool GameOpensNoAudioDevice => true;

        public bool StartedByApp => true;

        public async Task EndAsync(Func<CancellationToken, Task<bool>> sendQuit, CancellationToken ct) => await sendQuit(ct);
    }
}
