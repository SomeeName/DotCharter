using DotCharter.Services.Editing.ChordShapes;
namespace DotCharter.Tests.Services.Editing.Validation;

public sealed class ShowlightRuleTests
{
    [Theory]
    [InlineData(24, "Validation_ShowlightsMissingBeam")]
    [InlineData(42, "Validation_ShowlightsMissingFog")]
    public void MissingLane_WarnsAtTheFirstShowlight(int note, string key)
    {
        var project = CreateProject();
        project.Showlights.Add(new Showlight { Note = note, Position = new FractionalPosition(4) });
        project.Showlights.Add(new Showlight { Note = 66, Position = new FractionalPosition(2) });

        var finding = Assert.Single(Validate(project), issue => issue.MessageKey == key);
        Assert.Equal(ArrangementIssueSeverity.Warning, finding.Severity);
        Assert.Equal(1000, finding.TimeMs);
    }

    [Fact]
    public void AListWithoutFogOrBeams_WarnsForBothLanes()
    {
        var project = CreateProject();
        project.Showlights.Add(new Showlight { Note = 66, Position = new FractionalPosition(2) });

        var keys = Validate(project).Select(issue => issue.MessageKey).ToArray();

        Assert.Contains("Validation_ShowlightsMissingFog", keys);
        Assert.Contains("Validation_ShowlightsMissingBeam", keys);
    }

    [Fact]
    public void NoAuthoredShowlights_UsesExportDefaultsWithoutWarnings() => Assert.Empty(ShowlightFindings(CreateProject()));

    [Theory]
    [InlineData(null)]
    [InlineData(5500.0)]
    public void MissingClosingFogChange_PointsAtTheAudioEndAndNamesTheColour(double? audioLengthMs)
    {
        var project = CreateProject();
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = new FractionalPosition(6) });
        project.Showlights.Add(new Showlight { Note = 24, Position = new FractionalPosition(1) });
        project.Showlights.Add(new Showlight { Note = 42, Position = new FractionalPosition(11) });
        project.Showlights.Add(new Showlight { Note = 28, Position = new FractionalPosition(11) });

        var finding = Assert.Single(ShowlightFindings(project, audioLengthMs));
        Assert.Equal("Validation_ShowlightsClosingFog", finding.MessageKey);
        Assert.Equal(ArrangementIssueSeverity.Warning, finding.Severity);
        Assert.Equal(5500, finding.TimeMs);
        Assert.Equal(["Blue"], finding.MessageArgs);
        Assert.Contains("after the audio ends", finding.Message, StringComparison.Ordinal);
        Assert.Contains("(Blue)", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ClosingFogDefaultFix_AddsAnotherColourAtTheAudioEnd_AndClearsTheFinding()
    {
        var project = CreateProject();
        project.Showlights.Add(new Showlight { Type = "FOG_GREEN", Position = new FractionalPosition(2) });
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = new FractionalPosition(6) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = new FractionalPosition(1) });
        var finding = Assert.Single(ShowlightFindings(project, 5000));

        var action = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, project.Arrangements[0], null, project.Beats, project);

        Assert.NotNull(action);
        action.Execute();
        var added = Assert.Single(project.Showlights, light => light.Position == new FractionalPosition(10));
        Assert.Equal("FOG_GREEN", added.Type);
        Assert.Empty(ShowlightFindings(project, 5000));
        action.Undo();
        Assert.Equal(3, project.Showlights.Count);
    }

    [Fact]
    public void ClosingFogDefaultFix_WhenTheOnlyColourIsTheLast_PicksAnotherOne()
    {
        var project = CreateProject();
        project.Showlights.Add(new Showlight { Type = "FOG_GREEN", Position = new FractionalPosition(2) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = new FractionalPosition(1) });
        var finding = Assert.Single(ShowlightFindings(project));

        var fix = ShowlightFixes.ClosingFog(finding, project);

        Assert.NotNull(fix);
        Assert.Equal("Pink", fix.Colour);
        fix.Action.Execute();
        Assert.Empty(ShowlightFindings(project));
    }

    [Fact]
    public void ShowlightsAfterTheLastBeat_WarnOnceAtTheFirstOfThem()
    {
        var project = CreateProject();
        project.Showlights.Add(new Showlight { Type = "FOG_GREEN", Position = new FractionalPosition(2) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = new FractionalPosition(1) });
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = new FractionalPosition(11) });
        project.Showlights.Add(new Showlight { Type = "FOG_RED", Position = new FractionalPosition(12) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_BLUE", Position = new FractionalPosition(14) });

        var finding = Assert.Single(Validate(project), issue => issue.Type == ArrangementIssueType.ShowlightAfterLastBeat);

        Assert.Equal("D130", finding.Code);
        Assert.Equal(ArrangementIssueSeverity.Warning, finding.Severity);
        Assert.Equal(6000, finding.TimeMs);
        Assert.Equal([2], finding.MessageArgs);
    }

    [Fact]
    public void ShowlightsUpToTheLastBeat_DoNotWarnAboutTheBeatMap() =>
        Assert.DoesNotContain(Validate(ClosedProject()), issue => issue.Type == ArrangementIssueType.ShowlightAfterLastBeat);

    private static ChartProject ClosedProject()
    {
        var project = CreateProject();
        project.Showlights.Add(new Showlight { Type = "FOG_GREEN", Position = new FractionalPosition(2) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = new FractionalPosition(1) });
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = new FractionalPosition(11) });
        return project;
    }

    [Fact]
    public void AClosingFogColourChange_UsesTheAttachedAudioEnd()
    {
        var project = CreateProject();
        project.Showlights.Add(new Showlight { Note = 24, Position = new FractionalPosition(6) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = new FractionalPosition(1) });
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = new FractionalPosition(10) });

        Assert.Empty(ShowlightFindings(project, 5000));
    }

    private static IReadOnlyList<ArrangementIssue> Validate(ChartProject project, double? audioLengthMs = null) =>
        new ArrangementValidationService(new FakeAppLogger())
            .Validate(project.Arrangements[0], project.Beats, audioLengthMs, project);

    private static IEnumerable<ArrangementIssue> ShowlightFindings(ChartProject project, double? audioLengthMs = null) =>
        Validate(project, audioLengthMs).Where(issue =>
            issue.MessageKey?.StartsWith("Validation_Showlights", StringComparison.Ordinal) == true);

    private static ChartProject CreateProject()
    {
        var project = new ChartProject();
        for (var i = 0; i < 12; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500 });
        project.Arrangements.Add(new Arrangement());
        return project;
    }
}
