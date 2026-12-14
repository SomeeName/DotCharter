using System.Text.Json;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Selection;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over MCP: <c>get_selection</c> names what the charter selected and what the Inspector shows;
///     <c>get_changes</c> lists what the charter changed after a kept revision (a fixed fingering is one template row, a
///     moved anchor its old and new place, a note moved to another string at the same pitch one row);
///     <c>list_proposals</c> carries the charter's reason for a reject or a revert and
///     the revision an apply left.
/// </summary>
public sealed class McpReviewContextToolsTests
{
    [Fact]
    public async Task Get_selection_lists_the_selection_and_the_chord_the_inspector_shows()
    {
        await using var rig = await McpTestRig.StartAsync();
        var f = rig.Fixture;
        var selection = new SelectionService();
        rig.Chart.ShownArrangement = f.Arrangement;
        rig.Chart.Selection = selection;

        var empty = await rig.ReadAsync("get_selection");
        selection.SelectedChords.Add(f.ChordAt(8));
        selection.SelectedChord = f.ChordAt(8);
        selection.SelectedNotes.Add(f.Level.Notes[0]);
        var picked = await rig.ReadAsync("get_selection");

        Assert.True(empty.GetProperty("empty").GetBoolean());
        Assert.Equal("Lead", picked.GetProperty("arrangementName").GetString());
        Assert.Equal(0, picked.GetProperty("level").GetInt32());
        Assert.Equal("1.1", picked.GetProperty("from").GetProperty("at").GetString());
        Assert.Equal(1, picked.GetProperty("chords").GetProperty("count").GetInt32());
        Assert.Equal(1, picked.GetProperty("notes").GetProperty("count").GetInt32());
        var inspected = picked.GetProperty("inspected");
        Assert.Equal("chord", inspected.GetProperty("type").GetString());
        Assert.Equal("3.1", inspected.GetProperty("at").GetProperty("at").GetString());
        Assert.Equal("C5", inspected.GetProperty("name").GetString());
        Assert.Equal([-1, 1, 3, 4, -1, -1], Ints(inspected.GetProperty("fingers")));
        Assert.Equal("3.1", inspected.GetProperty("handShape").GetProperty("from").GetString());
    }

