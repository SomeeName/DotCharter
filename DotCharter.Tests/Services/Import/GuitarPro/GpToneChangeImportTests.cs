using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Import.GuitarPro;

/// <summary>
///     Guitar Pro sound switches import as tone changes: the sound playing at the first note is the base tone,
///     and each later switch to a different sound becomes one change a 32nd note before the first note at or
///     after it, so the editor's tone rules have nothing to report.
/// </summary>
public sealed class GpToneChangeImportTests : IDisposable
{
    private static readonly string[] ToneCodes = ["D20", "D21", "D22", "D23", "D24", "D25", "I30"];

    private readonly string _tempDir = Directory.CreateTempSubdirectory("dotcharter-gptones-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_tempDir);

    [Fact]
    public void Sound_automations_read_bar_quarter_offset_and_name()
    {
        var track = XElement.Parse("""
            <Track id="0">
              <Sounds><Sound><Name>Clean</Name></Sound><Sound><Name>Drive</Name></Sound></Sounds>
              <Automations>
                <Automation><Type>Sound</Type><Bar>2</Bar><Position>2.5</Position><Value>a/b;Drive;User</Value></Automation>
                <Automation><Type>Volume</Type><Bar>1</Bar><Position>0</Position><Value>0.5</Value></Automation>
                <Automation><Type>Sound</Type><Bar>1</Bar><Position>3</Position><Value>a/c;Clean;Factory</Value></Automation>
              </Automations>
            </Track>
            """);

        var switches = GpToneChanges.ReadSwitches(track);

        Assert.Equal(
            [
                new GpSoundSwitch(0, Fraction.Zero, "Clean"),
                new GpSoundSwitch(1, new Fraction(3, 1), "Clean"),
                new GpSoundSwitch(2, new Fraction(5, 2), "Drive")
            ],
            switches);
    }

    [Fact]
    public void A_sound_name_with_spaces_becomes_a_valid_tone_key()
    {
        var track = XElement.Parse("""
            <Track id="0">
              <Sounds><Sound><Name>Clean 1</Name></Sound></Sounds>
              <Automations>
                <Automation><Type>Sound</Type><Bar>1</Bar><Position>0</Position><Value>a/b;Lead-Drive 2;User</Value></Automation>
              </Automations>
            </Track>
            """);

        var switches = GpToneChanges.ReadSwitches(track);

        Assert.Equal(["Clean_1", "Lead_Drive_2"], switches.Select(s => s.Sound));
        Assert.All(switches, s => Assert.True(RsToneAuthoring.IsValidKey(s.Sound), s.Sound));
    }

    [Fact]
    public void Sound_names_that_sanitize_to_the_same_key_stay_two_tones()
    {
        var track = XElement.Parse("""
            <Track id="0">
              <Sounds><Sound><Name>Clean 1</Name></Sound></Sounds>
              <Automations>
                <Automation><Type>Sound</Type><Bar>1</Bar><Position>0</Position><Value>a/b;Clean-1;User</Value></Automation>
                <Automation><Type>Sound</Type><Bar>2</Bar><Position>0</Position><Value>a/b;Clean 1;User</Value></Automation>
                <Automation><Type>Sound</Type><Bar>3</Bar><Position>0</Position><Value>a/b;Clean_1;User</Value></Automation>
                <Automation><Type>Sound</Type><Bar>4</Bar><Position>0</Position><Value>a/b;Clean-1;User</Value></Automation>
              </Automations>
            </Track>
            """);

        var switches = GpToneChanges.ReadSwitches(track);

        Assert.Equal(["Clean_1", "Clean_1_2", "Clean_1", "Clean_1_3", "Clean_1_2"], switches.Select(s => s.Sound));
    }

    [Fact]
    public void Import_sets_base_tone_and_places_changes_a_32nd_before_their_notes()
    {
        var result = new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(WriteScore(), [0]);
        var arrangement = Assert.Single(result.Arrangements);

        // Clean and Drive both switch before the first note (beat 1): Drive is playing there, so it is the base.
        Assert.Equal("Drive", arrangement.ToneBase);
        Assert.Equal(["Drive", "Clean", "Lead"], arrangement.ToneNames);
        // Bar 1 back to Clean: before the note on beat 4. The repeat of Clean in bar 1 is skipped. Bar 2's Drive and
        // Lead both precede the note on beat 9: only Lead stays. Bar 3's switch has no note after it.
        Assert.Equal(
            [("3 7/8", "Clean"), ("8 7/8", "Lead")],
            arrangement.ToneChanges.Select(c => (c.Position.ToString(), c.ToneName)).ToList());
    }

    [Fact]
    public void Imported_tone_changes_raise_no_tone_findings()
    {
        var result = new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(WriteScore(), [0]);
        var arrangement = Assert.Single(result.Arrangements);
        var beats = GpBeatMapBuilder.Build(result.Metadata, GpBeatMapBuilder.InitialBpm(result.Metadata, 120), 0);

        var issues = new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, beats, null, null);

        Assert.NotEmpty(arrangement.ToneChanges);
        Assert.DoesNotContain(issues, issue => ToneCodes.Contains(issue.Code));
    }

