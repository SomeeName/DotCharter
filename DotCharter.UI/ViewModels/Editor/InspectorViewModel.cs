// InspectorViewModel: the hub of the inspector's tab view models, the tab strip, the selection it follows and the events it forwards to its collaborators - what the Sound tab shows (InspectorSelectionState), the selection's findings and the 150 ms issue debounce (SelectionIssuesFeed), the note badges (NoteReadouts) and the one-undo-step writes (SelectionMutationDispatcher).

using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Tone.UI.ViewModels.Shell;
using DotCharter.UI.Controls;
using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.UI.Platform;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Panels;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.Presentation.Screens.Editor;

namespace DotCharter.UI.ViewModels.Editor;

public partial class InspectorViewModel : ViewModelBase, IDisposable, IInspectorIssuesHost
{
    private static readonly PropertyChangedEventArgs PlayheadLabelChangedArgs = new(nameof(PlayheadLabel));

    private readonly ChartEditorViewModel _chartEditor;
    private readonly InspectorTabs _tabs;
    private readonly IHistoryService _historyService;
    private readonly ProjectState _projectState;
    private readonly ILocalizationService _localization;
    private readonly InspectorSelectionState _selectionState;
    private readonly SelectionIssuesFeed _issuesFeed;
    private readonly NoteReadouts _noteReadouts;
    private readonly SelectionMutationDispatcher _mutations;

    // The chord-bend string picker's target: one string inside SelectedChord.
    [ObservableProperty] private ChordNote? _bendTargetChordNote;

    // Guitar-Pro-style bend editor. One instance per selection target:
    //   * NoteBendEditor edits SelectedNote.BendValues
    //   * ChordBendEditor edits BendTargetChordNote.BendValues (which is
    //     one string inside SelectedChord).
    //
    // When the selection changes we rebuild the editors so their internal
    // projection of slots/steps is fresh. History undo calls
    // ReloadFromDomain on both editors so the graph reflects the
    // re-applied state.
    [ObservableProperty] private BendEditorViewModel? _chordBendEditor;
    [ObservableProperty] private BendEditorViewModel? _noteBendEditor;

    [ObservableProperty] private ObservableCollection<ChordNote> _chordBendStrings = [];

    // The placement board's grid: the arrangement's string count, colours and names.
    [ObservableProperty] private int _noteStringCount = 6;
    [ObservableProperty] private StringColorLayout _noteColorLayout = StringColorLayout.Standard(StandardOpenStrings.DefaultStringCount);
    [ObservableProperty] private IReadOnlyList<string>? _noteTuningNames;

    [ObservableProperty] private Chord? _selectedChord;

    [ObservableProperty] private GuitarNote? _selectedNote;
    [ObservableProperty] private int _selectedTabIndex;

    /// <summary>Whether the ONE selected chord ships as Rocksmith's repeat box and,
    /// when it does not, why. Empty for no chord or several.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChordRepeatVerdict))]
    private string _chordRepeatVerdict = string.Empty;

    /// <summary>
    ///     The one selected note or chord carries a bend, so the Sound rail's Bends entry wears a
    ///     dot. Bends is a section of its own: a disclosure that opens by
    ///     itself for a bent sound would steal the section the
    ///     user is working in, so the rail says it instead.
    /// </summary>
    [ObservableProperty] private bool _selectionHasBends;

    /// <summary>The chord whose strings <see cref="ChordBendStrings" /> was
    /// last built from — the reference test behind the target's survival. A
    /// mutation keeps the Chord instance and swaps its ChordNotes, so identity
    /// here means "the same chord, re-read", and a DIFFERENT chord is a fresh
    /// selection that legitimately starts at its lowest string.</summary>
    private Chord? _bendTargetChord;

    // Note and Chord are merged into ONE `Sound` tab whose
    // content is a function of the SELECTION, not of which header was clicked
    // (04-inspector-redesign.md §3): they authored the same thing through two
    // headers, two footers and three fretboards.
    public bool IsSoundTabSelected => SelectedTabIndex == 0;
    public bool IsMixerTabSelected => SelectedTabIndex == 1;
    public bool IsSongTabSelected => SelectedTabIndex == SongTabIndex;
    public bool IsLyricsTabSelected => SelectedTabIndex == LyricsTabIndex;
    public bool IsIssuesTabSelected => SelectedTabIndex == 4;
    public bool IsNotesTabSelected => SelectedTabIndex == 5;

    /// <summary>
    ///     The Riff Library, an inspector TAB rather than a dock
    ///     pane. A dock pane would be a second tab strip under the inspector's own, and
    ///     that strip should not exist — the Stem Mixer
    ///     pane duplicated the Mixer tab outright, and a riff library is the same
    ///     kind of thing as the other tabs: a surface you edit the open chart
    ///     from. One strip.
    /// </summary>
    public bool IsRiffLibraryTabSelected => SelectedTabIndex == RiffLibraryTabIndex;

    public bool IsChordShapesTabSelected => SelectedTabIndex == ChordShapesTabIndex;

    /// <summary>The open arrangement's string names, low string first (the v3 Chord area's board).</summary>
    public IReadOnlyList<string> StringLabels => DotCharter.Core.Labels.TuningDisplayNames.For(_chartEditor.ActiveArrangement) ?? [];

    /// <summary>True while the user's explicit tab pick should hold —
    /// selection-driven auto-switching (note ⇒ Note tab, chord ⇒ Chord tab)
    /// then stops stomping their choice. Every write to
    /// <see cref="SelectedTabIndex" /> outside <see cref="AutoSelectTab" />
    /// is by definition a user pick (the tab header click path). The pin is
    /// NOT forever (that would kill auto-switching for the whole
    /// session after one click): a user selection of a DIFFERENT sound kind
    /// (note ⇄ chord) is fresh intent and releases it. Programmatic
    /// selections (<see cref="InspectorIssuesViewModel.JumpToIssue" />) never touch the pin or switch
    /// tabs — the Issues triage loop stays on the Issues tab.</summary>
    private bool _userPinnedTab;

