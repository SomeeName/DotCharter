using System.IO.Compression;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.Tests.Services.Editing.Maintenance;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Import.GuitarPro;

/// <summary>
///     #1202: "replace measures [from] to [to] of the current arrangement". The tab's bars go onto the
///     chart's measures of the same number, on the chart's own tempo map; inside the range the notes,
///     chords, hand shapes and hand positions become the tab's, everything outside stays exactly as it
///     was, and the whole import is one undo step. A range past the end of the tab or the chart is
///     refused without touching anything.
/// </summary>
public sealed class GpMeasureRangeImportTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("dotcharter-gprange-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_tempDir);

    /// <summary>
    ///     <paramref name="bars" /> 4/4 bars, one whole note each on the third string at fret 3 + bar,
    ///     except the third bar, which is a two-string grip at fret 9.
    /// </summary>
    private string WriteScore(int bars)
    {
        var masterBars = new StringBuilder();
        var barXml = new StringBuilder();
        var voices = new StringBuilder();
        var beats = new StringBuilder();
        var notes = new StringBuilder();
        var noteId = 0;
        for (var i = 0; i < bars; i++)
        {
            masterBars.Append($"<MasterBar><Time>4/4</Time><Bars>{i}</Bars></MasterBar>");
            barXml.Append($"<Bar id=\"{i}\"><Voices>{i} -1 -1 -1</Voices></Bar>");
            voices.Append($"<Voice id=\"{i}\"><Beats>{i}</Beats></Voice>");
            var ids = new List<int>();
            foreach (var (stringIndex, fret) in i == 2 ? new[] { (2, 9), (3, 9) } : [(2, 3 + i)])
            {
                notes.Append($"<Note id=\"{noteId}\"><Properties><Property name=\"String\"><String>{stringIndex}</String></Property>" +
                             $"<Property name=\"Fret\"><Fret>{fret}</Fret></Property></Properties></Note>");
                ids.Add(noteId++);
            }

            beats.Append($"<Beat id=\"{i}\"><Rhythm ref=\"0\" /><Notes>{string.Join(' ', ids)}</Notes></Beat>");
        }

        var gpif = $"""
            <GPIF>
              <Score><Title>Range Fixture</Title></Score>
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
              <Rhythms><Rhythm id="0"><NoteValue>Whole</NoteValue></Rhythm></Rhythms>
            </GPIF>
            """;
        var path = Path.Combine(_tempDir, $"fixture-{Guid.NewGuid():N}.gp");
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("Content/score.gpif").Open(), Encoding.UTF8);
        writer.Write(gpif);
        return path;
    }

    /// <summary>
    ///     The harness's eight 4/4 measures, charted: a fret-1 note on every downbeat, a grip with its
    ///     shape in measure 2 (ending exactly where measure 3 starts) and in measure 5 (starting exactly
    ///     where measure 4 ends), and hand positions at measures 1, 3, 4 and 5.
    /// </summary>
    private static (ChartPowerToolsTests.Harness H, GpImportApplier Applier) ChartedHarness()
    {
        var h = new ChartPowerToolsTests.Harness();
        var arrangement = h.State.ActiveArrangement!;
        var level = h.State.ActiveLevel!;
        level.Notes.Clear();
        arrangement.ChordTemplates.Add(new ChordTemplate
        {
            Id = 0, Name = "Chart grip", Frets = { [0] = 1, [1] = 3 }, Fingers = { [0] = 1, [1] = 3 }, GhostMask = 0b10
        });
        for (var measure = 0; measure < 8; measure++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(measure * 4), StringIndex = 5, Fret = 1 });
        foreach (var beat in new[] { 4, 16 })
        {
            level.Chords.Add(new Chord { Position = new FractionalPosition(beat + 1), TemplateId = 0 });
            level.HandShapes.Add(new HandShape
            {
                Position = new FractionalPosition(beat), EndPosition = new FractionalPosition(beat + 4), TemplateId = 0, Name = "Chart grip",
                GhostMask = 0b10
            });
        }

        level.Anchors.Add(new FretAnchor(new FractionalPosition(0), 1));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(8), 20));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(12), 15));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(16), 12, 5));

        var config = new FakeConfigurationService();
        var transport = new TransportViewModel(new FakeAudioPlaybackService(), h.State, config, FakeLocalization.KeysOnly());
        var applier = new GpImportApplier(h.State, h.Editor, transport, config, h.Maintenance, new FakeAppLogger(),
            FakeLocalization.English(), FixedChordNamingPolicy.Default);
        return (h, applier);
    }

    private static GpImportResult Parse(string path) =>
        new GpImporter(TestChordNaming.Policy).ImportTracksWithMetadata(path, [0], GpImportSettings.FromConfig(new FakeConfigurationService().LoadAppConfig()));

    private static void ApplyRange(GpImportApplier applier, string path, int from, int to) =>
        applier.Apply(GpImportMode.ReplaceMeasures, path, [new GpTrackTarget(0, "Lead", null)], Parse(path), null, false,
            new GpMeasureRange(from, to));

    private static string Describe(ChartLevel level, Func<FractionalPosition, bool> keep, Arrangement arrangement)
    {
        string Template(int id) => arrangement.FindChordTemplate(id) is { } t
            ? $"{t.GetTemplateFrets()}/{t.GetTemplateFingers()}/g{t.GhostMask}/{t.Name}"
            : "none";

        return string.Join("\n", level.Notes.Where(n => keep(n.Position)).Select(n => $"N {n.Position} s{n.StringIndex} f{n.Fret} {n.Sustain}")
            .Concat(level.Chords.Where(c => keep(c.Position)).Select(c => $"C {c.Position} {Template(c.TemplateId)}"))
            .Concat(level.HandShapes.Where(s => keep(s.Position))
                .Select(s => $"S {s.Position}-{s.EndPosition} {s.Name} g{s.GhostMask} {Template(s.TemplateId)}"))
            .Concat(level.Anchors.Where(a => keep(a.Position)).Select(a => $"A {a.Position} f{a.Fret} w{a.Width}"))
            .Order(StringComparer.Ordinal));
    }

    private static bool Outside(FractionalPosition p) => p < new FractionalPosition(8) || p >= new FractionalPosition(16);

    [Fact]
    public void Only_the_range_changes_and_the_tab_s_notes_grip_and_hand_position_land_on_the_chart_s_measures()
    {
        var (h, applier) = ChartedHarness();
        var arrangement = h.State.ActiveArrangement!;
        var level = h.State.ActiveLevel!;
        var outsideBefore = Describe(level, Outside, arrangement);
        var path = WriteScore(6);
        var parsed = Parse(path);
        var tabShapes = parsed.Arrangements[0].Levels[0].HandShapes.Count;

        ApplyRange(applier, path, 3, 4);

        // Measures 1-2 and 5-8, the shapes ending at and starting on the edges and the anchor ON the
        // end edge included, are exactly as they were.
        Assert.Equal(outsideBefore, Describe(level, Outside, arrangement));

        // Inside: the chart's fret-1 notes and its fret-20/15 hand positions are gone; bar 3's grip sits
        // on measure 3's downbeat (beat 8) and bar 4's note (fret 6) on measure 4's (beat 12).
        static bool Inside(FractionalPosition p) => !Outside(p);
        Assert.DoesNotContain(level.Notes, n => Inside(n.Position) && n.Fret == 1);
        Assert.DoesNotContain(level.Anchors, a => Inside(a.Position) && a.Fret is 20 or 15);
        Assert.Contains(level.Notes, n => n.Position == new FractionalPosition(12) && n.Fret == 6);
        var chord = Assert.Single(level.Chords, c => Inside(c.Position));
        Assert.Equal(new FractionalPosition(8), chord.Position);
        var grip = arrangement.FindChordTemplate(chord.TemplateId)!;
        Assert.Equal([9, 9], grip.Frets.Values.Order().ToArray());
        Assert.NotEqual(0, chord.TemplateId);
        Assert.Contains(level.Anchors, a => a.Position == new FractionalPosition(8));
        if (tabShapes > 0)
        {
            var shape = Assert.Single(level.HandShapes, s => Inside(s.Position));
            Assert.Equal(chord.TemplateId, shape.TemplateId);
            Assert.True(shape.EndPosition <= new FractionalPosition(16));
        }

        // The chart's hand position after the range (fret 12, width 5, at beat 16) is untouched.
        Assert.Contains(level.Anchors, a => a.Position == new FractionalPosition(16) && a.Fret == 12 && a.Width == 5);
        Assert.Contains("3", h.State.MainDisplayMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void One_undo_restores_the_original_range()
    {
        var (h, applier) = ChartedHarness();
        var before = Describe(h.State.ActiveLevel!, _ => true, h.State.ActiveArrangement!);
        var templatesBefore = h.State.ActiveArrangement!.ChordTemplates.Count;
        Assert.False(h.History.CanUndo);

        ApplyRange(applier, WriteScore(6), 3, 4);
        Assert.NotEqual(before, Describe(h.State.ActiveLevel!, _ => true, h.State.ActiveArrangement!));

        h.History.Undo();

        Assert.False(h.History.CanUndo, "the range import must be exactly one undo step");
        var arrangement = h.State.ActiveProject!.Arrangements[0];
        Assert.Equal(before, Describe(arrangement.Levels[0], _ => true, arrangement));
        Assert.Equal(templatesBefore, arrangement.ChordTemplates.Count);
    }

    [Fact]
    public void A_chart_shape_running_into_the_range_ends_where_the_range_starts()
    {
        var (h, applier) = ChartedHarness();
        var level = h.State.ActiveLevel!;
        var crossing = level.HandShapes[0];
        crossing.EndPosition = new FractionalPosition(10);

        ApplyRange(applier, WriteScore(6), 3, 4);

        Assert.Equal(new FractionalPosition(4), crossing.Position);
        Assert.Equal(new FractionalPosition(8), crossing.EndPosition);
    }

    [Theory]
    [InlineData(5, 7, "The tab ends before measure 7")]
    [InlineData(5, 9, "The tab ends before measure 9")]
    [InlineData(0, 2, "are not a range")]
    [InlineData(4, 3, "are not a range")]
    public void A_range_past_the_tab_or_not_a_range_is_refused_and_changes_nothing(int from, int to, string why)
    {
        var (h, applier) = ChartedHarness();
        var before = Describe(h.State.ActiveLevel!, _ => true, h.State.ActiveArrangement!);

        var error = Assert.Throws<InvalidDataException>(() => ApplyRange(applier, WriteScore(6), from, to));

        Assert.Contains(why, error.Message, StringComparison.Ordinal);
        Assert.Equal(before, Describe(h.State.ActiveLevel!, _ => true, h.State.ActiveArrangement!));
        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public void A_range_past_the_chart_is_refused_and_changes_nothing()
    {
        var (h, applier) = ChartedHarness();
        var before = Describe(h.State.ActiveLevel!, _ => true, h.State.ActiveArrangement!);
        var beats = h.State.ActiveProject!.Beats.Count;

        var error = Assert.Throws<InvalidDataException>(() => ApplyRange(applier, WriteScore(10), 7, 9));

        Assert.Contains("The chart ends before measure 9: it has 8 measures", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, Describe(h.State.ActiveLevel!, _ => true, h.State.ActiveArrangement!));
        Assert.Equal(beats, h.State.ActiveProject!.Beats.Count);
        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public async Task The_dialog_passes_its_range_to_the_import_and_shows_a_refusal_inside()
    {
        var (h, applier) = ChartedHarness();
        var config = new FakeConfigurationService();
        var path = WriteScore(6);
        var vm = new GpImportViewModel(applier, new FakeFileStorageService(), config, h.State, new FakeAppLogger(),
            FakeLocalization.English());
        vm.Configure(new GpImportRequest(path, new GpImporter(TestChordNaming.Policy).GetAvailableTracks(path)));
        vm.IsReplaceMeasuresMode = true;
        Assert.True(vm.ShowsMeasureRange);
        Assert.False(vm.RequiresTargetSelection);
        Assert.False(vm.ShowsTempoMapChoice);

        (vm.RangeFrom, vm.RangeTo) = (5, 7);
        await ((IAsyncRelayCommand)vm.ImportCommand).ExecuteAsync(null);
        Assert.Contains("The tab ends before measure 7", vm.ErrorMessage, StringComparison.Ordinal);

        (vm.RangeFrom, vm.RangeTo) = (3, 4);
        await ((IAsyncRelayCommand)vm.ImportCommand).ExecuteAsync(null);
        Assert.True(ChartEditHarness.Answer(vm.Result), vm.ErrorMessage);
        Assert.Contains(h.State.ActiveLevel!.Notes, n => n.Position == new FractionalPosition(12) && n.Fret == 6);
    }

    [Fact]
    public void More_than_one_track_is_refused()
    {
        var (_, applier) = ChartedHarness();
        var path = WriteScore(6);

        var error = Assert.Throws<InvalidDataException>(() => applier.Apply(GpImportMode.ReplaceMeasures, path,
            [new GpTrackTarget(0, "Lead", null), new GpTrackTarget(1, "Rhythm", null)], Parse(path), null, false,
            new GpMeasureRange(3, 4)));

        Assert.Contains("exactly one track", error.Message, StringComparison.Ordinal);
    }
}
