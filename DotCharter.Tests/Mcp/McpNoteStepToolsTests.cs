using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1255 over a real MCP client: the <c>notes</c> step of <c>propose_steps</c> with its edits spelled on the grid,
///     and <c>get_notes</c>, which shows every field a note edit can change.
/// </summary>
public sealed class McpNoteStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task A_notes_step_is_held_and_its_refusals_and_bad_positions_come_back()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        // Beats 0 to 7 are measures 1 and 2; measure 8 is beats 28 to 31, empty.
        var held = await rig.ReadAsync("propose_steps", Steps(revision, Notes(
            new { kind = "add", at = "8.1", @string = 1, fret = 5, techniques = new { palmMute = true } },
            new { kind = "set", at = "2.3", @string = 2, endAt = "2.3+1/2", techniques = new { bend = "bendRelease" } },
            new { kind = "delete", at = "1.2", @string = 2 })));
        var offNeck = await rig.ReadAsync("propose_steps", Steps(revision, Notes(new { kind = "add", at = "8.1", @string = 1, fret = 30 })));
        var (offGrid, offGridError) = await rig.CallAsync("propose_steps", Steps(revision, Notes(new { kind = "delete", at = "99.1" })));
        var (unknown, unknownError) = await rig.CallAsync("propose_steps", Steps(revision, Notes(new { kind = "delete", at = "1.2", colour = "red" })));

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(3, held.GetProperty("changes").GetInt32());
        Assert.Equal(ChartProposalRejectionCodes.FretRange, offNeck.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(offGridError, offGrid);
        Assert.Contains("not a position", offGrid, StringComparison.Ordinal);
        Assert.True(unknownError, unknown);
        Assert.Equal(before, fixture.Snapshot());
    }

    [Fact]
    public async Task Get_notes_shows_the_sustain_end_techniques_slide_and_bend_of_a_note()
    {
        var fixture = new ChartProposalFixture();
        var note = fixture.Level.Notes.Single(n => n.Position == ChartProposalFixture.At(6));
        note.Sustain = new FractionalPosition(0, new Fraction(1, 2));
        note.Mute = MuteType.Palm;
        note.SlideTo = 9;
        note.UnpitchedSlide = true;
        note.BendValues.Add(new BendValue(ChartProposalFixture.At(6), 2.0));
        await using var rig = await McpTestRig.StartAsync(fixture);

        var notes = await rig.ReadAsync("get_notes", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 2 });

        var row = notes.GetProperty("notes").EnumerateArray().Single(r => r.GetProperty("position").GetProperty("at").GetString() == "2.3");
        var fields = row.GetProperty("fields");
        Assert.Equal("2.3+1/2", fields.GetProperty("endAt").GetString());
        Assert.Equal("palm", fields.GetProperty("mute").GetString());
        Assert.Equal(9, fields.GetProperty("unpitchedSlideTo").GetInt32());
        Assert.Equal(2.0, fields.GetProperty("bend")[0].GetProperty("step").GetDouble());
        Assert.Equal(4, notes.GetProperty("total").GetInt32());
    }

    /// <summary>#1423: get_notes reads a note's slide-in mark, and a notes step sets it.</summary>
    [Fact]
    public async Task Get_notes_reads_the_slide_in_mark_and_a_notes_step_sets_it()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        var note = fixture.Level.Notes.Single(n => n.Position == ChartProposalFixture.At(6));
        note.SlideIn = SlideInDirection.FromAbove;
        await using var rig = await McpTestRig.StartAsync(fixture);

        var notes = await rig.ReadAsync("get_notes", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 2 });
        var row = notes.GetProperty("notes").EnumerateArray().Single(r => r.GetProperty("position").GetProperty("at").GetString() == "2.3");
        Assert.Equal("fromAbove", row.GetProperty("fields").GetProperty("slideIn").GetString());

        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var held = await rig.ReadAsync("propose_steps", Steps(revision, Notes(
            new { kind = "set", at = "2.3", @string = note.StringIndex, techniques = new { slideIn = "fromBelow" } })));
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(1, held.GetProperty("changes").GetInt32());
    }

    /// <summary>#1475: get_notes reads the charter's slide-in start fret, and a notes step sets it or refuses one on
    /// the wrong side of the note.</summary>
    [Fact]
    public async Task Get_notes_reads_the_slide_in_start_fret_and_a_notes_step_sets_it()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        var note = fixture.Level.Notes.Single(n => n.Position == ChartProposalFixture.At(6));
        note.SlideIn = SlideInDirection.FromAbove;
        note.SlideInFret = note.Fret + 3;
        await using var rig = await McpTestRig.StartAsync(fixture);

        var notes = await rig.ReadAsync("get_notes", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 2 });
        var row = notes.GetProperty("notes").EnumerateArray().Single(r => r.GetProperty("position").GetProperty("at").GetString() == "2.3");
        Assert.Equal(note.Fret + 3, row.GetProperty("fields").GetProperty("slideInFret").GetInt32());

        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var held = await rig.ReadAsync("propose_steps", Steps(revision, Notes(
            new { kind = "set", at = "2.3", @string = note.StringIndex, techniques = new { slideInFret = note.Fret + 1 } })));
        var wrongSide = await rig.ReadAsync("propose_steps", Steps(revision, Notes(
            new { kind = "set", at = "2.3", @string = note.StringIndex, techniques = new { slideInFret = note.Fret - 1 } })));
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.Malformed, wrongSide.GetProperty("rejections")[0].GetProperty("code").GetString());
    }

    private static object Notes(params object[] edits) => new { op = "notes", arrangement = Lead, edits };

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
