using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Services.Import.GuitarPro;

/// <summary>What an add-new Guitar Pro import did to the project it ran on.</summary>
/// <param name="Imported">The new arrangements, in score order.</param>
/// <param name="GridReplaced">True when the beat map is now the score's.</param>
/// <param name="MeasuresAppended">Measures added at the end of a kept beat map so every score bar has one.</param>
/// <param name="NewBpm">The project's new tempo when the beat map was replaced, else null.</param>
public sealed record GpAddNewOutcome(IReadOnlyList<Arrangement> Imported, bool GridReplaced, int MeasuresAppended, double? NewBpm);

/// <summary>
///     The add-new Guitar Pro import as one edit of a project and nothing else: the score's tempo map (when asked and the
///     beat map is not locked) or measures added for its bars, the key and the song fields, the new arrangements with their
///     spacing enforced, and a fresh project's untouched stub arrangement taken out. The editor's import
///     (<see cref="GpImportApplier" />) runs it on the live project inside one undo step; the MCP step runs it on a copy.
/// </summary>
public static class GpAddNewImport
{
    /// <summary>
    ///     Adds <paramref name="result" />'s arrangements to <paramref name="project" />, as File ▸ Import ▸ Guitar Pro's
    ///     add-new, and records <paramref name="sourceFile" /> (the .gp file read) so the MCP <c>get_tab</c> can read it again.
    /// </summary>
    public static GpAddNewOutcome Apply(ChartProject project, GpImportResult result, AppConfig config, bool replaceTempoMap,
        IAppLogger? logger = null, string? sourceFile = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(config);
        var imported = result.Arrangements;

        // The beat map MUST land BEFORE spacing enforcement: the enforcer resolves positions to milliseconds against
        // the map it is handed. ApplyTempoAndKey still reads the OLD first beat for its start offset.
        var (gridReplaced, appended, bpm) = ApplyTempoAndKey(project, result.Metadata, config, replaceTempoMap, logger);

        // A kept (or locked) map is not the score's: its bars are the user's, so each score bar goes onto the map's bar
        // of the same number, whatever either side's beats per bar.
        if (!gridReplaced) GpMeterGrid.OntoMeasures(imported, result.Metadata.Bars, project.Beats, config.GpImportTimeSignatures);

        foreach (var arrangement in imported)
            ChartSpacingEnforcer.EnforceArrangement(arrangement, project.Beats, config);
        logger?.Info(AppLogCategory.Import,
            $"Guitar Pro tracks imported and spacing enforced. Arrangements={imported.Count}, names={string.Join(", ", imported.Select(a => a.Name))}.");

        if (gridReplaced)
        {
            project.GpSourceBars = [.. GpSourceMap.Capture(result.Metadata, project.Beats)];
            MarkTempoGuessed(imported);
        }

        if (!string.IsNullOrWhiteSpace(sourceFile)) project.GpSourceFile = sourceFile;
        RemoveDefaultEmptyArrangement(project, logger);
        foreach (var arrangement in imported) project.Arrangements.Add(arrangement);
        return new GpAddNewOutcome([.. imported], gridReplaced, appended, bpm);
    }

    /// <summary>True when any level of <paramref name="arrangement" /> has notes, chords, hand shapes or anchors.</summary>
    public static bool HasContent(Arrangement arrangement) =>
        arrangement.Levels.Any(l => l.Notes.Count > 0 || l.Chords.Count > 0 || l.HandShapes.Count > 0 || l.Anchors.Count > 0);

    /// <summary>The score's tempo map replaced the beat map unsynced to any recording: a D110 spot at each new
    /// arrangement's first sound (or the chart start).</summary>
    private static void MarkTempoGuessed(IEnumerable<Arrangement> imported)
    {
        foreach (var arrangement in imported)
        {
            var first = arrangement.Levels.SelectMany(l => l.Notes.Select(n => n.Position).Concat(l.Chords.Select(c => c.Position)))
                .DefaultIfEmpty(FractionalPosition.Zero).Min();
            arrangement.AudioCheckSpots.Add(new AudioCheckSpot(first, AudioCheckReason.TempoFromTab));
        }
    }

    /// <summary>A fresh project's one untouched stub arrangement goes, rather than sitting beside the imports.</summary>
    private static void RemoveDefaultEmptyArrangement(ChartProject project, IAppLogger? logger)
    {
        if (project.Arrangements.Count != 1) return;
        var only = project.Arrangements[0];
        if (HasContent(only)) return;

        logger?.Info(AppLogCategory.Import, $"Removing default empty arrangement '{only.Name}' before adding GP imports.");
        project.Arrangements.Remove(only);
    }

    /// <summary>
    ///     A kept tempo map that ends before the score does gets measures added at its end, so every score bar has a
    ///     measure of its own to land on. The new measures carry on the last measure's tempo and time signature, and the
    ///     ones already there are left exactly as they were. A grid with no measure at all is left alone. Returns how many
    ///     were added.
    /// </summary>
    private static int AppendMeasuresForScoreBars(ChartProject project, int scoreBars, IAppLogger? logger)
    {
        var measures = MeasureGrid.Build(project.Beats).Count;
        var missing = scoreBars - measures;
        if (measures == 0 || missing <= 0) return 0;

        // The same append as the editor's "Add measures at end". It also fills up a last measure the grid cut short.
        var beats = TempoMapBeats.AppendMeasures(project, missing);
        logger?.Info(AppLogCategory.Import,
            $"The score has {scoreBars} bars but the kept tempo map only {measures} measures; added {missing} measure(s) ({beats} beat(s)) at the end.");
        return missing;
    }

