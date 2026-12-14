using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Services.Parsing.Xml.Song;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     #1425: Guitar Pro's left-hand tapping (gpif <c>LeftHandTapped</c>) imports as the note's own mark, with no
///     hammer-on, and only the Rocksmith XML spells it as a hammer-on. The import used to write the hammer-on itself,
///     so the Rocksmith XML of a tapped tab is what it was before.
/// </summary>
public sealed class GpLeftHandTapImportTests
{
    /// <summary>A picked 5, then left-hand taps on 9 and (descending) 7 of the same string, then a plain hammer-on to 9.</summary>
    private static readonly string Tab = Score(
        Note(0, 3, 5) + Note(1, 3, 9, leftHandTap: true) + Note(2, 3, 7, leftHandTap: true) + Note(3, 3, 9, hopo: true));

    [Fact]
    public void Gpif_LeftHandTap_ImportsAsTheMark_WithNoHammerOn_AndADescendingTapIsNotAPullOff()
    {
        var notes = Import(Tab).Arrangements[0].Levels[^1].Notes.OrderBy(n => n.Position).ToList();

        Assert.Equal([false, true, true, false], notes.Select(n => n.LeftHandTap));
        Assert.Equal([HopoType.None, HopoType.None, HopoType.None, HopoType.HammerOn], notes.Select(n => n.Hopo));
    }

    [Fact]
    public void Gpif_LeftHandTap_ExportsToRocksmithAsAHammerOn_AsTheImportUsedToWriteIt()
    {
        var imported = Import(Tab);
        var xml = RocksmithXml(imported);

        var hammerOns = xml.Descendants("note").Where(n => n.Parent?.Name == "notes")
            .Select(n => n.Attribute("hammerOn")?.Value).ToList();
        Assert.Equal([null, "1", "1", "1"], hammerOns);

        var asBefore = ChartProjectCloner.Clone(imported);
        foreach (var note in asBefore.Arrangements[0].Levels.SelectMany(l => l.Notes).Where(n => n.LeftHandTap))
        {
            note.LeftHandTap = false;
            note.Hopo = HopoType.HammerOn;
        }

        Assert.Equal(RocksmithXml(asBefore).ToString(), xml.ToString());
    }

    private static string Note(int id, int stringIndex, int fret, bool leftHandTap = false, bool hopo = false) => $"""
        <Note id="{id}"><Properties>
          <Property name="String"><String>{stringIndex}</String></Property>
          <Property name="Fret"><Fret>{fret}</Fret></Property>
          {(leftHandTap ? "<Property name=\"LeftHandTapped\"><Enable /></Property>" : "")}
          {(hopo ? "<Property name=\"HopoDestination\"><Enable /></Property>" : "")}
        </Properties></Note>
        """;

    /// <summary>One 4/4 bar of four quarters, one note each.</summary>
    private static string Score(string notes) => $"""
        <GPIF>
          <Score><Title>Left-hand tap fixture</Title></Score>
          <MasterTrack><Tracks>0</Tracks></MasterTrack>
          <Tracks><Track id="0"><Name>Lead</Name><Staves><Staff><Properties>
            <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
          </Properties></Staff></Staves></Track></Tracks>
          <MasterBars><MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar></MasterBars>
          <Bars><Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar></Bars>
          <Voices><Voice id="0"><Beats>0 1 2 3</Beats></Voice></Voices>
          <Beats>
            <Beat id="0"><Rhythm ref="0" /><Notes>0</Notes></Beat>
            <Beat id="1"><Rhythm ref="0" /><Notes>1</Notes></Beat>
            <Beat id="2"><Rhythm ref="0" /><Notes>2</Notes></Beat>
            <Beat id="3"><Rhythm ref="0" /><Notes>3</Notes></Beat>
          </Beats>
          <Rhythms><Rhythm id="0"><NoteValue>Quarter</NoteValue></Rhythm></Rhythms>
          <Notes>{notes}</Notes>
        </GPIF>
        """;

    private static ChartProject Import(string gpif)
    {
        var project = new ChartProject();
        for (var i = 0; i < 8; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
        var path = Path.Combine(Path.GetTempPath(), $"dotcharter-gplht-{Guid.NewGuid():N}.gp");
        using (var fs = File.Create(path))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8))
        {
            writer.Write(gpif);
        }

        try
        {
            project.Arrangements.Add(Assert.Single(new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(path, [0], GpImportSettings.Default).Arrangements));
            return project;
        }
        finally
        {
            BestEffortDelete.File(path);
        }
    }

    private static XDocument RocksmithXml(ChartProject project)
    {
        var xml = new RsXmlSongWriter().Write(project);
        xml.Root!.Element("lastConversionDateTime")?.Remove();
        return xml;
    }
}
