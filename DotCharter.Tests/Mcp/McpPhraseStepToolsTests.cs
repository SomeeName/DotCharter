using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1289 over a real MCP client: <c>propagatePhrase</c>, <c>stampSection</c>, <c>renameSection</c> and
///     <c>deleteSection</c> are listed by <c>list_operations</c> with their fields and refusals, and read from
///     <c>propose_steps</c>, held or refused with the planner's reason, writing nothing while they wait.
/// </summary>
public sealed class McpPhraseStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Phrase_and_section_steps_are_listed_and_held_or_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        CopyEditsStepProposalTests.LiftTheOpeningHand(fixture);
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(8), Phrase = "riff" });
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(20), Phrase = "intro" });
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(4), Section = "chorus" });
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];
        Assert.Equal(["arrangement", "level", "at"], Fields("propagatePhrase"));
        Assert.Contains(ChartProposalRejectionCodes.UnknownMarker, Refusals("propagatePhrase"));
        Assert.Equal(["arrangement", "at", "section", "phrase"], Fields("stampSection"));
        Assert.Contains(ChartProposalRejectionCodes.SectionName, Refusals("stampSection"));
        Assert.Equal(["section", "name"], Fields("renameSection"));
        Assert.Equal(["section"], Fields("deleteSection"));

        // Beat 0 is measure 1 beat 1, beat 16 (the "verse" phrase) measure 5 beat 1.
        var propagate = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "propagatePhrase", arrangement = Lead, at = "1.1" }));
        var stamp = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "stampSection", arrangement = Lead, at = "5.1", section = "verse", phrase = "verse" }));
        var rename = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "renameSection", section = "chorus", name = "bridge" }));
        var delete = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "deleteSection", section = "outro" }));
        var (extra, extraError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "deleteSection", section = "chorus", name = "x" }));

        Assert.True(propagate.GetProperty("status").GetString() == "held", propagate.ToString());
        Assert.True(stamp.GetProperty("status").GetString() == "held", stamp.ToString());
        Assert.True(rename.GetProperty("status").GetString() == "held", rename.ToString());
        Assert.Equal(ChartProposalRejectionCodes.UnknownMarker, delete.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(extraError, extra);
        Assert.Equal(before, fixture.Snapshot());
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
