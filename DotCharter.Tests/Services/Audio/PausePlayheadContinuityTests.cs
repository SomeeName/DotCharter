using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Playback;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Targets;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Tone.Audio.Engine;
using DotCharter.Tone.Diagnostics;
using DotCharter.UI.Controls;
using DotCharter.UI.Input;
using DotCharter.UI.ViewModels.Editor;
using JuceSharp;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     #1236: pausing with Space moved the playhead back (and the next Play moved it
///     again). The drawn playhead leads the heard song by the renderers' visual lead,
///     and the pause parked at the heard position, reached through the ≤60 Hz
///     coalesced UI value, while the lead eased out; Play then resumed one output
///     latency behind. These tests drive the real playhead pieces with an injected
///     clock and a fake source: no audio device, no wall clock.
/// </summary>
public sealed class PausePlayheadContinuityTests
{
    private const long TicksPerSecond = 1_000_000; // the injected clock counts microseconds
    private const double FrameMs = 1000.0 / 60.0;
    private const double LatencyMs = 6.0;          // device output latency (wall ms)
    private const double LeadMs = 30.0;            // the renderers' visual lead (wall ms)
    private const double BlockMs = 2.0;            // one device block

    // A pitch shift (or any stretching) puts the time stretcher's own delay into the
    // engine's audible position; the playhead must follow it the same way.
    [Theory]
    [InlineData(1.0, 1_000.0, 0.0)]
    [InlineData(1.0, 1_337.3, 0.0)]
    [InlineData(1.0, 2_004.9, 0.0)]
    [InlineData(1.5, 1_511.1, 0.0)]
    [InlineData(2.0, 1_511.1, 0.0)]
    [InlineData(0.5, 1_777.7, 0.0)]
    [InlineData(0.1, 1_234.5, 0.0)]
    [InlineData(0.1, 4_321.0, 0.0)]
    [InlineData(1.0, 1_456.7, 42.0)] // pitch shift at 1.0: a 42 ms stretcher delay
    [InlineData(0.5, 1_456.7, 42.0)]
    public void PauseAtAnyMoment_StopsWithinOneFrameOfTheDrawnPlayhead_StaysThere_AndPlayStartsThere(
        double speed, double pressWallMs, double stretcherDelayMs)
    {
        var sim = new Pipeline(speed, stretcherDelayMs);
        sim.PlayFrom(0, 0, pressWallMs);

        // A position tick that read its epoch and the native position just before
        // the press, and reaches the floor after the pause parked the playhead.
        var lateEpoch = sim.Playhead.Epoch;
        var lateRaw = sim.NativeAt(pressWallMs);

        var parkMs = TimelineViewMath.ResolvePausePlayheadMs(sim.Heard(pressWallMs), sim.LastDrawnMs,
            LeadMs * speed, speed);
        sim.Park(parkMs);

        Assert.InRange(parkMs - sim.LastDrawnMs, -0.001, FrameMs * speed);

        // The late tick: refused by the interpolator, and its compensated value
        // cannot overwrite the parked one.
        Assert.False(sim.Playhead.TryTick(lateRaw, sim.Ticks(pressWallMs), speed, lateEpoch, out _));
        Assert.Equal(parkMs, PlayheadReadback.PublishTick(sim.Floor, sim.Compensate(lateRaw), lateEpoch));

        // Every paused frame and every paused read is the parked position.
        for (var t = pressWallMs; t < pressWallMs + 500; t += FrameMs)
        {
            Assert.Equal(parkMs, sim.Heard(t));
            Assert.Equal(parkMs, sim.DrawPaused(t));
        }

        // Play from there: the first frame is the parked position, and no frame
        // after it is drawn behind it.
        var resumeWall = pressWallMs + 1_000;
        sim.PlayFrom(parkMs, resumeWall, resumeWall + 400);
        Assert.Equal(parkMs, sim.FirstDrawnAfterPlayMs, 6);
        Assert.True(sim.MinDrawnAfterPlayMs >= parkMs - 1e-6,
            $"Play drew {sim.MinDrawnAfterPlayMs:F3} ms, behind the parked {parkMs:F3} ms.");
        Assert.True(sim.LastDrawnMs > parkMs, "The playhead never moved after Play.");
    }

