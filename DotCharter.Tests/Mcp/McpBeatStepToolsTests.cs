using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1259 over a real MCP client: the beat and level steps of <c>propose_steps</c> name a beat by measure and beat as
///     <c>get_beats</c> lists them, and <c>get_beats</c> shows each beat's tempo and the anchor beats.
/// </summary>
public sealed class McpBeatStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Beat_steps_name_a_beat_by_measure_and_beat_and_a_beat_off_the_measure_is_refused()
    {
        var fixture = new ChartProposalFixture();
        fixture.Project.Beats[29].IsAnchor = true;
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        var beats = await rig.ReadAsync("get_beats", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 8, toMeasure = 8 });
        var tempo = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setBeat", measure = 8, beat = 3, bpm = 100.0 }));
        var squash = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "squashLevels", arrangement = Lead }));
        var (offBeat, offBeatError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "removeBeat", measure = 8, beat = 5 }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "moveBeat", measure = 8, beat = 2, toMs = 14600.0, count = 1 }));

        var measure = beats.GetProperty("measures")[0];
        Assert.Equal([2], measure.GetProperty("anchors").EnumerateArray().Select(a => a.GetInt32()));
        Assert.Equal(4, measure.GetProperty("beatBpm").GetArrayLength());
        Assert.True(tempo.GetProperty("status").GetString() == "held", tempo.ToString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, squash.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(offBeatError, offBeat);
        Assert.Contains("has beats 1 to 4", offBeat, StringComparison.Ordinal);
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only measure, beat, toMs", mixed, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
    }

    /// <summary>#1519: anchorMeasures and clearAnchors, with and without a measure range, change only the anchor flags.</summary>
    [Fact]
    public async Task Anchor_steps_take_an_optional_measure_range_and_change_only_the_anchor_flags()
    {
        var fixture = new ChartProposalFixture();
        fixture.Project.Beats[6].IsAnchor = true;
        await using var rig = await McpTestRig.StartAsync(fixture);
        var times = fixture.Project.Beats.Select(b => (b.Time, b.Bpm)).ToList();

        await ApplyAsync(rig, fixture, new { op = "anchorMeasures", fromMeasure = 2, toMeasure = 3 });
        Assert.Equal([4, 6, 8], Anchors(fixture));
        await ApplyAsync(rig, fixture, new { op = "anchorMeasures" });
        Assert.Equal([0, 4, 6, 8, 12, 16, 20, 24, 28, 32], Anchors(fixture));
        await ApplyAsync(rig, fixture, new { op = "clearAnchors", fromMeasure = 2, toMeasure = 2 });
        Assert.Equal([0, 8, 12, 16, 20, 24, 28, 32], Anchors(fixture));
        await ApplyAsync(rig, fixture, new { op = "clearAnchors" });
        Assert.Empty(Anchors(fixture));
        Assert.Equal(times, fixture.Project.Beats.Select(b => (b.Time, b.Bpm)));
        Assert.Equal(4, fixture.History.GetUndoSteps().Count());

        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var (extra, extraError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "clearAnchors", measure = 2 }));
        var offGrid = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "anchorMeasures", fromMeasure = 2, toMeasure = 99 }));
        Assert.True(extraError, extra);
        Assert.Contains("takes only fromMeasure, toMeasure", extra, StringComparison.Ordinal);
        Assert.Equal(ChartProposalRejectionCodes.StepFailed, offGrid.GetProperty("rejections")[0].GetProperty("code").GetString());
    }

    private static async Task ApplyAsync(McpTestRig rig, ChartProposalFixture fixture, object step)
    {
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var held = await rig.ReadAsync("propose_steps", Steps(revision, step));
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, fixture.Host.Apply(held.GetProperty("id").GetString()!, fixture.Project, fixture.History));
    }

    private static int[] Anchors(ChartProposalFixture fixture) =>
        [.. fixture.Project.Beats.Select((b, i) => (b, i)).Where(x => x.b.IsAnchor).Select(x => x.i)];

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