    [Fact]
    public void Unticked_box_imports_no_tones()
    {
        var settings = GpImportSettings.Default with { ImportToneChanges = false };

        var arrangement = Assert.Single(new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(WriteScore(), [0], settings).Arrangements);

        Assert.Empty(arrangement.ToneChanges);
        Assert.Equal("", arrangement.ToneBase);
        Assert.Empty(arrangement.ToneNames);
    }

    [Fact]
    public void Tones_past_the_limit_are_dropped_and_reported()
    {
        var arrangement = NotesOnEveryBeat(8);
        for (var i = 0; i < 7; i++)
            arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(i), ToneName = $"T{i}" });

        var dropped = GpToneChanges.Place(arrangement, Beats(10));

        Assert.Equal(["T5", "T6"], dropped);
        Assert.Equal(["T0", "T1", "T2", "T3", "T4"], arrangement.ToneNames);
        Assert.Equal(["T1", "T2", "T3", "T4"], arrangement.ToneChanges.Select(c => c.ToneName));
    }

    [Fact]
    public void A_change_never_crosses_a_section_start_or_lands_on_a_note()
    {
        var arrangement = NotesOnEveryBeat(4);
        // A 32nd note just before beat 2 and a section start just before beat 3.
        arrangement.Levels[0].Notes.Add(Note(new FractionalPosition(1, new Fraction(7, 8))));
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(2, new Fraction(15, 16)), Section = "verse" });
        arrangement.ToneChanges.Add(new ToneChange { Position = FractionalPosition.Zero, ToneName = "A" });
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(2), ToneName = "B" });
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(3), ToneName = "A" });

        GpToneChanges.Place(arrangement, Beats(6));

        Assert.Equal(
            [("1 15/16", "B"), ("2 31/32", "A")],
            arrangement.ToneChanges.Select(c => (c.Position.ToString(), c.ToneName)).ToList());
    }

    private static Arrangement NotesOnEveryBeat(int count)
    {
        var level = new ChartLevel();
        for (var beat = 0; beat < count; beat++) level.Notes.Add(Note(new FractionalPosition(beat)));
        var arrangement = new Arrangement();
        arrangement.Levels.Add(level);
        return arrangement;
    }

    private static GuitarNote Note(FractionalPosition at) => new() { Position = at, Fret = 5, StringIndex = 2 };

    private static List<BeatMarker> Beats(int count) =>
        [.. Enumerable.Range(0, count).Select(i => new BeatMarker { Time = i * 500 })];

    /// <summary>Four 4/4 bars at 120 BPM: a quarter rest then quarter notes in bar 0, quarter notes in bars 1 and
    ///     2, a whole rest in bar 3. Sound switches at bar 0 (Clean, then Drive on the off-beat), bar 1 (Clean,
    ///     Clean again at 2.5), bar 2 (Drive at 1, Lead at 0.5) and bar 3 (Clean, no note after).</summary>
    private string WriteScore()
    {
        var beats = new StringBuilder();
        var notes = new StringBuilder();
        for (var i = 0; i < 12; i++)
        {
            var sounding = i > 0;
            beats.Append($"<Beat id=\"{i}\"><Rhythm ref=\"0\" />{(sounding ? $"<Notes>{i}</Notes>" : "")}</Beat>");
            if (sounding)
            {
                notes.Append($"<Note id=\"{i}\"><Properties><Property name=\"String\"><String>2</String></Property>" +
                             $"<Property name=\"Fret\"><Fret>{3 + (i % 5)}</Fret></Property></Properties></Note>");
            }
        }

        beats.Append("<Beat id=\"12\"><Rhythm ref=\"1\" /></Beat>");
        var gpif = $"""
            <GPIF>
              <Score><Title>Tone Fixture</Title></Score>
              <MasterTrack><Tracks>0</Tracks><Automations>
                <Automation><Type>Tempo</Type><Bar>0</Bar><Position>0</Position><Value>120 2</Value></Automation>
              </Automations></MasterTrack>
              <Tracks>
                <Track id="0"><Name>Lead</Name><Staves><Staff><Properties>
                  <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                </Properties></Staff></Staves>
                <Sounds><Sound><Name>Clean</Name></Sound><Sound><Name>Drive</Name></Sound><Sound><Name>Lead</Name></Sound></Sounds>
                <Automations>
                  <Automation><Type>Sound</Type><Bar>0</Bar><Position>0</Position><Value>p;Clean;Factory</Value></Automation>
                  <Automation><Type>Sound</Type><Bar>0</Bar><Position>0.5</Position><Value>p;Drive;User</Value></Automation>
                  <Automation><Type>Sound</Type><Bar>1</Bar><Position>0</Position><Value>p;Clean;Factory</Value></Automation>
                  <Automation><Type>Sound</Type><Bar>1</Bar><Position>2.5</Position><Value>p;Clean;Factory</Value></Automation>
                  <Automation><Type>Sound</Type><Bar>2</Bar><Position>0.5</Position><Value>p;Drive;User</Value></Automation>
                  <Automation><Type>Sound</Type><Bar>2</Bar><Position>0.75</Position><Value>p;Lead;User</Value></Automation>
                  <Automation><Type>Sound</Type><Bar>3</Bar><Position>0</Position><Value>p;Clean;Factory</Value></Automation>
                </Automations></Track>
              </Tracks>
              <MasterBars>
                <MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar>
                <MasterBar><Time>4/4</Time><Bars>1</Bars></MasterBar>
                <MasterBar><Time>4/4</Time><Bars>2</Bars></MasterBar>
                <MasterBar><Time>4/4</Time><Bars>3</Bars></MasterBar>
              </MasterBars>
              <Bars>
                <Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar>
                <Bar id="1"><Voices>1 -1 -1 -1</Voices></Bar>
                <Bar id="2"><Voices>2 -1 -1 -1</Voices></Bar>
                <Bar id="3"><Voices>3 -1 -1 -1</Voices></Bar>
              </Bars>
              <Voices>
                <Voice id="0"><Beats>0 1 2 3</Beats></Voice>
                <Voice id="1"><Beats>4 5 6 7</Beats></Voice>
                <Voice id="2"><Beats>8 9 10 11</Beats></Voice>
                <Voice id="3"><Beats>12</Beats></Voice>
              </Voices>
              <Beats>{beats}</Beats>
              <Notes>{notes}</Notes>
              <Rhythms><Rhythm id="0"><NoteValue>Quarter</NoteValue></Rhythm><Rhythm id="1"><NoteValue>Whole</NoteValue></Rhythm></Rhythms>
            </GPIF>
            """;
        var path = Path.Combine(_tempDir, $"fixture-{Guid.NewGuid():N}.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }
}