    private bool _autoSwitchingTab;

    /// <summary>Set around selection mutations the INSPECTOR itself makes
    /// (issue jumps): those must not be mistaken for user intent.</summary>
    private bool _programmaticSelection;

    /// <summary>Sound kind of the last selection change (0 none, 1 note,
    /// 2 chord) — the transition detector behind the pin release.</summary>
    private int _lastSelectionKind;

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (!_autoSwitchingTab) _userPinnedTab = true;
        OnPropertyChanged(nameof(IsSoundTabSelected));
        SoundV2.IsTabSelected = IsSoundTabSelected;
        OnPropertyChanged(nameof(IsMixerTabSelected));
        OnPropertyChanged(nameof(IsSongTabSelected));
        OnPropertyChanged(nameof(IsLyricsTabSelected));
        OnPropertyChanged(nameof(IsIssuesTabSelected));
        OnPropertyChanged(nameof(IsNotesTabSelected));
        OnPropertyChanged(nameof(IsRiffLibraryTabSelected));
        OnPropertyChanged(nameof(IsChordShapesTabSelected));
        _tabActivation.Activated(value);
    }

    /// <summary>What leaving and opening a tab does (commit a draft, catch a hidden tab up).</summary>
    private readonly InspectorTabActivation _tabActivation;

    /// <summary>Index of the Lyrics tab, whose draft is committed when the strip leaves it.</summary>
    internal const int LyricsTabIndex = 3;

    /// <summary>Index of the Song tab, which hosts the Phrases section beside Sections and Tones.</summary>
    internal const int SongTabIndex = 2;

    /// <summary>Index of the Mixer tab. Named for the same reason as the two
    /// below: the shell selects it when "show the stem mixer" is asked for.</summary>
    internal const int MixerTabIndex = 1;

    /// <summary>Index of the Riff Library tab (0.42.4, was a dock pane).</summary>
    internal const int RiffLibraryTabIndex = 6;

    /// <summary>Index of the Chord shapes tab: every chord template, its uses and duplicates.</summary>
    internal const int ChordShapesTabIndex = 7;

    /// <summary>Index of the merged Sound tab — where a sound selection lands.</summary>
    internal const int SoundTabIndex = 0;

    private void AutoSelectTab(int index)
    {
        if (_userPinnedTab) return;
        _autoSwitchingTab = true;
        SelectedTabIndex = index;
        _autoSwitchingTab = false;
    }

    public InspectorViewModel(
        ChartEditorViewModel chartEditor,
        IHistoryService historyService,
        IHighwayEditingService highwayEditingService,
        TransportViewModel transport,
        ProjectState projectState,
        ILocalizationService localization,
        IConfigurationService configuration,
        InspectorTabs tabs,
        SoundSectionsViewModel sections,
        DotCharter.Services.Editing.Phrases.IPhraseIterationPropagationService? phrasePropagation = null)
    {
        _tabs = tabs;
        Sections = sections;
        _chartEditor = chartEditor;
        _historyService = historyService;
        _projectState = projectState;
        _localization = localization;
        _selectionState = new InspectorSelectionState(SelectedNotes, SelectedChords, SelectedHandShapes, localization);
        _noteReadouts = new NoteReadouts(localization);
        // The "Apply to" ladder reaches past the selection only while the Sound tab
        // shows the chord panel's scope and its lit rung is not the selection itself
        // (a note or a multi-selection without a chord in it: an edit is never
        // broader than the bar above it).
        _mutations = new SelectionMutationDispatcher(chartEditor, SelectedNotes, SelectedChords, highwayEditingService,
            historyService, projectState,
            () => Sections.HasChordScope && ChordTemplateEditor.TechniqueTargets() is { IsSelection: false } targets
                ? targets.Chords
                : null,
            chords => ChordTemplateEditor.Ladder.DescribeTechnique(chords));
        StagedEdits = new InspectorStagedEdits(chartEditor, historyService, highwayEditingService, localization, projectState,
            () => transport.GridDivisor, _mutations.ChordTargets);
        Sections.PropertyChanged += OnSectionsChanged;
        Transport = transport;
        ProjectState = projectState;
        IssuesSections = new IssuesSectionsViewModel(ExportReadiness);
        SynthPlayStyle = new ChartSynthPlayStyleViewModel(projectState, historyService, localization);
        MixerSections = new MixerSectionsViewModel(StemMixer) { V3 = new(transport, projectState, StemMixer, localization, SynthPlayStyle) };
        // the Issues tab (debounce, tab switch), tied back through IInspectorIssuesHost.
        Issues.AttachHost(this);
        _issuesFeed = new SelectionIssuesFeed(new DispatcherDebounceTimer(TimeSpan.FromMilliseconds(150)),
            Issues.RecomputeIssues, () => Issues.Items, SelectedNotes, SelectedChords, SelectedHandShapes,
            () => TuningDisplayNames.For(_chartEditor.ActiveArrangement), localization);
        GripInspector = new GripInspectorViewModel(chartEditor, projectState, historyService, localization, Sections, ChordTemplateEditor);
        // v0.29 phrase browser: STANDALONE sub-VM (inspector ceiling — this
        // class only composes it and forwards tab activation).
        Phrases = new PhrasesInspectorViewModel(
            () => _chartEditor.ActiveArrangement,
            () => _chartEditor.Beats,
            _chartEditor.ExecuteSeek,
            phrasePropagation,
            localization,
            historyService);
        // The Song tab's Phrases section reads this view model and its Refresh re-reads it.
        SongOverview.PhrasesPanel = Phrases;
        SongOverview.Places.Issues = Issues.Rows;
        // v0.29 audio-verified lint (explicit-run block on the FEHLER tab):
        // same standalone composition pattern.
        // v0.36 work queue: the same standalone composition pattern — the host
        // only builds it and forwards refreshes.
        // The ACTIVE level, not the arrangement's first: on a multi-level chart
        // level 0 is the thinnest difficulty and is not what the charter is
        // looking at. ProjectState raises ActiveLevel, and the handler above
        // already routes that into ScheduleIssueRefresh -> Queue.Refresh().
        Queue = new SoundQueueViewModel(
            () => _chartEditor.ActiveArrangement,
            () => _projectState.ActiveLevel,
            () => _chartEditor.Beats,
            () => Issues.Items,
            _chartEditor.Selection,
            _chartEditor.ExecuteSeek,
            localization,
            arr =>
            {
                var config = configuration.LoadAppConfig();
                return (ChordNamingOptions.For(config.ChordNamingStyle, arr, _chartEditor.ActiveProject?.Chart),
                    new DoubleStopNameOptions(config.SuppressDoubleStopChordNames, config.KeepPowerChordNames));
            });
        NextTask = new SoundNextTaskViewModel(Queue, localization);
        _tabActivation = new InspectorTabActivation(Lyrics, Issues, ExportReadiness, Queue, Phrases, RiffLibrary);
        Lyrics.Syllables.IsShown = SelectedTabIndex == LyricsTabIndex;

        _chartEditor.Selection.PropertyChanged += OnSelectionChanged;
        _chartEditor.Selection.SelectedNotes.CollectionChanged += (_, _) => SyncNoteProperties();
        _chartEditor.Selection.SelectedChords.CollectionChanged += (_, _) => SyncChordProperties();
        // The state matrix reads hand shapes too (states 3 and 6), and nothing
        // else on this VM was watching them.
        _chartEditor.Selection.SelectedHandShapes.CollectionChanged += (_, _) => HandShapeEditor.SyncHandShapeProperties();
        HandShapeEditor.Synced += OnHandShapeEditorSynced;
        _historyService.HistoryChanged += OnHistoryChanged;
        _projectState.PropertyChanged += OnProjectStateChanged;
        Transport.PropertyChanged += OnTransportChanged;
        Clock = new InspectorPlayheadClock(_projectState, Transport);
        Staged = new InspectorStagedPages(StagedEdits, chartEditor, historyService, projectState, localization, Sections, Queue,
            () => transport.GridDivisor, ChordTemplateEditor);
        var soundSource = new InspectorSoundSource(chartEditor, historyService, StagedEdits, GripInspector, Queue)
        {
            OpenIssues = () => SelectedTabIndex = IssuesTabIndex
        };
        SoundV2 = new InspectorSoundV2Panel(soundSource, configuration, localization, projectState, Issues)
        {
            IsTabSelected = IsSoundTabSelected
        };
        Library = new ChordLibraryViewModel(chartEditor, ChordTemplateEditor, Sections, Queue, historyService, localization,
            () => projectState.CurrentTimeMs)
        {
            PlaceTemplate = template => ChordShapes?.Rows.FirstOrDefault(r => r.Diagram.Id == template.Id)?.PlaceCommand.Execute(null)
        };
        Findings = new SelectionFindingsViewModel(() => SelectionFieldIssues, _issuesFeed.Issues, chartEditor, historyService,
            localization, issue =>
            {
                Issues.JumpToIssue(issue);
                ShowIssuesSection(IssuesSection.Findings);
            }, Sections, Staged.Footer.AskToConfirm);

        SelectedNote = _chartEditor.Selection.SelectedNote;
        SelectedChord = _chartEditor.Selection.SelectedChord;
        if (SelectedChord != null) AutoSelectTab(1);
        else if (SelectedNote != null) AutoSelectTab(0);
        SyncNoteProperties();
        SyncChordProperties();
        SyncChordTemplate();
        Issues.RecomputeIssues();
    }

    /// <summary>Runs a refresh queued on the 150 ms debounce now, so a test can wait for its pass
    /// (<c>Issues.Pending</c>) instead of for the timer.</summary>
    internal void FlushIssueRefresh() => _issuesFeed.Flush();

    public TransportViewModel Transport { get; }
    public ChartSynthPlayStyleViewModel SynthPlayStyle { get; }
    public ProjectState ProjectState { get; }

    public ObservableCollection<GuitarNote> SelectedNotes => _chartEditor.Selection.SelectedNotes;
    public ObservableCollection<Chord> SelectedChords => _chartEditor.Selection.SelectedChords;

    public ChordTemplateEditorViewModel ChordTemplateEditor => _tabs.ChordTemplateEditor;
    public SongOverviewViewModel SongOverview => _tabs.SongOverview;

    /// <summary>v0.29 phrase-iteration browser (tab 7) — standalone sub-VM.</summary>
    public PhrasesInspectorViewModel Phrases { get; }

    /// <summary>The Riff Library tab's view model (0.42.4). Optional so the many
    /// tests that construct an inspector without the shell still compile; the tab
    /// header hides itself when it is absent.</summary>
    public PhraseCatalogViewModel? RiffLibrary => _tabs.RiffLibrary;

    /// <summary>The Chord shapes tab's screen, a target-architecture contract. Optional for the
    /// same reason as <see cref="RiffLibrary" />; the tab header hides itself when it is absent.</summary>
    public IShapePanelScreen? ChordShapes => _tabs.ChordShapes;

    /// <summary>The Sound tab's "Linked · edits apply to N places" banner. Optional for the
    /// same reason as <see cref="RiffLibrary" />; the banner hides itself when it is absent.</summary>
    public Linking.LinkedMeasuresViewModel? LinkedMeasures => _tabs.LinkedMeasures;

    /// <summary>v0.36 work queue (the Sound tab's header strip) — standalone sub-VM.</summary>
    public SoundQueueViewModel Queue { get; }

    /// <summary>The Sound tab's Task section with nothing selected: the next thing that needs work.</summary>
    public SoundNextTaskViewModel NextTask { get; }

    /// <summary>The Issues tab: validation, severity groups, jump / auto-fix and the fix menu — standalone sub-VM.</summary>
    public InspectorIssuesViewModel Issues => _tabs.Issues;

    /// <summary>The Issues tab's "AI proposals" block: what AI apps proposed, waiting for Apply or Reject.</summary>
    public ChartProposalsViewModel Proposals => _tabs.Proposals;
    public LyricsInspectorViewModel Lyrics => _tabs.Lyrics;
    public StemMixerViewModel StemMixer => _tabs.StemMixer;

    /// <summary>The Stems card's "Separate stems": the shell's run, bound here so a floated pane reaches it too.</summary>
    public Shell.StemSeparationViewModel StemSeparation => _tabs.StemSeparation;

    /// <summary>The Notes tab's charting annotations — standalone sub-VM.</summary>
    public AnnotationsInspectorViewModel Annotations => _tabs.Annotations;

    /// <summary>The FEHLER tab's export-readiness block — standalone sub-VM.</summary>
    public ExportReadinessViewModel ExportReadiness => _tabs.ExportReadiness;

    /// <summary>The Issues tab's rail: which section is open and what each entry says.</summary>
    public IssuesSectionsViewModel IssuesSections { get; }

    /// <summary>The Mixer tab's section strip: Stems (while the song has them), EQ, MIDI.</summary>
    public MixerSectionsViewModel MixerSections { get; }

    /// <summary>The Shape page's fit-to-sounds and enclosed count — standalone sub-VM.</summary>
    public HandShapeEditorViewModel HandShapeEditor => _tabs.HandShapeEditor;

    /// <summary>The Shape page's grip editor — standalone sub-VM.</summary>
    public GripInspectorViewModel GripInspector { get; }

    /// <summary>The string-edit mask's verbs and the keyboard readouts — standalone sub-VM.</summary>
    public StringMaskViewModel StringMask => _tabs.StringMask;

    /// <summary>Which section of the Sound tab's rail is on screen — standalone sub-VM.</summary>
    public SoundSectionsViewModel Sections { get; }

    /// <summary>The Note pages' staged edits and their one-node Apply — standalone collaborator.</summary>
    public InspectorStagedEdits StagedEdits { get; }

    /// <summary>The staged Note pages and their pinned footer — standalone collaborator.</summary>
    public InspectorStagedPages Staged { get; }

    /// <summary>Inspector v2 on the Note tab: the layout picker and the shared Sound view model.</summary>
    public InspectorSoundV2Panel SoundV2 { get; }

    /// <summary>The Library page's template search, grip and uses — standalone collaborator.</summary>
    public ChordLibraryViewModel Library { get; }

    /// <summary>The Findings page's list, detail and review — standalone collaborator.</summary>
    public SelectionFindingsViewModel Findings { get; }

    /// <summary>The Note footer's playhead time — standalone sub-VM.</summary>
    public InspectorPlayheadClock Clock { get; }

    public ObservableCollection<HandShape> SelectedHandShapes => _chartEditor.Selection.SelectedHandShapes;

    public void Dispose()
    {
        _issuesFeed.Dispose();
        _chartEditor.Selection.PropertyChanged -= OnSelectionChanged;
        _historyService.HistoryChanged -= OnHistoryChanged;
        _projectState.PropertyChanged -= OnProjectStateChanged;
        Transport.PropertyChanged -= OnTransportChanged;
        HandShapeEditor.Synced -= OnHandShapeEditorSynced;
        GripInspector.Dispose();
        Sections.PropertyChanged -= OnSectionsChanged;
        Issues.DetachHost(this);
        MixerSections.V3?.Dispose();
        SynthPlayStyle.Dispose();
        Staged.Dispose();
        SoundV2.Dispose();
        Library.Dispose();
        Findings.Dispose();
        StagedEdits.Dispose();
        Clock.Dispose();
    }

    // ---- what the Sound tab SHOWS: InspectorSelectionState, forwarded under the names the views bind ----

    /// <summary>THE one switch the Sound tab reads; see <see cref="InspectorSelectionState.SelectionKind" />.</summary>
    public SoundSelectionKind SelectionKind => _selectionState.SelectionKind;

    public bool ShowSpanCard => _selectionState.ShowSpanCard;

    public bool ShowNoteTechnique => _selectionState.ShowNoteTechnique;

    public bool ShowChordTechnique => _selectionState.ShowChordTechnique;

    public bool ShowNoteBends => _selectionState.ShowNoteBends;

    public bool ShowChordBends => _selectionState.ShowChordBends;

    public bool ShowBendSummary => _selectionState.ShowBendSummary;

    public string BendSummary => _selectionState.BendSummary;

    public string SelectionShapeSummary => _selectionState.SelectionShapeSummary;

    public string AppliesToLabel => _selectionState.AppliesToLabel;

    public string SelectionSummary => _selectionState.SelectionSummary;

    private void NotifySelectionKindChanged()
    {
        Sections.HasChords = SelectedChords.Count > 0;
        Sections.Kind = SelectionKind;
        foreach (var name in InspectorSelectionState.DerivedPropertyNames)
            OnPropertyChanged(name);
    }

    /// <summary>Where the playhead is, for the empty state's block: with the pen
    /// on, a charter spends whole minutes with nothing selected, so the block shows more than
    /// a grey "select a note" hint.
    /// <para>
    ///     It must raise a change itself, or it reads the time the
    ///     view first bound (0:00.000 in the live app, with the playhead at 1:37).
    ///     It follows the playhead while stopped, catches up once when playback
    ///     stops and follows the grid; during playback it holds still rather than
    ///     re-formatting every frame (the status rail runs the live clock).
    /// </para></summary>
    public string PlayheadLabel
    {
        get
        {
            var ms = _projectState.CurrentTimeMs;
            var time = TimeSpan.FromMilliseconds(Math.Max(0, ms));
            return _localization.Format("Inspector_Empty_PlayheadAt",
                $"{(int)time.TotalMinutes}:{time.Seconds:00}.{time.Milliseconds:000}",
                Transport.GridDivisor);
        }
    }

    /// <summary>A <see cref="ProjectState" /> change moves <see cref="PlayheadLabel" /> when it is
    /// the playhead moving while stopped.</summary>
    internal static bool ProjectStateChangeRefreshesPlayheadLabel(string? propertyName, bool isPlaying) =>
        !isPlaying && propertyName == nameof(ProjectState.CurrentTimeMs);

    /// <summary>A transport change moves <see cref="PlayheadLabel" /> when playback starts or stops
    /// (it catches up with where the playhead stopped) or the grid it prints changes.</summary>
    internal static bool TransportChangeRefreshesPlayheadLabel(string? propertyName) =>
        propertyName is nameof(TransportViewModel.IsPlaying) or nameof(TransportViewModel.GridDivisor);

    // ---- the service event handlers: each forwards to what it moves ----

    /// <summary>The hand-shape selection, or the shape itself, moved: re-read what
    /// this view model derives from the selection.</summary>
    private void OnHandShapeEditorSynced()
    {
        OnPropertyChanged(nameof(SelectionSummary));
        // The selection-issue memo reads SelectedHandShapes (an issue can
        // back-reference a hand shape), but it was invalidated from only two
        // places: NotifySelectionIssuesChanged on a fresh issue list, and the
        // ISelectionService.PropertyChanged handler — and that service raises
        // PropertyChanged for the SCALARS SelectedNote/SelectedChord only.
        // Selecting a hand shape is a CollectionChanged, so the memo kept the
        // answer it computed for whatever was selected before: the header badge
        // read 0 over a shape carrying a finding, and stayed 0.
        NotifySelectionIssuesChanged();
        NotifySelectionKindChanged();
    }

    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (TransportChangeRefreshesPlayheadLabel(e.PropertyName)) OnPropertyChanged(PlayheadLabelChangedArgs);
    }

    private void OnHistoryChanged()
    {
        SyncNoteProperties();
        SyncChordProperties();
        SyncChordTemplate();
        // An undo or redo moves a selected hand shape's span and grip without touching the
        // selection, so the Span card's typed end, the enclosed count and the grip re-read it.
        if (SelectedHandShapes.Count > 0) HandShapeEditor.SyncHandShapeProperties();
        NoteBendEditor?.ReloadFromDomain();
        ChordBendEditor?.ReloadFromDomain();
        _issuesFeed.ScheduleRefresh();
    }

    private void OnProjectStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ProjectStateChangeRefreshesPlayheadLabel(e.PropertyName, Transport.IsPlaying))
            OnPropertyChanged(PlayheadLabelChangedArgs);

        // Export readiness is per-project and only computed on request: a
        // project switch invalidates the old result instead of silently
        // re-checking the new project.
        if (e.PropertyName == nameof(ProjectState.ActiveProject))
        {
            ExportReadiness.Reset();
        }

        if (e.PropertyName is nameof(ProjectState.ActiveProject) or nameof(ProjectState.ActiveArrangement))
        {
            // The mask readout and the string chips name strings by the arrangement's tuning.
            NotifyMaskScopeChanged();
            // The Song tab's phrase rows belong to one arrangement: an open tab follows the switch
            // (a hidden one catches up when it is opened). The fingerprint keeps it cheap.
            if (IsSongTabSelected) Phrases.EnsureCurrent();
        }

        // The string-edit mask is keyboard-driven (Ctrl+1..9) as well as
        // pointer-driven, so the panel has to follow it: the string chips and
        // the outside-the-mask hint quote the mask. Nothing else would produce
        // a notification.
        if (e.PropertyName == nameof(ProjectState.StringEditMask))
            NotifyMaskScopeChanged();

        if (e.PropertyName == nameof(ProjectState.PreviewNoteFret))
            StringMask.NotifyPenFretChanged();

        if (e.PropertyName is nameof(ProjectState.ActiveArrangement)
            or nameof(ProjectState.ActiveLevel)
            or nameof(ProjectState.Beats)
            or nameof(ProjectState.TotalAudioLengthMs)
            or nameof(ProjectState.CheckLyrics)
            or nameof(ProjectState.ChartingRulesRevision)
            or nameof(ProjectState.ActiveProject))
        {
            _issuesFeed.ScheduleRefresh();
        }
    }

    /// <summary>The Sound tab tells the chord panel which edits its pinned ladder sits over.</summary>
    private void OnSectionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SoundSectionsViewModel.ApplyFamily))
            ChordTemplateEditor.ApplyFamily = Sections.ApplyFamily;
    }

    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The selection's findings are a function of the selection: forget the
        // materialized list so the next bound read recomputes it.
        _issuesFeed.Invalidate();
        if (e.PropertyName == nameof(ISelectionService.SelectedNote))
        {
            SelectedNote = _chartEditor.Selection.SelectedNote;
            if (SelectedNote != null) OnUserOrProgrammaticSelection(kind: 1);
            SyncNoteProperties();
        }
        else if (e.PropertyName == nameof(ISelectionService.SelectedChord))
        {
            SelectedChord = _chartEditor.Selection.SelectedChord;
            if (SelectedChord != null) OnUserOrProgrammaticSelection(kind: 2);
            SyncChordProperties();
            SyncChordTemplate();
        }
    }

    /// <summary>
    ///     The auto-switch, shrunk. With Note and Chord merged into one tab
    ///     there is nothing to auto-switch BETWEEN, so this collapses to "if the
    ///     user is on another tab and picks a sound, go to Sound — unless the
    ///     tab is pinned". The pin survives, and an issue jump still never
    ///     switches tabs.
    /// </summary>
    private void OnUserOrProgrammaticSelection(int kind)
    {
        // A tick or a press on the Chord shapes tab's Uses page is a selection made FROM that tab: it stays.
        if (_programmaticSelection || ChordShapes is ShapesPanelViewModel { IsDrivingSelection: true })
        {
            // An inspector-driven selection (issue jump) — record the kind so
            // the user's NEXT direct pick is judged against it, but never
            // switch tabs or release the pin.
            _lastSelectionKind = kind;
            return;
        }

        // A different sound kind than last time is fresh user intent — the
        // inspector follows it even if a tab was pinned before.
        if (kind != _lastSelectionKind) _userPinnedTab = false;
        _lastSelectionKind = kind;
        AutoSelectTab(SoundTabIndex);
    }

    partial void OnSelectedNoteChanged(GuitarNote? value)
    {
        _noteReadouts.Note = value;
        OnPropertyChanged(nameof(SelectionSummary));
    }

    partial void OnSelectedChordChanged(Chord? value)
    {
        _ = value;
        OnPropertyChanged(nameof(SelectionSummary));
    }

    // ---- the NOTE side: what the selection's note puts on the placement board, its bends and its badges ----

    private void SyncNoteProperties()
    {
        OnPropertyChanged(nameof(NoteStringIsOutsideMask));
        // Same reason OnHandShapeEditorSynced does it: the selection-issue memo
        // reads SelectedNotes, and ISelectionService raises PropertyChanged only
        // when the SCALAR SelectedNote changes — which it does not when a
        // Ctrl+click appends a second note behind the first. The badge, the
        // field lines and the chord-box pips then still described the previous
        // selection. This handler IS the CollectionChanged path, so it is where
        // the memo has to be dropped.
        NotifySelectionIssuesChanged();
        NotifySelectionKindChanged();
        if (SelectedNote == null)
        {
            NoteBendEditor = null;
            return;
        }

        // The strings the placement board draws.
        NoteStringCount = _chartEditor.ActiveArrangement?.Tuning.Length ?? 6;
        NoteColorLayout = StringColorLayout.Of(_chartEditor.ActiveArrangement);
        NoteTuningNames = TuningDisplayNames.For(_chartEditor.ActiveArrangement);

        NoteBendEditor = BuildNoteBendEditor(SelectedNote);
        FollowSelectionBends(SelectedNote.BendValues.Count > 0);

        NotifyProvenanceChanged();
    }

    /// <summary>The single-note card's provenance badges; see <see cref="NoteReadouts" />.</summary>
    public bool HasImportedVibratoDepth => _noteReadouts.HasImportedVibratoDepth;

    public string VibratoDepthBadge => _noteReadouts.VibratoDepthBadge;

    public bool HasGraceFret => _noteReadouts.HasGraceFret;

    public string GraceFretBadge => _noteReadouts.GraceFretBadge;

    public bool HasNotationDuration => _noteReadouts.HasNotationDuration;

    public string NotationDurationBadge => _noteReadouts.NotationDurationBadge;

    public bool NoteIgnoreIsDerived => _noteReadouts.NoteIgnoreIsDerived;

    public bool HasProvenanceBadges => _noteReadouts.HasProvenanceBadges;

    private void NotifyProvenanceChanged()
    {
        foreach (var name in NoteReadouts.PropertyNames)
            OnPropertyChanged(name);
    }

    /// <summary>True when a SINGLE selected note sits on a string the mask
    /// excludes — the keyboard verbs skip it, so the panel says so and offers
    /// the clear inline instead of letting the user wonder.</summary>
    public bool NoteStringIsOutsideMask =>
        SelectedNote != null && SelectedNotes.Count + SelectedChords.Count <= 1 &&
        StringMaskTargets.Excludes(_projectState.StringEditMask, SelectedNote.StringIndex);

    private void NotifyMaskScopeChanged()
    {
        OnPropertyChanged(nameof(NoteStringIsOutsideMask));
        StringMask.SyncChips(SelectedChords.SelectMany(c => c.ChordNotes).Select(n => n.StringIndex), NoteStringCount,
            StringColorLayout.Of(_chartEditor.ActiveArrangement), NoteTuningNames);
        StringMask.NotifyMaskChanged();
    }

    /// <summary>Re-read on every note or chord sync (a bend edit re-syncs too).</summary>
    private void FollowSelectionBends(bool hasBends) => SelectionHasBends = hasBends;

    // ---- the CHORD side: the repeat verdict, the chord-bend string picker and the template resolve ----

    public bool HasChordRepeatVerdict => ChordRepeatVerdict.Length > 0;

    /// <summary>
    ///     The repeat verdict of <paramref name="chord" /> in the level these lists
    ///     describe — <see cref="RepeatChords.Explain" />, the function the export's own
    ///     set is derived from — or null when the chord is not in <paramref name="chords" />.
    /// </summary>
    internal static RepeatChordVerdict? ExplainRepeat(IEnumerable<ChordTemplate> templates, IList<GuitarNote> notes,
        IList<Chord> chords, IList<HandShape> handShapes, IList<BeatMarker> beats, Chord chord) =>
        RepeatChords.Explain(templates, notes, chords, handShapes, beats).TryGetValue(chord, out var verdict)
            ? verdict
            : null;

    private void SyncChordRepeatVerdict(IReadOnlyList<Chord> chords)
    {
        var verdict = chords.Count == 1
            ? ExplainRepeat(_chartEditor.ActiveArrangement?.ChordTemplates ?? [], _chartEditor.PlacedNotes,
                _chartEditor.PlacedChords, _chartEditor.HandShapes, _chartEditor.Beats, chords[0])
            : null;
        ChordRepeatVerdict = verdict is { } v
            ? RepeatVerdictText.Format(v, NoteStringCount, NoteTuningNames, _localization)
            : string.Empty;
    }

    private void SyncChordProperties()
    {
        // See SyncNoteProperties — a Ctrl+click that appends a second chord
        // leaves the scalar SelectedChord alone, so nothing else invalidates the
        // selection-issue memo.
        NotifySelectionIssuesChanged();
        NotifySelectionKindChanged();
        if (SelectedChord == null)
        {
            ChordRepeatVerdict = string.Empty;
            ChordBendStrings = [];
            BendTargetChordNote = null;
            ChordBendEditor = null;
            _bendTargetChord = null;
            return;
        }

        var chords = SelectedChords.Count > 0 ? SelectedChords : (IReadOnlyList<Chord>)[SelectedChord];

        // Which STRING the user is authoring, preserved across the rebuild.
        // Every committed chord edit lands here (OnHistoryChanged ->
        // SyncChordProperties) and Chord.CopyFrom REPLACES every ChordNote with
        // a clone, so the old target is an orphan and the list is fresh — but
        // resetting to FirstOrDefault() snapped the bend/technique target back
        // to the LOWEST string after every single commit. Authoring a bend on
        // any other string was therefore impossible past its first point: the
        // graph blanked and the next point was written to string 1.
        // The arrangement's strings, so the chord-bend picker names them the way
        // the Placement card and the lane gutter do.
        NoteStringCount = _chartEditor.ActiveArrangement?.Tuning.Length ?? 6;
        NoteColorLayout = StringColorLayout.Of(_chartEditor.ActiveArrangement);
        NoteTuningNames = TuningDisplayNames.For(_chartEditor.ActiveArrangement);
        SyncChordRepeatVerdict(chords);
        FollowSelectionBends(SelectedChord.ChordNotes.Any(n => n.BendValues.Count > 0));

        var previousTargetString = ReferenceEquals(_bendTargetChord, SelectedChord)
            ? BendTargetChordNote?.StringIndex
            : null;
        ChordBendStrings = new ObservableCollection<ChordNote>(
            SelectedChord.ChordNotes.OrderBy(n => n.StringIndex));
        BendTargetChordNote = PreserveBendTarget(ChordBendStrings, previousTargetString);
        _bendTargetChord = SelectedChord;

        RebuildChordBendEditor();
        NotifyMaskScopeChanged();
    }

    /// <summary>
    ///     The per-string target to keep after the strings were re-read: the one
    ///     on the same STRING as before, else the lowest string.
    ///     <para>
    ///         Pure so it is testable without the inspector's twelve services —
    ///         the same reason <see cref="Inspector.HandShapeEditorViewModel.CountRebindableChords" /> and
    ///         <see cref="StringMaskTargets.MaskedChordNotes" /> are.
    ///     </para>
    /// </summary>
    internal static ChordNote? PreserveBendTarget(IReadOnlyList<ChordNote> strings, int? previousStringIndex)
    {
        if (strings.Count == 0) return null;
        if (previousStringIndex is { } wanted)
        {
            foreach (var note in strings)
            {
                if (note.StringIndex == wanted)
                    return note;
            }
        }

        return strings[0];
    }

    /// <summary>
    /// The panel resolves the shape itself: a chord naming a real
    ///     template loads it by ID — never by list position — and an untemplated
    ///     chord, a hand shape or no selection resolve as selecting them did. A
    ///     fabricated <c>new ChordTemplate { Name = "Custom" }</c> here carried no
    ///     frets, so every technique edit turned the Shape card into "Custom" and
    ///     the ladder's selection into "selected (0)".
    /// </summary>
    private void SyncChordTemplate() => ChordTemplateEditor.ReloadForSelectedChord();

    partial void OnBendTargetChordNoteChanged(ChordNote? value)
    {
        _ = value;
        OnPropertyChanged(nameof(ChordBendStringPosition));
        RebuildChordBendEditor();
    }

    private void RebuildChordBendEditor()
    {
        if (SelectedChord == null || BendTargetChordNote == null)
        {
            ChordBendEditor = null;
            return;
        }

        ChordBendEditor = BuildChordBendEditor(SelectedChord, BendTargetChordNote);
    }

    /// <summary>One label per <see cref="ChordBendStrings" /> entry, in the same
    /// order, through <see cref="GuitarStringLabel" />. The picker printed the
    /// model's 0-based index ("String 0") before.</summary>
    public IReadOnlyList<string> ChordBendStringLabels
    {
        get
        {
            var format = _localization["Inspector_StringLabelFmt"];
            return ChordBendStrings
                .Select(n => GuitarStringLabel.Format(n.StringIndex, NoteStringCount, NoteTuningNames, format))
                .ToArray();
        }
    }

    /// <summary>The picker's selected row: the position of
    /// <see cref="BendTargetChordNote" /> in <see cref="ChordBendStrings" />. A
    /// negative write (the picker clearing itself while its items are replaced)
    /// is ignored.</summary>
    public int ChordBendStringPosition
    {
        get => BendTargetChordNote == null ? -1 : ChordBendStrings.IndexOf(BendTargetChordNote);
        set
        {
            if (value < 0 || value >= ChordBendStrings.Count) return;
            BendTargetChordNote = ChordBendStrings[value];
        }
    }

    partial void OnChordBendStringsChanged(ObservableCollection<ChordNote> value)
    {
        _ = value;
        OnPropertyChanged(nameof(ChordBendStringLabels));
        OnPropertyChanged(nameof(ChordBendStringPosition));
    }

    // --- Bend editor factories: a curve edit STAGES on the Bends page; the footer's Apply writes it ---

    private BendEditorViewModel BuildNoteBendEditor(GuitarNote note) =>
        Staged.Bends.BuildEditor(note, null, () => note.Position, () => note.EndPosition);

    /// <summary>A chord's curve is drawn on the picked STRING; Apply lands it on that string of every chord the "Apply
    /// to" rung reaches (a chord without it is passed by), remapped onto each one's onset and sustain.</summary>
    private BendEditorViewModel BuildChordBendEditor(Chord chord, ChordNote target) =>
        Staged.Bends.BuildEditor(chord, target.StringIndex, () => chord.Position, () => chord.Position + target.Sustain);

    // ---- the multi-selection verbs - apply the current values to every selected sound, and set a finger on the masked strings. ----

    // "Apply current values to all selected" — re-issues the selection's
    // agreed chip/combo picture to every selected sound, treating an
    // indeterminate slot as "leave alone". The picture is read from the
    // selection as it is now, through the same agreements the staged pages
    // fold their chips with.

    [RelayCommand]
    private void ApplyNoteValuesToAll()
    {
        if (SelectedNotes.Count == 0) return;

        // "Indeterminate = leave alone" has to hold for the four ENUM pickers
        // too. `Seg` has no indeterminate state, so Mute / HOPO / Harmonic /
        // Picking show the FIRST selected sound's value; writing that back
        // unconditionally stamped one sound's palm mute (or HOPO, or pinch
        // harmonic, or slap/pop) over every other sound in a mixed selection.
        // The enum agreement writes only what the selection agrees on.
        var enums = NoteEnumAgreement.Over(SelectedNotes);
        var flags = NoteFlagAgreement.Over(SelectedNotes);
        _mutations.ApplyToNotes(n =>
        {
            flags.ApplyTo(n);
            enums.ApplyTo(n);
        });
    }

    [RelayCommand]
    private void ApplyChordValuesToAll()
    {
        if (SelectedChords.Count == 0) return;
        var flags = ChordFlagAgreement.Over(SelectedChords);
        _mutations.ApplyToChords(flags.ApplyTo);
    }

    /// <summary>
    /// Set the fingering for the strings the string-edit mask targets. An EMPTY
    /// mask means every string of the active chord template — the same "empty =
    /// all" reading every other per-string verb uses. fingerId: -1 =
    /// unspecified, 0 = thumb, 1..4 = index/middle/ring/pinky. Used by the
    /// SetFingerNone/Thumb/1..4 keybinds.
    /// </summary>
    [RelayCommand]
    private void SetFingerOnSelectedStrings(int fingerId)
    {
        if (SelectedChord == null) return;
        var mask = _projectState.StringEditMask;
        // null, not an empty list, for "every string": an empty list means NO
        // strings, which is the honest answer when the mask is set and this
        // chord plays none of the masked ones. Passing an empty list for both
        // made that case write the finger to the WHOLE chord - the opposite of
        // what the mask asked for. The scope bar already names this state
        // (Inspector_Scope_NoStringInMask), and the per-string funnels no-op on
        // it through MaskedChordNotes.
        var indices = mask.IsEmpty
            ? null
            : StringMaskTargets.ExplicitStrings(SelectedChord.ChordNotes, mask);
        ChordTemplateEditor.SetFingerForStrings(fingerId, indices);
    }

    // ---- the CURRENT SELECTION's field-level findings (bound by the Sound tab): SelectionIssuesFeed, forwarded; the two "open the Issues tab" commands; the IInspectorIssuesHost tie-back. ----

    /// <summary>PROBLEM count for the CURRENT SELECTION only — the header's ●2
    /// badge. It counts the folded rows the tab prints, not lint findings: a
    /// three-note chord outside its anchor is ONE problem. The FEHLER
    /// tab's global badge is unchanged.</summary>
    public int SelectionIssueCount => _issuesFeed.Count;

    public bool HasSelectionIssues => _issuesFeed.HasIssues;

    /// <summary>True while at least one of the selection's issues would make the
    /// export REFUSE the package — so the badge can read danger rather than
    /// warning, and a charter cannot walk into a failed export.</summary>
    public bool SelectionBlocksExport => _issuesFeed.BlocksExport;

    /// <summary>One line per PROBLEM on the selection, prefixed "blocks export"
    /// when it does. Rendered on the card, not in another tab.</summary>
    public IReadOnlyList<InspectorFieldIssue> SelectionFieldIssues => _issuesFeed.FieldIssues;

    /// <summary>Strings of the selected chord that carry a finding — the chord box's rail pips.</summary>
    public IReadOnlyList<ChordBoxIssuePip> SelectionIssuePips => _issuesFeed.Pips;

    /// <summary>Open the FEHLER tab on the selection's findings.</summary>
    [RelayCommand]
    private void ShowSelectionIssues() => ShowIssuesSection(IssuesSection.Findings);

    internal const int IssuesTabIndex = 4;

    /// <summary>
    /// The Sound tab's way to the export verdict: it opens the Issues
    ///     tab, which OWNS the export check. The Sound tab's footer must not carry
    ///     a second "Check export" button that would run the check where its result
    ///     could not be seen, beside a tile that already claims "export
    ///     blockers" from the lint alone.
    /// </summary>
    [RelayCommand]
    private void ShowExportReadiness() => ShowIssuesSection(IssuesSection.Project);

    /// <summary>Opens the Issues tab on one of its sections.</summary>
    public void ShowIssuesSection(IssuesSection section)
    {
        IssuesSections.Open(section);
        SelectedTabIndex = IssuesTabIndex;
    }

    private void NotifySelectionIssuesChanged()
    {
        _issuesFeed.Invalidate();
        OnPropertyChanged(nameof(SelectionIssueCount));
        OnPropertyChanged(nameof(HasSelectionIssues));
        OnPropertyChanged(nameof(SelectionBlocksExport));
        OnPropertyChanged(nameof(SelectionFieldIssues));
        OnPropertyChanged(nameof(SelectionIssuePips));
        Findings.Reread();
    }

    // ---- IInspectorIssuesHost: what the Issues tab asks of the inspector ----

    /// <summary>A fresh issue list: the selection's findings and the work queue follow it.</summary>
    void IInspectorIssuesHost.OnIssuesRecomputed()
    {
        NotifySelectionIssuesChanged();
        // The queue's counts are derived from the issue list, so they follow the
        // SAME 150 ms debounce rather than adding a timer of their own — but
        // ONLY while the Sound tab is showing. Everything the queue feeds is
        // bound by SoundInspectorView.axaml and nothing else, and a refresh
        // rebuilds the whole level's ordered sound list plus seven filter
        // passes; off-tab that was a whole-level rebuild nobody could see, per
        // committed edit. Same deferral as the Issues tab's severity groups, and
        // the queue's own Step/TriageFilter settle it for the keybinds.
        if (IsSoundTabSelected) Queue.Refresh();
        else Queue.MarkStale();
    }

    /// <summary>An issue jump's selection — the inspector talking to itself, so it
    /// must not switch the tab away from Issues mid-triage (see _programmaticSelection).</summary>
    void IInspectorIssuesHost.SelectProgrammatically(Action select)
    {
        _programmaticSelection = true;
        try
        {
            select();
        }
        finally
        {
            _programmaticSelection = false;
        }
    }
}
