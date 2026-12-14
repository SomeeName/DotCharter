using System.Text.Json;
using DotCharter.Services.Ai.Generate;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The tone workflow gaps of #1366 over a real MCP client: a tone key with spaces (as old Guitar Pro imports made them)
///     can be renamed and then defined, one <c>replaceToneInArrangement</c> step swaps a tone the single edits cannot,
///     a fifth effect is refused before Apply, and <c>get_tones</c> / <c>get_tone</c> read another project's tones.
/// </summary>
public sealed class McpToneGapsToolsTests : IDisposable
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };
    private static readonly string[] CleanDescriptor = [RsToneAuthoring.CleanDescriptorUIName];

    private readonly string _tempDir = Directory.CreateTempSubdirectory("dotcharter-mcp-tones-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_tempDir);

    [Fact]
    public async Task A_spaced_key_the_chart_uses_is_renamed_and_then_defined()
    {
        var f = new ChartProposalFixture();
        ToneProposalFixture.AddTone(f.Project, "clean");
        f.Arrangement.ToneBase = f.Arrangement.StartingTone = "clean";
        f.Arrangement.ToneA = "Clean 1";
        f.Arrangement.ToneNames.Add("Clean 1");
        f.Arrangement.ToneChanges.Add(new ToneChange { Position = ChartProposalFixture.At(8), ToneName = "Clean 1" });
        await using var rig = await McpTestRig.StartAsync(f);

        var spaced = await rig.ReadAsync("propose_tone", NewTone("Clean 1"));
        Assert.Equal(RsToneFaultCodes.BadKey, Code(spaced));
        Assert.Contains("propose_tone_rename", spaced.GetProperty("rejections")[0].GetProperty("reason").GetString(), StringComparison.Ordinal);

        var rename = await rig.ReadAsync("propose_tone_rename", new { key = "Clean 1", revision = 0, newKey = "Clean_1" });
        Assert.True(Code(rename) == "held", rename.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(rename.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Equal(("Clean_1", "Clean_1"), (f.Arrangement.ToneA, Assert.Single(f.Arrangement.ToneChanges).ToneName));

        var define = await rig.ReadAsync("propose_tone", NewTone("Clean_1"));
        Assert.True(Code(define) == "held", define.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(define.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Contains(f.Project.ToneDefinitions, t => t.Key == "Clean_1");
        Assert.Empty((await rig.ReadAsync("get_tones")).GetProperty("undefinedKeys").EnumerateArray());
    }

    [Fact]
    public async Task Replace_tone_swaps_a_tone_used_in_tone_changes_in_one_proposal()
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        foreach (var key in new[] { "clean", "crunch", "drive", "lead", "spare" }) ToneProposalFixture.AddTone(f.Project, key).Name = key;
        ToneSlotAssignment.FromSlots("clean", "clean", "crunch", "drive", "lead").ApplyTo(f.Arrangement);
        foreach (var (beat, tone) in new[] { (9, "crunch"), (17, "drive"), (25, "lead") })
            f.Arrangement.ToneChanges.Add(new ToneChange { Position = ChartProposalFixture.At(beat), ToneName = tone });
        await using var rig = await McpTestRig.StartAsync(f);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = f.Snapshot();

        var replace = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "replaceToneInArrangement", arrangement = Lead, fromTone = "lead", tone = "spare" }));
        Assert.True(replace.GetProperty("status").GetString() == "held", replace.ToString());
        Assert.Equal(before, f.Snapshot());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(replace.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());
        // The tone list stays at four: "lead" leaves it as "spare" comes in, which setToneChangeTone alone does not do.
        Assert.Equal(["clean", "crunch", "drive", "spare"], f.Arrangement.ToneNames);
        Assert.Equal(("clean", "spare"), (f.Arrangement.ToneBase, f.Arrangement.ToneD));
        Assert.Equal(["crunch", "drive", "spare"], f.Arrangement.ToneChanges.OrderBy(c => c.Position).Select(c => c.ToneName));

        // A change that would switch to the tone already playing goes, so no two equal changes follow each other (D25).
        revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var merge = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "replaceToneInArrangement", arrangement = Lead, fromTone = "drive", tone = "crunch" }));
        Assert.True(merge.GetProperty("status").GetString() == "held", merge.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(merge.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Equal(["crunch", "spare"], f.Arrangement.ToneChanges.OrderBy(c => c.Position).Select(c => c.ToneName));
        Assert.DoesNotContain("drive", f.Arrangement.ToneNames);
        Assert.Equal(("crunch", ""), (f.Arrangement.ToneB, f.Arrangement.ToneC));

        revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var unused = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "replaceToneInArrangement", arrangement = Lead, fromTone = "drive", tone = "crunch" }));
        Assert.Equal(ChartProposalRejectionCodes.UnknownTone, Code(unused));

        revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var rebase = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "replaceToneInArrangement", arrangement = Lead, fromTone = "clean", tone = "spare" }));
        Assert.True(rebase.GetProperty("status").GetString() == "held", rebase.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(rebase.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Equal(("spare", "spare"), (f.Arrangement.ToneBase, f.Arrangement.StartingTone));

        f.History.Undo();
        f.History.Undo();
        f.History.Undo();
        Assert.Equal(before, f.Snapshot());
    }

    [Fact]
    public async Task A_fifth_effect_is_refused_before_apply_in_a_new_tone_and_an_edit()
    {
        var f = new ChartProposalFixture();
        var crunch = ToneProposalFixture.AddTone(f.Project, "crunch");
        await using var rig = await McpTestRig.StartAsync(f);
        var pedal = ToneProposalFixture.Pedal.Key;

        var five = await rig.ReadAsync("propose_tone", NewTone("lead",
            [.. new[] { "PrePedal1", "PrePedal2", "PrePedal3", "PrePedal4", "PostPedal1" }.Select(s => (object)new { slot = s, gear = pedal })]));
        var four = await rig.ReadAsync("propose_tone", NewTone("lead",
            [.. new[] { "PrePedal1", "PrePedal2", "PrePedal3", "PrePedal4" }.Select(s => (object)new { slot = s, gear = pedal })]));
        var edit = await rig.ReadAsync("propose_tone_edit", new
        {
            key = "crunch",
            revision = ToneRevisions.Of(crunch),
            gear = new[] { "PrePedal1", "PrePedal3", "PrePedal4", "PostPedal1" }.Select(s => new { slot = s, gear = pedal }).ToArray()
        });

        Assert.Equal(ChartProposalRejectionCodes.TooManyEffects, Code(five));
        Assert.Equal("held", Code(four));
        Assert.Equal(ChartProposalRejectionCodes.TooManyEffects, Code(edit));
    }

    [Fact]
    public async Task A_dry_run_of_a_five_effect_tone_lists_the_refusal_and_holds_nothing()
    {
        var f = new ChartProposalFixture();
        await using var rig = await McpTestRig.StartAsync(f);
        var pedal = ToneProposalFixture.Pedal.Key;
        var body = JsonSerializer.SerializeToNode(NewTone("lead",
            [.. new[] { "PrePedal1", "PrePedal2", "PrePedal3", "PrePedal4", "PostPedal1" }.Select(s => (object)new { slot = s, gear = pedal })]))!.AsObject();
        body["dryRun"] = true;

        var dry = await rig.ReadAsync("propose_tone", body);
        var listed = await rig.ReadAsync("list_proposals");

        Assert.Equal("rejected", dry.GetProperty("status").GetString());
        Assert.True(dry.GetProperty("dryRun").GetBoolean());
        Assert.Contains(dry.GetProperty("rejections").EnumerateArray(),
            r => r.GetProperty("code").GetString() == ChartProposalRejectionCodes.TooManyEffects);
        Assert.False(dry.TryGetProperty("id", out _), dry.ToString());
        Assert.Equal(0, listed.GetProperty("proposals").GetArrayLength());
        Assert.Empty(rig.Fixture.Host.List());
    }
    [Fact]
    public async Task Get_tones_and_get_tone_read_another_projects_tones_without_opening_it()
    {
        var other = new ChartProposalFixture();
        ToneProposalFixture.AddTone(other.Project, "borrowed").Name = "Borrowed";
        var path = Path.Combine(_tempDir, "other" + ProjectFiles.Extension);
        new RscpChartSerializer().Save(path, other.Project);
        var f = new ChartProposalFixture();
        ToneProposalFixture.AddTone(f.Project, "mine");
        await using var rig = await McpTestRig.StartAsync(f);

        var tones = await rig.ReadAsync("get_tones", new { project = path });
        var tone = await rig.ReadAsync("get_tone", new { key = "borrowed", project = path });
        var (missing, missingError) = await rig.CallAsync("get_tones", new { project = Path.Combine(_tempDir, "none.dcproj") });

        Assert.Equal(["borrowed"], tones.GetProperty("tones").EnumerateArray().Select(t => t.GetProperty("key").GetString()));
        Assert.Equal(path, tones.GetProperty("project").GetString());
        Assert.Equal("Borrowed", tone.GetProperty("name").GetString());
        Assert.Contains(tone.GetProperty("gear").EnumerateArray(), g => g.GetProperty("slot").GetString() == "PrePedal2");
        Assert.True(missingError, missing);
        Assert.Equal(["mine"], f.Project.ToneDefinitions.Select(t => t.Key));
    }

    private static object NewTone(string key, object[]? more = null) => new
    {
        key,
        name = "Tone",
        volumeDb = -10,
        descriptors = CleanDescriptor,
        gear = new object[]
        {
            new { slot = "Amp", gear = ToneProposalFixture.Amp.Key },
            new { slot = "Cabinet", gear = RsToneJsonParser.DefaultCabinetKey }
        }.Concat(more ?? []).ToArray()
    };

    private static string? Code(JsonElement verdict) =>
        verdict.GetProperty("status").GetString() == "rejected" ? verdict.GetProperty("rejections")[0].GetProperty("code").GetString() : "held";

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
