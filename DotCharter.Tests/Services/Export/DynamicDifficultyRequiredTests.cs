using System.Xml.Linq;
using DotCharter.Services.Export;
using DotCharter.Services.Export.DlcBuilder;
using DotCharter.Services.Export.DynamicDifficulty;
using DotCharter.Services.Infrastructure.Documents;
using DotCharter.Services.Parsing;
using DotCharter.Services.Parsing.Xml;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tone.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Services.Export;

/// <summary>
///     A .psarc is never written without dynamic difficulty: when DLC Builder's steps fail, the level
///     generator is tried alone, and when that fails too the whole package build stops. The XML
///     bundle keeps shipping the chart as it is.
/// </summary>
public sealed class DynamicDifficultyRequiredTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-ddreq-").FullName;
    private readonly FakeAppLogger _logger = new();

    public void Dispose()
    {
        DlcBuilderBuildSteps.ForcedFailure.Value = null;
        BestEffortDelete.Directory(_dir);
    }

    [Fact]
    public async Task When_the_fixes_fail_the_levels_are_still_generated_and_a_warning_says_the_fixes_were_left_out()
    {
        DlcBuilderBuildSteps.ForcedFailure.Value = steps => steps.ApplyFixes;

        var result = await Build(HardestLevelExportTests.SingleLevel());

        Assert.True(File.Exists(result.PsarcPath));
        Assert.True(HardestLevelExportTests.MaxPhraseDifficulty(result.PsarcPath) > 0);
        Assert.Contains(result.Warnings, w => w.Contains("left out", StringComparison.Ordinal));
        Assert.Contains(_logger.Snapshot(), e => e.Message.Contains("generated dynamic difficulty", StringComparison.Ordinal));
    }

    [Fact]
    public async Task When_the_level_generator_fails_too_the_build_fails_and_writes_nothing()
    {
        DlcBuilderBuildSteps.ForcedFailure.Value = _ => true;
        var output = Path.Combine(_dir, "out", "song_p.psarc");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, "previous");

        var ex = await Assert.ThrowsAsync<DynamicDifficultyUnavailableException>(() => Build(HardestLevelExportTests.SingleLevel(), output));

        Assert.Equal("Lead", ex.ArrangementName);
        Assert.Contains("'Lead'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("not written", ex.Message, StringComparison.Ordinal);
        Assert.Equal("previous", File.ReadAllText(output));
        Assert.Equal([output], Directory.EnumerateFiles(Path.GetDirectoryName(output)!));
    }

    [Fact]
    public async Task An_arrangement_with_several_levels_still_ships_with_a_warning_when_the_steps_fail()
    {
        DlcBuilderBuildSteps.ForcedFailure.Value = _ => true;
        var project = HardestLevelExportTests.SingleLevel();
        var lead = project.Arrangements[0];
        lead.Levels.Add(new ChartLevel { DifficultyIndex = 1 });

        var result = await Build(project);

        Assert.True(File.Exists(result.PsarcPath));
        Assert.Contains(result.Warnings, w => w.Contains("ships as charted", StringComparison.Ordinal));
    }

    [Fact]
    public void The_xml_bundle_still_ships_the_chart_as_charted_when_the_steps_fail()
    {
        DlcBuilderBuildSteps.ForcedFailure.Value = _ => true;
        var project = HardestLevelExportTests.SingleLevel();
        var projectPath = Path.Combine(_dir, "song.dcproj");

        Documents().SaveDlcBuilderXmlBundle(projectPath, project);

        var song = XDocument.Load(Path.Combine(DlcBuilderBundle.DirectoryFor(projectPath), project.ArrangementFiles[0])).Root!;
        Assert.Single(song.Element("levels")!.Elements("level"));
    }

    private async Task<RocksmithBuildResult> Build(ChartProject project, string? output = null)
    {
        using var keys = TestRocksmithKeys.UseNoKeys();
        var audio = Path.Combine(_dir, "audio.wem");
        File.WriteAllBytes(audio, new byte[4000]);
        return await new RocksmithPackageBuilder(_logger).BuildPsarcAsync(ChartProjectCloner.Clone(project), new RocksmithBuildOptions
        {
            OutputPath = output ?? Path.Combine(_dir, "song_p.psarc"), AudioPath = audio, PreviewAudioPath = audio, DlcKey = "DdRequired",
            SongLengthMs = project.Beats[^1].Time, IncludeVocals = false, PlainPackage = true, Platform = ExportPlatform.Pc,
            DlcBuilderSteps = DlcBuilderSteps.FromConfig(new AppConfig { ExportApplyDlcBuilderFixes = true })
        }, cancellationToken: TestContext.Current.CancellationToken);
    }

    private ProjectDocumentService Documents()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppLogger>(_logger);
        services.AddKeyedTransient<IChartSerializer, RscpChartSerializer>("rscp");
        services.AddKeyedTransient<IChartSerializer, XmlChartSerializer>("xml");
        services.AddSingleton<IConfigurationService>(new FakeConfigurationService { AppConfig = new AppConfig() });
        return new ProjectDocumentService(services.BuildServiceProvider(), _logger);
    }
}
