using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Import.GuitarPro;

/// <summary>
///     A tab import fills the chart's song name, artist and album only where they are empty; a value the user set stays,
///     and the log says which fields were filled and which were kept (#1320).
/// </summary>
public sealed class GpAddNewImportScoreMetadataTests
{
    [Fact]
    public void Set_song_fields_stay_after_an_import()
    {
        var project = new ChartProject { Chart = { SongName = "My Song", Artist = "My Artist", AlbumName = "My Album" } };
        var logger = new FakeAppLogger();

        GpAddNewImport.Apply(project, Score("bass", "Tab Artist", "Tab Album"), new AppConfig(), false, logger);

        Assert.Equal("My Song", project.Chart.SongName);
        Assert.Equal("My Artist", project.Chart.Artist);
        Assert.Equal("My Album", project.Chart.AlbumName);
        var line = Assert.Single(logger.Entries, e => e.Message.Contains("score metadata", StringComparison.Ordinal)).Message;
        Assert.Contains("filled []", line, StringComparison.Ordinal);
        Assert.Contains("kept the chart's [title='My Song', artist='My Artist', album='My Album']", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_song_fields_get_the_tab_values()
    {
        var project = new ChartProject { Chart = { SongName = " ", Artist = "", AlbumName = "My Album" } };
        var logger = new FakeAppLogger();

        GpAddNewImport.Apply(project, Score("Tab Title", "Tab Artist", "Tab Album"), new AppConfig(), false, logger);

        Assert.Equal("Tab Title", project.Chart.SongName);
        Assert.Equal("Tab Artist", project.Chart.Artist);
        Assert.Equal("My Album", project.Chart.AlbumName);
        var line = Assert.Single(logger.Entries, e => e.Message.Contains("score metadata", StringComparison.Ordinal)).Message;
        Assert.Contains("filled [title='Tab Title', artist='Tab Artist']", line, StringComparison.Ordinal);
        Assert.Contains("kept the chart's [album='My Album']", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("New Song")]
    [InlineData("Untitled Song")]
    public void A_fresh_projects_placeholder_song_name_gets_the_tab_title(string placeholder)
    {
        var project = new ChartProject { Chart = { SongName = placeholder } };

        GpAddNewImport.Apply(project, Score("Tab Title", "", ""), new AppConfig(), false);

        Assert.Equal("Tab Title", project.Chart.SongName);
    }

    private static GpImportResult Score(string title, string artist, string album)
    {
        var result = new GpImportResult();
        result.Metadata.Title = title;
        result.Metadata.Artist = artist;
        result.Metadata.Album = album;
        return result;
    }
}
