using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Sync;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1178 over a real MCP client: <c>preview_sync</c> reads what a copyEdits step would carry over (or why a pair is
///     refused) without changing the chart, and <c>propose_steps</c> takes a copyEdits step. The chart is the proposal
///     fixture's Lead, a Rhythm that plays the same but has no FHP anchors or hand shapes yet, and a Bass.
/// </summary>
public sealed class McpCopyEditsToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };
    private static readonly object Rhythm = new { arrangement = 1, arrangementName = "Rhythm" };
    private static readonly object Bass = new { arrangement = 2, arrangementName = "Bass" };

    [Fact]
    public async Task Preview_sync_counts_what_would_carry_over_and_names_a_refused_pair()
    {
        var fixture = Fixture();
        var before = fixture.Snapshot();
        var revision = fixture.Project.GetRevision();
        await using var rig = await McpTestRig.StartAsync(fixture);

        var ok = await rig.ReadAsync("preview_sync", new { from = Lead, to = Rhythm });
        var bass = await rig.ReadAsync("preview_sync", new { from = Lead, to = Bass });
        var (same, isError) = await rig.CallAsync("preview_sync", new { from = Lead, to = Lead });

        Assert.True(ok.GetProperty("compatible").GetBoolean());
        Assert.True(ok.GetProperty("wouldChange").GetBoolean());
        Assert.False(ok.GetProperty("byPitch").GetBoolean());
        Assert.Equal((1, 2), (ok.GetProperty("handShapes").GetInt32(), ok.GetProperty("anchors").GetInt32()));
        Assert.Equal(revision, ok.GetProperty("projectRevision").GetInt64());
        Assert.False(bass.GetProperty("compatible").GetBoolean());
        Assert.Equal(ChartProposalRejectionCodes.ArrangementMismatch, bass.GetProperty("code").GetString());
        Assert.True(isError, same);
        Assert.Equal(before, fixture.Snapshot());
        Assert.Equal(revision, fixture.Project.GetRevision());
        Assert.Empty(fixture.Project.Arrangements[1].Levels[0].Anchors);
    }

    [Fact]
    public async Task Preview_sync_takes_a_different_capo_and_counts_the_open_strings_it_skips()
    {
        var fixture = Fixture();
        fixture.Arrangement.Capo = 2;
        CopyEditsStepProposalTests.AddOpenNote(fixture.Arrangement, accent: true);
        CopyEditsStepProposalTests.AddOpenNote(fixture.Project.Arrangements[1], accent: false);
        fixture.Project.MarkEdited();
        var expected = ArrangementSoundSync.Preview(fixture.Arrangement, fixture.Project.Arrangements[1]);
        await using var rig = await McpTestRig.StartAsync(fixture);

        var ok = await rig.ReadAsync("preview_sync", new { from = Lead, to = Rhythm });

        Assert.True(ok.GetProperty("compatible").GetBoolean(), ok.ToString());
        Assert.True(expected.OpenStringsSkipped > 0);
        Assert.Equal(expected.OpenStringsSkipped, ok.GetProperty("openStringsSkipped").GetInt32());
        Assert.True(ok.GetProperty("wouldChange").GetBoolean());
    }

    [Fact]
    public async Task Propose_steps_holds_a_copy_of_edits_and_refuses_a_bass_and_a_field_it_does_not_take()
    {
        var fixture = Fixture();
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        object Steps(object to) => new { projectRevision = revision, steps = new[] { new { op = "copyEdits", from = Lead, to } } };

        var held = await rig.ReadAsync("propose_steps", Steps(Rhythm));
        var bass = await rig.ReadAsync("propose_steps", Steps(Bass));
        var (extra, isError) = await rig.CallAsync("propose_steps",
            new { projectRevision = revision, steps = new[] { new { op = "copyEdits", from = Lead, to = Rhythm, count = 2 } } });

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal("steps", held.GetProperty("kind").GetString());
        Assert.Equal("rejected", bass.GetProperty("status").GetString());
        Assert.Equal(ChartProposalRejectionCodes.ArrangementMismatch, bass.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(isError, extra);
        Assert.Contains("takes only from, to", extra, StringComparison.Ordinal);
        var proposal = Assert.Single(rig.Fixture.Host.List(ChartProposalFixture.Client));
        Assert.IsType<CopyEditsStep>(Assert.Single(proposal.Operations!.Steps));
        Assert.Empty(fixture.Project.Arrangements[1].Levels[0].Anchors);
    }

    /// <summary>#1383: preview_sync and a copyEdits step take the same kinds of edit and measure range.</summary>
    [Fact]
    public async Task Preview_sync_and_copyEdits_take_the_kinds_of_edit_and_a_measure_range()
    {
        var fixture = Fixture();
        var options = new ArrangementSyncOptions(ArrangementSyncFeatures.Anchors, new FractionalPosition(16), null);
        var expected = ArrangementSoundSync.Preview(fixture.Arrangement, fixture.Project.Arrangements[1], options);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var features = new[] { "anchors" };

        var ok = await rig.ReadAsync("preview_sync", new { from = Lead, to = Rhythm, features, fromMeasure = 5, toMeasure = 9 });
        var (bad, isError) = await rig.CallAsync("preview_sync", new { from = Lead, to = Rhythm, fromMeasure = 9, toMeasure = 5 });
        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new[] { new { op = "copyEdits", from = Lead, to = Rhythm, features, fromMeasure = 5, toMeasure = 9 } }
        });

        var selection = ok.GetProperty("selection");
        Assert.Equal((false, false, false, true), (selection.GetProperty("techniques").GetBoolean(),
            selection.GetProperty("fingerings").GetBoolean(), selection.GetProperty("handShapes").GetBoolean(),
            selection.GetProperty("anchors").GetBoolean()));
        Assert.Equal((5, 9), (selection.GetProperty("fromMeasure").GetInt32(), selection.GetProperty("toMeasure").GetInt32()));
        Assert.Equal((1, 0, 0), (expected.Anchors, expected.HandShapes, expected.SoundsChanged));
        Assert.Equal((expected.Anchors, expected.HandShapes, expected.SoundsChanged),
            (ok.GetProperty("anchors").GetInt32(), ok.GetProperty("handShapes").GetInt32(), ok.GetProperty("soundsChanged").GetInt32()));
        Assert.True(isError, bad);
        Assert.Contains("are not in 1 to 9", bad, StringComparison.Ordinal);
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        var step = Assert.IsType<CopyEditsStep>(Assert.Single(Assert.Single(rig.Fixture.Host.List(ChartProposalFixture.Client)).Operations!.Steps));
        Assert.Equal((ArrangementSyncFeatures.Anchors, 5, 9), (step.Features, step.FromMeasure, step.ToMeasure));
    }

    private static ChartProposalFixture Fixture()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        var rhythm = ChartProjectCloner.CloneArrangement(fixture.Arrangement);
        rhythm.Name = "Rhythm";
        rhythm.Levels[0].Anchors.Clear();
        rhythm.Levels[0].HandShapes.Clear();
        fixture.Project.Arrangements.Add(rhythm);

        var bass = new Arrangement { Name = "Bass", ArrangementType = ArrangementType.Bass, Tuning = ["E", "A", "D", "G"] };
        var level = new ChartLevel();
        for (var beat = 0; beat < 32; beat += 2) level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), StringIndex = 0, Fret = 3 });
        bass.Levels.Add(level);
        fixture.Project.Arrangements.Add(bass);
        fixture.Project.MarkEdited();
        return fixture;
    }
}
