using System.Text;
using System.Text.Json;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>#1568: the compact form of <c>get_structure</c> and <c>get_anchors</c> carries the same data in far fewer bytes.</summary>
public sealed class McpCompactStructureAnchorsTests
{
    [Fact]
    public async Task Compact_structure_rows_carry_the_same_markers_in_a_fraction_of_the_bytes()
    {
        var fixture = new ChartProposalFixture();
        AddMarkers(fixture, 40);
        await using var rig = await McpTestRig.StartAsync(fixture);

        var (fullText, full) = await ReadAsync(rig, "get_structure", compact: false);
        var (compactText, compact) = await ReadAsync(rig, "get_structure", compact: true);

        var rowsFull = full.GetProperty("markers").EnumerateArray().Select(m => (
            m.GetProperty("start").GetProperty("at").GetString(), m.GetProperty("kind").GetString()![0].ToString(),
            m.GetProperty("name").GetString(), m.GetProperty("iteration").GetInt32())).ToList();
        var rowsCompact = compact.GetProperty("markers").EnumerateArray().Select(m => (
            m.GetProperty("at").GetString(), m.GetProperty("k").GetString()!,
            m.GetProperty("name").GetString(), m.GetProperty("i").GetInt32())).ToList();

        Assert.True(rowsFull.Count > 40);
        Assert.Equal(rowsFull, rowsCompact);
        Assert.True(compactText.Length * 2 <= fullText.Length, $"full {Encoding.UTF8.GetByteCount(fullText)} bytes, compact {Encoding.UTF8.GetByteCount(compactText)} bytes");
    }

    [Fact]
    public async Task Compact_anchor_rows_keep_position_and_fret_and_repeat_the_width_only_when_it_changes()
    {
        var fixture = new ChartProposalFixture();
        for (var i = 0; i < 80; i++)
            fixture.Level.Anchors.Add(new FretAnchor(new FractionalPosition(32 + i * 2), 1 + i % 12, i is >= 30 and < 40 ? 5 : 4));
        await using var rig = await McpTestRig.StartAsync(fixture);

        var (fullText, full) = await ReadAsync(rig, "get_anchors", compact: false);
        var (compactText, compact) = await ReadAsync(rig, "get_anchors", compact: true);

        var rowsFull = full.GetProperty("anchors").EnumerateArray()
            .Select(a => (a.GetProperty("position").GetProperty("at").GetString(), a.GetProperty("fret").GetInt32(), a.GetProperty("width").GetInt32())).ToList();
        var rowsCompact = compact.GetProperty("anchors").EnumerateArray().ToList();
        var width = 0;
        var rebuilt = new List<(string?, int, int)>();
        foreach (var row in rowsCompact)
        {
            if (row.TryGetProperty("w", out var w)) width = w.GetInt32();
            rebuilt.Add((row.GetProperty("at").GetString(), row.GetProperty("f").GetInt32(), width));
        }

        Assert.Equal(rowsFull, rebuilt);
        Assert.Equal(3, rowsCompact.Count(r => r.TryGetProperty("w", out _)));
        Assert.True(compactText.Length * 2 <= fullText.Length, $"full {Encoding.UTF8.GetByteCount(fullText)} bytes, compact {Encoding.UTF8.GetByteCount(compactText)} bytes");
    }

    private static async Task<(string Text, JsonElement Page)> ReadAsync(McpTestRig rig, string tool, bool compact)
    {
        var (text, isError) = await rig.CallAsync(tool, new { arrangement = 0, arrangementName = "Lead", compact });
        Assert.False(isError, text);
        return (text, JsonDocument.Parse(text).RootElement);
    }

    private static void AddMarkers(ChartProposalFixture fixture, int measures)
    {
        for (var m = 0; m < measures; m++)
        {
            var section = m % 8 == 0 ? new[] { "verse", "chorus" }[m / 8 % 2] : "";
            fixture.Arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(m * 4), Section = section, Phrase = $"p{m % 5}" });
        }
    }
}
