using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1369 over a real MCP client: the <c>unlinkAll</c> step, a chord template named by <c>templateFrets</c>, the
///     <c>copyStructure</c> options and <c>splitHandShapesAtMarkers</c> on <c>addPhrase</c> and on
///     <c>propose_structure</c> are listed, read and held or refused.
/// </summary>
public sealed class McpStepOptionToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task The_new_fields_are_listed_by_list_operations()
    {
        await using var rig = await McpTestRig.StartAsync(new ChartProposalFixture());

        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];

        Assert.Equal(["arrangements"], Fields("unlinkAll"));
        Assert.Equal(["from", "to", "emptyPhrasesNoguitar", "restateAnchors", "fitToTarget"], Fields("copyStructure"));
        Assert.Equal(["arrangement", "at", "name", "splitHandShapesAtMarkers"], Fields("addPhrase"));
        Assert.Contains("templateFrets", Fields("editChordTemplate"));
    }

    [Fact]
    public async Task UnlinkAll_is_refused_with_no_links_and_a_template_named_by_frets_is_held()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var unlink = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "unlinkAll" }));
        var pin = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setChordTemplatePinned", arrangement = Lead, templateFrets = "x-3-5-5-x-x", on = true }));
        var (both, bothError) = await rig.CallAsync("propose_steps",
            Steps(revision, new { op = "setChordTemplatePinned", arrangement = Lead, templateId = 0, templateFrets = "x-3-5-5-x-x", on = true }));
        var (neither, neitherError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "setChordTemplatePinned", arrangement = Lead, on = true }));

        Assert.Equal(ChartProposalRejectionCodes.StepFailed, unlink.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(pin.GetProperty("status").GetString() == "held", pin.ToString());
        Assert.True(bothError, both);
        Assert.Contains("not both", both, StringComparison.Ordinal);
        Assert.True(neitherError, neither);
        Assert.Contains("templateFrets", neither, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SplitHandShapesAtMarkers_lets_a_phrase_start_inside_a_hand_shape_on_both_tools()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var arrangementRevision = fixture.Arrangement.GetRevision();

        // The fixture's C5 hand shape runs from beat 8 to 13; beat 10 is measure 3, beat 3.
        var plain = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "addPhrase", arrangement = Lead, at = "3.3", name = "riff" }));
        var split = await rig.ReadAsync("propose_steps",
            Steps(revision, new { op = "addPhrase", arrangement = Lead, at = "3.3", name = "riff", splitHandShapesAtMarkers = true }));
        var structure = await rig.ReadAsync("propose_structure", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            revision = arrangementRevision,
            splitHandShapesAtMarkers = true,
            changes = new[] { new { op = "add", kind = "phrase", to = "3.3", name = "riff" } }
        });

        Assert.Equal("rejected", plain.GetProperty("status").GetString());
        Assert.True(split.GetProperty("status").GetString() == "held", split.ToString());
        Assert.True(structure.GetProperty("status").GetString() == "held", structure.ToString());
    }

    [Fact]
    public async Task FitToTarget_on_copyStructure_is_held_and_lists_every_change_in_notes()
    {
        var fixture = new ChartProposalFixture();
        CopyStructureFitTests.AddBass(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var to = new { arrangement = 1, arrangementName = "Bass" };

        var plain = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "copyStructure", from = Lead, to }));
        var fitted = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "copyStructure", from = Lead, to, fitToTarget = true }));

        Assert.Equal("rejected", plain.GetProperty("status").GetString());
        Assert.True(fitted.GetProperty("status").GetString() == "held", fitted.ToString());
        var notes = fitted.GetProperty("notes").EnumerateArray().Select(n => n.GetString()!).ToList();
        Assert.Equal(3, notes.Count);
        Assert.Contains(notes, n => n.Contains("moved \"chorus\"", StringComparison.Ordinal));
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