    /// <summary>
    ///     The drawn playhead is derived from the audio clock every frame, never a free-running
    ///     animation: over ten minutes of playback on a device whose clock runs 0.1 % fast
    ///     against the wall clock, every drawn frame stays within one frame of the song time
    ///     actually being heard plus the lead.
    /// </summary>
    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void LongPlayback_TheDrawnPlayheadStaysWithinOneFrameOfTheAudioClock(double speed)
    {
        const double deviceRate = 1.001;
        const double blockWallMs = BlockMs / deviceRate;
        var playhead = new PlayheadInterpolator(TicksPerSecond);
        var floor = new PlayheadFloor();
        var ease = new RenderLeadEase();
        var source = new FakeSource();
        PlayheadReadback.Park(playhead, floor, 0);
        double Compensate(double raw) => PlayheadReadback.CompensateLatency(raw, LatencyMs, speed);

        var worst = 0.0;
        var nextTick = 0.0;
        for (var t = 0.0; t < 600_000; t += FrameMs)
        {
            for (; nextTick <= t; nextTick += 4.0)
            {
                var boundary = Math.Floor(nextTick / blockWallMs) * blockWallMs;
                var raw = Math.Floor(nextTick / blockWallMs) * BlockMs * speed;
                var epoch = playhead.Epoch;
                var ticked = playhead.TryTick(raw, (long)Math.Round(boundary * 1000), (long)Math.Round(nextTick * 1000),
                    speed, epoch, out var report);
                Assert.True(ticked);
                PlayheadReadback.PublishTick(floor, Compensate(report), epoch);
            }

            var heard = PlayheadReadback.Read(source, playhead, floor, speed, 10_000_000, Compensate,
                (long)Math.Round(t * 1000));
            var lead = ease.Resolve(true, LeadMs, (long)t);
            var drawn = TimelineViewMath.ResolveRenderPlayheadMs(heard, heard, true, lead, speed);
            var audioClock = Math.Max(0, t * deviceRate * speed - LatencyMs * speed);
            var expected = TimelineViewMath.ResolveRenderPlayheadMs(audioClock, audioClock, true, lead, speed);
            if (t > LatencyMs + BlockMs) worst = Math.Max(worst, Math.Abs(drawn - expected));
        }

        Assert.True(worst < FrameMs * speed, $"worst |drawn - audio clock| = {worst:F3} ms over ten minutes");
        Assert.True(worst < 1.0, $"the playhead drifts from the audio clock: worst {worst:F3} ms");
    }

    /// <summary>
    ///     A rate change mid-playback bends the playhead instead of stepping it: the audio
    ///     already queued in the device was made at the old rate, so the heard position keeps
    ///     the old rate for one output latency, and the led frame follows the same clock.
    /// </summary>
    [Theory]
    [InlineData(1.0, 0.5)]
    [InlineData(1.0, 0.1)]
    [InlineData(0.5, 1.5)]
    [InlineData(1.5, 1.0)]
    public void ARateChangeDuringPlayback_NeitherJumpsNorDrifts(double from, double to)
    {
        const double changeWall = 1_000.0;
        const double latency = 40.0; // a big output buffer makes a step obvious
        double Raw(double wall) => wall < changeWall ? from * wall : from * changeWall + to * (wall - changeWall);
        var playhead = new PlayheadInterpolator(TicksPerSecond);
        var floor = new PlayheadFloor();
        var source = new FakeSource();
        PlayheadReadback.Park(playhead, floor, 0);
        playhead.ChangeSpeed(from, 0);
        double Compensate(double raw) => PlayheadReadback.CompensateLatency(raw, latency, from);

        var worst = 0.0;
        var worstStep = 0.0;
        var previous = double.NaN;
        var nextTick = 0.0;
        for (var t = 0.0; t < 3_000; t += FrameMs)
        {
            for (; nextTick <= t; nextTick += 4.0)
            {
                if (nextTick >= changeWall && nextTick - 4.0 < changeWall)
                    playhead.ChangeSpeed(to, (long)Math.Round(changeWall * 1000));
                var speedNow = nextTick < changeWall ? from : to;
                var boundary = Math.Floor(nextTick / BlockMs) * BlockMs;
                var epoch = playhead.Epoch;
                Assert.True(playhead.TryTick(Raw(boundary), (long)Math.Round(boundary * 1000),
                    (long)Math.Round(nextTick * 1000), speedNow, epoch, out _));
                playhead.TryReadAudible((long)Math.Round(nextTick * 1000), speedNow, latency, out var heardTick, out _);
                PlayheadReadback.PublishTick(floor, Math.Max(0, heardTick), epoch);
            }

            var speed = t < changeWall ? from : to;
            var now = (long)Math.Round(t * 1000);
            var heard = PlayheadReadback.Read(source, playhead, floor, speed, 1_000_000, Compensate, now, latency);
            var drawn = heard + playhead.AudibleSpanMs(now, speed, latency, LeadMs);
            var truth = Math.Max(0, Raw(t - latency + LeadMs));
            if (t > latency + BlockMs)
            {
                worst = Math.Max(worst, Math.Abs(drawn - truth));
                worst = Math.Max(worst, Math.Abs(heard - Math.Max(0, Raw(t - latency))));
                if (!double.IsNaN(previous)) worstStep = Math.Max(worstStep, drawn - previous);
                Assert.True(drawn >= previous - 1e-6, $"the playhead stepped back at {t:F1} ms: {previous:F3} -> {drawn:F3}");
            }

            previous = drawn;
        }

        Assert.True(worst < 0.5, $"worst |drawn - audio clock| = {worst:F3} ms across the rate change");
        Assert.True(worstStep <= FrameMs * Math.Max(from, to) + 0.5, $"largest frame step {worstStep:F3} ms");
    }

