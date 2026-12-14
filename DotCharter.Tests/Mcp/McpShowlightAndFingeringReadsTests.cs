using DotCharter.Tests.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client (#1551): <c>get_showlights</c> lists the project's show lights with the index the show-light
///     steps name, and <c>get_measure_view</c> with <c>fingering</c> prints each single note's anchor and finger.
/// </summary>
public sealed class McpShowlightAndFingeringReadsTests
{
    [Fact]
    public async Task Get_showlights_lists_each_light_with_its_index_type_and_place()
    {
        var fixture = new ChartProposalFixture();
        fixture.Project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Note = 28, Position = At(4) });
        fixture.Project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Note = 42, Position = At(0) });
        await using var rig = await McpTestRig.StartAsync(fixture);

        var read = await rig.ReadAsync("get_showlights");

        var lights = read.GetProperty("showlights").EnumerateArray().ToList();
        Assert.Equal(2, lights.Count);
        Assert.Equal(0, lights[0].GetProperty("index").GetInt32());
        Assert.Equal("FOG_BLUE", lights[0].GetProperty("type").GetString());
        Assert.Equal("fog", lights[0].GetProperty("lane").GetString());
        Assert.Equal("Blue", lights[0].GetProperty("colour").GetString());
        Assert.Equal("2.1", lights[0].GetProperty("at").GetString());
        Assert.False(lights[0].GetProperty("afterLastBeat").GetBoolean());
        Assert.Equal("BEAMS_OFF", lights[1].GetProperty("type").GetString());
        Assert.Contains("LASERS_ON", read.GetProperty("types").EnumerateArray().Select(t => t.GetString()));
    }

    [Fact]
    public async Task Measure_view_with_fingering_prints_each_single_notes_anchor_and_finger()
    {
        var fixture = new ChartProposalFixture();
        fixture.Level.Notes.Single(n => n.Position == At(7)).Fret = 9;
        await using var rig = await McpTestRig.StartAsync(fixture);

        var plain = await rig.ReadAsync("get_measure_view", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2 });
        var view = await rig.ReadAsync("get_measure_view", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, fingering = true });

        Assert.DoesNotContain("fingering", plain.GetProperty("text").GetString(), StringComparison.Ordinal);
        var text = view.GetProperty("text").GetString()!;
        Assert.Contains("fingering: 4 single notes", text, StringComparison.Ordinal);
        Assert.Contains("2.1 string 2 fret 5: finger 1, anchor 5 width 4", text, StringComparison.Ordinal);
        Assert.Contains("2.2 string 2 fret 7: finger 3, anchor 5 width 4", text, StringComparison.Ordinal);
        Assert.Contains("2.4 string 2 fret 9: OUTSIDE anchor 5 width 4", text, StringComparison.Ordinal);
    }
}