    /// <summary>
    ///     Replaces the beat map with the score's tempo and time-signature map (when asked to and it is not locked) and
    ///     copies the key and the song fields over. Never touches the arrangements.
    /// </summary>
    private static (bool Replaced, int Appended, double? Bpm) ApplyTempoAndKey(ChartProject project, GpImportMetadata meta,
        AppConfig config, bool replaceTempoMap, IAppLogger? logger)
    {
        var replaced = false;
        var appended = 0;
        double? bpm = null;

        if (project.IsBeatMapLocked)
        {
            logger?.Info(AppLogCategory.Import, "Beat map is locked — tempo/time-signature import skipped.");
        }
        else if (!replaceTempoMap)
        {
            logger?.Info(AppLogCategory.Import, $"Kept the project's tempo map; the score's {meta.Bars.Count} bars go onto its measures.");
            appended = AppendMeasuresForScoreBars(project, meta.Bars.Count, logger);
        }
        else if (meta.Bars.Count > 0)
        {
            // The EARLIEST tempo point by (bar, position), not the first one the parser appended.
            var initialBpm = GpBeatMapBuilder.InitialBpm(meta, project.Bpm);
            if (initialBpm <= 0) initialBpm = 120.0;

            var startOffset = project.Beats.Count > 0 ? project.Beats[0].Time : 0.0;
            var newBeats = GpBeatMapBuilder.Build(meta, initialBpm, startOffset, config.GpImportTimeSignatures,
                config.GpImportDropMidBeatTempoChanges);
            project.Beats.Clear();
            foreach (var beat in newBeats) project.Beats.Add(beat);

            project.Bpm = initialBpm;
            bpm = initialBpm;
            replaced = true;
            logger?.Info(AppLogCategory.Import,
                $"Applied Guitar Pro tempo map. bars={meta.Bars.Count}, tempoPoints={meta.TempoPoints.Count}, initialBpm={initialBpm:0.###}, beats={newBeats.Count}, importTs={config.GpImportTimeSignatures}, dropMidBeatTempo={config.GpImportDropMidBeatTempoChanges}, fermatas={meta.Fermatas.Count}, syncPoints={meta.SyncPoints.Count}, linedUpWithTabAudio={meta.UsesTabAudio}, audioPaddingFrames={meta.AudioPaddingFrames}.");
            if (meta.UsesTabAudio && newBeats.Count > 0 && newBeats[0].Time < 0)
            {
                logger?.Warning(AppLogCategory.Import,
                    $"The tab's sync points put its first bar {-newBeats[0].Time:0} ms before the audio starts.");
            }
        }

        // The key is informational, so the tempo lock does not gate it.
        project.Chart.KeyAccidentals = meta.KeyAccidentals;
        project.Chart.KeyIsMinor = meta.KeyIsMinor;
        ApplyScoreMetadata(project, meta, logger);
        return (replaced, appended, bpm);
    }

    /// <summary>
    ///     The score's title, artist and album only FILL a chart field that is still empty; a value the user set is never
    ///     replaced, and an empty score value never erases anything (Guitar Pro writes blanks for unfilled properties). A
    ///     song name still at a fresh project's placeholder counts as empty, so a new project still gets the tab's title.
    ///     Only fields the .dcproj round-trips are mapped.
    /// </summary>
    private static void ApplyScoreMetadata(ChartProject project, GpImportMetadata meta, IAppLogger? logger)
    {
        var chart = project.Chart;
        var filled = new List<string>(3);
        var kept = new List<string>(3);
        if (Fill(chart.SongName, meta.Title, "title", IsPlaceholderSongName(chart.SongName), filled, kept))
            chart.SongName = meta.Title;
        if (Fill(chart.Artist, meta.Artist, "artist", false, filled, kept)) chart.Artist = meta.Artist;
        if (Fill(chart.AlbumName, meta.Album, "album", false, filled, kept)) chart.AlbumName = meta.Album;

        if (filled.Count > 0 || kept.Count > 0)
        {
            logger?.Info(AppLogCategory.Import,
                $"Guitar Pro score metadata: filled [{string.Join(", ", filled)}], kept the chart's [{string.Join(", ", kept)}].");
        }
    }

    /// <summary>True when the tab's <paramref name="scoreValue" /> should go into a field holding <paramref name="current" />.</summary>
    private static bool Fill(string? current, string scoreValue, string field, bool currentIsPlaceholder, List<string> filled,
        List<string> kept)
    {
        if (string.IsNullOrWhiteSpace(scoreValue)) return false;
        if (string.IsNullOrWhiteSpace(current) || currentIsPlaceholder)
        {
            filled.Add($"{field}='{scoreValue}'");
            return true;
        }

        kept.Add($"{field}='{current}'");
        return false;
    }

    /// <summary>The song names a project gets before anyone types one: the startup project's and the model default.</summary>
    private static bool IsPlaceholderSongName(string? name) =>
        name is "New Song" || string.Equals(name, new ChartData().SongName, StringComparison.Ordinal);
}
