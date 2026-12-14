using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1292 over a real MCP client: the project-level steps (annotations, bookmarks, ignored findings, arrangement
///     settings, add and delete an arrangement) are listed with their fields and refusals, read from
///     <c>propose_steps</c>, held or refused and write nothing while they wait; <c>get_annotations</c>,
///     <c>get_bookmarks</c>, <c>get_project</c> and <c>get_findings</c> show what they act on.
/// </summary>
public sealed class McpProjectStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Project_steps_are_listed_with_their_fields_and_refusals()
    {
        await using var rig = await McpTestRig.StartAsync(new ChartProposalFixture());
        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];

        Assert.Equal(["at", "ms", "text", "kind"], Fields("addAnnotation"));
        Assert.Equal(["annotation", "text", "kind"], Fields("editAnnotation"));
        Assert.Equal(["annotation", "resolved"], Fields("resolveAnnotation"));
        Assert.Equal(["annotation"], Fields("deleteAnnotation"));
        Assert.Equal(["slot", "at", "ms"], Fields("setBookmark"));
        Assert.Equal(["slot"], Fields("clearBookmark"));
        Assert.Equal(["arrangement", "code", "at", "ms", "level", "reason"], Fields("ignoreFinding"));
        Assert.Equal(["arrangement", "code", "at", "ms", "level"], Fields("unignoreFinding"));
        Assert.Equal(["arrangement", "name", "tuning", "capo", "centOffset", "type", "subtype"], Fields("setArrangementSettings"));
        Assert.Equal(["name", "tuning", "capo", "centOffset", "type", "subtype"], Fields("addArrangement"));
        Assert.Equal(["arrangement"], Fields("deleteArrangement"));
        Assert.Contains(ChartProposalRejectionCodes.UnknownAnnotation, Refusals("editAnnotation"));
        Assert.Contains(ChartProposalRejectionCodes.BookmarkSlot, Refusals("setBookmark"));
        Assert.Contains(ChartProposalRejectionCodes.NotIgnorable, Refusals("ignoreFinding"));
        Assert.Contains(ChartProposalRejectionCodes.SettingRange, Refusals("setArrangementSettings"));
        Assert.Contains(ChartProposalRejectionCodes.LastArrangement, Refusals("deleteArrangement"));
    }

    [Fact]
    public async Task Project_steps_are_held_or_refused_and_the_reads_show_what_they_act_on()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        fixture.Project.Annotations.Add(new ChartAnnotation { TimeMs = 1000, Text = "check", Kind = ChartAnnotationKind.Reminder });
        fixture.Project.Bookmarks.Add(new Bookmark { Index = 2, Time = 750 });
        await using var rig = await McpTestRig.StartAsync(fixture);
        var project = await rig.ReadAsync("get_project");
        var revision = project.GetProperty("projectRevision").GetInt64();
        var lead = project.GetProperty("arrangements")[0];
        Assert.Equal("Main", lead.GetProperty("subtype").GetString());
        Assert.Equal(0, lead.GetProperty("capo").GetInt32());
        Assert.True(lead.TryGetProperty("tuningOffsets", out _));
        Assert.True(lead.TryGetProperty("centOffset", out _));

        var annotation = (await rig.ReadAsync("get_annotations")).GetProperty("annotations")[0];
        Assert.Equal((0, "check", "reminder", false), (annotation.GetProperty("index").GetInt32(), annotation.GetProperty("text").GetString(),
            annotation.GetProperty("kind").GetString(), annotation.GetProperty("resolved").GetBoolean()));
        var bookmark = (await rig.ReadAsync("get_bookmarks")).GetProperty("bookmarks")[0];
        Assert.Equal((2, 750.0), (bookmark.GetProperty("slot").GetInt32(), bookmark.GetProperty("ms").GetDouble()));
        foreach (var finding in (await rig.ReadAsync("get_findings", Lead)).GetProperty("findings").EnumerateArray())
            Assert.False(finding.GetProperty("ignored").GetBoolean());

        var before = fixture.Snapshot();
        var add = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "addAnnotation", at = "2.1", text = "fix the slide", kind = "mark" }));
        var edit = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "editAnnotation", annotation = 0, text = "checked" }));
        var unknown = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "deleteAnnotation", annotation = 5 }));
        var setMark = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setBookmark", slot = 4, ms = 1200.0 }));
        var badSlot = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "clearBookmark", slot = 10 }));
        var settings = await rig.ReadAsync("propose_steps", Steps(revision,
            new { op = "setArrangementSettings", arrangement = Lead, name = "Lead 2", capo = 1, subtype = "bonus" }));
        var newOne = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "addArrangement", name = "Bass", type = "bass", tuning = new[] { 0, 0, 0, 0 } }));
        var last = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "deleteArrangement", arrangement = Lead }));
        var (both, bothError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "setBookmark", slot = 1, at = "2.1", ms = 5.0 }));
        var (extra, extraError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "deleteArrangement", arrangement = Lead, name = "x" }));

        foreach (var held in new[] { add, edit, setMark, settings, newOne })
            Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.UnknownAnnotation, unknown.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.BookmarkSlot, badSlot.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.LastArrangement, last.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(bothError, both);
        Assert.Contains("not both", both, StringComparison.Ordinal);
        Assert.True(extraError, extra);
        Assert.Equal(before, fixture.Snapshot());
        Assert.Single(fixture.Project.Annotations);
        Assert.Single(fixture.Project.Bookmarks);
        Assert.Single(fixture.Project.Arrangements);
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
