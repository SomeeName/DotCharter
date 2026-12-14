using DotCharter.Services.Editing.Catalog;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.Export;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Plans are tried before they are kept: <see cref="ChartOperationRegistry.Plan" /> runs each step and undoes it, and
///     <see cref="ChartOperationGate.Check" /> runs the whole plan on a scratch copy and undoes it. The riff library steps
///     write a per-user file, not the chart, so inside a trial they write nothing; only the charter's Apply (and the
///     history's undo and redo after it) touches the library.
/// </summary>
internal static class PlanTrial
{
    [ThreadStatic] private static int _depth;

    /// <summary>Whether a plan is only being tried on this thread.</summary>
    public static bool Active => _depth > 0;

    /// <summary>A trial until the returned scope is disposed.</summary>
    public static Scope Enter()
    {
        _depth++;
        return new Scope();
    }

    /// <summary>Ends the trial <see cref="Enter" /> began.</summary>
    public readonly struct Scope : IDisposable
    {
        public void Dispose() => _depth--;
    }
}

/// <summary>What the riff library steps share.</summary>
internal static class RiffPlan
{
    public static ChartOperationStepPlan NoLibrary => ChartOperationStepPlan.Refused(Codes.StepFailed, "the riff library cannot be reached");

    public static PhraseCatalogEntry? ById(IPhraseCatalogService library, string id) =>
        library.Entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.Ordinal));

    public static ChartOperationStepPlan Unknown(string what) =>
        ChartOperationStepPlan.Refused(Codes.UnknownRiff, $"no riff in the riff library is {what}");
}

/// <summary>
///     The <see cref="CaptureRiffStep" /> on the allow-list: the Riff library's Capture
///     (<see cref="EditingClipboardCoordinator.PromoteRiffContent" />, the capture's own promotion, then
///     <see cref="IPhraseCatalogService.Add" />) over the sounds of a range. Undo removes the riff.
/// </summary>
internal sealed class CaptureRiffStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(CaptureRiffStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var capture = (CaptureRiffStep)step;
        if (ChordStepPlan.Resolve(project, capture.Span, out var refusal) is not var (arrangement, level)) return refusal!;
        var name = (capture.RiffName ?? "").Trim();
        if (name.Length == 0) return ChartOperationStepPlan.Refused(Codes.NameInvalid, "a riff needs a name");
        if (PlayOnlyExportGuard.IsPlayOnly(arrangement))
            return ChartOperationStepPlan.Refused(Codes.PlayOnly, $"\"{arrangement.Name}\" is play-only: its notes are never stored outside the chart");
        if (capture.Library is not { } library) return RiffPlan.NoLibrary;

        var (notes, chords) = NoteRangePlan.Sounds(level, capture.Span);
        if (notes.Count + chords.Count == 0) return ChordStepPlan.Nothing(capture.Span, "no note or chord to capture");
        var track = new TrackEditorContext(arrangement, new SelectionService()) { Project = project, Level = level };
        var content = EditingClipboardCoordinator.PromoteRiffContent(track, notes, chords, [], []);
        return new ChartOperationStepPlan(new RiffCaptureAction(library, name, arrangement, content), notes.Count + chords.Count, null);
    }

    private sealed class RiffCaptureAction(
        IPhraseCatalogService library,
        string name,
        Arrangement source,
        (List<GuitarNote> Notes, List<Chord> Chords, List<HandShape> HandShapes, List<FretAnchor> Anchors) content)
        : IChartAction, ILinkPolicyAction
    {
        private PhraseCatalogEntry? _stored;

        /// <summary>A riff library file: it cannot touch linked content.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.Retain;

        public void Execute()
        {
            if (PlanTrial.Active) return;
            _stored = library.Add(name, source, content.Notes, content.Chords, content.HandShapes, content.Anchors) ??
                      throw new InvalidOperationException($"the riff library could not store \"{name}\"");
        }

        public void Undo()
        {
            if (_stored is null) return;
            library.Remove(_stored);
            _stored = null;
        }
    }
}

