using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1258 over a real MCP client: <c>setChordFrets</c>, <c>repeatPreviousChord</c>, <c>addChordTemplate</c> and
///     <c>editChordTemplate</c> are read from <c>propose_steps</c>, held or refused with the planner's reason and write
///     nothing while they wait; <c>get_chord_templates</c> and <c>get_sounds</c> show the chords and templates they act on.
/// </summary>
public sealed class McpChordContentToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Chord_content_steps_are_held_or_refused_and_write_nothing()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        // Room after the chord a repeat places at beat 20, so its hand shape leaves the gap the rules ask for (D15).
        fixture.Level.Notes.Remove(fixture.Level.Notes.Single(n => n.Position == ChartProposalFixture.At(21)));
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        // Beat 18 is measure 5 beat 3, a C5 chord; beat 20 is measure 6 beat 1, a single note.
        var frets = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setChordFrets", arrangement = Lead, at = "5.3", frets = new[] { -1, -1, 3, 5, 5, -1 } }));
        var repeat = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "repeatPreviousChord", arrangement = Lead, at = "6.1" }));
        var add = await rig.ReadAsync("propose_steps", Steps(revision,
            new { op = "addChordTemplate", arrangement = Lead, name = "Hand grip", frets = new[] { -1, -1, -1, 5, 7, -1 }, fingers = new[] { -1, -1, -1, 1, 3, -1 }, arpeggio = true }));
        var edit = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "editChordTemplate", arrangement = Lead, templateId = 0, name = "Ab5" }));
        var noChord = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "repeatPreviousChord", arrangement = Lead, at = "1.1" }));
        var unknown = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "editChordTemplate", arrangement = Lead, templateId = 99, name = "x" }));
        var (noAt, noAtError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "setChordFrets", arrangement = Lead, frets = new[] { -1, -1, 3, 5, 5, -1 } }));
        var (offGrid, offGridError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "repeatPreviousChord", arrangement = Lead, at = "99.1" }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "repeatPreviousChord", arrangement = Lead, at = "6.1", frets = new[] { 1 } }));

        Assert.True(frets.GetProperty("status").GetString() == "held", frets.ToString());
        Assert.Equal(1, frets.GetProperty("changes").GetInt32());
        Assert.True(add.GetProperty("status").GetString() == "held", add.ToString());
        Assert.True(edit.GetProperty("status").GetString() == "held", edit.ToString());
        Assert.Equal(ChartProposalRejectionCodes.Rules, repeat.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.StepFailed, noChord.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.StepFailed, unknown.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(noAtError, noAt);
        Assert.Contains("needs at", noAt, StringComparison.Ordinal);
        Assert.True(offGridError, offGrid);
        Assert.Contains("not a position", offGrid, StringComparison.Ordinal);
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only arrangement, level, at", mixed, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
    }

    [Fact]
    public async Task The_chord_templates_and_the_chords_in_a_range_can_be_read_before_a_step_is_proposed()
    {
        await using var rig = await McpTestRig.StartAsync();

        var templates = await rig.ReadAsync("get_chord_templates", new { arrangement = 0, arrangementName = "Lead" });
        var sounds = await rig.ReadAsync("get_sounds", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 3, toMeasure = 3 });

        var power = templates.GetProperty("templates").EnumerateArray().Single(t => t.GetProperty("id").GetInt32() == 0);
        Assert.Equal([-1, 3, 5, 5, -1, -1], power.GetProperty("frets").EnumerateArray().Select(f => f.GetInt32()));
        Assert.Equal("C5", power.GetProperty("name").GetString());
        Assert.Contains(sounds.GetProperty("sounds").EnumerateArray(), s => s.GetProperty("type").GetString() == "chord");
    }

    [Fact]
    public async Task Chord_template_steps_are_listed_with_their_fields_and_held_or_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        fixture.Arrangement.ChordTemplates.Add(new ChordTemplate
        {
            Id = 7, Unnamed = true, Frets = new(fixture.TemplateById(ChartProposalFixture.PowerC).Frets),
            Fingers = new(fixture.TemplateById(ChartProposalFixture.PowerC).Fingers)
        });
        fixture.ChordAt(10).TemplateId = 7;
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "at", "templateId", "templateFrets", "onlyFromTemplateId", "onlyFromTemplateFrets"],
            Fields("applyChordTemplate"));
        Assert.Contains(ChartProposalRejectionCodes.TemplateFrets, Refusals("applyChordTemplate"));
        Assert.Equal(["arrangement", "fromTemplateId", "fromTemplateFrets", "intoTemplateId", "intoTemplateFrets"], Fields("mergeChordTemplate"));
        Assert.Contains(ChartProposalRejectionCodes.TemplateArpeggio, Refusals("mergeChordTemplate"));
        Assert.Equal(["arrangement"], Fields("removeUnusedChordTemplates"));

        // Beat 10 is measure 3 beat 3.
        var range = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "applyChordTemplate", arrangement = Lead, fromMeasure = 3, toMeasure = 3, templateId = 0, onlyFromTemplateId = 7 }));
        var at = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "applyChordTemplate", arrangement = Lead, at = "3.3", templateId = 0 }));
        var mismatch = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "applyChordTemplate", arrangement = Lead, at = "3.3", templateId = 1 }));
        var merge = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "mergeChordTemplate", arrangement = Lead, fromTemplateId = 7, intoTemplateId = 0 }));
        var (both, bothError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "applyChordTemplate", arrangement = Lead, at = "3.3", fromMeasure = 3, toMeasure = 3, templateId = 0 }));

        Assert.True(range.GetProperty("status").GetString() == "held", range.ToString());
        Assert.Equal(1, range.GetProperty("changes").GetInt32());
        Assert.True(at.GetProperty("status").GetString() == "held", at.ToString());
        Assert.True(merge.GetProperty("status").GetString() == "held", merge.ToString());
        Assert.Equal(ChartProposalRejectionCodes.TemplateFrets, mismatch.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(bothError, both);
        Assert.Contains("not both", both, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
    }

    [Fact]
    public async Task Chord_shape_panel_steps_are_listed_with_their_fields_and_held_or_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];
        Assert.Equal(["arrangement", "templateId", "templateFrets"], Fields("deleteChordTemplate"));
        Assert.Contains(ChartProposalRejectionCodes.TemplateInUse, Refusals("deleteChordTemplate"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "at", "positions", "templateId", "templateFrets"], Fields("splitChordTemplate"));
        Assert.Contains(ChartProposalRejectionCodes.EveryUse, Refusals("splitChordTemplate"));
        Assert.Equal(["arrangement", "templateId", "templateFrets", "on"], Fields("setChordTemplatePinned"));
        Assert.Contains(ChartProposalRejectionCodes.GhostGrip, Refusals("setChordTemplatePinned"));
        Assert.Equal(["arrangement", "templateId", "templateFrets", "name"], Fields("applySuggestedChordName"));
        Assert.Contains(ChartProposalRejectionCodes.NotOffered, Refusals("applySuggestedChordName"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure", "at", "templateId", "templateFrets", "intoTemplateId", "intoTemplateFrets"],
            Fields("applyContainingShape"));
        Assert.Contains(ChartProposalRejectionCodes.NotOffered, Refusals("applyContainingShape"));

        // After MakeLeadClean OpenEm (template 2) is unused; C5 (0) plays at beats 16, 18, 24 and 26 (5.1, 5.3, 7.1, 7.3).
        var delete = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "deleteChordTemplate", arrangement = Lead, templateId = 2 }));
        var inUse = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "deleteChordTemplate", arrangement = Lead, templateId = 0 }));
        var split = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "splitChordTemplate", arrangement = Lead, positions = new[] { "5.1", "7.3" }, templateId = 0 }));
        var pin = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setChordTemplatePinned", arrangement = Lead, templateId = 0, on = true }));
        var name = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "applySuggestedChordName", arrangement = Lead, templateId = 0, name = "Not a name" }));
        var containing = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "applyContainingShape", arrangement = Lead, at = "5.1", templateId = 0, intoTemplateId = 1 }));
        var (both, bothError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "splitChordTemplate", arrangement = Lead, at = "5.1", positions = new[] { "5.3" }, templateId = 0 }));

        Assert.True(delete.GetProperty("status").GetString() == "held", delete.ToString());
        Assert.True(split.GetProperty("status").GetString() == "held", split.ToString());
        Assert.Equal(2, split.GetProperty("changes").GetInt32());
        Assert.True(pin.GetProperty("status").GetString() == "held", pin.ToString());
        Assert.Equal(ChartProposalRejectionCodes.TemplateInUse, inUse.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.NotOffered, name.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.NotOffered, containing.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(bothError, both);
        Assert.Contains("only one of them", both, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
