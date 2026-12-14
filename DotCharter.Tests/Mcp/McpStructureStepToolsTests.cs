using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1362 over a real MCP client: the structure, anchor and tone-list steps are listed by <c>list_operations</c> with
///     their fields and refusals, and read from <c>propose_steps</c>: one proposal with a phrase, its section and two
///     anchor edits is held, a bad anchor is refused with the planner's code, and a field the step does not take is a
///     tool error. Nothing is written while they wait.
/// </summary>
public sealed class McpStructureStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Structure_anchor_and_tone_steps_are_listed_and_held_or_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        CopyEditsStepProposalTests.LetTheVerseNeedAWiderHand(fixture);
        fixture.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(22), 3, 4));
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];
        foreach (var op in new[] { "removePhrase", "addSection", "removeSection" }) Assert.Equal(["arrangement", "at", "name"], Fields(op));
        Assert.Equal(["arrangement", "at", "name", "splitHandShapesAtMarkers"], Fields("addPhrase"));
        Assert.Equal(["arrangement", "level", "at", "fret", "width"], Fields("setAnchor"));
        Assert.Equal(["arrangement", "level", "at", "moveTo"], Fields("moveAnchor"));
        Assert.Equal(["arrangement", "level", "at"], Fields("removeAnchor"));
        Assert.Equal(["arrangement", "level", "at", "width"], Fields("setAnchorWidth"));
        Assert.Equal(["arrangement", "tones", "default"], Fields("setArrangementTones"));
        Assert.Contains(ChartProposalRejectionCodes.AnchorBelowCapo, Refusals("setAnchor"));
        Assert.Contains(ChartProposalRejectionCodes.UnknownMarker, Refusals("removePhrase"));

        // Beat 24 is measure 7 beat 1, beat 22 measure 6 beat 3, beat 21 measure 6 beat 2.
        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[]
            {
                new { op = "addPhrase", arrangement = Lead, at = "7.1", name = "solo" },
                new { op = "addSection", arrangement = Lead, at = "7.1", name = "solo" },
                new { op = "setAnchorWidth", arrangement = Lead, at = "5.1", width = 5 },
                new { op = "moveAnchor", arrangement = Lead, at = "6.3", moveTo = "6.2" }
            }
        });
        var refused = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setAnchor", arrangement = Lead, at = "6.2", fret = 0 }));
        var (extra, extraError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "removeAnchor", arrangement = Lead, at = "6.3", fret = 3 }));

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.AnchorBelowCapo, refused.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(extraError, extra);
        Assert.Equal(before, fixture.Snapshot());
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