/// <summary>
///     The <see cref="PasteRiffStep" /> on the allow-list: the Riff library's Paste
///     (<see cref="EditingClipboardCoordinator.PastePhrase" />): the same fit check
///     (<see cref="PhrasePasteCompatibility" />), the riff shifted to the position (<see cref="ClipboardPayload.ShiftedTo" />)
///     and dropped through the highway's drag-and-drop command with nothing removed. Paste by name takes a name only one
///     riff has, as the panel's paste by name does.
/// </summary>
internal sealed class PasteRiffStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(PasteRiffStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var paste = (PasteRiffStep)step;
        if (ChordStepPlan.Resolve(project, paste.Arrangement, paste.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (paste.Library is not { } library) return RiffPlan.NoLibrary;
        if (Find(library, paste) is not { } entry) return Missing(library, paste);

        var check = PhrasePasteCompatibility.Evaluate(entry, arrangement);
        if (check.IsBlocked)
        {
            return ChartOperationStepPlan.Refused(Codes.RiffDoesNotFit,
                $"\"{entry.Name}\" cannot go into \"{arrangement.Name}\": {string.Join(", ", check.Issues.Select(i => i.LocalizationKey))}");
        }

        var payload = entry.Payload.ShiftedTo(paste.At);
        var action = HandShapeBarCommit.Build(policy, project, arrangement, level,
            new HighwayDragDropChange([], payload.Notes, [], payload.Chords, [], payload.HandShapes, [], payload.Anchors),
            [], payload.ChordTemplates, true, paste.Config ?? new AppConfig());
        return action is null
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"pasting \"{entry.Name}\" there changes nothing")
            : new ChartOperationStepPlan(action, payload.Notes.Count + payload.Chords.Count, null);
    }

    private static PhraseCatalogEntry? Find(IPhraseCatalogService library, PasteRiffStep paste)
    {
        if (paste.RiffId is { } id) return RiffPlan.ById(library, id);
        var named = Named(library, paste.RiffName);
        return named.Count == 1 ? named[0] : null;
    }

    private static ChartOperationStepPlan Missing(IPhraseCatalogService library, PasteRiffStep paste)
    {
        if (paste.RiffId is null && paste.RiffName is null)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "name the riff by its id (riff) or its name (name)");
        if (paste.RiffId is { } id) return RiffPlan.Unknown($"\"{id}\"");
        return Named(library, paste.RiffName).Count > 1
            ? ChartOperationStepPlan.Refused(Codes.RiffAmbiguous, $"more than one riff is called \"{paste.RiffName}\": name it by its id")
            : RiffPlan.Unknown($"called \"{paste.RiffName}\"");
    }

    // The panel's paste by name: trimmed, compared without case, as IPhraseCatalogService.FindByName compares.
    private static List<PhraseCatalogEntry> Named(IPhraseCatalogService library, string? name)
    {
        var trimmed = (name ?? "").Trim();
        return trimmed.Length == 0 ? [] : [.. library.Entries.Where(e => string.Equals(e.Name, trimmed, StringComparison.OrdinalIgnoreCase))];
    }
}

/// <summary>
///     The <see cref="RenameRiffStep" /> on the allow-list: the Riff library's Rename (<see cref="IPhraseCatalogService.Rename" />).
///     Undo renames it back.
/// </summary>
internal sealed class RenameRiffStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RenameRiffStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var rename = (RenameRiffStep)step;
        if (rename.Library is not { } library) return RiffPlan.NoLibrary;
        if (RiffPlan.ById(library, rename.RiffId) is not { } entry) return RiffPlan.Unknown($"\"{rename.RiffId}\"");
        var name = (rename.NewName ?? "").Trim();
        if (name.Length == 0) return ChartOperationStepPlan.Refused(Codes.NameInvalid, "a riff needs a name");
        return string.Equals(name, entry.Name, StringComparison.Ordinal)
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"the riff is already called \"{name}\"")
            : new ChartOperationStepPlan(new RiffRenameAction(library, entry.Id, name, entry.Name), 1, null);
    }

    private sealed class RiffRenameAction(IPhraseCatalogService library, string id, string name, string before) : IChartAction, ILinkPolicyAction
    {
        /// <summary>A riff library file: it cannot touch linked content.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.Retain;

        public void Execute() => Rename(name);

        public void Undo() => Rename(before);

        private void Rename(string to)
        {
            if (PlanTrial.Active) return;
            if (RiffPlan.ById(library, id) is not { } entry || !library.Rename(entry, to))
                throw new InvalidOperationException($"the riff library could not rename \"{id}\"");
        }
    }
}

/// <summary>
///     The <see cref="DeleteRiffStep" /> on the allow-list: the Riff library's Delete (<see cref="IPhraseCatalogService.Remove" />).
///     The file's bytes are kept, so undo writes the riff back under the same id.
/// </summary>
internal sealed class DeleteRiffStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(DeleteRiffStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var delete = (DeleteRiffStep)step;
        if (delete.Library is not { } library) return RiffPlan.NoLibrary;
        return RiffPlan.ById(library, delete.RiffId) is { } entry
            ? new ChartOperationStepPlan(new RiffDeleteAction(library, entry.Id), 1, null)
            : RiffPlan.Unknown($"\"{delete.RiffId}\"");
    }

    private sealed class RiffDeleteAction(IPhraseCatalogService library, string id) : IChartAction, ILinkPolicyAction
    {
        private byte[]? _file;
        private DateTime _written;

        /// <summary>A riff library file: it cannot touch linked content.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.Retain;

        private string FilePath => Path.Combine(library.StorageDirectory, id + PhraseCatalogService.FileExtension);

        public void Execute()
        {
            if (PlanTrial.Active) return;
            if (RiffPlan.ById(library, id) is not { } entry) throw new InvalidOperationException($"no riff \"{id}\" to delete");
            _file = File.ReadAllBytes(FilePath);
            _written = File.GetLastWriteTimeUtc(FilePath);
            if (!library.Remove(entry)) throw new InvalidOperationException($"the riff library could not delete \"{id}\"");
        }

        public void Undo()
        {
            if (_file is null) return;
            Directory.CreateDirectory(library.StorageDirectory);
            File.WriteAllBytes(FilePath, _file);
            File.SetLastWriteTimeUtc(FilePath, _written);
            _file = null;
            library.InvalidateCache();
        }
    }
}
