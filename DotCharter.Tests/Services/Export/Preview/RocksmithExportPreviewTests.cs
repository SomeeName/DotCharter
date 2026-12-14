using DotCharter.Services.Export;
using DotCharter.Services.Export.DynamicDifficulty;
using DotCharter.Services.Export.Preview;

namespace DotCharter.Tests.Services.Export.Preview;

/// <summary>
///     The export preview lists what a Rocksmith export would drop or change, from a dry run of the export's
///     own steps. One 16-measure lead chart at 120 bpm (a beat is 500 ms, a measure four beats): COUNT, "riff" at
///     measure 3, "verse" at measure 7, END at measure 15, a note on every beat from measure 3, one anchor at the
///     riff's start (and, unless asked otherwise, one at the verse's).
/// </summary>
public sealed class RocksmithExportPreviewTests
{
    private const int SongLengthMs = 31000;

    [Fact]
    public void CleanArrangement_ListsNothing()
    {
        var changes = RocksmithExportPreview.Build(Chart(), Options(null), new FakeAppLogger());

        Assert.True(changes.Count == 0, string.Join("\n", changes));
    }

    [Fact]
    public void TechniqueTheExportCannotCarry_IsListedAtItsSpot()
    {
        var project = Chart();
        var note = project.Arrangements[0].Levels[0].Notes.Single(n => Ms(project, n.Position) == 13000);
        note.Staccato = true;

        var changes = RocksmithExportPreview.Build(project, Options(null), new FakeAppLogger());

        var staccato = Assert.Single(changes, c => c is { Kind: ExportChangeKind.TechniqueChanged, Subject: "Staccato" });
        Assert.Equal(("Lead", 13000d, 7, 2, 5, "on", "off"),
            (staccato.Arrangement, staccato.TimeMs!.Value, staccato.Measure!.Value, staccato.String!.Value, staccato.Fret!.Value,
                staccato.Before, staccato.After));
        Assert.True(note.Staccato);
    }

    [Fact]
    public void PhraseStartWithoutAnchor_ListsTheCopiedAnchor()
    {
        var project = Chart(verseAnchor: false);

        var changes = RocksmithExportPreview.Build(project, Options(new DlcBuilderSteps(true, false)), new FakeAppLogger());

        var copied = Assert.Single(changes, c => c.Kind == ExportChangeKind.AnchorCopiedToPhraseStart);
        Assert.Equal((12000d, 7, "5+4"), (copied.TimeMs!.Value, copied.Measure!.Value, copied.Subject));
        Assert.Single(project.Arrangements[0].Levels[0].Anchors);
    }

    [Fact]
    public void PhraseNameTheGameCannotTake_IsListedAsRenamed()
    {
        var project = Chart();
        project.Arrangements[0].Phrases[1] = "riff-A!";

        var changes = RocksmithExportPreview.Build(project, Options(new DlcBuilderSteps(true, false)), new FakeAppLogger());

        var renamed = Assert.Single(changes, c => c.Kind == ExportChangeKind.PhraseRenamed);
        Assert.Equal((4000d, "riff-A!", "riff A"), (renamed.TimeMs!.Value, renamed.Before, renamed.After));
    }

    [Fact]
    public void SingleLevelChart_ListsTheFilledLevels()
    {
        var changes = RocksmithExportPreview.Build(Chart(), Options(new DlcBuilderSteps(false, true)), new FakeAppLogger());

        var levels = Assert.Single(changes, c => c.Kind == ExportChangeKind.LevelsGenerated);
        Assert.Equal("1", levels.Before);
        Assert.True(int.Parse(levels.After, System.Globalization.CultureInfo.InvariantCulture) > 1);
    }

    private static RocksmithBuildOptions Options(DlcBuilderSteps? steps) => new()
    {
        OutputPath = "", AudioPath = "", SongLengthMs = SongLengthMs, DlcBuilderSteps = steps
    };

    private static double Ms(ChartProject project, FractionalPosition position) =>
        Math.Round(TimelineMath.CalculateTimeMs(position, project.Beats));

    private static ChartProject Chart(bool verseAnchor = true)
    {
        var project = new ChartProject();
        for (var i = 0; i < 64; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, BeatsInMeasure = 4, IsMeasure = i % 4 == 0 });
        var arrangement = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead, StringCount = 6 };
        arrangement.Phrases.AddRange(["COUNT", "riff", "verse", "END"]);
        arrangement.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(0), 0));
        arrangement.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(8), 1));
        arrangement.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(24), 2));
        arrangement.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(56), 3));
        var level = new ChartLevel { DifficultyIndex = 0 };
        level.Anchors.Add(new FretAnchor { Position = new FractionalPosition(8), Fret = 5, Width = 4 });
        if (verseAnchor) level.Anchors.Add(new FretAnchor { Position = new FractionalPosition(24), Fret = 5, Width = 4 });
        for (var beat = 8; beat < 56; beat++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), StringIndex = 1, Fret = 5 + beat % 2 * 2 });
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);
        return project;
    }
}
