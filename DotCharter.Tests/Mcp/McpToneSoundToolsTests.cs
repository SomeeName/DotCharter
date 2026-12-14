using System.Text.Json;
using System.Text.Json.Nodes;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Ai.Match;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Audio.Dsp.Spectrum;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>get_tone_summary</c> (#1603) and <c>get_tone_levels</c> (#1598) over a real MCP client: the answers' shapes,
///     two tones 6 dB apart levelled through the <c>propose_tone_edit</c> arguments each row carries, the renders going
///     through the offline host only, and the refusals.
/// </summary>
public sealed class McpToneSoundToolsTests
{
    [Fact]
    public async Task The_summary_names_its_curve_gain_drive_modulation_and_echo()
    {
        await using var rig = await StartAsync(new KnownHost());

        var answer = await rig.ReadAsync("get_tone_summary", new { key = "clean" });

        Assert.Equal("clean", answer.GetProperty("key").GetString());
        var curve = answer.GetProperty("eqCurve").EnumerateArray().ToList();
        Assert.True(curve.Count > 20);
        Assert.All(curve, p => Assert.Equal(["hz", "db"], p.EnumerateObject().Select(o => o.Name)));
        Assert.Equal(JsonValueKind.Number, answer.GetProperty("gainDb").ValueKind);
        Assert.Equal(JsonValueKind.Number, answer.GetProperty("harmonicsPercent").ValueKind);
        foreach (var list in new[] { "drive", "modulation", "echo" }) Assert.Equal(JsonValueKind.Array, answer.GetProperty(list).ValueKind);
        Assert.Contains("Measured offline", answer.GetProperty("note").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_tones_6_dB_apart_report_the_gap_and_the_edits_that_level_them()
    {
        await using var rig = await StartAsync(new KnownHost(), ("lead", -18f));

        var answer = await rig.ReadAsync("get_tone_levels");

        Assert.Equal(6, answer.GetProperty("spreadDb").GetDouble(), 1);
        Assert.True(answer.GetProperty("spreadAfterDb").GetDouble() <= 1);
        var rows = answer.GetProperty("tones").EnumerateArray().ToDictionary(r => r.GetProperty("key").GetString()!);
        Assert.Equal(["clean", "crunch", "lead"], rows.Keys.Order());
        var lead = rows["lead"];
        Assert.Equal(-18, lead.GetProperty("volumeDb").GetDouble(), 1);
        foreach (var name in new[] { "lufs", "peakDbfs", "truePeakDbtp", "levelLufs", "changeDb", "suggestedVolumeDb", "levelAfterLufs" })
            Assert.Equal(JsonValueKind.Number, lead.GetProperty(name).ValueKind);
        Assert.Equal(-6, lead.GetProperty("changeDb").GetDouble(), 1);
        Assert.False(rows["clean"].TryGetProperty("proposeToneEdit", out _), "a tone already level needs no edit");

        // The row's own arguments, sent as they are, make a held tone edit with that Volume.
        var edit = lead.GetProperty("proposeToneEdit");
        await rig.ReadAsync("propose_tone_edit", JsonSerializer.Deserialize<Dictionary<string, object>>(edit.GetRawText()));
        var held = Assert.Single(rig.Fixture.Host.List(), p => p.Status == ChartProposalStatus.Held);
        Assert.Equal((float)lead.GetProperty("suggestedVolumeDb").GetDouble(), held.Tone!.Request.VolumeDb);
    }

    [Fact]
    public async Task The_levels_take_some_tones_and_the_refusals_name_what_is_wrong()
    {
        await using var rig = await StartAsync(new KnownHost());
        await using var bare = await McpTestRig.StartAsync();

        var some = await rig.ReadAsync("get_tone_levels", new { keys = new[] { "crunch" } });
        var (none, noneError) = await bare.CallAsync("get_tone_summary", new { key = "clean" });
        var (unknown, unknownError) = await rig.CallAsync("get_tone_levels", new { keys = new[] { "nope" } });

        Assert.Equal("crunch", Assert.Single(some.GetProperty("tones").EnumerateArray()).GetProperty("key").GetString());
        Assert.True(noneError && unknownError);
        Assert.Contains("not available", none, StringComparison.Ordinal);
        Assert.Contains("get_tones", unknown, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tools_can_reach_only_the_offline_engine()
    {
        var parameters = typeof(McpToneSoundTools).GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();

        Assert.Contains(typeof(IOfflineRigHost), parameters);
        Assert.DoesNotContain(parameters, t => t.Namespace?.StartsWith("DotCharter.Tone.Audio", StringComparison.Ordinal) == true);
    }

    private static async Task<McpTestRig> StartAsync(IOfflineRigHost host, params (string Key, float VolumeDb)[] extra)
    {
        var f = new ChartProposalFixture();
        foreach (var key in new[] { "clean", "crunch" }) ToneProposalFixture.AddTone(f.Project, key);
        foreach (var (key, volume) in extra)
        {
            var tone = ToneProposalFixture.AddTone(f.Project, key);
            var body = JsonNode.Parse(tone.Json)!.AsObject();
            body["Volume"] = volume.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            tone.Json = body.ToJsonString();
        }

        return await McpTestRig.StartAsync(f, offlineRig: host);
    }

    /// <summary>The summarizer tests' closed-form units behind the offline host's seam.</summary>
    private sealed class KnownHost : IOfflineRigHost
    {
        private readonly ToneSoundSummarizerTests.KnownChainRenderer _units = new();

        public bool IsAvailable => true;

        public string Describe() => "known units";

        public void Render(DcRigPreset rig, float[] left, float[] right, int sampleRate) => _units.TryRender(rig, left, right, sampleRate);

        public void Dispose()
        {
        }
    }
}