    [Fact]
    public async Task Get_changes_shows_a_fixed_fingering_and_a_moved_anchor_after_a_revision()
    {
        await using var rig = await McpTestRig.StartAsync();
        var f = rig.Fixture;
        var since = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        // The charter fixes the C5 grip's fingers and moves the anchor at 3.1 to 3.2.
        var fixedGrip = f.TemplateById(ChartProposalFixture.PowerC).Clone();
        fixedGrip.Fingers = new() { [1] = 1, [2] = 2, [3] = 3 };
        f.Arrangement.ChordTemplates[ChartProposalFixture.PowerC] = fixedGrip;
        f.Level.Anchors.Single(a => a.Position == ChartProposalFixture.At(8)).Position = ChartProposalFixture.At(9);
        f.Project.MarkEdited();
        var changes = await rig.ReadAsync("get_changes", new { sinceRevision = since });

        var rows = changes.GetProperty("changes").EnumerateArray().ToList();
        var grip = Assert.Single(rows, r => r.GetProperty("kind").GetString() == "chordTemplate");
        Assert.Equal("changed", grip.GetProperty("change").GetString());
        Assert.Equal(ChartProposalFixture.PowerC, grip.GetProperty("templateId").GetInt32());
        Assert.Equal(["fingers"], grip.GetProperty("fields").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal([-1, 1, 3, 4, -1, -1], Ints(grip.GetProperty("fromFingers")));
        Assert.Equal([-1, 1, 2, 3, -1, -1], Ints(grip.GetProperty("toFingers")));
        var anchors = rows.Where(r => r.GetProperty("kind").GetString() == "anchor")
            .Select(r => $"{r.GetProperty("change").GetString()} {r.GetProperty("at").GetString()}").Order().ToList();
        Assert.Equal(["added 3.2", "removed 3.1"], anchors);
        // The grip's chords and hand shape are not listed once per use.
        Assert.DoesNotContain(rows, r => r.GetProperty("kind").GetString() is "chord" or "handShape");
        Assert.Equal(f.Project.GetRevision(), changes.GetProperty("projectRevision").GetInt64());
    }

    [Fact]
    public async Task Get_changes_lists_a_note_moved_to_another_string_at_the_same_pitch_as_one_row()
    {
        await using var rig = await McpTestRig.StartAsync();
        var f = rig.Fixture;
        var since = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        // 1.1 and 1.2 move to another string at the same pitch (G3 and A3), 1.1 with a finger; 1.3 moves to another
        // pitch, so it stays a removed and an added note; 1.4 keeps its string and only changes fret and finger.
        var notes = f.Level.Notes.OrderBy(n => n.Position).Take(4).ToList();
        (notes[0].StringIndex, notes[0].Fret, notes[0].LeftHandFinger) = (1, 10, 3);
        (notes[1].StringIndex, notes[1].Fret) = (3, 2);
        (notes[2].StringIndex, notes[2].Fret) = (1, 7);
        (notes[3].Fret, notes[3].LeftHandFinger) = (9, 1);
        f.Project.MarkEdited();
        var changes = await rig.ReadAsync("get_changes", new { sinceRevision = since });

        var rows = changes.GetProperty("changes").EnumerateArray().Where(r => r.GetProperty("kind").GetString() == "note").ToList();
        Assert.Equal(["changed 1.1", "changed 1.2", "added 1.3", "removed 1.3", "changed 1.4"],
            rows.Select(r => $"{r.GetProperty("change").GetString()} {r.GetProperty("at").GetString()}"));
        var moved = rows[0];
        Assert.Equal(2, moved.GetProperty("fromString").GetInt32());
        Assert.Equal(1, moved.GetProperty("toString").GetInt32());
        Assert.Equal(5, moved.GetProperty("fromFret").GetInt32());
        Assert.Equal(10, moved.GetProperty("toFret").GetInt32());
        Assert.True(moved.GetProperty("samePitch").GetBoolean());
        Assert.Equal("moved from string 2 to string 1, same pitch", moved.GetProperty("summary").GetString());
        Assert.Equal(["String", "Fret", "LeftHandFinger"], moved.GetProperty("fields").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(-1, moved.GetProperty("fromFinger").GetInt32());
        Assert.Equal(3, moved.GetProperty("toFinger").GetInt32());
        Assert.Equal(["String", "Fret"], rows[1].GetProperty("fields").EnumerateArray().Select(e => e.GetString()));
        Assert.False(rows[1].TryGetProperty("fromFinger", out _));
        Assert.Equal(1, rows[4].GetProperty("toFinger").GetInt32());
        Assert.Equal(3, changes.GetProperty("changed").GetInt32());
    }

    [Fact]
    public async Task Get_changes_refuses_a_revision_that_is_not_kept()
    {
        await using var rig = await McpTestRig.StartAsync();

        var (text, isError) = await rig.CallAsync("get_changes", new { sinceRevision = rig.Fixture.Project.GetRevision() + 1_000_000 });

        Assert.True(isError);
        Assert.Contains("is not kept", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_proposals_gives_the_applied_revision_and_the_charters_reasons()
    {
        await using var rig = await McpTestRig.StartAsync();
        var f = rig.Fixture;
        // A history over the project, so each apply moves the project revision as in the app.
        var history = new HistoryService(new FakeAppLogger(), new FixedEditingScope(f.Project, f.Arrangement, f.Level));
        var first = await Propose(rig, "7.1");
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(first, f.Project, history));
        var applied = f.Project.GetRevision();
        var second = await Propose(rig, "7.2");
        Assert.True(f.Host.Reject(second, "  wrong\n beat  "));
        var revert = f.Host.ProposeRevert(f.Project, ChartProposalFixture.Client, first, "the crowd cue belongs on the chorus");
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(revert.Proposal!.Id, f.Project, history));

        var listed = (await rig.ReadAsync("list_proposals")).GetProperty("proposals").EnumerateArray().ToList();
        var nothingSince = await rig.ReadAsync("get_changes", new { sinceRevision = f.Project.GetRevision() });

        var reverted = listed.Single(p => p.GetProperty("id").GetString() == first);
        Assert.Equal(applied, reverted.GetProperty("appliedRevision").GetInt64());
        Assert.Equal("the crowd cue belongs on the chorus", reverted.GetProperty("reason").GetString());
        Assert.Equal("wrong beat", listed.Single(p => p.GetProperty("id").GetString() == second).GetProperty("reason").GetString());
        Assert.NotEqual(applied, f.Project.GetRevision());
        Assert.Equal(0, nothingSince.GetProperty("total").GetInt32());
    }

    private static async Task<string> Propose(McpTestRig rig, string at)
    {
        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = rig.Fixture.Project.GetRevision(),
            steps = new[] { new { op = "addEvent", arrangement = new { arrangement = 0, arrangementName = "Lead" }, at, events = new[] { "E3" } } }
        });
        return held.GetProperty("id").GetString()!;
    }

    private static int[] Ints(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetInt32())];
}
