using DotCharter.Core.Linking;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     When the audio runs past the beat map, the closing fog (D12) and the show lights past the last beat (D130)
///     can both be cleared. The D12 fix adds whole measures until the beat map covers the audio's end, and adding measures
///     at the end makes new bars.
/// </summary>
public sealed class ClosingFogBeatMapTests
{
    private const double AudioEndMs = 7200;

    [Fact]
    public void TheClosingFogFix_ExtendsTheBeatMapPastTheAudioEnd_AndLeavesNeitherD12NorD130()
    {
        var project = Project();
        var finding = Assert.Single(Validate(project), issue => issue.Code == "D12");

        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, project.Arrangements[0], null, project.Beats, project);

        Assert.NotNull(fix);
        fix.Execute();
        Assert.DoesNotContain(Validate(project), issue => issue.Code is "D12" or "D130");
        Assert.True(project.Beats[^1].Time >= AudioEndMs);
        Assert.Equal(4, MeasureGrid.Build(project.Beats).Count);
        Assert.Equal(3, project.Showlights.Count);

        fix.Undo();
        Assert.Equal(12, project.Beats.Count);
        Assert.Equal(2, project.Showlights.Count);
    }

    [Fact]
    public void TheClosingFogFix_PastTheLastBeat_IsNotOffered_WhenTheBeatMapIsLocked()
    {
        var project = Project();
        project.IsBeatMapLocked = true;
        var finding = Assert.Single(Validate(project), issue => issue.Code == "D12");

        Assert.Null(ShowlightFixes.ClosingFog(finding, project));
    }

    [Fact]
    public void GeneratingShowLights_OnABeatMapThatEndsBeforeTheAudio_ExtendsItAndLeavesNeitherD12NorD130()
    {
        var project = Project();
        project.Showlights.Clear();
        project.Arrangements[0].ArrangementType = ArrangementType.Lead;

        var generated = ShowlightFixes.Generate(project, AudioEndMs);

        Assert.NotNull(generated);
        Assert.True(generated.AddedBeats > 0);
        generated.Action.Execute();
        Assert.DoesNotContain(Validate(project), issue => issue.Code is "D12" or "D130");
        Assert.True(project.Beats[^1].Time >= AudioEndMs);

        generated.Action.Undo();
        Assert.Equal(12, project.Beats.Count);
        Assert.Empty(project.Showlights);
    }

    [Fact]
    public void TheD130Fix_AddsMeasuresAtTheLastTempoUntilTheLastLightIsCovered_InOneUndoStep()
    {
        var project = Project();
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = TimelineMath.PositionFromMs(AudioEndMs, project.Beats) });
        var finding = Assert.Single(Validate(project), issue => issue.Code == "D130");

        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, project.Arrangements[0], null, project.Beats, project);

        Assert.NotNull(fix);
        fix.Execute();
        Assert.DoesNotContain(Validate(project), issue => issue.Code == "D130");
        Assert.Equal(16, project.Beats.Count);
        Assert.All(project.Beats.Skip(11), beat => Assert.Equal(120, beat.Bpm));

        fix.Undo();
        Assert.Equal(12, project.Beats.Count);
    }

    [Fact]
    public void TheD130Fix_IsNotOffered_WhenTheBeatMapIsLocked()
    {
        var project = Project();
        project.IsBeatMapLocked = true;
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = TimelineMath.PositionFromMs(AudioEndMs, project.Beats) });
        var finding = Assert.Single(Validate(project), issue => issue.Code == "D130");

        Assert.Null(ShowlightFixes.ExtendBeatMap(finding, project));
    }

    // A grid that ends on beat 6 of a 6/4 bar: two measures more are two new bars, not beats 7 to 18 of the last one.
    [Fact]
    public void AddingMeasuresAtTheEnd_MakesNewBars()
    {
        var project = new ChartProject();
        for (var beat = 0; beat < 12; beat++)
            project.Beats.Add(new BeatMarker { Time = beat * 319.15, Bpm = 188, IsMeasure = beat % 6 == 0, BeatsInMeasure = 6 });

        Assert.Equal(12, TempoMapBeats.AppendMeasures(project, 2));

        Assert.Equal(4, MeasureGrid.Build(project.Beats).Count);
        Assert.True(project.Beats[12].IsMeasure);
        Assert.True(project.Beats[18].IsMeasure);
    }

    // Three bars of 4/4 (500 ms beats) end at 5.5 s; the audio runs to 7.2 s. A green fog opens the song and nothing
    // closes it after the audio.
    private static ChartProject Project()
    {
        var project = new ChartProject();
        for (var beat = 0; beat < 12; beat++)
            project.Beats.Add(new BeatMarker { Time = beat * 500, Bpm = 120, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        project.Arrangements.Add(new Arrangement());
        project.Showlights.Add(new Showlight { Type = "FOG_GREEN", Position = new FractionalPosition(0) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = new FractionalPosition(1) });
        return project;
    }

    private static IReadOnlyList<ArrangementIssue> Validate(ChartProject project) =>
        new ArrangementValidationService(new FakeAppLogger()).Validate(project.Arrangements[0], project.Beats, AudioEndMs, project);
}