    [Fact]
    public void ParkedRead_ReportsTheParkedPosition_NotTheNativePositionMinusTheLatency()
    {
        var sim = new Pipeline(1.0);
        sim.Park(1_234);

        Assert.Equal(1_234, sim.Heard(0));
    }

    [Fact]
    public void PauseResolver_FallsBackToHeardPlusLead_WhenTheTimelineDrewNothingRecent()
    {
        Assert.Equal(1_030, TimelineViewMath.ResolvePausePlayheadMs(1_000, double.NaN, 30, 1.0), 6);
        Assert.Equal(1_030, TimelineViewMath.ResolvePausePlayheadMs(1_000, 400, 30, 1.0), 6);
        Assert.Equal(1_020, TimelineViewMath.ResolvePausePlayheadMs(1_000, 1_020, 30, 1.0), 6);
    }

    [Fact]
    public void EditorPause_ParksTheEngineAtTheDrawnPlayhead_AndALateTickDoesNotMoveIt()
    {
        var h = new EditorHarness();
        h.Audio.IsPlaying = true;
        h.Audio.PublishPosition(1_000);            // heard
        h.State.TimelineRenderedAnchorMs = 1_028;  // drawn: heard + lead
        h.State.CurrentTimeMs = 990;               // the coalesced UI value, older

        h.Transport.PauseCommand.Execute(null);

        Assert.Equal(1_028, h.Audio.LastPauseAtMs);
        Assert.Equal(1_028, h.State.CurrentTimeMs);

        // A position tick that was already running raises its reading after the pause.
        h.Coordinator.OnAudioPositionChanged(null, 1_001);
        foreach (var post in h.Ui.Held.ToArray()) post();

        Assert.Equal(1_028, h.State.CurrentTimeMs);
    }

    /// <summary>
    ///     The playhead path from the native source to the drawn frame: the 4 ms
    ///     position tick (<see cref="PlayheadInterpolator" /> →
    ///     <see cref="PlayheadReadback.PublishTick" />), the render read
    ///     (<see cref="PlayheadReadback.Read" />) and the 2D frame
    ///     (<see cref="RenderLeadEase" /> → <see cref="TimelineViewMath.ResolveRenderPlayheadMs" />).
    /// </summary>
    private sealed class Pipeline(double speed, double stretcherDelayMs = 0.0)
    {
        private readonly FakeSource _source = new();
        private readonly RenderLeadEase _ease = new();
        private double _nativeStartMs;
        private double _playWallMs;
        private bool _playing;

        public PlayheadInterpolator Playhead { get; } = new(TicksPerSecond);
        public PlayheadFloor Floor { get; } = new();
        public double LastDrawnMs { get; private set; }
        public double FirstDrawnAfterPlayMs { get; private set; }
        public double MinDrawnAfterPlayMs { get; private set; }

        public long Ticks(double wallMs) => (long)Math.Round(wallMs * 1000);

        public double Compensate(double rawMs) => PlayheadReadback.CompensateLatency(rawMs, LatencyMs, speed);

        // The engine renders whole blocks: the native position is the start of the
        // next block, which runs one output latency ahead of what is heard.
        public double NativeAt(double wallMs)
        {
            if (!_playing) return _nativeStartMs;
            var blocks = Math.Floor((wallMs - _playWallMs) / BlockMs);
            return Math.Max(_nativeStartMs, _nativeStartMs + Math.Max(0, blocks) * BlockMs * speed - stretcherDelayMs);
        }

        public double Heard(double wallMs)
        {
            _source.RawMs = NativeAt(wallMs);
            return PlayheadReadback.Read(_source, Playhead, Floor, speed, 60_000, Compensate, Ticks(wallMs), LatencyMs);
        }

