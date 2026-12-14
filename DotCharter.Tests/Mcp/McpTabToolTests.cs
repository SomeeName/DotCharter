using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>get_tab</c> over a real MCP client (#1389): a small Guitar Pro tab written in the test (three written bars, the
///     middle one repeated, so four bars as played) read per chart measure. The chart's first measure starts 2.5 s in, as a
///     grid moved to the recording does; the bars still land on measures 1 to 4. Without a recorded tab or a path the answer
///     says so; the attachTab step records a tab for a project that has none.
/// </summary>
public sealed class McpTabToolTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-tab-" + Guid.NewGuid().ToString("N"));

    public McpTabToolTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task The_recorded_tab_comes_back_per_measure_with_its_markers_tones_and_notes_on_the_right_measures()
    {
        var fixture = Song(4, 2500);
        fixture.Project.GpSourceFile = WriteTab();
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var tab = await rig.ReadAsync("get_tab");

        Assert.Equal(["Lead"], tab.GetProperty("tracks").EnumerateArray().Select(t => t.GetString()));
        var rows = tab.GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal([1, 2, 3, 4], rows.Select(r => r.GetProperty("measure").GetInt32()));
        Assert.Equal([2500, 4500, 6500, 8500], rows.Select(r => r.GetProperty("ms").GetDouble()));
        Assert.Equal([1, 2, 2, 3], rows.Select(r => r.GetProperty("writtenBar").GetInt32()));
        Assert.Equal(2, rows[2].GetProperty("pass").GetInt32());
        Assert.Equal("Intro", rows[0].GetProperty("marker").GetString());
        Assert.Equal("Chorus", rows[3].GetProperty("marker").GetString());
        Assert.False(rows[1].TryGetProperty("marker", out _), "a bar without a marker has none");

        Assert.Equal(["b1 s2f5 vibrato"], Notes(rows[0]));
        Assert.Equal(["b1 s1f7", "b3 s1f9"], Notes(rows[1]));
        Assert.Equal(Notes(rows[1]), Notes(rows[2]));
        Assert.Equal(["b1 s0f3+s1f5"], Notes(rows[3]));

        var tone = Assert.Single(rows[3].GetProperty("tones").EnumerateArray());
        Assert.Equal(("Lead", "Lead_Dist", 1.0),
            (tone.GetProperty("track").GetString(), tone.GetProperty("tone").GetString(), tone.GetProperty("beat").GetDouble()));
        Assert.Equal("Clean", Assert.Single(rows[0].GetProperty("tones").EnumerateArray()).GetProperty("tone").GetString());
        Assert.False(rows[1].TryGetProperty("tones", out _));
    }

    [Fact]
    public async Task The_add_new_import_records_its_tab_and_the_save_keeps_it()
    {
        var file = WriteTab();
        var fixture = Song(4, 2500);
        var importer = new GpImporter(TestChordNaming.Policy);
        var result = importer.ImportTracksWithMetadata(file, [.. importer.GetAvailableTracks(file).Select(t => t.Id)]);

        GpAddNewImport.Apply(fixture.Project, result, new AppConfig(), replaceTempoMap: true, sourceFile: file);

        Assert.Equal(file, fixture.Project.GpSourceFile);
        var saved = Path.Combine(_dir, "saved.dcproj");
        new RscpChartSerializer().Save(saved, fixture.Project);
        Assert.Equal(file, new RscpChartSerializer().Load(saved).GpSourceFile);
        Assert.Equal(file, ChartProjectCloner.Clone(fixture.Project).GpSourceFile);

        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = saved;
        var rows = (await rig.ReadAsync("get_tab")).GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal("Chorus", rows[3].GetProperty("marker").GetString());
        Assert.Equal(2500, rows[0].GetProperty("ms").GetDouble());
    }

    [Fact]
    public async Task A_path_reads_a_tab_the_project_did_not_record_and_a_range_pages()
    {
        var file = WriteTab();
        await using var rig = await McpTestRig.StartAsync(Song(6, 0));
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var tab = await rig.ReadAsync("get_tab", new { path = Path.GetFileName(file), fromMeasure = 2, toMeasure = 4 });

        Assert.Equal([2, 3, 4], tab.GetProperty("measures").EnumerateArray().Select(r => r.GetProperty("measure").GetInt32()));
        Assert.Equal(4, tab.GetProperty("tabBars").GetInt32());
        Assert.Contains("4 bars", tab.GetProperty("note").GetString());
    }

    [Fact]
    public async Task A_project_with_no_recorded_tab_says_the_tab_is_unavailable()
    {
        await using var rig = await McpTestRig.StartAsync(Song(4, 0));
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var tab = await rig.ReadAsync("get_tab");

        Assert.Contains("does not record", tab.GetProperty("unavailable").GetString());
        Assert.False(tab.TryGetProperty("measures", out _));
    }

    [Fact]
    public async Task A_recorded_tab_that_is_gone_says_so()
    {
        var fixture = Song(4, 0);
        fixture.Project.GpSourceFile = Path.Combine(_dir, "moved", "gone.gp");
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");

        var tab = await rig.ReadAsync("get_tab");

        Assert.Contains("gone.gp", tab.GetProperty("unavailable").GetString());
    }

    [Fact]
    public async Task AttachTab_records_the_tab_so_get_tab_needs_no_path_and_undo_takes_it_back()
    {
        var fixture = Song(4, 0);
        var file = WriteTab();
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "not a tab");
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        var history = new HistoryService(new FakeAppLogger(), new FixedEditingScope(fixture.Project, fixture.Arrangement, fixture.Level));
        var chart = fixture.Snapshot();
        var notes = string.Join(";", fixture.Level.Notes.Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}"));

        var before = await rig.ReadAsync("get_tab");
        var notATab = await rig.ReadAsync("propose_steps", AttachTab(fixture, "notes.txt"));
        var held = await rig.ReadAsync("propose_steps", AttachTab(fixture, "tab.gp"));
        Assert.Equal("held", held.GetProperty("status").GetString());
        Assert.Equal(ChartProposalApplyResult.Applied, fixture.Host.Apply(held.GetProperty("id").GetString()!, fixture.Project, history));
        var attached = await rig.ReadAsync("get_tab");
        var again = await rig.ReadAsync("propose_steps", AttachTab(fixture, "tab.gp"));
        var recorded = fixture.Project.GpSourceFile;
        history.Undo();
        var undone = await rig.ReadAsync("get_tab");

        Assert.Contains("does not record", before.GetProperty("unavailable").GetString(), StringComparison.Ordinal);
        Assert.Equal(ChartProposalRejectionCodes.Malformed, notATab.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(file, recorded);
        Assert.Equal("tab.gp", attached.GetProperty("file").GetString());
        Assert.Equal("Chorus", attached.GetProperty("measures")[3].GetProperty("marker").GetString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, again.GetProperty("rejections")[0].GetProperty("code").GetString());
        // The chart itself never changed; undo takes the recorded tab back.
        Assert.Equal(chart, fixture.Snapshot());
        Assert.Equal(notes, string.Join(";", fixture.Level.Notes.Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}")));
        Assert.Equal("", fixture.Project.GpSourceFile);
        Assert.Contains("does not record", undone.GetProperty("unavailable").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_tab_timing_comes_back_per_bar_with_its_ramp_sync_points_slide_flags_and_time_signatures()
    {
        var song = Path.Combine(_dir, "song.wav");
        File.WriteAllBytes(song, [1, 2, 3, 4, 5, 6, 7, 8]);
        var fixture = Song(4, 0);
        fixture.Project.GpSourceFile = WriteTimingTab(Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(song))));
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.ProjectPath = Path.Combine(_dir, "song.dcproj");
        rig.Chart.AudioFile = "song.wav";

        var tab = await rig.ReadAsync("get_tab");

        var rows = tab.GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal(["4/4", "4/4", "3/4"], rows.Select(r => r.GetProperty("timeSignature").GetString()));

        var ramp = Assert.Single(rows[0].GetProperty("tempos").EnumerateArray());
        Assert.Equal((0.0, 1.0, 100.0, true),
            (ramp.GetProperty("position").GetDouble(), ramp.GetProperty("beat").GetDouble(), ramp.GetProperty("bpm").GetDouble(), ramp.GetProperty("linear").GetBoolean()));
        var landing = Assert.Single(rows[1].GetProperty("tempos").EnumerateArray());
        Assert.Equal((0.5, 3.0, 140.0, false),
            (landing.GetProperty("position").GetDouble(), landing.GetProperty("beat").GetDouble(), landing.GetProperty("bpm").GetDouble(), landing.GetProperty("linear").GetBoolean()));
        Assert.False(rows[2].TryGetProperty("tempos", out _), "a bar without a written tempo lists none");

        var first = rows[0].GetProperty("sync");
        Assert.Equal((48510L, 1000.0, 100.0), (first.GetProperty("frameOffset").GetInt64(), first.GetProperty("audioMs").GetDouble(), first.GetProperty("modifiedTempo").GetDouble()));
        Assert.False(rows[1].TryGetProperty("sync", out _));
        var second = rows[2].GetProperty("sync");
        Assert.Equal((269010L, 6000.0, 140.0), (second.GetProperty("frameOffset").GetInt64(), second.GetProperty("audioMs").GetDouble(), second.GetProperty("modifiedTempo").GetDouble()));

        Assert.Equal(["b1 s1f7 slideTo9 linkNext gpSlide:shift", "b3 s1f9"], Notes(rows[1]));
        Assert.Equal(["b1 s2f5 gpSlide:inFromBelow"], Notes(rows[2]));

        var audio = tab.GetProperty("audio");
        Assert.Equal((4410L, 100.0, 2), (audio.GetProperty("framePadding").GetInt64(), audio.GetProperty("paddingMs").GetDouble(), audio.GetProperty("syncPoints").GetInt32()));
        Assert.True(audio.GetProperty("matchesSongAudio").GetBoolean());

        File.WriteAllBytes(song, [9, 9, 9]);
        Assert.False((await rig.ReadAsync("get_tab")).GetProperty("audio").GetProperty("matchesSongAudio").GetBoolean());
        rig.Chart.AudioFile = "";
        Assert.False((await rig.ReadAsync("get_tab")).GetProperty("audio").TryGetProperty("matchesSongAudio", out _), "no song audio, no comparison");
    }

    [Fact]
    public void The_slide_flag_names_cover_every_bit_guitar_pro_writes() =>
        Assert.Equal("shift,legato,outDown,outUp,inFromBelow,inFromAbove,pickScrapeDown,pickScrapeUp,256", GpTabReading.SlideNames(511));

    private static object AttachTab(ChartProposalFixture fixture, string path) =>
        new { projectRevision = fixture.Project.GetRevision(), steps = new[] { new { op = "attachTab", path } } };

    private static List<string?> Notes(JsonElement row) =>
        [.. Assert.Single(row.GetProperty("tracks").EnumerateArray()).GetProperty("notes").EnumerateArray().Select(n => n.GetString())];

    /// <summary><paramref name="measures" /> measures of 4/4 at 120 BPM, the first starting at <paramref name="startMs" />.</summary>
    private static ChartProposalFixture Song(int measures, double startMs)
    {
        var fixture = new ChartProposalFixture();
        var beats = fixture.Project.Beats;
        beats.Clear();
        for (var beat = 0; beat < measures * 4; beat++)
            beats.Add(new BeatMarker { Time = startMs + beat * 500, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        return fixture;
    }

    /// <summary>
    ///     Bar 1 at 100 BPM ramping (Linear) to 140 BPM halfway through bar 2; bar 2 a shift slide from fret 7 to 9; bar 3 in
    ///     3/4 with a slide in from below. Sync points on bars 1 and 3 (frames 48510 and 269010 over a padding of 4410, so 1 s
    ///     and 6 s into the audio file), and an audio track made from the file with SHA-1 <paramref name="audioSha1" />.
    /// </summary>
    private string WriteTimingTab(string audioSha1)
    {
        var gpif = $$"""
            <GPIF>
              <Score><Title>Timing Fixture</Title></Score>
              <MasterTrack><Tracks>0</Tracks><Automations>
                <Automation><Type>Tempo</Type><Linear>true</Linear><Bar>0</Bar><Position>0</Position><Value>100 2</Value></Automation>
                <Automation><Type>Tempo</Type><Linear>false</Linear><Bar>1</Bar><Position>0.5</Position><Value>140 2</Value></Automation>
                <Automation><Type>SyncPoint</Type><Bar>0</Bar><Position>0</Position><Value><BarIndex>0</BarIndex><BarOccurrence>0</BarOccurrence><ModifiedTempo>100</ModifiedTempo><OriginalTempo>100</OriginalTempo><FrameOffset>48510</FrameOffset></Value></Automation>
                <Automation><Type>SyncPoint</Type><Bar>2</Bar><Position>0</Position><Value><BarIndex>2</BarIndex><BarOccurrence>0</BarOccurrence><ModifiedTempo>140</ModifiedTempo><OriginalTempo>140</OriginalTempo><FrameOffset>269010</FrameOffset></Value></Automation>
              </Automations></MasterTrack>
              <BackingTrack><AssetId>0</AssetId><FramePadding>4410</FramePadding></BackingTrack>
              <Assets><Asset id="0"><OriginalFileSha1>{{audioSha1}}</OriginalFileSha1><EmbeddedFilePath>Content/Assets/audio.wav</EmbeddedFilePath></Asset></Assets>
              <Tracks>
                <Track id="0"><Name>Lead</Name>
                  <Staves><Staff><Properties>
                    <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                  </Properties></Staff></Staves>
                </Track>
              </Tracks>
              <MasterBars>
                <MasterBar><Time>4/4</Time><Bars>0</Bars></MasterBar>
                <MasterBar><Time>4/4</Time><Bars>1</Bars></MasterBar>
                <MasterBar><Time>3/4</Time><Bars>2</Bars></MasterBar>
              </MasterBars>
              <Bars>
                <Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar>
                <Bar id="1"><Voices>1 -1 -1 -1</Voices></Bar>
                <Bar id="2"><Voices>2 -1 -1 -1</Voices></Bar>
              </Bars>
              <Voices>
                <Voice id="0"><Beats>0</Beats></Voice>
                <Voice id="1"><Beats>1 2</Beats></Voice>
                <Voice id="2"><Beats>3</Beats></Voice>
              </Voices>
              <Beats>
                <Beat id="0"><Rhythm ref="0" /><Notes>0</Notes></Beat>
                <Beat id="1"><Rhythm ref="1" /><Notes>1</Notes></Beat>
                <Beat id="2"><Rhythm ref="1" /><Notes>2</Notes></Beat>
                <Beat id="3"><Rhythm ref="2" /><Notes>3</Notes></Beat>
              </Beats>
              <Notes>
                <Note id="0"><Properties><Property name="String"><String>0</String></Property><Property name="Fret"><Fret>3</Fret></Property></Properties></Note>
                <Note id="1"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>7</Fret></Property><Property name="Slide"><Flags>1</Flags></Property></Properties></Note>
                <Note id="2"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>9</Fret></Property></Properties></Note>
                <Note id="3"><Properties><Property name="String"><String>2</String></Property><Property name="Fret"><Fret>5</Fret></Property><Property name="Slide"><Flags>16</Flags></Property></Properties></Note>
              </Notes>
              <Rhythms>
                <Rhythm id="0"><NoteValue>Whole</NoteValue></Rhythm>
                <Rhythm id="1"><NoteValue>Half</NoteValue></Rhythm>
                <Rhythm id="2"><NoteValue>Half</NoteValue><AugmentationDot count="1" /></Rhythm>
              </Rhythms>
            </GPIF>
            """;
        var path = Path.Combine(_dir, "timing.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }

    /// <summary>
    ///     Bar 1 "Intro": a whole note with vibrato; bar 2 (played twice): two half notes; bar 3 "Chorus": a two-note chord.
    ///     The track starts on its first sound, "Clean", and switches to "Lead Dist" at bar 3.
    /// </summary>
    private string WriteTab()
    {
        const string gpif = """
            <GPIF>
              <Score><Title>Tab Fixture</Title></Score>
              <MasterTrack><Tracks>0</Tracks></MasterTrack>
              <Tracks>
                <Track id="0"><Name>Lead</Name>
                  <Staves><Staff><Properties>
                    <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                  </Properties></Staff></Staves>
                  <Sounds><Sound><Name>Clean</Name></Sound><Sound><Name>Lead Dist</Name></Sound></Sounds>
                  <Automations><Automation><Type>Sound</Type><Bar>2</Bar><Position>0</Position><Value>x;Lead Dist;User</Value></Automation></Automations>
                </Track>
              </Tracks>
              <MasterBars>
                <MasterBar><Time>4/4</Time><Section><Text>Intro</Text></Section><Bars>0</Bars></MasterBar>
                <MasterBar><Time>4/4</Time><Repeat start="true" end="true" count="2" /><Bars>1</Bars></MasterBar>
                <MasterBar><Time>4/4</Time><Section><Text>Chorus</Text></Section><Bars>2</Bars></MasterBar>
              </MasterBars>
              <Bars>
                <Bar id="0"><Voices>0 -1 -1 -1</Voices></Bar>
                <Bar id="1"><Voices>1 -1 -1 -1</Voices></Bar>
                <Bar id="2"><Voices>2 -1 -1 -1</Voices></Bar>
              </Bars>
              <Voices>
                <Voice id="0"><Beats>0</Beats></Voice>
                <Voice id="1"><Beats>1 2</Beats></Voice>
                <Voice id="2"><Beats>3</Beats></Voice>
              </Voices>
              <Beats>
                <Beat id="0"><Rhythm ref="0" /><Notes>0</Notes></Beat>
                <Beat id="1"><Rhythm ref="1" /><Notes>1</Notes></Beat>
                <Beat id="2"><Rhythm ref="1" /><Notes>2</Notes></Beat>
                <Beat id="3"><Rhythm ref="0" /><Notes>3 4</Notes></Beat>
              </Beats>
              <Notes>
                <Note id="0"><Vibrato>Slight</Vibrato><Properties><Property name="String"><String>2</String></Property><Property name="Fret"><Fret>5</Fret></Property></Properties></Note>
                <Note id="1"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>7</Fret></Property></Properties></Note>
                <Note id="2"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>9</Fret></Property></Properties></Note>
                <Note id="3"><Properties><Property name="String"><String>0</String></Property><Property name="Fret"><Fret>3</Fret></Property></Properties></Note>
                <Note id="4"><Properties><Property name="String"><String>1</String></Property><Property name="Fret"><Fret>5</Fret></Property></Properties></Note>
              </Notes>
              <Rhythms>
                <Rhythm id="0"><NoteValue>Whole</NoteValue></Rhythm>
                <Rhythm id="1"><NoteValue>Half</NoteValue></Rhythm>
              </Rhythms>
            </GPIF>
            """;
        var path = Path.Combine(_dir, "tab.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }
}
