using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tests.Services.Export.Preview;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>get_tone_export_preview</c> over a real MCP client: its shape for a clean tone, an unmapped pedal and a
///     clipped knob, one tone by key, a missing key refused, and nothing written.
/// </summary>
public sealed class McpToneExportPreviewToolTests
{
    [Fact]
    public async Task Lists_each_tone_with_its_game_gear_and_its_problems()
    {
        var f = new ChartProposalFixture();
        ToneProposalFixture.AddTone(f.Project, "clean");
        var amp = ToneProposalFixture.Amp;
        var knob = amp.Knobs![0];
        var high = Math.Max(knob.MinValue, knob.MaxValue);
        var bad = ToneExportPreviewTests.Default("crunch") with
        {
            Amp = new RsAmp(amp.Key, amp.Category, new Dictionary<string, float>(RsToneAuthoring.DefaultKnobValues(amp)) { [knob.Key] = high + 20 }),
            PrePedals = [new RsPedal(RsGearRole.PrePedal, 1, "Pedal_NotInTheGame", RsGearType.Pedal, null, new Dictionary<string, float>())]
        };
        f.Project.ToneDefinitions.Add(ToneExportPreviewTests.Definition(bad));
        var before = string.Join("|", f.Project.ToneDefinitions.Select(t => t.Json));
        await using var rig = await McpTestRig.StartAsync(f);

        var all = await rig.ReadAsync("get_tone_export_preview");
        var one = await rig.ReadAsync("get_tone_export_preview", new { key = "crunch" });
        var (missing, isError) = await rig.CallAsync("get_tone_export_preview", new { key = "nope" });

        Assert.Equal(2, all.GetProperty("count").GetInt32());
        Assert.Equal(2, all.GetProperty("problems").GetInt32());
        var clean = all.GetProperty("tones")[0];
        Assert.Equal("clean", clean.GetProperty("key").GetString());
        Assert.Equal(0, clean.GetProperty("problems").GetInt32());
        Assert.Equal(["prePedal2", "amp", "cabinet"], clean.GetProperty("gear").EnumerateArray().Select(g => g.GetProperty("slot").GetString()));
        Assert.All(clean.GetProperty("gear").EnumerateArray(), g =>
        {
            Assert.True(g.TryGetProperty("gameGear", out _));
            Assert.False(g.TryGetProperty("knobs", out _));
        });
        Assert.Equal(RsToneAuthoring.DefaultVolumeDb, clean.GetProperty("gameVolumeDb").GetSingle());

        var crunch = Assert.Single(one.GetProperty("tones").EnumerateArray());
        var pedal = crunch.GetProperty("gear")[0];
        Assert.Equal("prePedal1", pedal.GetProperty("slot").GetString());
        Assert.Equal("unknown-gear", pedal.GetProperty("unmapped").GetString());
        Assert.False(pedal.TryGetProperty("gameGear", out _));
        var clipped = Assert.Single(crunch.GetProperty("gear")[1].GetProperty("knobs").EnumerateArray());
        Assert.Equal(knob.Key, clipped.GetProperty("knob").GetString());
        Assert.Equal("clipped", clipped.GetProperty("change").GetString());
        Assert.Equal(high, clipped.GetProperty("gameValue").GetSingle());
        Assert.Equal(high + 20, clipped.GetProperty("value").GetSingle());
        Assert.True(isError);
        Assert.Contains("get_tones", missing, StringComparison.Ordinal);
        Assert.Equal(before, string.Join("|", f.Project.ToneDefinitions.Select(t => t.Json)));
    }
}