        public void PlayFrom(double nativeMs, double fromWallMs, double untilWallMs)
        {
            _nativeStartMs = nativeMs;
            _playWallMs = fromWallMs;
            _playing = true;
            var first = true;
            MinDrawnAfterPlayMs = double.MaxValue;
            var nextTick = fromWallMs;
            for (var t = fromWallMs; t < untilWallMs; t += FrameMs)
            {
                for (; nextTick <= t; nextTick += 4.0) Tick(nextTick);
                var drawn = TimelineViewMath.ResolveRenderPlayheadMs(Heard(t), Heard(t), true,
                    _ease.Resolve(true, LeadMs, (long)t), speed);
                if (first) FirstDrawnAfterPlayMs = drawn;
                first = false;
                MinDrawnAfterPlayMs = Math.Min(MinDrawnAfterPlayMs, drawn);
                LastDrawnMs = drawn;
            }
        }

        public void Park(double ms)
        {
            _nativeStartMs = ms;
            _playing = false;
            PlayheadReadback.Park(Playhead, Floor, ms);
        }

        public double DrawPaused(double wallMs) =>
            TimelineViewMath.ResolveRenderPlayheadMs(Heard(wallMs), Heard(wallMs), false,
                _ease.Resolve(false, LeadMs, (long)wallMs), speed);

        // The render clock: the host time of the block boundary NativeAt belongs to.
        private double BoundaryAt(double wallMs) =>
            _playWallMs + Math.Max(0, Math.Floor((wallMs - _playWallMs) / BlockMs)) * BlockMs;

        private void Tick(double wallMs)
        {
            var epoch = Playhead.Epoch;
            var ticked = Playhead.TryTick(NativeAt(wallMs), Ticks(BoundaryAt(wallMs)), Ticks(wallMs), speed, epoch,
                out _);
            if (!ticked) return;
            Playhead.TryReadAudible(Ticks(wallMs), speed, LatencyMs, out var heard, out _);
            PlayheadReadback.PublishTick(Floor, Math.Max(0, heard), epoch);
        }
    }

    private sealed class FakeSource : IJuceAudioSource
    {
        public double RawMs { get; set; }
        public TimeSpan AudiblePosition => TimeSpan.FromMilliseconds(RawMs);
        public int StretcherLatencySamples => 0;
        public TimeSpan Position => TimeSpan.FromMilliseconds(RawMs);
        public TimeSpan Length => TimeSpan.FromSeconds(60);
        public float Volume { get; set; }
        public bool Mute { get; set; }
        public JuceLoopRegion? Loop { get; set; }
        public float TempoRatio { get; set; }
        public float PitchSemitones { get; set; }
        public float Pan { get; set; }
        public bool StemGrouped { get; set; }
        public bool IsDisposed => false;
        public void Play() { }
        public void Pause() { }
        public void Stop() { }
        public void Seek(TimeSpan position) { }
        public JucePreloadDigest GetPreloadDigest() => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class EditorHarness
    {
        public EditorHarness()
        {
            var logger = new FakeAppLogger();
            var config = new FakeConfigurationService();
            var project = new ChartProject();
            var arr = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
            arr.Levels.Add(new ChartLevel());
            project.Arrangements.Add(arr);
            State.ActiveProject = project;
            State.ActiveArrangement = arr;
            State.ActiveLevel = arr.Levels[0];
            State.TotalAudioLengthMs = 8000;

            var selection = new SelectionService();
            var scope = new EditingScope(State);
            var loop = new EditorLoopService(State, new EditTargetService(selection, scope, config), scope, logger);
            Transport = new TransportViewModel(Audio, State, config, FakeLocalization.KeysOnly(), null, logger, loop);
            var editor = new ChartEditorViewModel(State, Transport, new HistoryService(logger), selection,
                new TempoService(logger), new TrackContextRegistry(State, selection), FakeLocalization.KeysOnly(), FixedChordNamingPolicy.Default);
            Coordinator = new AudioPlaybackCoordinator(Audio, Transport, editor, State, loop, Ui);
        }

        public ProjectState State { get; } = new();
        public FakeAudioPlaybackService Audio { get; } = new();
        public TransportViewModel Transport { get; }
        public AudioPlaybackCoordinator Coordinator { get; }
        public HeldUiDispatcher Ui { get; } = new();
    }

    private sealed class HeldUiDispatcher : IUiDispatcher
    {
        public List<Action> Held { get; } = [];
        public bool CheckAccess() => false;
        public void Post(Action action) => Held.Add(action);
        public void PostNormal(Action action) => Held.Add(action);
        public Task InvokeAsync(Action action) => new TaskCompletionSource().Task;
        public Task<T> InvokeAsync<T>(Func<T> func) => new TaskCompletionSource<T>().Task;
        public Task<T> InvokeAsync<T>(Func<Task<T>> func) => new TaskCompletionSource<T>().Task;
    }
}
