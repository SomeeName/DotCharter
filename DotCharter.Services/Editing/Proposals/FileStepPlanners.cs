using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Export;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Infrastructure;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Services.Parsing.Midi;
using DotCharter.Services.State;
using DotCharter.Services.Parsing.Xml;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>The <see cref="ImportRsXmlStep" /> on the allow-list: the import card's read and merge (<see cref="RsXmlImporter.Prepare" />, <see cref="ImportRsXmlAction" />).</summary>
internal sealed class ImportRsXmlStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ImportRsXmlStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var import = (ImportRsXmlStep)step;
        if (!File.Exists(import.FilePath)) return ChartOperationStepPlan.Refused(Codes.Malformed, "the file does not exist");
        RsXmlImportPlan plan;
        try
        {
            plan = RsXmlImporter.Prepare(import.FilePath, project.Beats.ToList(), import.Config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException
                                       or FormatException or ArgumentException or InvalidOperationException)
        {
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"the file is not a Rocksmith XML the import reads: {ex.Message}");
        }

        var action = new ImportRsXmlAction(project, plan, static () => { });
        return new ChartOperationStepPlan(action, 1, null);
    }
}

/// <summary>The <see cref="SetPackageMetadataStep" /> on the allow-list: the dialog's Save, one <see cref="SetSongMetadataAction" />.</summary>
internal sealed class SetPackageMetadataStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetPackageMetadataStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var change = ((SetPackageMetadataStep)step).Change;
        if (change.IsEmpty) return ChartOperationStepPlan.Refused(Codes.Malformed, "the step sets no field");
        if (Texts(change).FirstOrDefault(t => t.Text is not null && t.Text.Any(char.IsControl)) is { Field: { } bad })
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"{bad} may not contain control characters");
        if (RocksmithDlcKey.IsInvalidTypedKey(change.DlcKey))
        {
            return ChartOperationStepPlan.Refused(Codes.Malformed,
                $"the DLC key needs ASCII only and at least {RocksmithDlcKey.MinimumLength} letters or digits");
        }
        if (change.CoverArtPath is { Length: > 0 } cover && (Path.IsPathRooted(cover) || cover.Contains("..", StringComparison.Ordinal)))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the cover must be a path inside the project folder");

        var chart = project.Chart;
        var before = SongMetadataFields.From(chart);
        var after = before with
        {
            DlcKey = change.DlcKey?.Trim() ?? before.DlcKey,
            ArtistSort = change.ArtistSort?.Trim() ?? before.ArtistSort,
            TitleSort = change.TitleSort?.Trim() ?? before.TitleSort,
            AlbumSort = change.AlbumSort?.Trim() ?? before.AlbumSort,
            CoverArtPath = change.CoverArtPath ?? before.CoverArtPath
        };
        var action = new SetSongMetadataAction(chart, before, after);
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "every field already has that value");
    }

    private static IEnumerable<(string Field, string? Text)> Texts(PackageMetadataChange c) =>
    [
        ("dlcKey", c.DlcKey), ("artistSort", c.ArtistSort), ("titleSort", c.TitleSort), ("albumSort", c.AlbumSort), ("cover", c.CoverArtPath)
    ];
}

