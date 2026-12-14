using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export.Validation;

namespace DotCharter.Tests.Services.Editing.Quality;

/// <summary>
///     Check lyrics (Settings ▸ Editor): off by default, and while it is off the lyric style
///     warnings are left out of the quality report, which the Issues tab, the export readiness
///     card and the MCP findings tools all read. Lyric errors the export gate stops on stay.
/// </summary>
public sealed class LyricCheckSettingTests
{
    [Fact]
    public void CheckLyrics_IsOffByDefault() => Assert.False(new AppConfig().CheckLyrics);

    [Fact]
    public void WithTheDefaultConfig_ALyricStyleProblem_IsNotReported()
    {
        var reporter = Reporter(new FakeConfigurationService());

        var report = reporter.Build(ProjectWithLyrics("hold", "on"));

        Assert.DoesNotContain(report.Findings, f => f.Code == "D13");
    }

    [Fact]
    public void WithCheckLyricsOn_ALyricStyleProblem_IsReported()
    {
        var reporter = Reporter(new FakeConfigurationService { AppConfig = new AppConfig { CheckLyrics = true } });

        var report = reporter.Build(ProjectWithLyrics("hold", "on"));

        var lyrics = report.Findings.Where(f => f.Code == "D13").ToList();
        Assert.NotEmpty(lyrics);
        Assert.All(lyrics, f => Assert.Equal(QualitySeverity.Warning, f.Severity));
    }

    [Fact]
    public void TurningCheckLyricsOn_BringsTheWarningsBack_WithoutANewReporter()
    {
        var config = new FakeConfigurationService();
        var reporter = Reporter(config);
        var project = ProjectWithLyrics("hold", "on");
        Assert.DoesNotContain(reporter.Build(project).Findings, f => f.Code == "D13");

        config.AppConfig.CheckLyrics = true;

        Assert.Contains(reporter.Build(project).Findings, f => f.Code == "D13");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALyricTheExportRefuses_IsReportedEitherWay(bool checkLyrics)
    {
        var reporter = Reporter(new FakeConfigurationService { AppConfig = new AppConfig { CheckLyrics = checkLyrics } });

        var report = reporter.Build(ProjectWithLyrics(new string('x', 60), "on"));

        var finding = Assert.Single(report.Findings, f => f.Code == ChartExportValidator.KeyLyricTooLong);
        Assert.Equal(QualitySeverity.Error, finding.Severity);
    }

    [Fact]
    public void TheValidationService_LeavesOutOnlyLyricWarnings()
    {
        var config = new FakeConfigurationService();
        var service = new ArrangementValidationService(new FakeAppLogger(),
            ArrangementValidationService.DefaultRules(), config);
        var project = ProjectWithLyrics("hold", "on");

        Assert.Empty(service.ValidateLyrics(project, project.Beats));
        config.AppConfig.CheckLyrics = true;
        Assert.NotEmpty(service.ValidateLyrics(project, project.Beats));
    }

    private static ChartQualityReporter Reporter(IConfigurationService config) =>
        new(new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(), config));

    private static ChartProject ProjectWithLyrics(params string[] syllables)
    {
        var project = new ChartProject();
        for (var i = 0; i < 16; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
        var phrase = new LyricPhrase { Position = new FractionalPosition(2) };
        for (var i = 0; i < syllables.Length; i++)
            phrase.Lyrics.Add(new LyricEvent { Text = syllables[i], Position = new FractionalPosition(2 + i) });
        phrase.Lyrics[^1].IsPhraseEnd = true;
        var track = new VocalTrack { Name = "Vocals" };
        track.Phrases.Add(phrase);
        project.VocalTracks.Add(track);
        return project;
    }
}
