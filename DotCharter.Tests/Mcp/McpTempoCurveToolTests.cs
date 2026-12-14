using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Analysis;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client, <c>get_tempo_curve</c> tracks a synthetic click track that ramps from 165 to 230 BPM in
///     6/4: every beat within ±15 ms, a tempo that rises, bars of six. Its steps for a stretch of measures go through
///     <c>propose_steps</c> as one held proposal, and once the charter applies it the chart's beats sit on the clicks.
/// </summary>
public sealed class McpTempoCurveToolTests : IDisposable
{
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    [Fact]
    public async Task A_ramp_in_six_four_is_tracked_and_its_steps_put_the_charts_beats_on_the_clicks()
    {
        var clicks = TempoCurveTrackerTests.Ramp(1.85, 30, 165, 230);
        _audio.Write("song.wav", TempoCurveTrackerTests.ClickTrack(clicks, new HashSet<int> { 0, 6, 12, 18, 24 }, clicks[^1] + 1.0));
        var fixture = new ChartProposalFixture();
        await using var rig = await McpTestRig.StartAsync(fixture, tempo: _audio.Sources);
        rig.Chart.ProjectPath = _audio.ProjectPath;
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var answer = await rig.ReadAsync("get_tempo_curve",
            new { stepsFromMeasure = 2, stepsToMeasure = 7, firstBeatMs = clicks[0] * 1000 });

        var beats = answer.GetProperty("beats").EnumerateArray().ToList();
        Assert.Equal(clicks.Count, beats.Count);
        for (var i = 0; i < beats.Count; i++) Assert.InRange(beats[i].GetProperty("ms").GetDouble() - clicks[i] * 1000, -15, 15);
        Assert.True(beats[^2].GetProperty("bpm").GetDouble() > beats[1].GetProperty("bpm").GetDouble() + 50, answer.ToString());
        Assert.Equal(6, answer.GetProperty("beatsPerBar").GetInt32());
        var steps = answer.GetProperty("steps");
        Assert.Equal(24, steps.GetProperty("beatsPaired").GetInt32());

        var held = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = steps.GetProperty("list") });
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, fixture.Host.Apply(held.GetProperty("id").GetString()!, fixture.Project, fixture.History));

        for (var b = 4; b < 28; b++) Assert.InRange(fixture.Project.Beats[b].Time - clicks[b - 4] * 1000, -15, 15);
    }

    [Fact]
    public async Task Steps_need_both_measures_and_a_source_with_audio()
    {
        _audio.Write("song.wav", new float[McpAudioFixture.Rate]);
        await using var rig = await McpTestRig.StartAsync(tempo: _audio.Sources);

        var (half, halfError) = await rig.CallAsync("get_tempo_curve", new { stepsFromMeasure = 2 });
        var (range, rangeError) = await rig.CallAsync("get_tempo_curve", new { minBpm = 200.0, maxBpm = 100.0 });
        var (stem, stemError) = await rig.CallAsync("get_tempo_curve", new { source = "drums" });

        Assert.True(halfError, half);
        Assert.True(rangeError, range);
        Assert.True(stemError, stem);
        Assert.Contains("separate_stems", stem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Silence_tracks_no_beats_and_says_no_downbeat_stands_out()
    {
        _audio.Write("song.wav", new float[3 * McpAudioFixture.Rate]);
        await using var rig = await McpTestRig.StartAsync(tempo: _audio.Sources);

        var answer = await rig.ReadAsync("get_tempo_curve");

        Assert.Equal(0, answer.GetProperty("beats").GetArrayLength());
        Assert.Equal(JsonValueKind.String, answer.GetProperty("downbeatNote").ValueKind);
    }
}