/// <summary>
///     The <see cref="ImportGuitarProStep" /> on the allow-list: the import dialog's read (<see cref="GpImporter" />) and its
///     add-new apply (<see cref="GpAddNewImport" />) on a copy of the project, written back as one undo step.
/// </summary>
internal sealed class ImportGuitarProStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(ImportGuitarProStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var import = (ImportGuitarProStep)step;
        if (!File.Exists(import.FilePath)) return ChartOperationStepPlan.Refused(Codes.Malformed, "the file does not exist");
        GpImportResult result;
        try
        {
            var importer = new GpImporter(policy);
            var tracks = importer.GetAvailableTracks(import.FilePath);
            var ids = import.TrackIds?.ToList() ?? [.. tracks.Select(t => t.Id)];
            var unknown = ids.Where(id => tracks.All(t => t.Id != id)).Select(id => $"track {id} is not in the file").ToList();
            if (ids.Count == 0) unknown.Add("the track list is empty");
            if (unknown.Count > 0)
            {
                return ChartOperationStepPlan.Refused(Codes.Malformed,
                    $"{unknown[0]}; its tracks are {string.Join(", ", tracks.Select(t => $"{t.Id} \"{t.Name}\""))}");
            }

            result = importer.ImportTracksWithMetadata(import.FilePath, ids, GpImportSettings.FromConfig(import.Config).WithEveryMark());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"the file is not a Guitar Pro score the import reads: {ex.Message}");
        }

        if (result.Arrangements.Count == 0) return ChartOperationStepPlan.Refused(Codes.Malformed, "the file has no track the import can chart");
        if (import.Into is { } into) return PlanReplaceNotes(policy, project, import, into, result);
        if (import.ReplaceTempoMap)
        {
            result.Metadata.UsesTabAudio = GpTabAudio.IsProjectAudio(result.Metadata, import.FilePath,
                ProjectAudioLocator.TryResolve(import.ProjectPath, project.AudioFileName));
        }

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var outcome = GpAddNewImport.Apply(after, result, import.Config, import.ReplaceTempoMap, sourceFile: import.FilePath);
        var kept = result.ArrangementsByTrackId.Where(p => outcome.Imported.Contains(p.Value)).Select(p => (p.Value, p.Key)).ToList();

        // A track named like an arrangement the project has gets a number, so the two stay apart in every list and check.
        foreach (var arrangement in outcome.Imported)
        {
            var name = arrangement.Name;
            for (var i = 2; after.Arrangements.Any(a => !ReferenceEquals(a, arrangement) && a.Name == arrangement.Name); i++)
                arrangement.Name = $"{name} {i}";
        }

        return new ChartOperationStepPlan(new ImportGuitarProAction(project, ChartProjectCloner.Clone(project, retainIdentities: true), after,
            KeepCopy(import, kept, null)), outcome.Imported.Count, null);
    }

    // One track's notes into an arrangement the project has, on the project's own tempo map.
    private static ChartOperationStepPlan PlanReplaceNotes(IChordNamingPolicy policy, ChartProject project, ImportGuitarProStep import, ChartArrangementTarget into,
        GpImportResult result)
    {
        if (import.ReplaceTempoMap) return ChartOperationStepPlan.Refused(Codes.Malformed, "replacing notes keeps the project's tempo map; leave replaceGrid out");
        if (result.ArrangementsByTrackId.Count != 1)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "replacing notes takes exactly one track; name it in tracks");
        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        if (into.Resolve(after) is not { } target)
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"arrangement {into.Index} \"{into.Name}\" is not in the project");
        var source = GpNotesReimport.Prepare(after, result, result.ArrangementsByTrackId.Keys.Single(), import.Config)!;
        var report = GpNotesReimport.Replace(policy, after, target, source);
        var action = new ImportGuitarProAction(project, ChartProjectCloner.Clone(project, retainIdentities: true), after,
            KeepCopy(import, [(target, result.ArrangementsByTrackId.Keys.Single())], target.Name));
        return new ChartOperationStepPlan(action, report.SoundsChanged, null) { Notes = report.Lines() };
    }

    // The copy of the file is made when the proposal is applied, not while it waits: a rejected proposal leaves no file behind.
    private static Action<ChartProject>? KeepCopy(ImportGuitarProStep import, List<(Arrangement Arrangement, int TrackId)> links, string? trackName) =>
        !import.KeepTab || links.Count == 0
            ? null
            : applied =>
            {
                var projectPath = import.ProjectPath ?? "";
                try
                {
                    var stored = ProjectTabStore.FindStored(applied, projectPath, import.FilePath) ??
                                 ProjectTabStore.Store(applied, projectPath, import.FilePath, DateTime.UtcNow);
                    if (stored == null) return;
                    foreach (var (arrangement, trackId) in links)
                        ProjectTabStore.Link(applied, arrangement, stored, trackId, trackName ?? arrangement.Name);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* The import stands without its copy. */ }
            };
}

