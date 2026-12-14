using DotCharter.Tests.Analysis;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client, <c>get_audio_features</c> reads a synthetic song (uneven clicks, then a steady A3)
///     and a declared guitar stem (a steady E4): onsets within ±10 ms, the band curve, and the pitch class and note at a
///     time. A stem the project does not have on disk is a tool error that names <c>separate_stems</c>, never a separation.
/// </summary>
public sealed class McpAudioFeaturesToolTests : IDisposable
{
    private const int Rate = McpAudioFixture.Rate;
    private readonly McpAudioFixture _audio = new();

    public void Dispose() => _audio.Dispose();

    [Fact]
    public async Task The_song_gives_its_onsets_curve_and_pitch()
    {
        var song = AudioFeatureAnalyzerTests.Clicks(8);
        AddSine(song, 5.0, 7.5, 220);
        _audio.Write("song.wav", song);
        await using var rig = await StartAsync();

        var answer = await rig.ReadAsync("get_audio_features", new { fromMs = 0.0, toMs = 4500.0, curve = true, pitchAt = new[] { 6000.0 } });

        Assert.Equal("song", answer.GetProperty("source").GetString());
        var onsets = answer.GetProperty("onsets").EnumerateArray().Select(o => o.GetProperty("ms").GetDouble()).ToList();
        Assert.Equal(AudioFeatureAnalyzerTests.ClickSeconds.Length, onsets.Count);
        for (var i = 0; i < onsets.Count; i++) Assert.InRange(onsets[i] - AudioFeatureAnalyzerTests.ClickSeconds[i] * 1000, -10, 10);
        var curve = answer.GetProperty("curve");
        Assert.Equal(450, curve.GetProperty("rows").GetArrayLength());
        Assert.Equal(5, curve.GetProperty("rows")[0].GetArrayLength());
        var pitch = answer.GetProperty("pitch")[0];
        Assert.Equal("A", pitch.GetProperty("pitchClass").GetString());
        Assert.Equal("A3", pitch.GetProperty("note").GetString());
    }

    [Fact]
    public async Task A_declared_stem_is_read_and_a_missing_one_names_separate_stems()
    {
        _audio.Write("song.wav", new float[3 * Rate]);
        var guitar = new float[3 * Rate];
        AddSine(guitar, 0.5, 2.5, 329.63);
        _audio.Write(Path.Combine("stems", "guitar.wav"), guitar);
        await using var rig = await StartAsync(new Stem { Name = "guitar", Path = "stems/guitar.wav" });

        var read = await rig.ReadAsync("get_audio_features", new { source = "Guitar", pitchAt = new[] { 1000.0 } });
        var (missing, isError) = await rig.CallAsync("get_audio_features", new { source = "drums" });

        Assert.Equal("guitar", read.GetProperty("source").GetString());
        Assert.Equal("E4", read.GetProperty("pitch")[0].GetProperty("note").GetString());
        Assert.True(isError, missing);
        Assert.Contains("separate_stems", missing, StringComparison.Ordinal);
        Assert.Contains("guitar", missing, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_audio.Folder, "stems", "drums.wav")));
    }

    [Fact]
    public async Task A_span_over_the_limit_or_a_bad_band_is_refused()
    {
        _audio.Write("song.wav", new float[Rate]);
        await using var rig = await StartAsync();

        var (span, spanError) = await rig.CallAsync("get_audio_features", new { fromMs = 0.0, toMs = 200_000.0 });
        var (band, bandError) = await rig.CallAsync("get_audio_features", new { band = "treble" });

        Assert.True(spanError, span);
        Assert.Contains("120 s", span, StringComparison.Ordinal);
        Assert.True(bandError, band);
    }

    [Fact]
    public async Task Audio_features_are_a_tool_error_without_the_apps_audio()
    {
        await using var rig = await McpTestRig.StartAsync();

        var (text, isError) = await rig.CallAsync("get_audio_features");

        Assert.True(isError, text);
        Assert.Contains("not available", text, StringComparison.Ordinal);
    }

    private async Task<McpTestRig> StartAsync(params Stem[] stems)
    {
        var fixture = new ChartProposalFixture();
        foreach (var stem in stems) fixture.Project.Stems.Add(stem);
        var rig = await McpTestRig.StartAsync(fixture, tempo: _audio.Sources);
        rig.Chart.ProjectPath = _audio.ProjectPath;
        return rig;
    }

    private static void AddSine(float[] buffer, double fromSeconds, double toSeconds, double hz)
    {
        for (var i = (int)(fromSeconds * Rate); i < Math.Min(buffer.Length, (int)(toSeconds * Rate)); i++)
            buffer[i] += 0.3f * MathF.Sin((float)(2 * Math.PI * hz * i / Rate));
    }
}
