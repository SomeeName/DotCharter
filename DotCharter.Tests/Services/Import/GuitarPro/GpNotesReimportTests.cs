using System.IO.Compression;
using System.Text;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tests.Services.Editing.Maintenance;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.Services.Import.GuitarPro;

/// <summary>
///     #1570: a Guitar Pro track imported again into a charted arrangement replaces only its notes and chords.
///     Sections, phrases, tones and ignored findings stay; hand shapes and hand positions stay over unchanged notes;
///     the report names the spots where a kept marker no longer fits; and the whole replace is one undo step.
/// </summary>
public sealed class GpNotesReimportTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("dotcharter-gpreimport-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_tempDir);

    /// <summary>Six 4/4 bars on string 2: bar N a whole note at fret 3 + N, except the changed spots of the second
    ///     version (bar 3 at fret 10), and bar 5, two half notes in the first version and one whole note in the second.</summary>
    private string WriteScore(bool changed)
    {
        var (masterBars, barXml, voices, beats, notes) = (new StringBuilder(), new StringBuilder(), new StringBuilder(), new StringBuilder(),
            new StringBuilder());
        var (noteId, beatId) = (0, 0);
        for (var i = 0; i < 6; i++)
        {
            masterBars.Append($"<MasterBar><Time>4/4</Time><Bars>{i}</Bars></MasterBar>");
            barXml.Append($"<Bar id=\"{i}\"><Voices>{i} -1 -1 -1</Voices></Bar>");
            var fret = changed && i == 2 ? 10 : 3 + i;
            var rhythms = !changed && i == 4 ? new[] { 1, 1 } : [0];
            var ids = new List<int>();
            foreach (var rhythm in rhythms)
            {
                notes.Append($"<Note id=\"{noteId}\"><Properties><Property name=\"String\"><String>2</String></Property>" +
                             $"<Property name=\"Fret\"><Fret>{fret}</Fret></Property></Properties></Note>");
                beats.Append($"<Beat id=\"{beatId}\"><Rhythm ref=\"{rhythm}\" /><Notes>{noteId++}</Notes></Beat>");
                ids.Add(beatId++);
            }

            voices.Append($"<Voice id=\"{i}\"><Beats>{string.Join(' ', ids)}</Beats></Voice>");
        }

        var gpif = $"""
            <GPIF>
              <Score><Title>Reimport Fixture</Title></Score>
              <MasterTrack>
                <Tracks>0</Tracks>
                <Automations>
                  <Automation><Type>Tempo</Type><Bar>0</Bar><Position>0</Position><Value>120 2</Value></Automation>
                </Automations>
              </MasterTrack>
              <Tracks>
                <Track id="0"><Name>Lead</Name><Staves><Staff><Properties>
                  <Property name="Tuning"><Pitches>40 45 50 55 59 64</Pitches></Property>
                </Properties></Staff></Staves></Track>
              </Tracks>
              <MasterBars>{masterBars}</MasterBars>
              <Bars>{barXml}</Bars>
              <Voices>{voices}</Voices>
              <Beats>{beats}</Beats>
              <Notes>{notes}</Notes>
              <Rhythms><Rhythm id="0"><NoteValue>Whole</NoteValue></Rhythm><Rhythm id="1"><NoteValue>Half</NoteValue></Rhythm></Rhythms>
            </GPIF>
            """;
        var path = Path.Combine(_tempDir, $"fixture-{Guid.NewGuid():N}.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }

    private static GpImportResult Parse(string path) =>
        new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(path, [0], GpImportSettings.FromConfig(new FakeConfigurationService().LoadAppConfig()));

    private static FractionalPosition Beat(int beat) => new(beat);

    /// <summary>
    ///     The harness's arrangement charted from the first version of the tab, then given what a charter adds: sections
    ///     and phrases at measures 1, 3 and 5 plus a phrase in the middle of measure 5, a tone change, an ignored finding,
    ///     a hand shape over measures 1, 3 and 5, and hand positions at measures 1, 3 and 4.
    /// </summary>
    private (ChartPowerToolsTests.Harness H, GpImportApplier Applier) ChartedHarness()
    {
        var h = new ChartPowerToolsTests.Harness();
        var arrangement = h.State.ActiveArrangement!;
        var level = h.State.ActiveLevel!;
        var config = new FakeConfigurationService();
        level.Notes.Clear();
        var first = GpNotesReimport.Prepare(h.State.ActiveProject!, Parse(WriteScore(changed: false)), 0, config.LoadAppConfig())!;
        GpNotesReimport.Replace(FixedChordNamingPolicy.Default, h.State.ActiveProject!, arrangement, first);
        level.HandShapes.Clear();
        level.Anchors.Clear();

        foreach (var (beat, name) in new[] { (0, "intro"), (8, "verse"), (16, "chorus") })
            arrangement.EventPoints.Add(new EventPoint { Position = Beat(beat), Section = name, Phrase = name });
        arrangement.EventPoints.Add(new EventPoint { Position = Beat(18), Phrase = "turn" });
        arrangement.ToneChanges.Add(new ToneChange { Position = Beat(8), ToneName = "Clean" });
        h.State.ActiveProject!.IgnoredFindings.Add(new IgnoredFinding("D11", "kept on purpose", arrangement.Name));
        foreach (var beat in new[] { 0, 8, 16 })
            level.HandShapes.Add(new HandShape { Position = Beat(beat), EndPosition = Beat(beat + 4), Name = $"shape {beat}" });
        level.Anchors.Add(new FretAnchor(Beat(0), 3));
        level.Anchors.Add(new FretAnchor(Beat(8), 5));
        level.Anchors.Add(new FretAnchor(Beat(12), 6));

        var transport = new TransportViewModel(new FakeAudioPlaybackService(), h.State, config, FakeLocalization.KeysOnly());
        var applier = new GpImportApplier(h.State, h.Editor, transport, config, h.Maintenance, new FakeAppLogger(),
            FakeLocalization.English(), FixedChordNamingPolicy.Default);
        return (h, applier);
    }

    private static void Reimport(GpImportApplier applier, Arrangement target, string path) =>
        applier.Apply(GpImportMode.ReplaceNotes, path, [new GpTrackTarget(0, "Lead", target)], Parse(path), null, false);

    private static string Describe(ChartProject project)
    {
        var arrangement = project.Arrangements[0];
        var level = arrangement.Levels[0];
        return string.Join("\n", level.Notes.Select(n => $"N {n.Position} s{n.StringIndex} f{n.Fret} {n.Sustain}")
            .Concat(level.HandShapes.Select(s => $"S {s.Position}-{s.EndPosition} {s.Name}"))
            .Concat(level.Anchors.Select(a => $"A {a.Position} f{a.Fret} w{a.Width}"))
            .Concat(arrangement.EventPoints.Select(e => $"E {e.Position} {e.Section}/{e.Phrase}"))
            .Concat(arrangement.ToneChanges.Select(t => $"T {t.Position} {t.ToneName}"))
            .Concat(project.IgnoredFindings.Select(f => $"I {f.Code} {f.Subject}")));
    }

    [Fact]
    public void A_reimport_with_changed_bars_keeps_structure_tones_and_the_hand_shapes_of_unchanged_bars()
    {
        var (h, applier) = ChartedHarness();
        var project = h.State.ActiveProject!;
        var arrangement = h.State.ActiveArrangement!;
        var level = h.State.ActiveLevel!;
        var events = arrangement.EventPoints.Select(e => $"{e.Position} {e.Section}/{e.Phrase}").ToList();
        var keptShape = level.HandShapes[0];
        var keptAnchor = level.Anchors[0];

        Reimport(applier, arrangement, WriteScore(changed: true));

        // The notes are the new tab's: bar 3 now at fret 10, bar 5 one note.
        Assert.Contains(level.Notes, n => n.Position == Beat(8) && n.Fret == 10);
        Assert.Single(level.Notes, n => n.Position >= Beat(16) && n.Position < Beat(20));
        Assert.Equal(events, arrangement.EventPoints.Select(e => $"{e.Position} {e.Section}/{e.Phrase}"));
        Assert.Equal("Clean", Assert.Single(arrangement.ToneChanges).ToneName);
        Assert.Single(project.IgnoredFindings);

        // Measure 1 did not change: its hand shape and hand position are the charter's own objects.
        Assert.Contains(keptShape, level.HandShapes);
        Assert.Contains(keptAnchor, level.Anchors);
        Assert.Contains(level.HandShapes, s => s.Name == "shape 0");
        Assert.DoesNotContain(level.HandShapes, s => s.Name is "shape 8" or "shape 16");
        Assert.DoesNotContain(level.Anchors, a => a.Fret == 5 && a.Position == Beat(8));
    }

    [Fact]
    public void The_report_names_a_phrase_now_starting_mid_note_and_a_hand_shape_over_changed_notes()
    {
        var (h, applier) = ChartedHarness();

        Reimport(applier, h.State.ActiveArrangement!, WriteScore(changed: true));

        var spots = applier.LastReimport!.Spots;
        Assert.Contains(spots, s => s.Kind == GpReimportSpotKind.PhraseMidNote && s.Position == Beat(18) && s.Measure == 5);
        Assert.DoesNotContain(spots, s => s.Kind == GpReimportSpotKind.PhraseMidNote && s.Position != Beat(18));
        Assert.Contains(spots, s => s.Kind == GpReimportSpotKind.HandShapeOverChangedNotes && s.Measure == 3);
        Assert.Contains(spots, s => s.Kind == GpReimportSpotKind.HandShapeOverChangedNotes && s.Measure == 5);
        Assert.DoesNotContain(spots, s => s.Measure == 1);
        Assert.Contains("5", h.State.MainDisplayMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void One_undo_restores_notes_markers_and_structure()
    {
        var (h, applier) = ChartedHarness();
        var before = Describe(h.State.ActiveProject!);
        Assert.False(h.History.CanUndo);

        Reimport(applier, h.State.ActiveArrangement!, WriteScore(changed: true));
        Assert.NotEqual(before, Describe(h.State.ActiveProject!));

        h.History.Undo();

        Assert.False(h.History.CanUndo, "the re-import must be exactly one undo step");
        Assert.Equal(before, Describe(h.State.ActiveProject!));
    }

    [Fact]
    public void Easier_levels_follow_the_new_tab_and_one_undo_brings_them_back()
    {
        var (h, applier) = ChartedHarness();
        var arrangement = h.State.ActiveArrangement!;
        Assert.True(new LevelGenerationService(FixedChordNamingPolicy.Default).TryGenerate(arrangement, 3, h.State.ActiveProject!.Beats));
        string AllLevels() => string.Join("\n", arrangement.Levels.Select((l, i) =>
            $"L{i}: " + string.Join(",", l.Notes.Select(n => $"{n.Position}/{n.Fret}"))));
        var before = AllLevels();
        Assert.Contains(arrangement.Levels, l => l.Notes.Any(n => n.Position == Beat(8) && n.Fret == 5));

        Reimport(applier, arrangement, WriteScore(changed: true));

        Assert.Equal(3, arrangement.Levels.Count);
        foreach (var level in arrangement.Levels)
            Assert.DoesNotContain(level.Notes, n => n.Position == Beat(8) && n.Fret == 5);
        Assert.Contains(ChartLevels.Hardest(arrangement)!.Notes, n => n.Position == Beat(8) && n.Fret == 10);
        Assert.Contains("2 easier levels were rebuilt", string.Join("\n", applier.LastReimport!.Lines()), StringComparison.Ordinal);

        h.History.Undo();

        Assert.Equal(before, AllLevels());
    }

    [Fact]
    public void The_mcp_step_replaces_notes_in_one_proposal_and_lists_the_spots()
    {
        var (h, _) = ChartedHarness();
        var project = h.State.ActiveProject!;
        var before = Describe(project);
        var step = new ImportGuitarProStep(WriteScore(changed: true), [0], false, new FakeConfigurationService().LoadAppConfig(),
            Into: new ChartArrangementTarget(0, project.Arrangements[0].Name));

        var plan = new ImportGuitarProStepPlanner(FixedChordNamingPolicy.Default).Plan(project, step);

        Assert.Null(plan.Rejection);
        Assert.Contains(plan.Notes, n => n.Contains("measure 5: a phrase", StringComparison.Ordinal));
        Assert.Equal(before, Describe(project));
        plan.Action!.Execute();
        Assert.Contains(project.Arrangements[0].Levels[0].Notes, n => n.Position == Beat(8) && n.Fret == 10);
        Assert.Contains(project.Arrangements[0].Levels[0].HandShapes, s => s.Name == "shape 0");
        plan.Action.Undo();
        Assert.Equal(before, Describe(project));
    }
}
