using System.Text.Json;
using DotCharter.Analysis.Features;
using DotCharter.Mcp;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Ai.Match;
using DotCharter.Services.Audio.Dsp.Tones;
using DotCharter.Services.Audio.Features;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>match_tone_to_recording</c> (#1597): a chart of two sections (verse measures 1-2, chorus 3-4) with a note on every
///     beat, and a driven guitar stem. The chart's notes rendered through a driven tone match it more closely than through a
///     clean one, and the clean one is told "more gain"; the answer has the whole stretch, each section and each measure;
///     the refusals name what is wrong; the render and comparison run off the UI thread.
///     <para>
///         #1858/#1860: the matching is tested on the tool itself, which has no time limit, so a busy test host can slow
///         it but never fail it. Only one small read (one measure, a short stem) goes through the MCP server and its
///         timed read, for the answer's shape.
///     </para>
/// </summary>
public sealed class McpToneMatchToolTests : IDisposable
{
    private const int Rate = McpAudioFixture.Rate;
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    [Fact]
    public async Task The_driven_tone_matches_a_driven_recording_better_and_the_clean_one_is_told_more_gain()
    {
        var clean = await MatchAsync(new FakeHost(0));
        var driven = await MatchAsync(new FakeHost(12));

        var cleanMatch = clean.GetProperty("match");
        var drivenMatch = driven.GetProperty("match");
        Assert.True(drivenMatch.GetProperty("distance").GetDouble() < cleanMatch.GetProperty("distance").GetDouble(), $"{driven}\n{clean}");
        Assert.Contains("more gain", Directions(cleanMatch));
        Assert.DoesNotContain("more gain", Directions(drivenMatch));
        Assert.True(clean.GetProperty("recording").GetProperty("drive").GetDouble() > clean.GetProperty("tone").GetProperty("drive").GetDouble() + 0.2, clean.ToString());
    }

    [Fact]
    public async Task The_answer_covers_the_stretch_each_section_and_each_measure()
    {
        var answer = await MatchAsync(new FakeHost(0));

        Assert.Equal("clean", answer.GetProperty("key").GetString());
        Assert.Equal("guitar", answer.GetProperty("stem").GetString());
        Assert.Equal("section", answer.GetProperty("by").GetString());
        Assert.Equal((1, 4), (answer.GetProperty("fromMeasure").GetInt32(), answer.GetProperty("toMeasure").GetInt32()));
        Assert.Equal(5, answer.GetProperty("tone").GetProperty("spectrumDb").GetArrayLength());
        var spans = answer.GetProperty("spans").EnumerateArray().ToList();
        Assert.Equal(["verse", "chorus"], spans.Select(s => s.GetProperty("where").GetProperty("name").GetString()));
        var measures = answer.GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal(Enumerable.Range(1, 4), measures.Select(m => m.GetProperty("where").GetProperty("measure").GetInt32()));
        Assert.All(measures, m => Assert.Contains("more gain", Directions(m.GetProperty("match"))));

        var part = await MatchAsync(new FakeHost(0), 3, 4);
        Assert.Equal(2, part.GetProperty("measures").GetArrayLength());
        Assert.Equal("chorus", Assert.Single(part.GetProperty("spans").EnumerateArray()).GetProperty("where").GetProperty("name").GetString());
    }

    // The one read through the MCP server (a timed read): one measure against a 2.5 s stem, for the answer's shape only.
    [Fact]
    public async Task Over_MCP_one_measure_answers_with_the_match_the_sounds_the_section_and_the_measure()
    {
        await using var rig = await StartAsync(new FakeHost(0), beats: 4);

        var answer = await rig.ReadAsync("match_tone_to_recording", new { key = "clean", arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 1 });

        Assert.Equal(("clean", "guitar", "section"), (answer.GetProperty("key").GetString(), answer.GetProperty("stem").GetString(), answer.GetProperty("by").GetString()));
        Assert.Equal((1, 1), (answer.GetProperty("fromMeasure").GetInt32(), answer.GetProperty("toMeasure").GetInt32()));
        Assert.True(answer.GetProperty("match").TryGetProperty("distance", out _), answer.ToString());
        Assert.Equal(5, answer.GetProperty("recording").GetProperty("spectrumDb").GetArrayLength());
        Assert.Equal("verse", Assert.Single(answer.GetProperty("spans").EnumerateArray()).GetProperty("where").GetProperty("name").GetString());
        Assert.Equal(1, Assert.Single(answer.GetProperty("measures").EnumerateArray()).GetProperty("where").GetProperty("measure").GetInt32());
    }

    [Fact]
    public async Task The_refusals_name_what_is_wrong()
    {
        await using var rig = await StartAsync(new FakeHost(0), beats: 4);
        await using var bare = await McpTestRig.StartAsync();

        var (none, e1) = await bare.CallAsync("match_tone_to_recording", new { key = "clean", arrangement = 0, arrangementName = "Lead" });
        var (unknown, e2) = await rig.CallAsync("match_tone_to_recording", new { key = "nope", arrangement = 0, arrangementName = "Lead" });
        var (by, e3) = await rig.CallAsync("match_tone_to_recording", new { key = "clean", arrangement = 0, arrangementName = "Lead", by = "bar" });

        Assert.True(e1 && e2 && e3);
        Assert.Contains("not available", none, StringComparison.Ordinal);
        Assert.Contains("get_tones", unknown, StringComparison.Ordinal);
        Assert.Contains("section or phrase", by, StringComparison.Ordinal);
    }

    // #1860: on a real UI thread only the snapshot is taken there. While the render is held, the UI thread still answers
    // an invoke; a render on the UI thread would block it until the render ends.
    [Fact]
    public async Task The_render_runs_off_the_UI_thread_and_the_UI_thread_stays_free_while_it_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        using var ui = new UiThreadDispatcher();
        using var host = new FakeHost(12, held: true);
        await using var rig = await StartAsync(host, beats: 4);
        var tool = new McpToneMatchTool(ui, rig.Chart, new StemPitchTrackStore(), host);

        var match = tool.ReadAsync(new MatchToneArgs("clean", 0, "Lead", FromMeasure: 1, ToMeasure: 1), ct);
        bool answered;
        try
        {
            Assert.True(await Task.Run(() => host.Rendering.Wait(TimeSpan.FromSeconds(60), ct), ct), "the render never started");
            var ping = ui.InvokeAsync(() => Environment.CurrentManagedThreadId);
            answered = await Task.WhenAny(ping, Task.Delay(TimeSpan.FromSeconds(20), ct)) == ping;
        }
        finally
        {
            host.Release.Set();
        }

        await match;
        Assert.True(answered, "the UI thread did not answer while the tone render ran");
        Assert.NotEqual(ui.ThreadId, host.RenderThreadId);
        Assert.True(ui.Ran > 0, "the snapshot was not taken on the UI thread");
    }

    [Fact]
    public async Task The_render_is_read_for_its_sound_only_never_with_the_full_stem_analysis()
    {
        using var host = new FakeHost(12);
        await using var rig = await StartAsync(host, beats: 4);
        var reads = new List<int>();
        var tool = new McpToneMatchTool(new TestUiDispatcher(), rig.Chart, new StemPitchTrackStore(), host, (mono, rate, ct) =>
        {
            reads.Add(mono.Length);
            return StemSoundAnalysis.Analyze(mono, rate, ct);
        });

        await tool.ReadAsync(new MatchToneArgs("clean", 0, "Lead", FromMeasure: 1, ToMeasure: 1), TestContext.Current.CancellationToken);

        // One read of the render, through the sound-only reading (whose type has no pitch track).
        Assert.Single(reads);
        Assert.True(reads[0] > 0);
    }

    private static List<string?> Directions(JsonElement match) =>
        [.. match.GetProperty("directions").EnumerateArray().Select(d => d.GetString())];

    // The tool itself, as the server runs it but without the server's read timeout; the answer as the client gets it.
    private async Task<JsonElement> MatchAsync(FakeHost host, int fromMeasure = 1, int toMeasure = 4)
    {
        await using var rig = await StartAsync(host);
        var tool = new McpToneMatchTool(new TestUiDispatcher(), rig.Chart, new StemPitchTrackStore(), host);
        var answer = await tool.ReadAsync(new MatchToneArgs("clean", 0, "Lead", FromMeasure: fromMeasure, ToMeasure: toMeasure), TestContext.Current.CancellationToken);
        return JsonDocument.Parse(McpJson.Text(answer)).RootElement.Clone();
    }

    // Beats every 500 ms in 4/4 (2 s bars), verse from measure 1 and chorus from measure 3, a G2 (low string, fret 3) on
    // each of the first <paramref name="beats" /> beats; the guitar stem is the same notes from the same plucked-string
    // synth, hard-clipped (at the fixture's rate), half a second longer than the last note.
    private async Task<McpTestRig> StartAsync(FakeHost host, int beats = 16)
    {
        var fixture = new ChartProposalFixture();
        var level = fixture.Level;
        level.Notes.Clear();
        level.Chords.Clear();
        level.HandShapes.Clear();
        fixture.Arrangement.EventPoints.Clear();
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(0), Section = "verse", Phrase = "verse" });
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(8), Section = "chorus", Phrase = "chorus" });
        for (var beat = 0; beat < beats; beat++) level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(beat), StringIndex = 0, Fret = 3 });
        ToneProposalFixture.AddTone(fixture.Project, "clean");

        var seconds = beats * 0.5 + 1;
        var played = ToneClipSignal.FromNotes([.. Enumerable.Range(0, beats).Select(b => new ToneClipNote(b * 500.0, 43, 500))], seconds);
        var stem = new float[(int)(seconds * Rate)];
        for (var n = 0; n < stem.Length; n++)
        {
            var at = (double)n * ToneClipSignal.SampleRate / Rate;
            var i = Math.Min((int)at, played.Length - 2);
            var dry = played[i] + (float)(at - i) * (played[i + 1] - played[i]);
            stem[n] = 0.3f * MathF.Tanh(12f * dry);
        }

        _audio.Write(Path.Combine("stems", "guitar.wav"), stem);
        _audio.Write("song.wav", stem);
        fixture.Project.Stems.Add(new Stem { Name = "guitar", Path = "stems/guitar.wav" });
        var rig = await McpTestRig.StartAsync(fixture, tempo: _audio.Sources, offlineRig: host);
        rig.Chart.ProjectPath = _audio.ProjectPath;
        return rig;
    }

    /// <summary>
    ///     Plays the input clean (gain 0) or through hard clipping at the given gain, standing in for a tone. When
    ///     <c>held</c>, a render signals <see cref="Rendering" /> and waits for <see cref="Release" />.
    /// </summary>
    private sealed class FakeHost(float gain, bool held = false) : IOfflineRigHost
    {
        public ManualResetEventSlim Rendering { get; } = new();
        public ManualResetEventSlim Release { get; } = new();
        public int RenderThreadId { get; private set; }

        public bool IsAvailable => true;

        public string Describe() => "fake";

        public void Render(DcRigPreset rig, float[] left, float[] right, int sampleRate)
        {
            RenderThreadId = Environment.CurrentManagedThreadId;
            if (held)
            {
                Rendering.Set();
                Release.Wait(TimeSpan.FromMinutes(2));
            }

            if (gain <= 0 || rig.Modules.Count == 0) return;
            for (var i = 0; i < left.Length; i++)
            {
                left[i] = 0.3f * MathF.Tanh(gain * left[i]);
                right[i] = 0.3f * MathF.Tanh(gain * right[i]);
            }
        }

        public void Dispose()
        {
            Rendering.Dispose();
            Release.Dispose();
        }
    }

    /// <summary>One dedicated thread that runs every invoke in turn, like the app's UI thread.</summary>
    private sealed class UiThreadDispatcher : IUiDispatcher, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> _queue = [];
        private readonly Thread _thread;
        private int _ran;

        public UiThreadDispatcher()
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "test UI thread" };
            _thread.Start();
        }

        public int ThreadId => _thread.ManagedThreadId;
        public int Ran => Volatile.Read(ref _ran);

        public bool CheckAccess() => Environment.CurrentManagedThreadId == ThreadId;

        public void Post(Action action) => _queue.Add(action);

        public void PostNormal(Action action) => _queue.Add(action);

        public Task InvokeAsync(Action action) => InvokeAsync(() =>
        {
            action();
            return true;
        });

        public Task<T> InvokeAsync<T>(Func<T> func)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Add(() =>
            {
                try
                {
                    done.SetResult(func());
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            });
            return done.Task;
        }

        public Task<T> InvokeAsync<T>(Func<Task<T>> func) => InvokeAsync<Task<T>>(func).Unwrap();

        public IDisposable SchedulePeriodic(TimeSpan period, Action tick) => new CancellationTokenSource();

        public void Dispose() => _queue.CompleteAdding();

        private void Run()
        {
            foreach (var action in _queue.GetConsumingEnumerable())
            {
                Interlocked.Increment(ref _ran);
                action();
            }
        }
    }
}
