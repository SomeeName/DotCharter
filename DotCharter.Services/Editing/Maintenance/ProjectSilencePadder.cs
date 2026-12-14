using System.Globalization;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Session;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
/// Tempo map ▸ Add silence, the verb behind
///     <see cref="ITempoMapMaintenance.AddSilenceAtBeginningAsync" /> and
///     <see cref="ITempoMapMaintenance.AddSilenceAtEndAsync" />: padded copies of the song
///     and its stems are written beside the originals in the project folder, and the project
///     switches to them in ONE undo step. At the start the chart moves with the music
///     (<see cref="SilenceSpliceTimeline" />); at the end nothing moves. Undo points the project
///     back at the original files, which are never touched.
///     <para>
///         <see cref="TempoMapMaintenance" /> owns it and hands it the whole-project
///         snapshot step every tempo verb records, so the undo node is the same kind the
///         other tempo-map verbs push; this class adds only the audio reload around it.
///     </para>
/// </summary>
internal sealed class ProjectSilencePadder(
    ProjectState projectState,
    IProjectSessionService projectSession,
    IHistoryService history,
    IAppLogger logger,
    IAudioSilenceSplicer? splicer,
    Func<ChartProject, ChartProject, IChartAction> projectSnapshot)
{
    /// <summary>The audio reload the last add-silence step started; awaited before its status line.</summary>
    private Task _pendingAudioReload = Task.CompletedTask;

    /// <summary>Bumped by every undo or redo, so a stem alignment a later one overtook applies nothing.</summary>
    private int _switchGeneration;

    /// <summary>The audio reload (and stem alignment) the last step, undo or redo started.</summary>
    internal Task PendingAudioReload => _pendingAudioReload;

    /// <summary>Pads <paramref name="seconds" /> of silence at the start or the end. The result says what
    /// happened, or why nothing did; <see cref="CommandResult.Succeeded" /> when the silence was added.</summary>
    public async Task<CommandResult> AddSilenceAsync(double seconds, bool atStart)
    {
        var project = projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        var sanitized = Math.Max(0, seconds);
        if (sanitized <= 0) return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

        var amount = sanitized.ToString("0.###", CultureInfo.CurrentCulture);
        var refused = await SpliceAsync(project, atStart ? sanitized : 0, atStart ? 0 : sanitized,
            CommandResult.Done("Status_AddingSilence", amount),
            after => { if (atStart) SilenceSpliceTimeline.ShiftForLeadingSilence(after, sanitized * 1000.0); });
        if (refused != null) return refused;

        logger.Info(AppLogCategory.Editing,
            $"Added {sanitized:0.###} s of silence at the {(atStart ? "start" : "end")}: audio '{project.AudioFileName}'" +
            $"{(atStart ? ", chart shifted" : "")}.");
        return CommandResult.Done(atStart ? "Status_SilenceAddedAtStart" : "Status_SilenceAddedAtEnd", amount);
    }

    /// <summary>
    ///     Tempo map ▸ Start &amp; end ▸ Put the first beat at: pads or cuts the silence at the
    ///     start so the first downbeat lands exactly on <paramref name="targetSeconds" />
    ///     (<see cref="FirstBeatPlacement" />). Only silence the app put there itself
    ///     (<c>MainAudioOffsetAdded</c>) is ever cut; when more would have to go, whole measures fill
    ///     a little added silence instead. Everything timed moves with the audio, in ONE undo step.
    /// </summary>
    public async Task<CommandResult> PutFirstBeatAtAsync(double targetSeconds)
    {
        var project = projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        if (project.Beats.Count == 0 || !double.IsFinite(targetSeconds))
            return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

        var targetMs = Math.Max(0, targetSeconds) * 1000.0;
        var target = (targetMs / 1000.0).ToString("0.###", CultureInfo.CurrentCulture);
        var plan = FirstBeatPlacement.Plan(project.Beats[0].Time, targetMs, TempoMapBeats.PrependMeasureMs(project),
            project.Chart.MainAudioOffsetAdded);
        if (plan.Move == FirstBeatMove.None) return CommandResult.NothingToDo("Status_FirstBeatAlreadyAt", target);

        // Added measures change the grid against the music; padding and cutting do not.
        if (plan.Move == FirstBeatMove.AddMeasures && project.IsBeatMapLocked) return CommandResult.BeatMapLocked();

        var beatCount = plan.Measures * Math.Max(1, project.Beats[0].BeatsInMeasure);
        void Move(ChartProject after)
        {
            SilenceSpliceTimeline.ShiftForLeadingSilence(after, plan.LeadingMs);
            if (beatCount > 0)
            {
                TempoMapBeats.PrependBeats(after, beatCount);
                ChartProjectPositions.ShiftAll(after, new FractionalPosition(beatCount));
            }

            // Rounding only: every case above already lands within a hair of the target.
            after.Beats[0].Time = targetMs;
        }

        var amount = (Math.Abs(plan.LeadingMs) / 1000.0).ToString("0.###", CultureInfo.CurrentCulture);
        if (Math.Abs(plan.LeadingMs) < FirstBeatPlacement.ToleranceMs)
        {
            // Whole measures fill the gap exactly: no silence to add, so the audio stays.
            var before = ChartProjectCloner.Clone(project, retainIdentities: true);
            var after = ChartProjectCloner.Clone(project, retainIdentities: true);
            Move(after);
            history.Do(projectSnapshot(before, after));
        }
        else
        {
            var refused = await SpliceAsync(project, plan.LeadingMs / 1000.0, 0,
                CommandResult.Done("Status_MovingFirstBeat", target), Move);
            if (refused != null) return refused;
        }

        logger.Info(AppLogCategory.Editing,
            $"Put the first beat at {targetMs:0.###} ms: {plan.Move}, {plan.LeadingMs:0.###} ms at the start, " +
            $"{plan.Measures} measure(s) ({beatCount} beat(s)) added; audio '{project.AudioFileName}'.");
        return plan.Move switch
        {
            FirstBeatMove.Pad => CommandResult.Done("Status_FirstBeatPadded", amount, target),
            FirstBeatMove.Trim => CommandResult.Done("Status_FirstBeatTrimmed", amount, target),
            _ => CommandResult.Counted(CommandOutcome.Done, "Status_FirstBeatMeasuresAddedOne", "Status_FirstBeatMeasuresAdded",
                plan.Measures, amount, target)
        };
    }

    /// <summary>
    ///     The splice every step here shares: writes the song and its stems with
    ///     <paramref name="leadingSeconds" /> added at the start (negative: cut off) and
    ///     <paramref name="trailingSeconds" /> at the end, then switches the project to them in ONE
    ///     undo step, with <paramref name="moveChart" /> applied to the new side. Null when the step was
    ///     recorded; otherwise the result that says why nothing happened.
    ///     <paramref name="progress" /> is the one line said while the files are written (see
    ///     <see cref="ProjectState.Report" />).
    /// </summary>
    private async Task<CommandResult?> SpliceAsync(ChartProject project, double leadingSeconds, double trailingSeconds,
        CommandResult progress, Action<ChartProject> moveChart)
    {
        var audioPath = ResolveCurrentAudioPath();
        if (audioPath == null)
            return CommandResult.NothingToDo("Status_ProjectAudioMissing").AsWarning();

        // The padded files are written into the project folder, never beside a source the
        // charter keeps elsewhere, so an unsaved session has nowhere to put them.
        var projectDir = ProjectDirectory();
        if (projectDir == null || splicer == null)
            return CommandResult.NothingToDo("Status_AddSilenceNeedsSavedProject").AsWarning();

        projectState.Report(progress);
        var stems = ResolveStemFiles(project, projectDir);
        var request = new SilenceSpliceRequest(audioPath, [.. stems.Select(s => s.File)], projectDir,
            leadingSeconds, trailingSeconds, projectState.CurrentSongIdentity);
        var result = await splicer.SpliceAsync(request);
        if (!result.Succeeded)
        {
            return CommandResult.Failed(result.Failure switch
            {
                SilenceSpliceFailure.NoFfmpeg => "Status_AddSilenceFailed_NoFfmpeg",
                SilenceSpliceFailure.StemFailed => "Status_AddSilenceFailed_Stem",
                _ => "Status_AddSilenceFailed_Audio"
            });
        }

        if (!ReferenceEquals(projectState.ActiveProject, project))
        {
            // Another song was opened while the files were written; they stay on disk unused.
            logger.Warning(AppLogCategory.Editing, "Add silence finished for a song that is no longer open; not applied.");
            return CommandResult.Silent;
        }

        var before = ChartProjectCloner.Clone(project, retainIdentities: true);
        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        after.AudioFileName = Path.GetRelativePath(projectDir, result.AudioPath!);
        for (var i = 0; i < stems.Count; i++)
            after.Stems[stems[i].Index].Path = Path.GetRelativePath(projectDir, result.Stems[i].Path);
        moveChart(after);

        var sides = new SpliceSides(before.AudioFileName, after.AudioFileName, SpliceStemSet.Of(before.Stems),
            SpliceStemSet.Of(after.Stems), leadingSeconds, trailingSeconds);
        history.Do(new AudioSpliceAction(this, projectSnapshot(before, after), sides));
        await _pendingAudioReload;
        logger.Info(AppLogCategory.Editing,
            $"Spliced the audio: {leadingSeconds:0.###} s at the start, {trailingSeconds:0.###} s at the end; " +
            $"audio '{after.AudioFileName}', {stems.Count} stem(s).");
        return null;
    }

    /// <summary>The project's stems that exist on disk, with their index in <c>Stems</c>. A relative
    /// path is resolved the way the stem mixer resolves it: the project folder, then the audio's.</summary>
    private List<(int Index, SilenceSpliceFile File)> ResolveStemFiles(ChartProject project, string projectDir)
        => ResolveStemFiles(project.Stems, projectDir);

    private List<(int Index, SilenceSpliceFile File)> ResolveStemFiles(IReadOnlyList<Stem> stems, string projectDir)
    {
        var audioDir = ProjectAudioLocator.ResolveOutputDirectory(
            projectState.CurrentProjectPath, projectState.CurrentAudioFileName);
        var found = new List<(int, SilenceSpliceFile)>();
        for (var i = 0; i < stems.Count; i++)
        {
            var stem = stems[i];
            // Data from the .dcproj: a UNC, device or network-drive path is refused unprobed.
            if (!ProjectRelativePath.IsReadableMediaReference(stem.Path)) continue;
            var path = Path.IsPathRooted(stem.Path)
                ? stem.Path
                : new[] { projectDir, audioDir }
                    .Where(d => !string.IsNullOrEmpty(d))
                    .Select(d => Path.Combine(d!, stem.Path))
                    .FirstOrDefault(File.Exists);
            if (path != null && File.Exists(path)) found.Add((i, new SilenceSpliceFile(stem.Name, path)));
        }

        return found;
    }

    private string? ProjectDirectory()
    {
        var projectPath = projectState.CurrentProjectPath;
        if (string.IsNullOrWhiteSpace(projectPath)) return null;
        var directory = Path.GetDirectoryName(Path.GetFullPath(projectPath));
        return string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory) ? null : directory;
    }

    private string? ResolveCurrentAudioPath()
        => ProjectAudioLocator.TryResolve(projectState.CurrentProjectPath, projectState.CurrentAudioFileName);

    /// <summary>
    ///     Points the session at the project's audio file and reloads it. The stem mixer follows the
    ///     audio file name and reloads the stems the project now lists.
    /// </summary>
    private void ReloadProjectAudio()
    {
        var project = projectState.ActiveProject;
        if (project == null) return;
        _pendingAudioReload = CommitAndLoadAsync(project);
    }

    private Task CommitAndLoadAsync(ChartProject project)
    {
        projectState.CommitSongAudio(project, project.AudioFileName);
        var path = ResolveCurrentAudioPath();
        if (path != null) return ReloadAudioAsync(path);
        logger.Warning(AppLogCategory.Audio, $"Add silence: '{project.AudioFileName}' is missing; the audio was not reloaded.");
        return Task.CompletedTask;
    }

    private async Task ReloadAudioAsync(string path)
    {
        try
        {
            await projectSession.LoadAudioFile(path, generateBeats: false);
        }
        catch (Exception ex)
        {
            logger.Error(AppLogCategory.Audio, $"Add silence: could not load '{path}'.", ex);
        }
    }

    /// <summary>
    ///     One undo or redo of the step. The snapshot puts back the chart, the audio name and the stems
    ///     it recorded, but stems separated AFTER the step was recorded are not in it: they were made
    ///     from the audio that was playing, and would play a lead (or a trail) out of step with the
    ///     audio the snapshot switches to. Those stems are kept and lined up instead: a known
    ///     earlier answer, a cached set made from the new audio, or new files padded or trimmed by the
    ///     step's silence. Until they are ready the old audio and its stems keep playing together.
    /// </summary>
    private void SwitchSide(Action restore, SpliceSides sides, bool toPadded, SpliceStemMemo memo)
    {
        var live = SpliceStemSet.Clone(projectState.ActiveProject?.Stems ?? []);
        var committed = projectState.CurrentAudioFileName;
        restore();
        _switchGeneration++;
        var project = projectState.ActiveProject;
        if (project == null) return;

        var fromPadded = SideOf(committed, sides);
        var recorded = fromPadded == true ? sides.PaddedStems : sides.OriginalStems;
        if (fromPadded is not { } from || live.Count == 0 || SpliceStemSet.Same(live, recorded))
        {
            ReloadProjectAudio();
            return;
        }

        var target = project.AudioFileName;
        SpliceStemSet.Replace(project.Stems, live);
        // Still the audio these stems were made from: an alignment the user overtook before it finished.
        if (from == toPadded)
        {
            ReloadProjectAudio();
            return;
        }

        if (memo.TryGet(toPadded, live, StemExists) is { } known)
        {
            SpliceStemSet.Replace(project.Stems, known);
            ReloadProjectAudio();
            return;
        }

        project.AudioFileName = committed!;
        _pendingAudioReload = AlignThenLoadAsync(project, live, target, toPadded, sides, memo, _switchGeneration);
    }

    private async Task AlignThenLoadAsync(ChartProject project, List<Stem> live, string target, bool toPadded,
        SpliceSides sides, SpliceStemMemo memo, int generation)
    {
        var (aligned, failed) = await AlignAsync(live, target, toPadded, sides);
        if (generation != _switchGeneration || !ReferenceEquals(projectState.ActiveProject, project)) return;

        SpliceStemSet.Replace(project.Stems, aligned);
        if (failed.Count == 0)
        {
            memo.Remember(toPadded, live, aligned);
        }
        else
        {
            var names = string.Join(", ", failed);
            logger.Warning(AppLogCategory.Audio, $"Add silence: {failed.Count} stem(s) could not be lined up with '{target}' and are muted: {names}.");
            projectState.Report(CommandResult.Done("Status_AddSilenceStemsNotAligned", names).AsWarning());
        }

        project.AudioFileName = target;
        await CommitAndLoadAsync(project);
    }

    /// <summary>The stems lined up with <paramref name="target" />; one that cannot be is kept muted
    /// and named, never played out of step.</summary>
    private async Task<(List<Stem> Aligned, List<string> Failed)> AlignAsync(List<Stem> live, string target,
        bool toPadded, SpliceSides sides)
    {
        var aligned = SpliceStemSet.Clone(live);
        var paths = new string?[live.Count];
        var projectDir = ProjectDirectory();
        var targetPath = ProjectAudioLocator.TryResolve(projectState.CurrentProjectPath, target);
        if (projectDir != null && targetPath != null && splicer != null)
        {
            var files = ResolveStemFiles(live, projectDir);
            try
            {
                var result = await splicer.AlignStemsAsync(new StemAlignRequest(targetPath, [.. files.Select(f => f.File)],
                    projectDir, sides.LeadingSeconds, sides.TrailingSeconds, toPadded, projectState.CurrentSongIdentity));
                for (var i = 0; i < files.Count && i < result.Paths.Count; i++)
                    paths[files[i].Index] = result.Paths[i] is { } path ? Path.GetRelativePath(projectDir, path) : null;
            }
            catch (Exception ex)
            {
                logger.Error(AppLogCategory.Audio, "Add silence: the stems could not be lined up.", ex);
            }
        }

        var failed = new List<string>();
        for (var i = 0; i < aligned.Count; i++)
        {
            if (paths[i] is { } path)
            {
                aligned[i].Path = path;
            }
            else
            {
                aligned[i].Muted = true;
                failed.Add(aligned[i].Name);
            }
        }

        return (aligned, failed);
    }

    /// <summary>True when the session plays the padded audio, false the original, null neither (another
    /// step changed the audio since; then nothing is lined up, as before).</summary>
    private bool? SideOf(string? committed, SpliceSides sides)
    {
        var audio = FullAudioPath(committed);
        if (audio == null) return null;
        if (string.Equals(audio, FullAudioPath(sides.PaddedAudio), StringComparison.OrdinalIgnoreCase)) return true;
        return string.Equals(audio, FullAudioPath(sides.OriginalAudio), StringComparison.OrdinalIgnoreCase) ? false : null;
    }

    private string? FullAudioPath(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        var directory = ProjectDirectory();
        if (Path.IsPathRooted(reference)) return Path.GetFullPath(reference);
        return directory == null ? null : Path.GetFullPath(Path.Combine(directory, reference));
    }

    private bool StemExists(Stem stem)
    {
        var directory = ProjectDirectory();
        return directory != null && ResolveStemFiles([stem], directory).Count == 1;
    }

    /// <summary>
    /// Add silence: the project snapshot plus the audio it plays and the stems that go with it. Both
    ///     ways round, the session then plays the snapshot's audio file with stems that line up with it;
    ///     the files themselves are never deleted.
    /// </summary>
    private sealed class AudioSpliceAction(ProjectSilencePadder padder, IChartAction snapshot, SpliceSides sides)
        : IChartAction, ILinkPolicyAction
    {
        private readonly SpliceStemMemo _memo = new();

        /// <summary>Linked measures: a whole-chart tool; placements it makes differ are unlinked, never propagated to.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

        public long EstimatedBytes => snapshot.EstimatedBytes;

        public void Execute() => padder.SwitchSide(snapshot.Execute, sides, toPadded: true, _memo);

        public void Undo() => padder.SwitchSide(snapshot.Undo, sides, toPadded: false, _memo);
    }
}