/// <summary>
///     The <see cref="ImportMidiStep" /> on the allow-list: the import dialog's read (<see cref="MidiFileParser" />, under the
///     same size cap), its draft (<see cref="MidiToDraftConverter" />) and its apply (<see cref="MidiDraftImport" />) on a copy
///     of the project, written back as one undo step.
/// </summary>
internal sealed class ImportMidiStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ImportMidiStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var import = (ImportMidiStep)step;
        if (!File.Exists(import.FilePath)) return ChartOperationStepPlan.Refused(Codes.Malformed, "the file does not exist");
        if (string.IsNullOrWhiteSpace(import.DraftName) || import.DraftName.Any(char.IsControl))
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the draft arrangement needs a name without control characters");
        var index = import.TemplateIndex >= 0 && import.TemplateIndex < project.Arrangements.Count ? import.TemplateIndex : 0;
        MidiChartDraft draft;
        try
        {
            ImportSizeLimits.RequireWithin(new FileInfo(import.FilePath).Length, ImportSizeLimits.MidiFileBytes, "The MIDI file");
            var file = MidiFileParser.Parse(File.ReadAllBytes(import.FilePath));
            if (import.Track is { } track && (track < 0 || track >= file.Tracks.Count))
                return ChartOperationStepPlan.Refused(Codes.Malformed, $"track {track} is not in the file (0 to {file.Tracks.Count - 1})");
            draft = MidiToDraftConverter.Convert(file, new MidiDraftOptions
            {
                TrackIndex = import.Track,
                IncludeDrumChannel = import.IncludeDrums,
                OpenStringMidi = MidiDraftImport.OpenStrings(project.Arrangements.ElementAtOrDefault(index))
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"the file is not a MIDI file the import reads: {ex.Message}");
        }

        if (draft.Notes.Count == 0) return ChartOperationStepPlan.Refused(Codes.NoChange, "the MIDI file has no notes to import");
        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        MidiDraftImport.Apply(after, draft, after.Arrangements.ElementAtOrDefault(index), import.DraftName.Trim(), import.ReplaceBeatGrid);
        return new ChartOperationStepPlan(new ImportMidiAction(project, ChartProjectCloner.Clone(project, retainIdentities: true), after),
            draft.Notes.Count, null);
    }
}

/// <summary>
///     The <see cref="IProjectMediaStep" />s on the allow-list: each is only checked here; nothing is read, downloaded or
///     written while the proposal waits. The plan changes no chart data; <see cref="ChartProposalHost.ApplyAsync" /> runs the
///     app's own command instead of it.
/// </summary>
internal sealed class MediaStepPlanner<TStep>(Func<TStep, string?> refusal) : IChartOperationStepPlanner where TStep : ChartOperationStep
{
    public Type StepType => typeof(TStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step) =>
        refusal((TStep)step) is { } reason
            ? ChartOperationStepPlan.Refused(Codes.Malformed, reason)
            : TempoMapStepPlan.Snapshot(project, ChartProjectCloner.Clone(project, retainIdentities: true), 1);
}

/// <summary>The shape checks of the audio-command steps: the file named exists; the URL is an https address.</summary>
internal static class MediaStepChecks
{
    public static string? AudioFile(AttachAudioStep step) => File.Exists(step.FilePath) ? null : "the audio file does not exist";

    public static string? YoutubeUrl(AttachYoutubeAudioStep step) =>
        Uri.TryCreate(step.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? null : "the URL must be an https address";
}

/// <summary>A Guitar Pro import step: the project as the import left it, written into the live project (a project snapshot).</summary>
internal sealed class ImportGuitarProAction(ChartProject project, ChartProject before, ChartProject after, Action<ChartProject>? keepCopy = null)
    : IChartAction, ILinkPolicyAction
{
    private Action<ChartProject>? _keepCopy = keepCopy;

    /// <summary>Only adds arrangements and may replace the grid, like the menu's import: linked copies that end up different are unlinked.</summary>
    public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

    public long EstimatedBytes { get; } = ChartProjectFootprint.EstimateHistoryBytes(before) + ChartProjectFootprint.EstimateHistoryBytes(after);

    public void Execute()
    {
        // The first real run stores the file (a trial run, which only checks the chart, writes nothing); a redo restores the
        // same result and its copy is already there.
        if (!PlanTrial.Active && _keepCopy is { } keep)
        {
            _keepCopy = null;
            keep(after);
        }

        ProjectSnapshotWrite.Restore(project, before, after, after);
    }

    public void Undo() => ProjectSnapshotWrite.Restore(project, before, after, before);
}

/// <summary>A MIDI import step: the project with the draft arrangement added, written into the live project (a project snapshot).</summary>
internal sealed class ImportMidiAction(ChartProject project, ChartProject before, ChartProject after) : IChartAction, ILinkPolicyAction
{
    /// <summary>Adds a new arrangement and may replace the grid: linked copies that end up different are unlinked.</summary>
    public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

    public long EstimatedBytes { get; } = ChartProjectFootprint.EstimateHistoryBytes(before) + ChartProjectFootprint.EstimateHistoryBytes(after);

    public void Execute() => ProjectSnapshotWrite.Restore(project, before, after, after);

    public void Undo() => ProjectSnapshotWrite.Restore(project, before, after, before);
}

/// <summary>Writes a snapshot into the live project so earlier history keeps pointing at live objects (<see cref="ChartProjectRestorer" />).</summary>
internal static class ProjectSnapshotWrite
{
    public static void Restore(ChartProject project, ChartProject before, ChartProject after, ChartProject snapshot)
    {
        var external = new ProjectSnapshotExternalState(project, before, after);
        ChartProjectRestorer.Restore(project, snapshot);
        external.Restore(project);
    }
}
