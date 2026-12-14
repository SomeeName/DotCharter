using DotCharter.Core.Linking;
using DotCharter.Localization;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Services.State;

namespace DotCharter.Services.Import.GuitarPro;

/// <summary>How a Guitar Pro score lands on the open project.</summary>
public enum GpImportMode
{
    /// <summary>Each chosen track becomes a new arrangement: on the project's tempo map, or on the score's
    /// when the import is told to replace it.</summary>
    AddNew,

    /// <summary>Only techniques (bends, slides, flags) fold onto arrangements the project already has.</summary>
    TechniqueOnly,

    /// <summary>Only what changed between an older and this version of the score folds onto them.</summary>
    DiffCompare,

    /// <summary>One track's bars replace a range of measures of the current arrangement, on the project's
    /// tempo map: bar N of the score lands on measure N of the chart.</summary>
    ReplaceMeasures,

    /// <summary>One track's notes and chords replace those of an arrangement the project has; sections, phrases,
    /// tones and ignored findings stay, and hand shapes and hand positions stay over unchanged notes
    /// (<see cref="GpNotesReimport" />).</summary>
    ReplaceNotes
}

/// <summary>A range of measures, counted from 1 as the editor shows them, both ends included.</summary>
public sealed record GpMeasureRange(int From, int To);

/// <summary>One chosen track, and the arrangement it merges into (technique-only, diff-compare and replace-notes).</summary>
public sealed record GpTrackTarget(int SourceTrackId, string Name, Arrangement? Target);

/// <summary>What an add-new import created: its arrangements, and per measure of the score's grid the
/// written bar it plays (null when the beat map was not replaced, so the measures are not the score's).</summary>
public sealed record GpImportedScore(IReadOnlyList<Arrangement> Arrangements, IReadOnlyList<int>? SourceBars);

/// <summary>Arrangements that still read an older version of a tab a re-import just stored a newer version of.</summary>
public sealed record TabUpdateOffer(string TabId, string FileName, Arrangement FromArrangement, IReadOnlyList<TabLink> Others);

