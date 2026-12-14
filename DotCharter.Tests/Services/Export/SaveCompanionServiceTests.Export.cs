using DotCharter.Services.Export;

namespace DotCharter.Tests.Services.Export;

/// <summary>The MCP export (#1260): the same build as the companion, into the project's export folder, whatever the companion setting says.</summary>
public sealed partial class SaveCompanionServiceTests
{
    [Fact]
    public async Task Export_builds_into_the_project_export_folder_even_with_the_companion_off()
    {
        WriteWav(Path.Combine(_dir, "song.wav"));
        IRocksmithProjectExporter service = Create(new AppConfig { SaveCompanionPsarc = false, SaveCompanionPsarcCodec = "Vorbis" });

        var project = CreateProject();
        project.Arrangements[0].Levels[0].Anchors.Add(new FretAnchor(TimelineMath.PositionFromMs(1000, project.Beats), 1, 4));
        project.Arrangements[0].Levels[0].Notes.Add(new GuitarNote { Position = TimelineMath.PositionFromMs(2000, project.Beats), StringIndex = 0, Fret = 3 });

        var result = await service.ExportAsync(Path.Combine(_dir, "MySong.rscp"), project, 0, CancellationToken.None);

        Assert.Null(result.Refusal);
        Assert.NotNull(result.Path);
        Assert.True(File.Exists(result.Path));
        Assert.EndsWith("_p.psarc", result.Path);
        Assert.Equal(Path.Combine(_dir, "export"), Path.GetDirectoryName(result.Path));
        Assert.Empty(Directory.GetFiles(_dir, "*.building"));
    }

    [Fact]
    public async Task Export_says_why_nothing_was_built_for_no_audio_and_for_blocking_errors()
    {
        IRocksmithProjectExporter service = Create(new AppConfig { SaveCompanionPsarc = false, SaveCompanionPsarcCodec = "Vorbis" });
        var projectPath = Path.Combine(_dir, "MySong.rscp");

        var noAudio = await service.ExportAsync(projectPath, CreateProject(), 0, CancellationToken.None);
        Assert.Null(noAudio.Path);
        Assert.Contains("no usable audio", noAudio.Refusal, StringComparison.Ordinal);

        WriteWav(Path.Combine(_dir, "song.wav"));
        var project = CreateProject();
        project.Arrangements[0].Levels[0].Anchors.Add(new FretAnchor(TimelineMath.PositionFromMs(1000, project.Beats), 1, 4));
        project.Arrangements[0].Levels[0].Notes.Add(new GuitarNote { Position = TimelineMath.PositionFromMs(2000, project.Beats), StringIndex = 0, Fret = 30 });
        var blocked = await service.ExportAsync(projectPath, project, 0, CancellationToken.None);
        Assert.Null(blocked.Path);
        Assert.Contains("blocking export error", blocked.Refusal, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_dir, "*.psarc", SearchOption.AllDirectories));
    }
}
