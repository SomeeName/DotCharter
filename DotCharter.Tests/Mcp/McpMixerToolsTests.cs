using DotCharter.Mcp;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Audio.Equalizer;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client (#1294): the Mixer tab. The play style is project state: list_operations shows the
///     <c>setSynthPlayStyle</c> step with its refusals, and propose_steps holds it until the charter applies one undo step.
///     The instrument, routing, EQ and stems are app and session state: the set_ tools hand them to the mixer at once, say
///     so, and are refused with the mixer's reason, an empty call or no mixer.
/// </summary>
public sealed class McpMixerToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task The_play_style_step_is_listed_held_and_applied_as_one_undo_step()
    {
        var f = new ChartProposalFixture();
        await using var rig = await McpTestRig.StartAsync(f);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var listed = (await rig.ReadListAsync("list_operations", "operations"))
            .Single(o => o.GetProperty("op").GetString() == "setSynthPlayStyle");
        Assert.Equal(SetSynthPlayStyleStep.Name, listed.GetProperty("step").GetString());
        Assert.Contains("chordGap", listed.GetProperty("fields").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains(ChartProposalRejectionCodes.NoChange, listed.GetProperty("refusals").EnumerateArray().Select(r => r.GetString()));

        var held = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setSynthPlayStyle", arrangement = Lead, handShapesRing = false, chordGap = 8 }));
        var bad = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setSynthPlayStyle", arrangement = Lead, chordGap = 3 }));
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.Malformed, bad.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(f.Project.SynthPlayStyle.Guitar.HandShapesRing);

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());
        var style = (await rig.ReadAsync("get_mixer")).GetProperty("playStyle").GetProperty("guitar");
        Assert.False(style.GetProperty("handShapesRing").GetBoolean());
        Assert.Equal(8, style.GetProperty("chordGap").GetInt32());

        f.History.Undo();
        Assert.True(f.Project.SynthPlayStyle.Guitar.HandShapesRing);
        Assert.Equal(ChartSynthPlayRules.DefaultGapDivisor, f.Project.SynthPlayStyle.Guitar.ChordGapDivisor);
    }

    [Fact]
    public async Task The_set_tools_apply_at_once_through_the_mixer_and_say_so()
    {
        var mixer = new RecordingMixer();
        await using var rig = await McpTestRig.StartAsync(mixer: mixer);

        var done = await rig.ReadAsync("set_synth_instrument", new { family = "bass", model = "jazzBass", pickup = "bridge" });
        await rig.ReadAsync("set_sound_routing", new { source = "ownRig", seatRoute = "guitarAndBass" });
        await rig.ReadAsync("set_eq", new { enabled = false, band = 2, gainDb = -3.5, type = "bell" });
        await rig.ReadAsync("set_stem", new { stem = "drums", levelDb = -6.0, muted = true });

        Assert.Equal("applied", done.GetProperty("status").GetString());
        Assert.Contains("not a chart edit", done.GetProperty("note").GetString(), StringComparison.Ordinal);
        Assert.Equal("drums", done.GetProperty("mixer").GetProperty("stems")[0].GetProperty("name").GetString());
        Assert.Equal(
        [
            "instrument bass JazzBass Bridge ", "routing OwnRig GuitarAndBass",
            "eq " + new McpEqChange(Enabled: false, Band: 2, Type: EqBandType.Bell, GainDb: -3.5), "stem drums -6 True "
        ], mixer.Calls);
    }

    [Fact]
    public async Task The_set_tools_are_refused_with_the_mixers_reason_an_empty_call_or_no_mixer()
    {
        var mixer = new RecordingMixer { Refusal = "no VST instrument is loaded" };
        await using var rig = await McpTestRig.StartAsync(mixer: mixer);
        var (refused, refusedError) = await rig.CallAsync("set_sound_routing", new { source = "myInstrument" });
        var (empty, emptyError) = await rig.CallAsync("set_stem", new { stem = "drums" });
        Assert.True(refusedError, refused);
        Assert.Contains("no VST instrument", refused, StringComparison.Ordinal);
        Assert.True(emptyError, empty);
        Assert.Contains("changes nothing", empty, StringComparison.Ordinal);
        Assert.Single(mixer.Calls);

        await using var bare = await McpTestRig.StartAsync();
        var (none, noneError) = await bare.CallAsync("set_eq", new { enabled = true });
        Assert.True(noneError, none);
        Assert.Contains("no mixer", none, StringComparison.Ordinal);
        Assert.False((await bare.ReadAsync("get_mixer")).TryGetProperty("mixer", out _));
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };

    private sealed class RecordingMixer : IMcpMixer
    {
        public List<string> Calls { get; } = [];
        public string? Refusal { get; init; }

        public McpMixerState Read() => new(null, null, null,
            new McpRoutingState(ChartSoundSource.SongTones, ChartSoundSeatRoute.GuitarOnly, false, false, false, "", ""),
            new McpEqState(true, true, null, EqRoute.Song, 0, [], []), [new McpStemState("drums", 0, false, false)]);

        public string? SetInstrument(bool bass, ChartSynthModel? model, ChartSynthPickup? pickup, bool? coilSplit) =>
            Record($"instrument {(bass ? "bass" : "guitar")} {model} {pickup} {coilSplit}");

        public string? SetSoundRouting(ChartSoundSource? source, ChartSoundSeatRoute? seatRoute) => Record($"routing {source} {seatRoute}");

        public string? SetEq(McpEqChange change) => Record($"eq {change}");

        public string? SetStem(string stem, double? levelDb, bool? muted, bool? solo) => Record($"stem {stem} {levelDb} {muted} {solo}");

        private string? Record(string call)
        {
            Calls.Add(call);
            return Refusal;
        }
    }
}
