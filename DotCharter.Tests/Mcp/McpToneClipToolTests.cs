using System.Text.Json;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Ai.Match;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>render_tone_clip</c> (#1384) over a real MCP client: a held <c>propose_tone_edit</c> and an inline edit are
///     both heard against the tone as it is, with no DI the stock riff plays and the answer says so, the renders go
///     through the offline host only (the tool has no way to reach the live engine), and the refusals.
/// </summary>
public sealed class McpToneClipToolTests : IDisposable
{
    private readonly string _projectFolder = Path.Combine(Path.GetTempPath(), "dc-toneclip-mcp", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_projectFolder)) Directory.Delete(_projectFolder, recursive: true);
    }

    [Fact]
    public async Task A_held_tone_edit_is_rendered_against_the_tone_as_it_is_through_the_offline_host()
    {
        var host = new SpyHost();
        await using var rig = await StartAsync(host);
        var crunch = rig.Fixture.Project.ToneDefinitions.Single(t => t.Key == "crunch");
        var knob = ToneProposalFixture.OtherAmpKnob(crunch);
        var verdict = await rig.ReadAsync("propose_tone_edit", new
        {
            key = "crunch",
            revision = ToneRevisions.Of(crunch),
            gear = new[] { new { slot = "Amp", knobs = new[] { new { knob = knob.Knob, value = knob.Value } } } }
        });

        var answer = await rig.ReadAsync("render_tone_clip", new { proposal = verdict.GetProperty("id").GetString(), seconds = 1.0 });

        Assert.Equal("crunch", answer.GetProperty("key").GetString());
        Assert.Equal("stock", answer.GetProperty("source").GetString());
        Assert.Contains("stock riff", answer.GetProperty("sourceNote").GetString(), StringComparison.Ordinal);
        var folder = answer.GetProperty("folder").GetString()!;
        Assert.Equal(Path.Combine(_projectFolder, "export", McpToneClipTool.FolderName), folder);
        var clips = answer.GetProperty("clips").EnumerateArray().ToList();
        Assert.Equal(["input", "current", "proposed"], clips.Select(c => c.GetProperty("label").GetString()));
        Assert.All(clips, c => Assert.True(File.Exists(c.GetProperty("path").GetString()), c.ToString()));
        Assert.Equal(5, clips[1].GetProperty("summary").GetProperty("bands").GetArrayLength());
        Assert.Equal(JsonValueKind.Object, answer.GetProperty("difference").ValueKind);
        // The two versions really were different rigs: the edit reached the render.
        Assert.Equal(2, host.Rigs.Count);
        Assert.NotEqual(Describe(host.Rigs[0]), Describe(host.Rigs[1]));
        Assert.Single(rig.Fixture.Host.List(), p => p.Status == ChartProposalStatus.Held);
    }

    [Fact]
    public async Task An_inline_edit_is_heard_without_proposing_anything_and_with_no_edit_the_tone_plays_alone()
    {
        var host = new SpyHost();
        await using var rig = await StartAsync(host);
        rig.Chart.ProjectPath = "";

        var alone = await rig.ReadAsync("render_tone_clip", new { key = "clean", seconds = 1.0 });
        var edited = await rig.ReadAsync("render_tone_clip", new { key = "clean", seconds = 1.0, edit = new { volumeDb = -3.0 } });

        Assert.Equal(["input", "current"], alone.GetProperty("clips").EnumerateArray().Select(c => c.GetProperty("label").GetString()));
        Assert.False(alone.TryGetProperty("difference", out _));
        Assert.True(alone.GetProperty("temporaryFolder").GetBoolean());
        Assert.StartsWith(Path.GetTempPath(), alone.GetProperty("folder").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, edited.GetProperty("clips").GetArrayLength());
        Assert.Empty(rig.Fixture.Host.List());
    }

    [Fact]
    public async Task The_refusals_name_what_is_wrong()
    {
        await using var rig = await StartAsync(new SpyHost());
        await using var bare = await McpTestRig.StartAsync();

        var (none, noneError) = await bare.CallAsync("render_tone_clip", new { key = "clean" });
        var (unknown, unknownError) = await rig.CallAsync("render_tone_clip", new { key = "nope" });
        var (both, bothError) = await rig.CallAsync("render_tone_clip", new { key = "clean", proposal = "x", edit = new { volumeDb = -3.0 } });
        var (longer, longerError) = await rig.CallAsync("render_tone_clip", new { key = "clean", seconds = 60.0 });
        var (bad, badError) = await rig.CallAsync("render_tone_clip", new { key = "clean", edit = new { gear = new[] { new { slot = "Amp", gear = "NoSuchAmp" } } } });

        Assert.True(noneError && unknownError && bothError && longerError && badError);
        Assert.Contains("not available", none, StringComparison.Ordinal);
        Assert.Contains("get_tones", unknown, StringComparison.Ordinal);
        Assert.Contains("not both", both, StringComparison.Ordinal);
        Assert.Contains("seconds", longer, StringComparison.Ordinal);
        Assert.Contains("refused", bad, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tool_can_reach_only_the_offline_engine()
    {
        var parameters = typeof(McpToneClipTool).GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();

        Assert.Contains(typeof(IOfflineRigHost), parameters);
        Assert.DoesNotContain(parameters, t => t.Namespace?.StartsWith("DotCharter.Tone.Audio", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Measures_two_to_four_render_a_clip_of_those_bars_played_from_the_charts_notes()
    {
        await using var rig = await StartAsync(new SpyHost());

        var answer = await rig.ReadAsync("render_tone_clip", new { key = "crunch", arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 4 });

        Assert.Equal("chart", answer.GetProperty("source").GetString());
        Assert.Equal(6.0, answer.GetProperty("seconds").GetDouble(), 3);
        Assert.Contains("measures 2 to 4", answer.GetProperty("sourceNote").GetString(), StringComparison.Ordinal);
        Assert.All(answer.GetProperty("clips").EnumerateArray(), c => Assert.True(File.Exists(c.GetProperty("path").GetString())));
    }

    [Fact]
    public async Task A_bar_range_needs_its_arrangement_fits_the_chart_and_excludes_seconds()
    {
        await using var rig = await StartAsync(new SpyHost());

        var (noArrangement, e1) = await rig.CallAsync("render_tone_clip", new { key = "crunch", fromMeasure = 2, toMeasure = 4 });
        var (tooLong, e2) = await rig.CallAsync("render_tone_clip", new { key = "crunch", arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 8 });
        var (both, e3) = await rig.CallAsync("render_tone_clip", new { key = "crunch", arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 3, seconds = 2.0 });

        Assert.True(e1 && e2 && e3);
        Assert.Contains("arrangementName", noArrangement, StringComparison.Ordinal);
        Assert.Contains("fewer or more", tooLong, StringComparison.Ordinal);
        Assert.Contains("not both", both, StringComparison.Ordinal);
    }

    private async Task<McpTestRig> StartAsync(IOfflineRigHost host)
    {
        var f = new ChartProposalFixture();
        foreach (var key in new[] { "clean", "crunch" }) ToneProposalFixture.AddTone(f.Project, key);
        var rig = await McpTestRig.StartAsync(f, offlineRig: host);
        rig.Chart.ProjectPath = Path.Combine(_projectFolder, "song.dcproj");
        return rig;
    }

    private static string Describe(DcRigPreset rig) =>
        string.Join("|", rig.Modules.Select(m => m.ModuleTypeId + ":" + string.Join(",", m.Params.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"))));

    /// <summary>Records the rigs it is asked to render (not the drain's empty ones) and passes the input through.</summary>
    private sealed class SpyHost : IOfflineRigHost
    {
        private readonly Lock _gate = new();

        public List<DcRigPreset> Rigs { get; } = [];

        public bool IsAvailable => true;

        public string Describe() => "spy";

        public void Render(DcRigPreset rig, float[] left, float[] right, int sampleRate)
        {
            lock (_gate)
            {
                if (rig.Modules.Count > 0) Rigs.Add(rig);
            }
        }

        public void Dispose()
        {
        }
    }
}
