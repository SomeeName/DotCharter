using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Export;
using DotCharter.Services.Export.Preview;

namespace DotCharter.Tests.UI.ViewModels.Dialogs;

/// <summary>
///     The export dialog's "What the export changes" section: greyed with its reason when there is no chart or
///     no beat map, and on List the dry run's changes become rows in the app's words with their spot.
/// </summary>
public sealed class RocksmithExportPreviewSectionTests
{
    private static Task<IReadOnlyList<ExportChange>> Inline(Func<IReadOnlyList<ExportChange>> work) => Task.FromResult(work());

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("ja-JP")]
    public void EveryKindOfChange_HasItsWords(string culture)
    {
        var localization = FakeLocalization.For(culture);
        foreach (var kind in Enum.GetValues<ExportChangeKind>())
        {
            var key = "Dialog_ExportPreview_Kind_" + kind;
            Assert.NotEqual(key, localization[key]);
        }
    }

    [Fact]
    public void NoChart_IsGreyedWithItsReason()
    {
        var section = new RocksmithExportPreviewSection(FakeLocalization.English(), new FakeAppLogger(), null, () => null, Inline);

        Assert.False(section.IsAvailable);
        Assert.True(section.HasUnavailableReason);
        Assert.NotEmpty(section.UnavailableReason);
        Assert.False(section.ListCommand.CanExecute(null));
    }

    [Fact]
    public void NoBeatMap_IsGreyedWithItsReason()
    {
        var section = new RocksmithExportPreviewSection(FakeLocalization.English(), new FakeAppLogger(), new ChartProject(), () => null, Inline);

        Assert.False(section.IsAvailable);
        Assert.NotEqual(new RocksmithExportPreviewSection(FakeLocalization.English(), new FakeAppLogger(), null, () => null, Inline)
            .UnavailableReason, section.UnavailableReason);
    }

    [Fact]
    public async Task List_TurnsEachChangeIntoARowWithItsSpot()
    {
        var project = new ChartProject();
        for (var i = 0; i < 64; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, BeatsInMeasure = 4, IsMeasure = i % 4 == 0 });
        var arrangement = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        arrangement.Phrases.AddRange(["COUNT", "riff", "END"]);
        arrangement.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(0), 0));
        arrangement.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(8), 1));
        arrangement.PhraseIterations.Add(new PhraseIteration(new FractionalPosition(56), 2));
        var level = new ChartLevel();
        level.Anchors.Add(new FretAnchor { Position = new FractionalPosition(8), Fret = 5, Width = 4 });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(26), StringIndex = 1, Fret = 5, Staccato = true });
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);
        var options = new RocksmithBuildOptions { OutputPath = "", AudioPath = "", SongLengthMs = 31000 };
        var section = new RocksmithExportPreviewSection(FakeLocalization.English(), new FakeAppLogger(), project,
            () => RocksmithExportPreviewSection.Capture(project, options), Inline);

        await section.ListAsync();

        var row = Assert.Single(section.Rows, r => r.Message.Contains("Staccato", StringComparison.Ordinal));
        Assert.Contains("Lead", row.Location, StringComparison.Ordinal);
        Assert.Contains("7", row.Location, StringComparison.Ordinal);
        Assert.Contains("0:13", row.Location, StringComparison.Ordinal);
        Assert.True(section.HasRows);
        Assert.False(section.IsListing);
        Assert.Contains(section.Rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), section.Summary, StringComparison.Ordinal);
        Assert.True(level.Notes[0].Staccato);
    }
}
