using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client: undo_scratch_step takes one step back and runs the rest again, snapshot_scratch and
///     restore_scratch bring back a named state exactly, and scratch_to_proposal sends only the net change, so a removal
///     and a re-add of the same thing propose nothing.
/// </summary>
public sealed class McpScratchUndoTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    private static readonly object[] Steps =
    [
        new { op = "setAnchorWidth", arrangement = Lead, at = "5.1", width = 5 },
        new { op = "addPhrase", arrangement = Lead, at = "7.1", name = "solo" },
        new { op = "setAnchorWidth", arrangement = Lead, at = "1.1", width = 6 }
    ];

    [Fact]
    public async Task Dropping_the_middle_of_three_steps_leaves_the_copy_and_the_proposal_at_steps_one_and_three()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        CopyEditsStepProposalTests.LetTheVerseNeedAWiderHand(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var scratch = await OpenAsync(rig);
        var ids = new List<string>();
        foreach (var step in Steps) ids.Add((await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { step } })).GetProperty("stepIds")[0].GetString()!);
        var expected = await OpenAsync(rig);
        await rig.ReadAsync("apply_scratch_steps", new { scratch = expected, steps = new[] { Steps[0], Steps[2] } });

        var undone = await rig.ReadAsync("undo_scratch_step", new { scratch, step = ids[1] });
        var held = await rig.ReadAsync("scratch_to_proposal", new { scratch });

        Assert.Equal("undone", undone.GetProperty("status").GetString());
        Assert.Equal([ids[0], ids[2]], undone.GetProperty("stepIds").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(0, undone.GetProperty("dropped").GetArrayLength());
        Assert.Equal(Describe(Copy(rig, expected)), Describe(Copy(rig, scratch)));
        Assert.DoesNotContain("solo", Describe(Copy(rig, scratch)), StringComparison.Ordinal);
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        var proposed = fixture.Host.List().Single(p => p.Id == held.GetProperty("id").GetString()).Operations!.Steps;
        Assert.Equal([SetAnchorWidthStep.Name, SetAnchorWidthStep.Name], proposed.Select(s => s.Op));
        Assert.Equal([5, 6], proposed.Cast<SetAnchorWidthStep>().Select(s => s.Width));
    }

    [Fact]
    public async Task A_removal_and_a_re_add_of_the_same_anchor_propose_nothing()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var scratch = await OpenAsync(rig);
        var before = Describe(Copy(rig, scratch));

        var removal = await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { new { op = "removeAnchor", arrangement = Lead, at = "5.1" } } });
        Assert.True(removal.GetProperty("status").GetString() == "applied", removal.ToString());
        var removed = Describe(Copy(rig, scratch));
        await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { new { op = "setAnchor", arrangement = Lead, at = "5.1", fret = 3, width = 4 } } });
        var answer = await rig.ReadAsync("scratch_to_proposal", new { scratch });

        Assert.NotEqual(before, removed);
        Assert.Equal(before, Describe(Copy(rig, scratch)));
        Assert.Equal("rejected", answer.GetProperty("status").GetString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, answer.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Empty(fixture.Host.List());
    }

    [Fact]
    public async Task Restoring_a_snapshot_brings_back_the_copy_and_its_steps_exactly()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var scratch = await OpenAsync(rig);
        await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { Steps[0] } });
        var point = await rig.ReadAsync("snapshot_scratch", new { scratch, name = "width" });
        var atPoint = Describe(Copy(rig, scratch));
        await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { Steps[1], Steps[2] } });
        var moved = Describe(Copy(rig, scratch));

        var restored = await rig.ReadAsync("restore_scratch", new { scratch, name = "width" });
        var (missing, isError) = await rig.CallAsync("restore_scratch", new { scratch, name = "nope" });

        Assert.Equal(1, point.GetProperty("steps").GetInt32());
        Assert.NotEqual(atPoint, moved);
        Assert.Equal(atPoint, Describe(Copy(rig, scratch)));
        Assert.Equal(["s1"], restored.GetProperty("stepIds").EnumerateArray().Select(e => e.GetString()));
        Assert.True(isError, missing);
        Assert.Contains("width", missing, StringComparison.Ordinal);
        Assert.Equal([SetAnchorWidthStep.Name], rig.Server.Scratches.Get(ChartProposalFixture.Client, scratch)!.Steps.Select(s => s.Op));
    }

    [Fact]
    public async Task A_removal_and_a_re_add_with_a_step_elsewhere_between_them_propose_only_that_step()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var scratch = await OpenAsync(rig);
        var noteA = Describe(Copy(rig, scratch));

        await ApplyAsync(rig, scratch, Notes(new { kind = "delete", at = "1.2", @string = 2 }));
        await ApplyAsync(rig, scratch, Notes(new { kind = "add", at = "8.1", @string = 1, fret = 5 }));
        await ApplyAsync(rig, scratch, Notes(new { kind = "add", at = "1.2", @string = 2, fret = 6 }));
        var held = await rig.ReadAsync("scratch_to_proposal", new { scratch });

        Assert.Contains("1:2:6", noteA, StringComparison.Ordinal);
        Assert.Contains("1:2:6", Describe(Copy(rig, scratch)), StringComparison.Ordinal);
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        var proposed = fixture.Host.List().Single(p => p.Id == held.GetProperty("id").GetString()).Operations!.Steps;
        var edit = Assert.Single(Assert.IsType<NotesStep>(Assert.Single(proposed)).Edits);
        Assert.Equal(new FractionalPosition(28), edit.At);
    }

    [Fact]
    public async Task Steps_and_restore_points_over_the_memory_limit_are_refused_and_change_nothing()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var scratch = await OpenAsync(rig);
        var copy = rig.Server.Scratches.Get(ChartProposalFixture.Client, scratch)!;
        var before = Describe(copy.Project);
        copy.ByteLimit = copy.Bytes;

        var applied = await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { Notes(new { kind = "add", at = "8.1", @string = 1, fret = 5 }) } });
        var (point, isError) = await rig.CallAsync("snapshot_scratch", new { scratch, name = "full" });

        Assert.True(ChartScratch.MaxBytes >= 3 * ChartProjectFootprint.EstimateBytes(fixture.Project));
        Assert.Equal("rejected", applied.GetProperty("status").GetString());
        Assert.Equal(ChartProposalRejectionCodes.TooMany, applied.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Contains("memory limit", applied.GetProperty("rejections")[0].GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.Equal(before, Describe(copy.Project));
        Assert.Empty(copy.Steps);
        Assert.True(isError, point);
        Assert.Contains("memory limit", point, StringComparison.Ordinal);
        Assert.Empty(copy.Snapshots);
    }

    private static object Notes(params object[] edits) => new { op = "notes", arrangement = Lead, edits };

    private static async Task ApplyAsync(McpTestRig rig, string scratch, object step)
    {
        var answer = await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { step } });
        Assert.True(answer.GetProperty("status").GetString() == "applied", answer.ToString());
    }

    private static async Task<string> OpenAsync(McpTestRig rig) => (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;

    private static ChartProject Copy(McpTestRig rig, string scratch) => rig.Server.Scratches.Get(ChartProposalFixture.Client, scratch)!.Project;

    // Every level's notes, chords, anchors and hand shapes, and the arrangement's markers and templates, by value.
    private static string Describe(ChartProject project)
    {
        var arrangement = project.Arrangements[0];
        return string.Join("|", string.Join("/", arrangement.Levels.Select(l => string.Join(";",
                   string.Join(",", l.Notes.Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}")),
                   string.Join(",", l.Chords.Select(c => $"{c.Position.BeatId}:{c.TemplateId}")),
                   string.Join(",", l.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position.BeatId}:{a.Fret}:{a.Width}")),
                   string.Join(",", l.HandShapes.Select(h => $"{h.Position.BeatId}:{h.TemplateId}"))))),
               string.Join(",", arrangement.EventPoints.OrderBy(e => e.Position).Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}")),
               string.Join(",", arrangement.ChordTemplates.Select(t => $"{t.Id}:{t.Name}")));
    }
}
