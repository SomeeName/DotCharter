using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client: <c>get_events</c> lists the markers of a range with their codes, and <c>addEvent</c>,
///     <c>editEvent</c>, <c>moveEvent</c> and <c>removeEvent</c> are read from <c>propose_steps</c>, held or refused with
///     the planner's reason, and write nothing while they wait.
/// </summary>
public sealed class McpEventToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Get_events_lists_the_markers_of_a_range_with_their_codes()
    {
        var fixture = new ChartProposalFixture();
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(8), Events = "B0,E3,zz" });
        await using var rig = await McpTestRig.StartAsync(fixture);

        var all = await rig.ReadAsync("get_events", Lead);
        var measure3 = await rig.ReadAsync("get_events", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 3, toMeasure = 3 });

        Assert.Equal(["1.1", "3.1", "5.1"], all.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("position").GetProperty("at").GetString()));
        var row = Assert.Single(measure3.GetProperty("events").EnumerateArray());
        Assert.Equal(["B0", "E3", "zz"], row.GetProperty("events").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal("intro", all.GetProperty("events")[0].GetProperty("phrase").GetString());
    }

    [Fact]
    public async Task Event_steps_are_read_held_or_refused_and_write_nothing()
    {
        var fixture = new ChartProposalFixture();
        fixture.Arrangement.EventPoints.Add(new EventPoint { Position = ChartProposalFixture.At(8), Events = "B0" });
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = string.Join(";", fixture.Arrangement.EventPoints.Select(e => $"{e.Position.BeatId}:{e.Events}"));

        var add = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "addEvent", arrangement = Lead, at = "2.1", events = new[] { "E3" } }));
        var edit = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "editEvent", arrangement = Lead, at = "3.1", events = new[] { "B1" } }));
        var move = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "moveEvent", arrangement = Lead, at = "3.1", moveTo = "4.1" }));
        var remove = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "removeEvent", arrangement = Lead, at = "3.1" }));
        var unknown = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "addEvent", arrangement = Lead, at = "2.1", events = new[] { "Q7" } }));
        var (offSong, offSongError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "addEvent", arrangement = Lead, at = "99.1", events = new[] { "B0" } }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "moveEvent", arrangement = Lead, at = "3.1", moveTo = "4.1", events = new[] { "B0" } }));

        foreach (var held in new[] { add, edit, move, remove }) Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.UnknownEvent, unknown.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(offSongError, offSong);
        Assert.Contains("not a position", offSong, StringComparison.Ordinal);
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only arrangement, at, moveTo", mixed, StringComparison.Ordinal);
        Assert.Equal(before, string.Join(";", fixture.Arrangement.EventPoints.Select(e => $"{e.Position.BeatId}:{e.Events}")));
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
