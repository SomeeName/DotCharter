using System.Text.Json;
using System.Xml.Linq;
using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.Export;
using DotCharter.Services.Export.DlcBuilder;
using DotCharter.Services.Export.DynamicDifficulty;
using DotCharter.Services.Infrastructure.Documents;
using DotCharter.Services.Parsing;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Parsing.Xml;
using DotCharter.Services.Parsing.Xml.Song;
using DotCharter.Tests.Services.Export.Rsxr;
using DotCharter.Tone.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Services.Export;

/// <summary>
///     #1155: "Hardest level only" writes one level with every note to the DTRS XML folder and the
///     DLC Builder project, from a copy, and never reaches a package.
/// </summary>
public sealed class HardestLevelExportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-hardest-").FullName;
    private readonly FakeAppLogger _logger = new();

    public void Dispose() => BestEffortDelete.Directory(_dir);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_phrase_comes_from_its_own_hardest_level(bool fixes)
    {
        var project = Ladder();
        var before = Snapshot(project);

        var song = Bundle(project, new AppConfig { ExportXmlHardestLevelOnly = true, ExportApplyDlcBuilderFixes = fixes });

        var level = Assert.Single(song.Element("levels")!.Elements("level"));
        Assert.Equal("0", (string)level.Attribute("difficulty")!);
        Assert.All(song.Element("phrases")!.Elements("phrase"), p => Assert.Equal("0", (string)p.Attribute("maxDifficulty")!));
        Assert.All(song.Descendants("heroLevel"), h => Assert.Equal("0", (string)h.Attribute("difficulty")!));
        var read = new RsXmlSongReader().ReadDocument(new XDocument(song), "back").Arrangements[0];
        // The verse tops out at level 1 (four notes), the chorus at level 2 (four others).
        Assert.Equal([5, 5, 7, 7, 12, 12, 14, 14], Assert.Single(read.Levels).Notes.Select(n => n.Fret));
        Assert.Equal(before, Snapshot(project));
    }

    /// <summary>A chart with 27 levels while every phrase says its highest level is 0.</summary>
    [Fact]
    public void The_hardest_notes_are_written_when_every_phrase_says_its_maximum_is_zero()
    {
        var project = Beats();
        var lead = Lead(6);
        for (var j = 0; j < 27; j++) lead.Levels.Add(Level(j, [.. Enumerable.Range(0, j + 1).Select(i => (4 + i, 5))]));
        foreach (var (beat, name) in new[] { (0, "COUNT"), (4, "verse"), (16, "chorus"), (34, "END") })
        {
            lead.EventPoints.Add(new EventPoint { Position = Beat(beat), Phrase = name });
            lead.PhraseInfos[name] = new PhraseInfo(0, false);
        }

        project.Arrangements.Add(lead);

        var song = Bundle(project, new AppConfig { ExportXmlHardestLevelOnly = true });

        var read = new RsXmlSongReader().ReadDocument(new XDocument(song), "back").Arrangements[0];
        Assert.Equal(27, Assert.Single(read.Levels).Notes.Count);
    }

    /// <summary>The shape of a real package: level 0 holds the full chart, levels 1 to 25 are a
    /// leftover sparse ladder that is empty from level 19 in the verse, and level 26 may be full again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_note_is_written_when_level_0_is_full_under_a_sparse_ladder(bool fullTop)
    {
        var project = Beats();
        var lead = Lead(6);
        var full = Enumerable.Range(4, 24).Select(beat => (beat, 5)).ToArray();
        lead.Levels.Add(Level(0, full));
        for (var j = 1; j <= 25; j++) lead.Levels.Add(Level(j, [.. full.Where(n => (n.beat + j) % 3 == 0 && (n.beat >= 16 || j < 19))]));
        if (fullTop) lead.Levels.Add(Level(26, full));
        foreach (var (beat, name) in new[] { (0, "COUNT"), (4, "verse"), (16, "chorus"), (34, "END") })
        {
            lead.EventPoints.Add(new EventPoint { Position = Beat(beat), Phrase = name });
            lead.PhraseInfos[name] = new PhraseInfo(0, false);
        }

        project.Arrangements.Add(lead);

        var song = Bundle(project, new AppConfig { ExportXmlHardestLevelOnly = true });

        var read = new RsXmlSongReader().ReadDocument(new XDocument(song), "back").Arrangements[0];
        Assert.Equal(full.Select(n => Beat(n.beat)), Assert.Single(read.Levels).Notes.Select(n => n.Position));
    }

    [Fact]
    public void Off_keeps_every_level_of_the_chart()
    {
        var song = Bundle(Ladder(), new AppConfig());

        Assert.Equal(3, song.Element("levels")!.Elements("level").Count());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_single_level_chart_gets_generated_levels_only_with_the_option_off(bool hardestOnly)
    {
        var project = SingleLevel();

        var song = Bundle(project, new AppConfig { ExportXmlHardestLevelOnly = hardestOnly });

        var levels = song.Element("levels")!.Elements("level").ToList();
        Assert.Equal(hardestOnly, levels.Count == 1);
        var read = new RsXmlSongReader().ReadDocument(new XDocument(song), "back").Arrangements[0];
        var top = read.Levels.MaxBy(l => l.DifficultyIndex)!;
        if (hardestOnly) Assert.Equal(project.Arrangements[0].Levels[0].Notes.Count, top.Notes.Count);
        Assert.Single(project.Arrangements[0].Levels);
    }

    [Fact]
    public void A_link_whose_note_is_not_in_the_merged_level_is_cleared_and_one_that_lands_is_kept()
    {
        var source = Ladder().Arrangements[0];
        // The verse's last note (level 1) is linked over the border. Level 1 lands on string 2 at the
        // chorus; level 2, where the chorus comes from, plays that string only later.
        var verse = source.Levels[1].Notes.Last(n => n.Position < Beat(8));
        verse.Sustain = Beat(8) - verse.Position;
        verse.LinkNext = true;
        var early = source.Levels[1].Notes[0];
        early.Sustain = source.Levels[1].Notes[1].Position - early.Position;
        early.LinkNext = true;
        source.Levels[1].Notes.Add(new GuitarNote { Position = Beat(8), StringIndex = 2, Fret = 7 });
        source.Levels[2].Notes.RemoveAt(0);
        var copy = ChartProjectCloner.CloneArrangement(source);

        HardestLevelCopy.Reduce(source, copy);

        var merged = Assert.Single(copy.Levels);
        Assert.False(merged.Notes.Single(n => n.Position == verse.Position).LinkNext);
        Assert.True(merged.Notes.Single(n => n.Position == early.Position).LinkNext);
        Assert.True(verse.LinkNext);
    }

    [Fact]
    public void A_link_over_the_border_that_meets_its_note_survives()
    {
        var source = Ladder().Arrangements[0];
        var verse = source.Levels[1].Notes.Last(n => n.Position < Beat(8));
        verse.Sustain = Beat(8) - verse.Position;
        verse.LinkNext = true;
        var copy = ChartProjectCloner.CloneArrangement(source);

        HardestLevelCopy.Reduce(source, copy);

        Assert.True(Assert.Single(copy.Levels).Notes.Single(n => n.Position == verse.Position).LinkNext);
    }

    [Fact]
    public void The_hand_position_and_the_hand_shape_of_the_next_phrase_start_at_the_border()
    {
        var source = Ladder().Arrangements[0];
        source.ChordTemplates.Add(new ChordTemplate { Id = 0, Name = "A" });
        source.ChordTemplates.Add(new ChordTemplate { Id = 1, Name = "B" });
        source.Levels[1].Anchors.Clear();
        source.Levels[1].Anchors.Add(new FretAnchor(Beat(0), 5));
        source.Levels[1].HandShapes.Add(new HandShape { Position = Beat(6), EndPosition = Beat(10), TemplateId = 0 });
        source.Levels[2].Anchors.Clear();
        source.Levels[2].Anchors.Add(new FretAnchor(Beat(4), 12));
        source.Levels[2].HandShapes.Add(new HandShape { Position = Beat(7), EndPosition = Beat(11), TemplateId = 1 });

        Assert.True(new LevelSquashService().TrySquash(source));

        var merged = Assert.Single(source.Levels);
        Assert.Equal([(Beat(0), 5), (Beat(8), 12)], merged.Anchors.Select(a => (a.Position, a.Fret)));
        Assert.Equal([(Beat(6), Beat(8), 0), (Beat(8), Beat(11), 1)],
            merged.HandShapes.Select(h => (h.Position, h.EndPosition, h.TemplateId)));
    }

    [Fact]
    public void Notes_before_the_first_phrase_that_only_the_hardest_level_plays_are_kept()
    {
        var source = Ladder().Arrangements[0];
        source.PhraseIterations.Clear();
        source.Phrases.Clear();
        source.EventPoints.Clear();
        source.EventPoints.Add(new EventPoint { Position = Beat(8), Phrase = "chorus" });

        Assert.True(new LevelSquashService().TrySquash(source));

        Assert.Contains(Assert.Single(source.Levels).Notes, n => n.Position < Beat(8));
    }

    [Fact]
    public void The_dialogs_project_names_the_one_level_xml_and_the_vocals_are_written_as_before()
    {
        var project = Ladder();
        var track = new VocalTrack();
        var line = new LyricPhrase { Position = Beat(2), EndPosition = Beat(3) };
        line.Lyrics.Add(new LyricEvent { Text = "la", Position = Beat(2), EndPosition = Beat(3) });
        track.Phrases.Add(line);
        project.VocalTracks.Add(track);

        var off = Export(project, false);
        var vocalsOff = VocalsXml(off);
        var on = Export(project, true);

        Assert.Equal(vocalsOff, VocalsXml(on));
        Assert.Contains("la", vocalsOff);
        using var json = JsonDocument.Parse(File.ReadAllText(on));
        var xml = json.RootElement.GetProperty("Arrangements").EnumerateArray()
            .Single(a => a.GetProperty("Case").GetString() == "Instrumental").GetProperty("Fields")[0].GetProperty("XML").GetString()!;
        var song = XDocument.Load(Path.Combine(Path.GetDirectoryName(on)!, xml)).Root!;
        Assert.Single(song.Element("levels")!.Elements("level"));
        Assert.Equal(3, project.Arrangements[0].Levels.Count);
    }

    [Fact]
    public void An_arrangement_xml_the_charter_saves_keeps_all_its_levels()
    {
        var path = Path.Combine(_dir, "lead.xml");

        Documents(new AppConfig { ExportXmlHardestLevelOnly = true }).SaveChart(path, Ladder());

        Assert.Equal(3, XDocument.Load(path).Root!.Element("levels")!.Elements("level").Count());
    }

    [Fact]
    public void A_vocal_arrangement_is_left_alone()
    {
        var source = Ladder().Arrangements[0];
        source.ArrangementType = ArrangementType.Vocal;

        HardestLevelCopy.Reduce(source, source);

        Assert.Equal(3, source.Levels.Count);
    }

    /// <summary>The steps every package caller asks for, on a real package, with the option on.</summary>
    [Theory]
    [InlineData(ExportPlatform.Pc, 6)]
    [InlineData(ExportPlatform.Mac, 6)]
    [InlineData(ExportPlatform.Pc, 7)]
    public async Task A_package_of_a_single_level_chart_has_generated_levels(ExportPlatform platform, int strings)
    {
        // A Mac package is always encrypted, so it needs keys (made-up ones).
        var mac = platform == ExportPlatform.Mac;
        using var keys = mac ? TestRocksmithKeys.UseSynthetic() : TestRocksmithKeys.UseNoKeys();
        var project = SingleLevel(strings);
        var audio = Path.Combine(_dir, "audio.wem");
        File.WriteAllBytes(audio, new byte[4000]);

        var result = await new RocksmithPackageBuilder(_logger).BuildPsarcAsync(ChartProjectCloner.Clone(project), new RocksmithBuildOptions
        {
            OutputPath = Path.Combine(_dir, "song_p.psarc"), AudioPath = audio, PreviewAudioPath = audio, DlcKey = "HardestOnly",
            SongLengthMs = project.Beats[^1].Time, IncludeVocals = false, PlainPackage = !mac, Platform = platform,
            DlcBuilderSteps = DlcBuilderSteps.FromConfig(new AppConfig { ExportXmlHardestLevelOnly = true })
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(_logger.Snapshot(), e => e.Message.Contains("generated dynamic difficulty", StringComparison.Ordinal));
        if (!mac) Assert.True(MaxPhraseDifficulty(result.PsarcPath) > 0);
    }

    internal static int MaxPhraseDifficulty(string package) =>
        RsxrTestSupport.Entries(package).Where(e => e.Key.EndsWith(".json", StringComparison.Ordinal))
            .Min(e => JsonDocument.Parse(e.Value).RootElement.GetProperty("Entries").EnumerateObject().Single().Value
                .GetProperty("Attributes").GetProperty("MaxPhraseDifficulty").GetInt32());

    private static FractionalPosition Beat(int beat) => new(beat);

    /// <summary>Three levels. The verse (beats 0-7) tops out at level 1, the chorus (8-15) at level 2.</summary>
    private static ChartProject Ladder()
    {
        var project = Beats();
        var lead = Lead(6);
        lead.Levels.Add(Level(0, (0, 5), (8, 12)));
        lead.Levels.Add(Level(1, (0, 5), (2, 5), (4, 7), (6, 7), (8, 12), (12, 14)));
        lead.Levels.Add(Level(2, (8, 12), (10, 12), (12, 14), (14, 14)));
        lead.EventPoints.Add(new EventPoint { Position = Beat(0), Phrase = "verse" });
        lead.EventPoints.Add(new EventPoint { Position = Beat(8), Phrase = "chorus" });
        lead.PhraseInfos["verse"] = new PhraseInfo(1, false);
        lead.PhraseInfos["chorus"] = new PhraseInfo(2, false);
        project.Arrangements.Add(lead);
        return project;
    }

    internal static ChartProject SingleLevel(int strings = 6)
    {
        var project = Beats();
        var lead = Lead(strings);
        var level = new ChartLevel { DifficultyIndex = 0 };
        for (var i = 0; i < 56; i++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(i / 2, new Fraction(i % 2, 2)), StringIndex = i % 3, Fret = 5 + i % 4 });
        level.Anchors.Add(new FretAnchor(Beat(0), 5));
        lead.Levels.Add(level);
        project.Arrangements.Add(lead);
        return project;
    }

    private static ChartProject Beats()
    {
        var project = new ChartProject { Bpm = 120, AudioFileName = "song.wav" };
        project.Chart.SongName = "Song";
        project.Chart.Artist = "Artist";
        for (var i = 0; i < 40; i++) project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 });
        return project;
    }

    private static Arrangement Lead(int strings)
    {
        var lead = new Arrangement { ArrangementType = ArrangementType.Lead, Name = "Lead", StringCount = strings };
        for (var i = 0; i < strings; i++) lead.TuningPitches.Add(new TuningOffset(0));
        return lead;
    }

    private static ChartLevel Level(int difficulty, params (int Beat, int Fret)[] notes)
    {
        var level = new ChartLevel { DifficultyIndex = difficulty };
        foreach (var (beat, fret) in notes) level.Notes.Add(new GuitarNote { Position = Beat(beat), StringIndex = 2, Fret = fret });
        level.Anchors.Add(new FretAnchor(Beat(notes[0].Beat), notes[0].Fret));
        return level;
    }

    private static string Snapshot(ChartProject project) =>
        new RsXmlSongWriter().Write(ChartProjectCloner.Clone(project)).ToString() +
        string.Join(',', project.Arrangements[0].PhraseInfos.Select(p => $"{p.Key}={p.Value.MaxDifficulty}"));

    private XElement Bundle(ChartProject project, AppConfig config)
    {
        var projectPath = Path.Combine(_dir, "song.dcproj");
        Documents(config).SaveDlcBuilderXmlBundle(projectPath, project);
        return XDocument.Load(Path.Combine(DlcBuilderBundle.DirectoryFor(projectPath), project.ArrangementFiles[0])).Root!;
    }

    private string Export(ChartProject project, bool hardestOnly)
    {
        // The setting says the opposite: the dialog's box decides.
        var config = new AppConfig { ExportXmlHardestLevelOnly = !hardestOnly };
        var folder = Directory.CreateDirectory(Path.Combine(_dir, hardestOnly ? "on" : "off")).FullName;
        return new DlcBuilderProjectWriter(Documents(config), new FakeConfigurationService { AppConfig = config }, _logger)
            .Write(folder, ChartProjectCloner.Clone(project), new DlcBuilderProjectSources("", "", null, false, hardestOnly)).Project;
    }

    private static string VocalsXml(string rs2dlc) => File.ReadAllText(Directory
        .EnumerateFiles(Path.Combine(Path.GetDirectoryName(rs2dlc)!, DlcBuilderBundle.DirectoryName), "*ocals*.xml").Single());

    private ProjectDocumentService Documents(AppConfig config)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppLogger>(_logger);
        services.AddKeyedTransient<IChartSerializer, RscpChartSerializer>("rscp");
        services.AddKeyedTransient<IChartSerializer, XmlChartSerializer>("xml");
        services.AddSingleton<IConfigurationService>(new FakeConfigurationService { AppConfig = config });
        return new ProjectDocumentService(services.BuildServiceProvider(), _logger);
    }
}
