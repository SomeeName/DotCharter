using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1287 over a real MCP client: <c>shiftNotes</c>, <c>noteTechnique</c>, <c>nudgeNotes</c>, <c>pasteRange</c>,
///     <c>applyHandShapeTemplate</c>, <c>acceptSuggestedHandShapes</c> and <c>nameChords</c> are listed by
///     <c>list_operations</c> with their fields and refusals, read from <c>propose_steps</c> (enums by their camelCase
///     names), held or refused with the planner's reason, and write nothing while they wait; a thumb is a finger
///     <c>propose_fingering</c> takes.
/// </summary>
public sealed class McpNoteRangeStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Note_range_steps_are_listed_and_held_or_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();
        var notesBefore = string.Join(";", fixture.Level.Notes.Select(n => $"{n.Position}:{n.StringIndex}:{n.Fret}"));

        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        JsonElement Row(string op) => rows.Single(r => r.GetProperty("op").GetString() == op);
        string[] Fields(string op) => [.. Row(op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. Row(op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "shift"], Fields("shiftNotes"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "technique"], Fields("noteTechnique"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "ms"], Fields("nudgeNotes"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "at", "mode"], Fields("pasteRange"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure"], Fields("applyHandShapeTemplate"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure"], Fields("acceptSuggestedHandShapes"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "at", "name"], Fields("nameChords"));
        Assert.Contains(ChartProposalRejectionCodes.Overlap, Refusals("nudgeNotes"));
        Assert.Contains(ChartProposalRejectionCodes.BeforeZero, Refusals("nudgeNotes"));
        Assert.Contains(ChartProposalRejectionCodes.NameInvalid, Refusals("nameChords"));
        Assert.Contains(ChartProposalRejectionCodes.NoChange, Refusals("applyHandShapeTemplate"));

        async Task<JsonElement> Step(object step) => await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = new[] { step } });
        var shift = await Step(new { op = "shiftNotes", arrangement = Lead, fromMeasure = 1, toMeasure = 1, shift = "fretDown" });
        var picking = await Step(new { op = "noteTechnique", arrangement = Lead, fromMeasure = 1, toMeasure = 1, technique = "picking" });
        var start = await Step(new { op = "nudgeNotes", arrangement = Lead, fromMeasure = 1, toMeasure = 1, ms = -10 });
        var paste = await Step(new { op = "pasteRange", arrangement = Lead, fromMeasure = 1, toMeasure = 1, at = "8.1", mode = "preserve" });
        var template = await Step(new { op = "applyHandShapeTemplate", arrangement = Lead, fromMeasure = 1, toMeasure = 1 });
        var name = await Step(new { op = "nameChords", arrangement = Lead, at = "5.3", name = "C5 (x)" });
        var (half, halfError) = await rig.CallAsync("propose_steps",
            new { projectRevision = revision, steps = new[] { new { op = "nudgeNotes", arrangement = Lead, fromMeasure = 1, toMeasure = 1, ms = 1.5 } } });
        var thumb = await rig.ReadAsync("propose_fingering", new Dictionary<string, object?>
        {
            ["arrangement"] = 0, ["arrangementName"] = "Lead", ["revision"] = fixture.Arrangement.GetRevision(),
            ["chords"] = new[] { new { at = "3.1", frets = new[] { -1, 3, 5, 5, -1, -1 }, fingers = new[] { -1, 0, 3, 3, -1, -1 } } }
        });

        Assert.True(shift.GetProperty("status").GetString() == "held", shift.ToString());
        Assert.True(picking.GetProperty("status").GetString() == "held", picking.ToString());
        Assert.Equal(ChartProposalRejectionCodes.BeforeZero, start.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(paste.GetProperty("status").GetString() == "held", paste.ToString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, template.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(name.GetProperty("status").GetString() == "held", name.ToString());
        Assert.True(halfError, half);
        Assert.Contains("whole number", half, StringComparison.Ordinal);
        Assert.True(thumb.GetProperty("status").GetString() == "held", thumb.ToString());
        Assert.Equal(before, fixture.Snapshot());
        Assert.Equal(notesBefore, string.Join(";", fixture.Level.Notes.Select(n => $"{n.Position}:{n.StringIndex}:{n.Fret}")));
    }
}
