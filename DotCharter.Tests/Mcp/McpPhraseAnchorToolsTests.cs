using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The phrase anchor and fingering summary tools over a real MCP client: <c>suggest_anchors</c> shows the current anchors next to the smallest set and
///     <c>suggestAnchors</c> holds it; <c>get_fingering_summary</c> puts the phrase with the widest stretch first.
/// </summary>
public sealed class McpPhraseAnchorToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Suggest_anchors_shows_both_sets_and_the_step_is_held_without_writing()
    {
        var fixture = new ChartProposalFixture();
        PhraseAnchorFixtures.FiveNotesOnOneString(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();

        var read = await rig.ReadAsync("suggest_anchors", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 2 });
        var held = await rig.ReadAsync("propose_steps",
            new { projectRevision = revision, steps = new object[] { new { op = "suggestAnchors", arrangement = Lead, fromMeasure = 1, toMeasure = 2 } } });

        Assert.Equal("suggested", read.GetProperty("status").GetString());
        Assert.Equal(5, read.GetProperty("current").GetArrayLength());
        Assert.InRange(read.GetProperty("suggested").GetArrayLength(), 1, 2);
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(before, fixture.Snapshot());
    }

    [Fact]
    public async Task Fingering_summary_lists_the_wide_stretch_phrase_first()
    {
        var fixture = new ChartProposalFixture();
        PhraseAnchorFixtures.OneWidePhrase(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);

        var read = await rig.ReadAsync("get_fingering_summary", Lead);

        var phrases = read.GetProperty("hardestFirst");
        Assert.Equal(2, read.GetProperty("phrases").GetInt32());
        Assert.Equal("verse", phrases[0].GetProperty("phrase").GetString());
        Assert.True(phrases[0].GetProperty("widestStretch").GetInt32() > phrases[1].GetProperty("widestStretch").GetInt32());
    }

    [Fact]
    public async Task Level_counts_marks_the_phrase_whose_top_level_adds_nearly_everything()
    {
        var fixture = ChartLevelNoteCountsTests.WithLevels((1, 2), (1, 5), (12, 8));
        await using var rig = await McpTestRig.StartAsync(fixture);

        var read = await rig.ReadAsync("get_level_counts", new { arrangement = 0, arrangementName = "Lead", unevenOnly = true });

        var table = read.GetProperty("table");
        Assert.Equal(1, read.GetProperty("uneven").GetInt32());
        Assert.Equal("intro", table[0].GetProperty("phrase").GetString());
        Assert.Equal("bigJump", table[0].GetProperty("levels")[2].GetProperty("jump").GetString());
    }
}
