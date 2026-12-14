using DotCharter.Tests.Services.Audio.Dsp.Tones;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>measure_game_tone</c> (#1600, #1601) over a real MCP client and a fake game: the take's measures come back,
///     the clip is written on request, <c>compareRig</c> adds the rig comparison, and a game that cannot play is refused
///     with the reason, never started.
/// </summary>
public sealed class McpGameToneToolTests : IDisposable
{
    private readonly string _projectFolder = Path.Combine(Path.GetTempPath(), "dc-gametone-mcp", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_projectFolder)) Directory.Delete(_projectFolder, recursive: true);
    }

    [Fact]
    public async Task The_game_plays_the_stock_riff_and_the_answer_measures_it_and_saves_the_clip()
    {
        var game = new FakeGameToneRenderer { Play = GameToneClips.Drive };
        await using var rig = await StartAsync(game);

        var answer = await rig.ReadAsync("measure_game_tone", new { key = "crunch", seconds = 1.0, saveClip = true });

        Assert.Equal("stock", answer.GetProperty("source").GetString());
        Assert.Equal("crunch", Assert.Single(game.Rendered).Key);
        var measured = answer.GetProperty("game");
        Assert.Equal(5, measured.GetProperty("bands").GetArrayLength());
        Assert.True(measured.GetProperty("drive").GetDouble() > 0.3, measured.ToString());
        Assert.True(measured.GetProperty("rmsDb").GetDouble() > -40, measured.ToString());
        Assert.True(File.Exists(answer.GetProperty("clip").GetString()));
        Assert.False(answer.TryGetProperty("comparison", out _));
    }

    [Fact]
    public async Task CompareRig_adds_the_difference_between_DotCharters_rig_and_the_game()
    {
        var host = new FuncRigHost((_, x) => GameToneClips.Scale(x, 2f));
        await using var rig = await StartAsync(new FakeGameToneRenderer(), host);

        var answer = await rig.ReadAsync("measure_game_tone", new { key = "crunch", seconds = 1.0, compareRig = true });

        var comparison = answer.GetProperty("comparison");
        Assert.Equal(6.02, comparison.GetProperty("levelDb").GetDouble(), 0);
        Assert.Equal(5, comparison.GetProperty("eq").GetArrayLength());
        Assert.NotEmpty(host.Rigs);
    }

    [Fact]
    public async Task A_game_that_is_not_running_is_refused_with_the_reason()
    {
        var game = new FakeGameToneRenderer { Refusal = GameRenderRefusals.NotReady, RefusalAfterWait = GameRenderRefusals.NotReady };
        await using var rig = await StartAsync(game);
        await using var bare = await McpTestRig.StartAsync(ToneFixture());

        var (notRunning, e1) = await rig.CallAsync("measure_game_tone", new { key = "crunch" });
        var (none, e2) = await bare.CallAsync("measure_game_tone", new { key = "crunch" });
        var (unknown, e3) = await rig.CallAsync("measure_game_tone", new { key = "nope" });
        var (noRig, e4) = await rig.CallAsync("measure_game_tone", new { key = "crunch", compareRig = true });

        Assert.True(e1 && e2 && e3 && e4);
        Assert.Contains(GameRenderRefusals.NotReady, notRunning, StringComparison.Ordinal);
        Assert.Contains("never starts", notRunning, StringComparison.Ordinal);
        Assert.Contains("cannot reach the game", none, StringComparison.Ordinal);
        Assert.Contains("get_tones", unknown, StringComparison.Ordinal);
        Assert.Contains("offline tone renderer", noRig, StringComparison.Ordinal);
        Assert.Empty(game.Rendered);
    }

    private async Task<McpTestRig> StartAsync(IGameToneRenderer game, DotCharter.Services.Ai.Match.IOfflineRigHost? host = null)
    {
        var rig = await McpTestRig.StartAsync(ToneFixture(), offlineRig: host, gameTone: game);
        rig.Chart.ProjectPath = Path.Combine(_projectFolder, "song.dcproj");
        return rig;
    }

    private static ChartProposalFixture ToneFixture()
    {
        var f = new ChartProposalFixture();
        ToneProposalFixture.AddTone(f.Project, "crunch");
        return f;
    }
}
