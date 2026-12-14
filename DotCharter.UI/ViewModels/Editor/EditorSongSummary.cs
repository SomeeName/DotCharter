// The empty editor's launch card and the song map's caption: two read-outs of the
// loaded project that the timeline area binds.
using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.UI.ViewModels.Editor;

/// <summary>What the editor shows about the loaded song as a whole: the launch card over an empty timeline and the song map's length and bar count.</summary>
public sealed class EditorSongSummary : ObservableObject
{
    private static readonly string[] ProjectDrivenNames = [nameof(IsEditorLaunchCardVisible), nameof(SongMapFacts), nameof(SongMapDuration)];

    private readonly ProjectState _projectState;
    private readonly ILocalizationService _localization;

    public EditorSongSummary(ProjectState projectState, ILocalizationService localization)
    {
        _projectState = projectState;
        _localization = localization;
        projectState.PropertyChanged += (_, e) =>
        {
            if (!IsProjectDriven(e.PropertyName)) return;
            foreach (var name in ProjectDrivenNames) OnPropertyChanged(name);
        };
    }

    private static bool IsProjectDriven(string? propertyName) =>
        propertyName is nameof(ProjectState.TotalAudioLengthMs)
            or nameof(ProjectState.ActiveProject) or nameof(ProjectState.ActiveArrangement)
            or nameof(ProjectState.Beats) or nameof(ProjectState.CurrentProjectPath);

    /// <summary>
    ///     The LAUNCH CARD over the empty timeline (New / Open / Attach Audio +
    ///     the recent list). Its predecessor (`IsEditorEmptyHintVisible`)
    ///     tracked AUDIO only — after a GP import (a 1000-note chart, no audio)
    ///     the "open a project or drop an audio file" hint sat over a full
    ///     chart. Content-aware now: no chart content AND no audio ⇒ the card;
    ///     a chart without audio shows the chart, covered by nothing.
    /// </summary>
    public bool IsEditorLaunchCardVisible =>
        ShowsLaunchCard(_projectState.TotalAudioLengthMs, _projectState.ActiveProject, _projectState.CurrentProjectPath);

    /// <summary>
    ///     The whole rule, static so it tests without the shell: no audio, no
    ///     chart content, and NO PROJECT PATH. The third term is what dismisses
    ///     the card after File > New Project - a fresh project has neither audio
    ///     nor notes, so the content rule alone left "open a project or drop an
    ///     audio file here" sitting over the project the user had just created.
    ///     The path is set by every create/open/import
    ///     (<c>NewProjectCreator</c>, <c>ProjectSessionService</c>, the EOF
    ///     import) and cleared to "" only when the untitled
    ///     default project is installed, which is exactly the state the card is
    ///     for.
    /// </summary>
    internal static bool ShowsLaunchCard(double totalAudioMs, ChartProject? project, string? projectPath)
        => totalAudioMs <= 0 && string.IsNullOrEmpty(projectPath) && !ProjectHasChartContent(project);

    /// <summary>
    ///     "Is there anything a launch card would cover?" — any note or chord on
    ///     any level, or any vocal phrase. Static + internal so the rule tests
    ///     without constructing the shell. Deliberately NOT per-edit reactive:
    ///     the card can only be dismissed by an open/new/attach (all of which
    ///     raise project-level changes), because an empty default project has no
    ///     beat grid to place a note against.
    /// </summary>
    internal static bool ProjectHasChartContent(ChartProject? project)
    {
        if (project == null) return false;
        foreach (var arrangement in project.Arrangements)
        {
            foreach (var level in arrangement.Levels)
            {
                if (level.Notes.Count > 0 || level.Chords.Count > 0)
                    return true;
            }
        }

        foreach (var vocalTrack in project.VocalTracks)
        {
            if (vocalTrack.Phrases.Count > 0)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The line under the minimap's <c>SONG MAP</c> eyebrow —
    ///     <c>4:12 · 84 BARS</c>. Both halves are real data: the duration is the
    ///     loaded audio's, the bar count is the chart's own beat map.
    ///     <para>
    ///         Recomputed on demand rather than cached, and re-announced when the
    ///         project, the arrangement, the beat map or the audio length changes
    ///         — deliberately NOT per beat. `ProjectState.Beats` is an
    ///         `ObservableCollection` and a project load appends to it one marker
    ///         at a time, so subscribing to its `CollectionChanged` would make an
    ///         O(n) count run n times during every open. The consequence is
    ///         narrow and known: Insert/Remove Beat leaves the bar count stale
    ///         until the next project or arrangement change.
    ///     </para>
    /// </summary>
    public string SongMapFacts
    {
        get
        {
            var bars = 0;
            foreach (var beat in _projectState.Beats)
            {
                if (beat.IsMeasure)
                    bars++;
            }

            return SongMapCaption.Describe(
                _projectState.TotalAudioLengthMs, bars,
                _localization.Plural(
                    "Timeline_SongMap_BarOne", "Timeline_SongMap_BarsFmt", bars),
                separator: "\n");
        }
    }

    /// <summary>The narrow song map cell prints only the length; the bar count is in its tooltip.</summary>
    public string SongMapDuration => SongMapCaption.Duration(_projectState.TotalAudioLengthMs) ?? string.Empty;
}
