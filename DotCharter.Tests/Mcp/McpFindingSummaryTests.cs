using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Quality;

namespace DotCharter.Tests.Mcp;

/// <summary><c>get_findings</c> with <c>summary</c> counts findings per code and per song section, each with a first spot.</summary>
public sealed class McpFindingSummaryTests
{
    private static readonly (FractionalPosition, string, string)[] Sections =
    [
        (new FractionalPosition(0), "verse", "1.1"),
        (new FractionalPosition(8), "chorus", "3.1")
    ];

    private static SummaryFinding F(string code, int beat, bool ignored = false) =>
        new(code, ignored, $"x{beat}", beat * 500.0, new FractionalPosition(beat));

    [Fact]
    public void Counts_PerCode_PerSection_AndIgnoredApart()
    {
        var result = McpFindingSummary.Build(
            [F("I43", 9), F("I43", 10), F("I43", 2), F("D40", 1), F("D40", 11, ignored: true), new SummaryFinding("I29", false, null, null, null)],
            Sections);
        var json = System.Text.Json.JsonSerializer.SerializeToElement(result);

        Assert.Equal(5, json.GetProperty("total").GetInt32());
        Assert.Equal(1, json.GetProperty("ignored").GetInt32());
        Assert.Equal(1, json.GetProperty("untimed").GetInt32());
        var byCode = json.GetProperty("byCode").EnumerateArray().ToDictionary(e => e.GetProperty("code").GetString()!);
        Assert.Equal(3, byCode["I43"].GetProperty("count").GetInt32());
        Assert.Equal("x2", byCode["I43"].GetProperty("first").GetProperty("at").GetString());
        Assert.Equal(1, byCode["D40"].GetProperty("count").GetInt32());
        Assert.Equal(1, byCode["D40"].GetProperty("ignored").GetInt32());

        var sections = json.GetProperty("bySection").EnumerateArray().ToList();
        Assert.Equal(["verse", "chorus"], sections.Select(s => s.GetProperty("section").GetString()));
        Assert.Equal(2, sections[0].GetProperty("count").GetInt32());
        Assert.Equal(2, sections[1].GetProperty("count").GetInt32());
        Assert.Equal(1, sections[1].GetProperty("ignored").GetInt32());
        Assert.Equal(2, sections[1].GetProperty("codes").GetProperty("I43").GetInt32());
        Assert.Equal("x9", sections[1].GetProperty("first").GetProperty("at").GetString());
    }

    [Fact]
    public void NoFindings_GivesEmptyCounts()
    {
        var json = System.Text.Json.JsonSerializer.SerializeToElement(McpFindingSummary.Build([], Sections));
        Assert.Equal(0, json.GetProperty("total").GetInt32());
        Assert.Empty(json.GetProperty("byCode").EnumerateArray());
        Assert.Empty(json.GetProperty("bySection").EnumerateArray());
    }

    [Fact]
    public async Task GetFindings_WithSummary_ReturnsCountsNotRows()
    {
        await using var rig = await McpTestRig.StartAsync();
        rig.Chart.AudioLengthMs = 12500;
        var page = await rig.ReadAsync("get_findings", new { arrangement = 0, arrangementName = "Lead", summary = true });
        var summary = page.GetProperty("summary");
        Assert.False(page.TryGetProperty("findings", out _));
        var all = await rig.ReadListAsync("get_findings", "findings", new { arrangement = 0, arrangementName = "Lead" });
        Assert.Equal(all.Count(r => !r.GetProperty("ignored").GetBoolean()), summary.GetProperty("total").GetInt32());
    }
}