/// <summary>
///     The apply half of a Guitar Pro import, run on the UI thread against the
///     LIVE project after the score was parsed off it — and always as ONE undo
///     step. Add-new may replace the beat map, which moves every already-charted
///     element in wall-clock time; technique-only overwrites flags in place.
///     Both are destructive, so neither may happen outside the history.
/// </summary>
public sealed class GpImportApplier(
    ProjectState state,
    IChartEditorSurface editor,
    IEditorTransport transport,
    IConfigurationService config,
    IChartGenerationMaintenance maintenance,
    IAppLogger logger,
    ILocalizationService localization,
    IChordNamingPolicy policy)
{
    private GpImportedScore? _lastImport;

    /// <summary>The last add-new import, handed out once (the link suggestions read it).</summary>
    public GpImportedScore? TakeLastImport()
    {
        var last = _lastImport;
        _lastImport = null;
        return last;
    }

    private TabUpdateOffer? _tabOffer;

    /// <summary>The arrangements the last re-import left on an older version of its tab, handed out once.</summary>
    public TabUpdateOffer? TakeTabOffer()
    {
        var offer = _tabOffer;
        _tabOffer = null;
        return offer;
    }

    /// <summary>
    ///     What the import dialog's "replace the tempo map" box starts as: ticked only when no
    ///     arrangement has content yet, because a charted project's beat map is usually synced to its
    ///     recording by hand, and a tab's map would throw that away.
    /// </summary>
    public static bool DefaultReplacesTempoMap(ChartProject? project) =>
        project == null || !project.Arrangements.Any(GpAddNewImport.HasContent);

    /// <summary>Applies the parsed score. <paramref name="replaceTempoMap" /> is read by add-new only: the
    ///     score's tempo map replaces the project's (unless it is locked); otherwise the new arrangements are
    ///     placed bar by bar on the project's map.
    ///     <paramref name="range" /> is read by replace-measures only, which refuses (throws, changing nothing)
    ///     a range that is empty or runs past the end of the score or the chart.</summary>
    public void Apply(GpImportMode mode, string filePath, IReadOnlyList<GpTrackTarget> tracks, GpImportResult parsed,
        GpImportResult? older, bool replaceTempoMap, GpMeasureRange? range = null, bool keepTabCopy = true, bool allowLargeTabCopy = false,
        string? intoTabId = null)
    {
        var appConfig = config.LoadAppConfig();
        _lastImport = null;
        _tabOffer = null;
        if (mode == GpImportMode.DiffCompare) ValidateDiffPairs(tracks, parsed, older);
        var rangeImport = mode == GpImportMode.ReplaceMeasures ? PrepareRange(tracks, parsed, range, appConfig) : null;
        (Arrangement Target, Arrangement Source)? notesImport = mode == GpImportMode.ReplaceNotes ? PrepareNotes(tracks, parsed, appConfig) : null;
        maintenance.RunAsSingleUndoStep(() =>
        {
            switch (mode)
            {
                case GpImportMode.AddNew:
                    ApplyAsNewArrangements(filePath, parsed, appConfig, replaceTempoMap);
                    if (keepTabCopy)
                    {
                        KeepTab(filePath, allowLargeTabCopy, parsed.ArrangementsByTrackId.Where(p => _lastImport!.Arrangements.Contains(p.Value))
                            .Select(p => (p.Value, p.Key)), null, intoTabId);
                    }

                    break;
                case GpImportMode.TechniqueOnly:
                    ApplyMerge(tracks, parsed, null, diff: false);
                    break;
                case GpImportMode.DiffCompare:
                    ApplyMerge(tracks, parsed, older, diff: true);
                    break;
                case GpImportMode.ReplaceMeasures when rangeImport != null:
                    ApplyRange(filePath, rangeImport);
                    break;
                case GpImportMode.ReplaceNotes when notesImport != null:
                    ApplyNotes(filePath, notesImport.Value.Target, notesImport.Value.Source);
                    if (keepTabCopy) KeepTab(filePath, allowLargeTabCopy, [(notesImport.Value.Target, tracks[0].SourceTrackId)], tracks[0].Name, intoTabId);
                    break;
            }
        });
    }

    private sealed record RangeImport(Arrangement Target, ChartLevel? Level, Arrangement Source, GpMeasureRange Range,
        FractionalPosition Start, FractionalPosition End);

    /// <summary>
    ///     Checks the range against the score and the chart and lays the chosen track onto the chart's
    ///     measures, all before the undo step opens, so a refusal leaves the project and its history
    ///     exactly as they were. The parsed track is a throwaway copy, so moving it here is safe.
    /// </summary>
    private RangeImport PrepareRange(IReadOnlyList<GpTrackTarget> tracks, GpImportResult parsed, GpMeasureRange? range,
        AppConfig appConfig)
    {
        var project = state.ActiveProject;
        var target = state.ActiveArrangement;
        if (project == null || target == null || !project.Arrangements.Contains(target))
            throw new InvalidDataException(localization["Status_GpImport_RangeNoArrangement"]);
        if (tracks.Count != 1 || !parsed.ArrangementsByTrackId.TryGetValue(tracks[0].SourceTrackId, out var source))
            throw new InvalidDataException(localization["Status_GpImport_RangeOneTrack"]);

        var measures = MeasureGrid.Build(project.Beats);
        var bars = parsed.Metadata.Bars.Count;
        if (range == null || range.From < 1 || range.To < range.From)
            throw new InvalidDataException(localization.Format("Status_GpImport_RangeInvalid", range?.From ?? 0, range?.To ?? 0));
        if (range.To > bars)
            throw new InvalidDataException(localization.Format("Status_GpImport_RangePastScore", range.To, bars));
        if (range.To > measures.Count)
            throw new InvalidDataException(localization.Format("Status_GpImport_RangePastChart", range.To, measures.Count));

        GpMeterGrid.OntoMeasures([source], parsed.Metadata.Bars, project.Beats, appConfig.GpImportTimeSignatures);
        ChartSpacingEnforcer.EnforceArrangement(source, project.Beats, appConfig);
        var level = state.ActiveLevel is { } active && target.Levels.Contains(active) ? active : ChartLevels.Hardest(target);
        return new RangeImport(target, level, source, range, measures[range.From - 1].Start, measures[range.To - 1].End);
    }

    private void ApplyRange(string filePath, RangeImport import)
    {
        var level = import.Level;
        if (level == null)
        {
            level = new ChartLevel();
            import.Target.Levels.Add(level);
        }

        var stats = GpMeasureRangeReplacer.Replace(import.Target, level, import.Source, import.Start, import.End);
        editor.RequestRedraw();
        logger.Info(AppLogCategory.Import,
            $"Guitar Pro measures {import.Range.From}-{import.Range.To} replaced in '{import.Target.Name}' from track '{import.Source.Name}'. File='{filePath}', span=[{import.Start},{import.End}), removed={stats.Removed}, added={stats.Added}.");
        state.SetMessage(localization.Format("Status_GpImport_RangeApplied", import.Range.From, import.Range.To, import.Target.Name),
            StatusSeverity.Success);
    }

    /// <summary>What the last replace-notes import kept, made again and left to check.</summary>
    public GpReimportReport? LastReimport { get; private set; }

    /// <summary>Checks the target and the track and lays the track onto the chart's measures before the undo step
    ///     opens, so a refusal changes nothing.</summary>
    private (Arrangement Target, Arrangement Source) PrepareNotes(IReadOnlyList<GpTrackTarget> tracks, GpImportResult parsed,
        AppConfig appConfig)
    {
        var project = state.ActiveProject;
        if (tracks.Count != 1) throw new InvalidDataException(localization["Status_GpImport_ReplaceNotesOneTrack"]);
        if (project == null || tracks[0].Target is not { } target || !project.Arrangements.Contains(target))
            throw new InvalidDataException(localization["Status_GpImport_ReplaceNotesNoTarget"]);
        var source = GpNotesReimport.Prepare(project, parsed, tracks[0].SourceTrackId, appConfig) ??
                     throw new InvalidDataException(localization["Status_GpImport_ReplaceNotesOneTrack"]);
        return (target, source);
    }

    private void ApplyNotes(string filePath, Arrangement target, Arrangement source)
    {
        var report = GpNotesReimport.Replace(policy, state.ActiveProject!, target, source);
        LastReimport = report;
        editor.RequestRedraw();
        logger.Info(AppLogCategory.Import,
            $"Guitar Pro notes replaced in '{target.Name}' from track '{source.Name}'. File='{filePath}'. {string.Join("; ", report.Lines())}.");
        var spots = report.Spots.Count == 0
            ? ""
            : " " + localization.Format("Status_GpImport_ReplaceNotesSpots",
                string.Join(", ", report.Spots.Select(s => s.Measure).Distinct().Take(12)));
        state.SetMessage(localization.Format("Status_GpImport_ReplaceNotesApplied", target.Name, report.SoundsChanged,
            report.HandShapesKept, report.AnchorsKept) + spots, report.Spots.Count == 0 ? StatusSeverity.Success : StatusSeverity.Warning);
    }

    /// <summary>
    ///     Stores the file as a version of its tab and links each arrangement to it and its track. A project with no
    ///     saved place, or a file too big to store unasked, keeps the old path link only.
    /// </summary>
    private void KeepTab(string filePath, bool allowLarge, IEnumerable<(Arrangement Arrangement, int TrackId)> links, string? trackName,
        string? intoTabId)
    {
        if (state.ActiveProject is not { } project) return;
        try
        {
            var stored = ProjectTabStore.FindStored(project, state.CurrentProjectPath, filePath) ??
                         ProjectTabStore.Store(project, state.CurrentProjectPath, filePath, DateTime.UtcNow, allowLarge, intoTabId);
            if (stored == null)
            {
                logger.Info(AppLogCategory.Import, $"Guitar Pro tab copy not stored (no saved project, file gone, or too large). File='{filePath}'.");
                return;
            }

            var linked = links.ToList();
            foreach (var (arrangement, trackId) in linked)
                ProjectTabStore.Link(project, arrangement, stored, trackId, trackName ?? arrangement.Name);
            logger.Info(AppLogCategory.Import,
                $"Guitar Pro tab copy stored. Tab={stored.Tab.Id}, version={stored.Version.Number}, bytes={stored.Version.Bytes}, audioStripped={stored.Version.AudioStripped}.");
            if (trackName != null && linked.Count == 1)
            {
                var others = ProjectTabStore.OnOlderVersion(project, stored.Tab.Id, stored.Version.Number, linked[0].Arrangement);
                if (others.Count > 0) _tabOffer = new TabUpdateOffer(stored.Tab.Id, stored.Tab.FileName, linked[0].Arrangement, others);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.Warning(AppLogCategory.Import, "Guitar Pro tab copy could not be stored.", e);
        }
    }

    private void ValidateDiffPairs(IReadOnlyList<GpTrackTarget> tracks, GpImportResult newer, GpImportResult? older)
    {
        foreach (var track in tracks)
        {
            var source = newer.ArrangementsByTrackId.GetValueOrDefault(track.SourceTrackId);
            if (source == null || older == null || PreviousTrack(source, track.SourceTrackId, newer, older) == null)
            {
                throw new InvalidDataException(localization.Format("Status_GpImport_UnpairedTrack", track.Name));
            }
        }
    }

    private void ApplyAsNewArrangements(string filePath, GpImportResult result, AppConfig appConfig, bool replaceTempoMap)
    {
        var project = state.ActiveProject;
        if (project == null) return;
        var active = state.ActiveArrangement;
        var outcome = GpAddNewImport.Apply(project, result, appConfig, replaceTempoMap, logger, filePath);
        if (outcome.NewBpm is { } bpm) transport.Bpm = bpm;
        if (active != null && !project.Arrangements.Contains(active)) state.ActiveArrangement = null;
        var imported = outcome.Imported;
        _lastImport = new GpImportedScore([.. imported],
            outcome.GridReplaced ? [.. result.Metadata.Bars.Select(b => b.SourceBarIndex)] : null);
        if (state.ActiveArrangement == null && project.Arrangements.Count > 0)
            state.ActiveArrangement = project.Arrangements[0];

        editor.RequestRedraw();
        logger.Info(AppLogCategory.Import,
            $"Guitar Pro arrangements added to project. File='{filePath}', total arrangements={project.Arrangements.Count}, tempoPoints={result.Metadata.TempoPoints.Count}, bars={result.Metadata.Bars.Count}, keyAccidentals={result.Metadata.KeyAccidentals}, keyIsMinor={result.Metadata.KeyIsMinor}.");
        var appended = outcome.MeasuresAppended > 0
            ? " " + localization.Plural("Status_GpImport_MeasuresAddedOne", "Status_GpImport_MeasuresAdded", outcome.MeasuresAppended)
            : "";
        state.SetMessage(localization.Format("Status_GpImport_AddNewApplied", string.Join(", ", imported.Select(a => a.Name))) + appended + " " +
            GpImportChecklist.Count(result.Metadata, imported).Text(localization) + DroppedTonesText(result),
            StatusSeverity.Success);
    }

    private string DroppedTonesText(GpImportResult result)
    {
        var parts = result.DroppedTones.Select(p => " " + localization.Format("Status_GpImport_TonesDropped",
            p.Key.Name, GpToneChanges.MaxTones, string.Join(", ", p.Value)));
        return string.Concat(parts);
    }

    private void ApplyMerge(IReadOnlyList<GpTrackTarget> tracks, GpImportResult newer, GpImportResult? older, bool diff)
    {
        var (updated, scanned, unmatched, fields) = (0, 0, 0, 0);
        foreach (var track in tracks)
        {
            newer.ArrangementsByTrackId.TryGetValue(track.SourceTrackId, out var source);
            var old = source != null && older != null ? PreviousTrack(source, track.SourceTrackId, newer, older) : null;
            if (source == null || track.Target is not { } target || (diff && old == null))
            {
                logger.Warning(AppLogCategory.Import,
                    $"GP {(diff ? "diff-compare" : "technique-only")}: skipped track '{track.Name}' (src={source?.Name ?? "null"}, old={old?.Name ?? "n/a"}, dst={track.Target?.Name ?? "null"}).");
                continue;
            }

            var stats = diff && old != null
                ? GpTechniqueMerger.ApplyDiff(target, old, source)
                : GpTechniqueMerger.ApplyTechniquesOnly(target, source);
            updated += stats.NotesUpdated;
            scanned += stats.NotesScanned;
            unmatched += stats.NotesUnmatched;
            fields += stats.FieldsChanged;
            logger.Info(AppLogCategory.Import,
                $"GP {(diff ? "diff-compare" : "technique-only")} merged. src='{source.Name}' (vs old='{old?.Name ?? "n/a"}') → dst='{target.Name}': scanned={stats.NotesScanned} updated={stats.NotesUpdated} unmatched={stats.NotesUnmatched} fields={stats.FieldsChanged} " +
                $"chords={stats.ChordsScanned}/{stats.ChordsUpdated} chordsUnmatched={stats.ChordsUnmatched}.");
        }

        editor.RequestRedraw();
        state.SetMessage(diff
            ? localization.Format("Status_GpImport_DiffApplied", updated, scanned, unmatched, fields)
            : localization.Format("Status_GpImport_TechniqueApplied", updated, scanned, unmatched, fields));
    }

    private static Arrangement? PreviousTrack(Arrangement source, int id, GpImportResult newer, GpImportResult older)
    {
        bool SameName(Arrangement arrangement) => string.Equals(arrangement.Name, source.Name, StringComparison.OrdinalIgnoreCase);
        var matches = older.Arrangements.Where(SameName).ToList();
        if (matches.Count == 1 && newer.Arrangements.Count(SameName) == 1) return matches[0];

        // Duplicate names need the unchanged file-local order. A differing
        // layout cannot establish correspondence safely without explicit pairs.
        if (newer.ArrangementsByTrackId.Count != older.ArrangementsByTrackId.Count ||
            newer.ArrangementsByTrackId.Any(pair => !older.ArrangementsByTrackId.TryGetValue(pair.Key, out var previous) ||
                !string.Equals(pair.Value.Name, previous.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }
        return older.ArrangementsByTrackId.GetValueOrDefault(id);
    }
}
