using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client (#1254): <c>get_tone_changes</c> lists each tone change with its index, position, time and
///     tone, and the tone-change steps of <c>propose_steps</c> (<c>setToneChangeTone</c>, <c>addToneChange</c>,
///     <c>moveToneChange</c>, <c>removeToneChange</c>) are held or refused, write nothing while they wait, and apply as one
///     undo step that the read tool then shows.
/// </summary>
public sealed class McpToneChangeStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Tone_change_steps_are_held_or_refused_and_get_tone_changes_shows_the_result()
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        foreach (var key in new[] { "clean", "crunch", "drive", "spare" }) ToneProposalFixture.AddTone(f.Project, key).Name = key;
        ToneSlotAssignment.FromSlots("clean", "clean", "crunch", "drive", "").ApplyTo(f.Arrangement);
        foreach (var (beat, tone) in new[] { (9, "crunch"), (17, "drive"), (25, "clean") })
            f.Arrangement.ToneChanges.Add(new ToneChange { Position = ChartProposalFixture.At(beat), ToneName = tone });
        await using var rig = await McpTestRig.StartAsync(f);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = f.Snapshot();

        var listed = await rig.ReadAsync("get_tone_changes", Lead);
        Assert.Equal(["3.2", "5.2", "7.2"], Rows(listed).Select(r => r.GetProperty("at").GetString()));
        Assert.Equal([4500.0, 8500.0, 12500.0], Rows(listed).Select(r => r.GetProperty("ms").GetDouble()));
        Assert.Equal(["crunch", "drive", "clean"], Rows(listed).Select(r => r.GetProperty("tone").GetString()));
        Assert.Equal([0, 1, 2], Rows(listed).Select(r => r.GetProperty("index").GetInt32()));

        var added = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "addToneChange", arrangement = Lead, at = "7.4", tone = "crunch" }));
        var moved = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "moveToneChange", arrangement = Lead, positions = new[] { "3.2" }, ms = 5500.0 }));
        var removed = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "removeToneChange", arrangement = Lead, changes = new[] { 1 } }));
        var outside = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "addToneChange", arrangement = Lead, ms = 99000.0, tone = "crunch" }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "removeToneChange", arrangement = Lead, changes = new[] { 1 }, tone = "crunch" }));
        var (both, bothError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "removeToneChange", arrangement = Lead, changes = new[] { 1 }, positions = new[] { "3.2" } }));

        foreach (var held in new[] { added, moved, removed }) Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.OutsideSong, outside.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only arrangement, changes, positions", mixed, StringComparison.Ordinal);
        Assert.True(bothError, both);
        Assert.Contains("not both", both, StringComparison.Ordinal);
        Assert.Equal(before, f.Snapshot());

        var retarget = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setToneChangeTone", arrangement = Lead, changes = new[] { 1 }, tone = "spare" }));
        Assert.True(retarget.GetProperty("status").GetString() == "held", retarget.ToString());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(retarget.GetProperty("id").GetString()!, f.Project, f.History));
        Assert.Single(f.History.GetUndoSteps());

        var after = await rig.ReadAsync("get_tone_changes", Lead);
        Assert.Equal(["crunch", "spare", "clean"], Rows(after).Select(r => r.GetProperty("tone").GetString()));
        Assert.All(Rows(after), r => Assert.True(r.GetProperty("declared").GetBoolean() && r.GetProperty("defined").GetBoolean()));
        Assert.Contains("spare", f.Arrangement.ToneNames);
        Assert.Equal("", f.Arrangement.ToneD);

        f.History.Undo();
        Assert.Equal(before, f.Snapshot());
        Assert.Equal(["crunch", "drive", "clean"], Rows(await rig.ReadAsync("get_tone_changes", Lead)).Select(r => r.GetProperty("tone").GetString()));
        Assert.DoesNotContain("spare", f.Arrangement.ToneNames);
    }

    private static List<JsonElement> Rows(JsonElement page) => [.. page.GetProperty("toneChanges").EnumerateArray()];

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
