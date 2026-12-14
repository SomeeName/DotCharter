using System.Runtime.Versioning;
using DotCharter.Tests.Ai.Generate;
using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Tests.Audio.Tonelab;

/// <summary>
///     The offline renderer over the real game: the DI pushed OFFLINE through tonelab's shared-memory exchange (the
///     loopback mock renders input × gain, delayed), each tone applied first and the game's own tone restored after; and
///     the refusals — a live preview routing audio, a game on its own device, a session that is not ready, a route
///     claimed mid-batch — and the session's lease that keeps the native insert closed meanwhile.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TonelabOfflineRendererTests
{
    private static readonly string ToneFiles = Path.Combine(Path.GetTempPath(), "dotcharter-tonelab-render-tests-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_tone_is_applied_then_the_di_comes_back_through_the_exchange_and_the_games_tone_is_restored()
    {
        using var game = new TonelabGameMock { Gain = 0.5f, DelaySamples = 3 };
        using var audio = game.CreateAudio(128);
        var session = ReadyFor(game);
        var di = Enumerable.Range(0, 3000).Select(i => (float)Math.Sin(i * 0.03)).ToArray();

        var results = await new TonelabOfflineRenderer(session, null, ToneFiles)
            .RenderAsync(di, [GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), GenerateFakes.MakeTone(GenerateFakes.AmpB, 50)], Ct);

        Assert.Equal(2, results.Count);
        var tail = (int)(TonelabOfflineRenderer.Tail.TotalSeconds * 48000);
        foreach (var result in results)
        {
            Assert.Null(result.Refusal);
            Assert.Equal(di.Length + tail, result.Samples!.Length);
            // The lead-in is cut exactly, so the game's own latency stays in the render: input × gain, 3 samples late.
            for (var i = 3; i < di.Length; i += 37) Assert.Equal(di[i - 3] * 0.5f, result.Samples[i], 5);
        }

        Assert.Equal(2, session.AppliedFiles.Count);
        Assert.Equal(1, session.Restores);
        Assert.True(session.Lease!.Ended);
    }

    [Fact]
    public async Task A_live_preview_that_cannot_be_paused_refuses_the_whole_batch_and_nothing_reaches_the_game()
    {
        var session = new FakeTonelabSession { State = TonelabSessionState.Ready, GameHoldsAudioDevice = false };
        session.RouteAudio(new object(), true);
        var renderer = new TonelabOfflineRenderer(session, null, ToneFiles);

        Assert.True(renderer.Availability().CanRender);
        var results = await renderer.RenderAsync([0f, 1f], [GenerateFakes.MakeTone(GenerateFakes.AmpA, 10)], Ct);

        Assert.Equal(GameRenderRefusals.LivePreview, Assert.Single(results).Refusal);
        Assert.Empty(session.AppliedFiles);
        Assert.Null(session.Lease);
    }

    [Theory]
    [InlineData(TonelabSessionState.Disconnected, false, GameRenderRefusals.NotReady)]
    [InlineData(TonelabSessionState.Starting, false, GameRenderRefusals.NotReady)]
    [InlineData(TonelabSessionState.Ready, true, GameRenderRefusals.GameOwnDevice)]
    [InlineData(TonelabSessionState.Ready, false, null)]
    public void Availability_names_why_the_game_cannot_render(TonelabSessionState state, bool ownDevice, string? refusal) =>
        Assert.Equal(refusal, new TonelabOfflineRenderer(new FakeTonelabSession { State = state, GameHoldsAudioDevice = ownDevice }, null, ToneFiles)
            .Availability().Refusal);

    [Fact]
    public async Task Connect_attaches_to_a_running_game_and_never_starts_one()
    {
        var running = new FakeTonelabSession { State = TonelabSessionState.Disconnected, GameHoldsAudioDevice = false, ProbeTo = TonelabSessionState.Ready, CanLaunch = true };
        var none = new FakeTonelabSession { State = TonelabSessionState.Disconnected, CanLaunch = true };

        var found = await new TonelabOfflineRenderer(running, null, ToneFiles).ConnectAsync(Ct);
        var missing = await new TonelabOfflineRenderer(none, null, ToneFiles).ConnectAsync(Ct);

        Assert.True(found.CanRender);
        Assert.Equal(GameRenderRefusals.NotReady, missing.Refusal);
        Assert.Equal(0, running.Launches + none.Launches);
    }

    [Fact]
    public async Task A_route_claimed_mid_batch_marks_the_render_interrupted_and_the_rest_are_not_sent()
    {
        using var game = new TonelabGameMock();
        using var audio = game.CreateAudio(128);
        var session = ReadyFor(game);
        session.Applied = () => session.RouteAudio(new object(), true);
        var tones = new[] { GenerateFakes.MakeTone(GenerateFakes.AmpA, 10), GenerateFakes.MakeTone(GenerateFakes.AmpA, 20) };

        var results = await new TonelabOfflineRenderer(session, null, ToneFiles).RenderAsync(new float[512], tones, Ct);

        Assert.All(results, r => Assert.Equal(GameRenderRefusals.Interrupted, r.Refusal));
        Assert.Single(session.AppliedFiles);
        Assert.Equal(1, session.Restores);
    }

    [Fact]
    public async Task No_exchange_is_a_refusal_with_the_fault()
    {
        using var game = new TonelabGameMock();
        var session = ReadyFor(game);

        var result = Assert.Single(await new TonelabOfflineRenderer(session, null, ToneFiles)
            .RenderAsync([0f], [GenerateFakes.MakeTone(GenerateFakes.AmpA, 10)], Ct));

        Assert.Equal(GameRenderRefusals.NoAudioRing, result.Refusal);
        Assert.Contains("no shared memory", result.Detail, StringComparison.Ordinal);
        Assert.Empty(session.AppliedFiles);
    }

    [Fact]
    public async Task The_sessions_lease_is_refused_while_routed_and_holds_a_route_claim_until_it_ends()
    {
        using var game = new TonelabGameMock();
        var insert = new TonelabSessionTests.FakeInsert();
        using var session = new TonelabSession(() => [game.ProcessId], insert, null, TonelabSessionTests.Quick, time: TonelabSessionTests.ReplyClock);
        Assert.Equal(TonelabSessionState.Ready, await session.ProbeAsync(Ct));
        var preview = new object();

        session.RouteAudio(preview, true);
        Assert.True(insert.IsOpen);
        Assert.Null(session.TryLeaseAudio());
        session.RouteAudio(preview, false);

        var lease = session.TryLeaseAudio()!;
        Assert.Null(session.TryLeaseAudio());   // one at a time
        session.RouteAudio(preview, true);
        Assert.True(lease.Interrupted);
        Assert.False(insert.IsOpen);            // queued: the exchange is the render's until the lease ends
        lease.Dispose();
        Assert.True(insert.IsOpen);
        Assert.True(session.IsRoutingAudio);
    }

    [Fact]
    public async Task A_live_preview_is_paused_for_the_render_and_put_back_after_the_games_tone_is_restored()
    {
        using var game = new TonelabGameMock();
        using var audio = game.CreateAudio(128);
        var session = ReadyFor(game);
        session.PausesPreviews = true;
        var preview = new object();
        session.RouteAudio(preview, true);

        var results = await new TonelabOfflineRenderer(session, null, ToneFiles).RenderAsync([0f, 0.5f], [GenerateFakes.MakeTone(GenerateFakes.AmpA, 10)], Ct);

        Assert.Null(Assert.Single(results).Refusal);
        Assert.Same(preview, Assert.Single(session.Lease!.Paused));
        Assert.Equal(1, session.Lease.RestoresBeforeResume);
        Assert.True(session.Lease.Ended);
        Assert.Contains(preview, session.RouteOwners);
    }

    [Fact]
    public async Task The_clip_goes_in_only_after_the_load_is_confirmed_and_the_switch_has_settled()
    {
        using var game = new TonelabGameMock();
        using var audio = game.CreateAudio(128);
        var session = ReadyFor(game);
        var time = new StepTimeProvider();

        var render = new TonelabOfflineRenderer(session, null, ToneFiles, time)
            .RenderAsync([0f, 0.5f], [GenerateFakes.MakeTone(GenerateFakes.AmpA, 10)], Ct);
        var cap = DateTime.UtcNow.AddSeconds(60);
        while (time.PendingTimers == 0 && !render.IsCompleted && DateTime.UtcNow < cap) await Task.Delay(1, Ct);

        // The tone is applied and confirmed; the settle wait is armed and not one input block has gone to the game.
        Assert.Single(session.AppliedFiles);
        Assert.False(render.IsCompleted);
        Assert.Equal(0u, audio.View.ReadUInt32(TonelabSharedMemoryMock.InWriteOffset));
        time.Advance(TonelabOfflineRenderer.SwitchSettle);

        Assert.NotNull(Assert.Single(await render.WaitAsync(TimeSpan.FromSeconds(60), Ct)).Samples);
    }

    [Theory]
    [InlineData(TonelabToneLoadState.Failed, "fallback")]
    [InlineData(TonelabToneLoadState.Unknown, "did not confirm")]
    public async Task A_tone_the_game_does_not_confirm_is_refused_and_nothing_is_recorded(TonelabToneLoadState load, string detail)
    {
        using var game = new TonelabGameMock();
        using var audio = game.CreateAudio(128);
        var session = ReadyFor(game);
        session.ToneLoad = load;

        var result = Assert.Single(await new TonelabOfflineRenderer(session, null, ToneFiles)
            .RenderAsync([0f, 0.5f], [GenerateFakes.MakeTone(GenerateFakes.AmpA, 10)], Ct));

        Assert.Equal(GameRenderRefusals.ToneNotLoaded, result.Refusal);
        Assert.Contains(detail, result.Detail, StringComparison.Ordinal);
        Assert.Null(result.Samples);
        Assert.Equal(1, session.Restores);
    }

    [Fact]
    public async Task Waiting_for_the_game_lasts_while_it_restarts_and_ends_when_it_is_ready()
    {
        var session = new FakeTonelabSession { State = TonelabSessionState.Disconnected, GameHoldsAudioDevice = false, RecoveringToneLoad = true };
        var time = new StepTimeProvider();
        var renderer = new TonelabOfflineRenderer(session, null, ToneFiles, time);

        var wait = renderer.WaitUntilReadyAsync(TimeSpan.FromMinutes(2), Ct);
        await Polls(time, wait, 3);
        Assert.False(wait.IsCompleted);
        session.RecoveringToneLoad = false;
        session.State = TonelabSessionState.Ready;

        Assert.True((await Polls(time, wait, int.MaxValue)).CanRender);
    }

    [Fact]
    public async Task Waiting_for_a_game_that_never_comes_back_gives_up_at_the_limit()
    {
        var session = new FakeTonelabSession { State = TonelabSessionState.Starting, GameHoldsAudioDevice = false };
        var time = new StepTimeProvider();
        var wait = new TonelabOfflineRenderer(session, null, ToneFiles, time).WaitUntilReadyAsync(TimeSpan.FromSeconds(1), Ct);

        Assert.Equal(GameRenderRefusals.NotReady, (await Polls(time, wait, int.MaxValue)).Refusal);
    }

    // Lets up to count polls pass (each as soon as the wait has armed its timer); the 60 s cap only catches a hang.
    private static async Task<GameRenderAvailability> Polls(StepTimeProvider time, Task<GameRenderAvailability> wait, int count)
    {
        var cap = DateTime.UtcNow.AddSeconds(60);
        while (count > 0 && !wait.IsCompleted && DateTime.UtcNow < cap)
        {
            if (time.PendingTimers == 0)
            {
                await Task.Delay(1, Ct);
                continue;
            }

            time.Advance(TonelabOfflineRenderer.ReadyPoll);
            count--;
        }

        return count > 0 ? await wait.WaitAsync(TimeSpan.FromSeconds(60), Ct) : GameRenderAvailability.Ready;
    }

    private static FakeTonelabSession ReadyFor(TonelabGameMock game) =>
        new() { State = TonelabSessionState.Ready, GameHoldsAudioDevice = false, Pid = game.ProcessId };
}
