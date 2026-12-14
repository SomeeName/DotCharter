using System.Text.Json;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1474: the MCP quality report runs with the song audio's length, as the Issues tab does. With audio loaded,
///     <c>get_findings</c> (live and on a scratch) never says D05 "no audio", a sound past the song end gets I29, and a
///     finding step finds that I29 in the same report.
/// </summary>
public sealed class McpFindingsAudioLengthTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Findings_use_the_song_audio_length_on_the_live_chart_and_on_a_scratch()
    {
        await using var rig = await McpTestRig.StartAsync();
        var scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;

        // The fixture's last chord is at 13000 ms, so 16000 ms of audio covers every sound.
        rig.Chart.AudioLengthMs = 16000;
        Assert.Empty(await SongEndCodes(rig, null));
        Assert.Empty(await SongEndCodes(rig, scratch));

        // 12500 ms of audio ends before that chord: I29 there and nowhere else, still no D05.
        rig.Chart.AudioLengthMs = 12500;
        Assert.Equal(["I29@13000"], await SongEndCodes(rig, null));
        Assert.Equal(["I29@13000"], await SongEndCodes(rig, scratch));

        // arrangement_overview counts from the same report: audio that ends early adds the after-song-end findings.
        var shortAudio = await OverviewCount(rig);
        rig.Chart.AudioLengthMs = 16000;
        Assert.True(await OverviewCount(rig) < shortAudio, "arrangement_overview ignored the audio length");

        // No audio at all: D05 says the check could not run.
        rig.Chart.AudioLengthMs = 0;
        Assert.Equal(["D05"], await SongEndCodes(rig, null));
    }

    [Fact]
    public async Task A_finding_step_finds_the_after_song_end_finding_get_findings_lists()
    {
        await using var rig = await McpTestRig.StartAsync();
        rig.Chart.AudioLengthMs = 12500;
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var answer = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            dryRun = true,
            steps = new object[] { new { op = "ignoreFinding", arrangement = Lead, code = "I29", ms = 13000 } }
        });

        Assert.False(answer.TryGetProperty("rejections", out var rejections) && rejections.GetArrayLength() > 0, answer.ToString());
    }

    private static async Task<int> OverviewCount(McpTestRig rig)
    {
        var counts = (await rig.ReadAsync("arrangement_overview")).GetProperty("arrangements")[0].GetProperty("findings");
        return counts.GetProperty("errors").GetInt32() + counts.GetProperty("important").GetInt32() + counts.GetProperty("warnings").GetInt32();
    }

    private static async Task<List<string>> SongEndCodes(McpTestRig rig, string? scratch)
    {
        var args = new Dictionary<string, object?> { ["arrangement"] = 0, ["arrangementName"] = "Lead", ["codes"] = new[] { "D05", "I29" } };
        if (scratch is not null) args["scratch"] = scratch;
        var rows = await rig.ReadListAsync("get_findings", "findings", args);
        return [.. rows.Select(r => r.TryGetProperty("ms", out var ms) && ms.ValueKind == JsonValueKind.Number
            ? $"{r.GetProperty("code").GetString()}@{ms.GetDouble():0}"
            : r.GetProperty("code").GetString()!)];
    }
}
