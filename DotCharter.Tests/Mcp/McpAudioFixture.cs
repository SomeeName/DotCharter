using DotCharter.Mcp.Tools;
using DotCharter.Tests.Analysis;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     A temp project folder for the MCP audio reads: synthetic song and stem WAVs (16-bit mono) and tempo sources whose
///     song audio is the written song file. Deleted on dispose.
/// </summary>
internal sealed class McpAudioFixture : IDisposable
{
    public const int Rate = AnalysisTestSignals.SampleRate;

    public McpAudioFixture() => Directory.CreateDirectory(Path.Combine(Folder, "stems"));

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "dc-mcp-audio-" + Guid.NewGuid().ToString("N"));

    public string SongPath => Path.Combine(Folder, "song.wav");

    public string ProjectPath => Path.Combine(Folder, "song.dcproj");

    /// <summary>Sources that play <see cref="SongPath" />; the dialogs' services are not used by the audio reads.</summary>
    public McpTempoSources Sources => new(null!, null!, () => SongPath, new FakeConfigurationService());

    public void Dispose()
    {
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
    }

    /// <summary>Writes <paramref name="mono" /> as a 16-bit mono WAV under the folder (relative path).</summary>
    public string Write(string relative, float[] mono)
    {
        var path = Path.Combine(Folder, relative);
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + mono.Length * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(mono.Length * 2);
        foreach (var v in mono) w.Write((short)Math.Clamp(v * 32767, -32768, 32767));
        return path;
    }
}
