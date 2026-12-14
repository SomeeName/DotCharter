// Panel and dock visibility: the inspector / preview / stem-mixer / riff-library
// flags, the gameplay-presentation snapshot, the minimap preference, and the
// derived grid geometry MainWindow binds its rows and columns to.
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.UI.Layout;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.ViewModels.Shell;

/// <summary>What the layout reads from outside itself: the persisted config, which surface is up, and whether a run is live.</summary>
/// <param name="Config">The app config the minimap and side-inspector preferences persist in.</param>
/// <param name="SaveConfig">Writes <paramref name="Config" /> to disk.</param>
/// <param name="IsEditorSurface">True while the chart editor is the visible surface.</param>
/// <param name="IsLivePlayActive">True while a practice or game run is on.</param>
public sealed record EditorPanelInputs(Func<AppConfig> Config, Action SaveConfig, Func<bool> IsEditorSurface, Func<bool> IsLivePlayActive);

/// <summary>
///     The editor's panel layout: which panes are up, where the Inspector sits, the gameplay
///     presentation that collapses them for a run, and the reset and pop-out requests the window answers.
/// </summary>
public sealed partial class EditorPanelLayout : ObservableObject, DotCharter.Presentation.Screens.PlayMode.IGameplayPresentationSwitch
{
    private static readonly string[] BottomAreaNames =
    [
        nameof(IsBottomToolAreaVisible), nameof(IsBottomDockVisible), nameof(AreBothBottomPanelsVisible),
        nameof(IsInspectorOnlyVisible), nameof(IsPreviewOnlyVisible), nameof(InspectorColumnSpan),
        nameof(PreviewColumnStart), nameof(PreviewColumnSpan), nameof(IsDockRowSplitterVisible)
    ];

    private readonly EditorPanelInputs _inputs;
    private readonly Action<bool> _onGameplayPresentation;
    private readonly Action<int> _selectInspectorTab;
    private readonly Action _focusPhraseSearch;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBottomToolAreaVisible))]
    [NotifyPropertyChangedFor(nameof(IsBottomDockVisible))]
    [NotifyPropertyChangedFor(nameof(AreBothBottomPanelsVisible))]
    [NotifyPropertyChangedFor(nameof(IsInspectorOnlyVisible))]
    [NotifyPropertyChangedFor(nameof(IsPreviewOnlyVisible))]
    [NotifyPropertyChangedFor(nameof(InspectorColumnSpan))]
    [NotifyPropertyChangedFor(nameof(PreviewColumnStart))]
    [NotifyPropertyChangedFor(nameof(PreviewColumnSpan))]
    [NotifyPropertyChangedFor(nameof(IsDockRowSplitterVisible))]
    private bool _isInspectorVisible = true;

    /// <summary>The Inspector is in its own window; its dock spot shows the way back.</summary>
    [ObservableProperty] private bool _isInspectorFloating;

    /// <summary>The sheet music is in its own window; its dock spot shows the way back.</summary>
    [ObservableProperty] private bool _isSheetMusicFloating;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBottomDockVisible))]
    [NotifyPropertyChangedFor(nameof(AreBothBottomPanelsVisible))]
    [NotifyPropertyChangedFor(nameof(IsInspectorOnlyVisible))]
    [NotifyPropertyChangedFor(nameof(IsPreviewOnlyVisible))]
    [NotifyPropertyChangedFor(nameof(InspectorColumnSpan))]
    [NotifyPropertyChangedFor(nameof(PreviewColumnStart))]
    [NotifyPropertyChangedFor(nameof(PreviewColumnSpan))]
    [NotifyPropertyChangedFor(nameof(Is3DPreviewActive))]
    [NotifyPropertyChangedFor(nameof(IsDockRowSplitterVisible))]
    private bool _isPreviewVisible = true;

    /// <summary>
    ///     Rocksmith-style gameplay presentation: while a Play Mode run is on,
    ///     every piece of charting chrome (toolbar, 2D timeline, minimap,
    ///     inspector, practice strip) collapses so the 3D highway + HUD own
    ///     the window. The layout rows are collapsed by MainWindow code-behind
    ///     listening to this flag; panel visibility is saved/restored here.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsPracticeStripVisible))]
    [NotifyPropertyChangedFor(nameof(IsMinimapShown))]
    [NotifyPropertyChangedFor(nameof(IsDockRowSplitterVisible))]
    [NotifyPropertyChangedFor(nameof(IsSheetSplitterVisible))]
    private bool _isGameplayPresentation;

    /// <summary>
    ///     The user's minimap preference, persisted across launches. The strip is
    ///     40 px of permanent vertical budget under a timeline that is already
    ///     short on it, and a charter working bar-by-bar does not navigate from
    ///     it — so it has to be closable, and stay closed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMinimapShown))]
    private bool _isMinimapVisible = true;

    /// <summary>Riff Repeater engaged from the pause menu: the practice/loop
    /// strip joins the gameplay HUD for the rest of the run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPracticeStripVisible))]
    private bool _showPracticeToolsInGameplay;

    [ObservableProperty] private bool _isStackedTracksVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDockRowSplitterVisible))]
    [NotifyPropertyChangedFor(nameof(IsSheetSplitterVisible))]
    private bool _isSheetMusicVisible;

    /// <summary>"The Mixer tab is up." A TAB SELECTOR, not a pane flag — see
    /// <see cref="IsBottomToolAreaVisible" />.</summary>
    [ObservableProperty] private bool _isStemMixerVisible;

    /// <summary>"The Riff Library tab is up." A TAB SELECTOR, not a pane flag —
    /// see <see cref="IsBottomToolAreaVisible" />.</summary>
    [ObservableProperty] private bool _isPhraseCatalogVisible;

    private GameplayPanelSnapshot _preGamePanels;

    /// <param name="inputs">The config and the two outside facts the derived flags read.</param>
    /// <param name="onGameplayPresentation">Runs first when a run starts or ends presenting, before the panes move.</param>
    /// <param name="selectInspectorTab">Selects an Inspector tab by index.</param>
    /// <param name="focusPhraseSearch">Puts the caret in the Riff Library's find box.</param>
    public EditorPanelLayout(EditorPanelInputs inputs, Action<bool> onGameplayPresentation, Action<int> selectInspectorTab,
        Action focusPhraseSearch)
    {
        _inputs = inputs;
        _onGameplayPresentation = onGameplayPresentation;
        _selectInspectorTab = selectInspectorTab;
        _focusPhraseSearch = focusPhraseSearch;
        // Restore the persisted minimap preference straight into the field: the
        // value comes from disk, so there is nothing to write back.
        _isMinimapVisible = inputs.Config().ShowMinimap;
        SideInspector = new SideInspectorViewModel(inputs.Config, inputs.SaveConfig);
        SideInspector.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SideInspectorViewModel.IsAtSide)) return;
            foreach (var name in BottomAreaNames) OnPropertyChanged(name);
        };
    }

    /// <summary>
    ///     Whether the minimap strip is actually on screen. Two independent
    ///     reasons to hide it, and they must not overwrite each other: the user
    ///     closed it, or the gameplay presentation has taken the window. Folding
    ///     the second into the first would make starting a run silently forget
    ///     the preference — the mistake the pre-game panel snapshot above exists
    ///     to avoid for the docked panes.
    /// </summary>
    public bool IsMinimapShown => IsMinimapVisible && !IsGameplayPresentation;

    partial void OnIsMinimapVisibleChanged(bool value)
    {
        // Layout preference, so it survives the session that set it.
        var config = _inputs.Config();
        if (config.ShowMinimap == value) return;
        config.ShowMinimap = value;
        _inputs.SaveConfig();
    }

    /// <summary>
    ///     Brings an inspector TAB up: shows the inspector if it is closed, then
    ///     selects the tab. The Stem Mixer and Riff Library are tabs
    ///     (rather than dock panes in a second strip), and this is what keeps their
    ///     View-menu items, palette entries and keybind meaningful — "show it"
    ///     still shows it, it just is not a pane.
    /// </summary>
    public void ShowInspectorTab(int tabIndex)
    {
        IsInspectorVisible = true;
        _selectInspectorTab(tabIndex);
    }

    [RelayCommand]
    private void ToggleMinimap() => IsMinimapVisible = !IsMinimapVisible;

    public bool IsToolbarVisible => _inputs.IsEditorSurface() && !IsGameplayPresentation;

    /// <summary>Loop/ladder/hit-window strip: practice-only, unless the
    /// pause menu's Riff Repeater pulled it into the game run.</summary>
    public bool IsPracticeStripVisible =>
        _inputs.IsLivePlayActive() && (!IsGameplayPresentation || ShowPracticeToolsInGameplay);

    /// <summary>A run started or ended: the riff-repeater strip does not leak into the next one.</summary>
    public void OnLivePlayActiveChanged()
    {
        if (!_inputs.IsLivePlayActive()) ShowPracticeToolsInGameplay = false;
        OnPropertyChanged(nameof(IsPracticeStripVisible));
    }

    /// <summary>The visible surface changed: the toolbar and the 3D preview follow the chart editor.</summary>
    public void OnSurfaceChanged()
    {
        OnPropertyChanged(nameof(Is3DPreviewActive));
        OnPropertyChanged(nameof(IsToolbarVisible));
    }

    internal void ResetGameplayPanelMemory() => _preGamePanels = _preGamePanels.Reset();

    partial void OnIsGameplayPresentationChanged(bool value)
    {
        _onGameplayPresentation(value);

        if (value)
        {
            _preGamePanels = new GameplayPanelSnapshot(IsInspectorVisible, IsPreviewVisible, IsStemMixerVisible,
                IsSheetMusicVisible, IsPhraseCatalogVisible);
            IsInspectorVisible = false;
            IsStemMixerVisible = false;
            IsSheetMusicVisible = false;
            IsPhraseCatalogVisible = false;
            IsPreviewVisible = true;
        }
        else
        {
            IsInspectorVisible = _preGamePanels.InspectorVisible;
            IsPreviewVisible = _preGamePanels.PreviewVisible;
            IsStemMixerVisible = _preGamePanels.StemMixerVisible;
            IsSheetMusicVisible = _preGamePanels.SheetMusicVisible;
            IsPhraseCatalogVisible = _preGamePanels.PhraseCatalogVisible;
        }
    }

    /// <summary>
    ///     Whether the bottom tool area (the <c>BottomDock</c> DockControl) has anything to show:
    ///     exactly "a registered DOCK PANE is visible" (<c>MainWindow.InitializeBottomDock</c>), the
    ///     Inspector, and only while it sits at the bottom. A tab flag never holds the dock open
    ///     (<c>DockPaneContractTests</c>).
    /// </summary>
    public bool IsBottomToolAreaVisible => IsInspectorVisible && !SideInspector.IsAtSide;

    /// <summary>The Inspector at the bottom or the side, with its pin and slide-out.</summary>
    public SideInspectorViewModel SideInspector { get; }

    public bool IsBottomDockVisible => IsBottomToolAreaVisible || IsPreviewVisible;
    public bool AreBothBottomPanelsVisible => IsBottomToolAreaVisible && IsPreviewVisible;
    public bool IsInspectorOnlyVisible => IsBottomToolAreaVisible && !IsPreviewVisible;
    public bool IsPreviewOnlyVisible => !IsBottomToolAreaVisible && IsPreviewVisible;

    /// <summary>The timeline-area / dock splitter: never above an empty band in a run (<see cref="EditorRowSplitterPolicy" />).</summary>
    public bool IsDockRowSplitterVisible =>
        EditorRowSplitterPolicy.DockSplitterVisible(IsBottomDockVisible, IsGameplayPresentation, IsSheetMusicVisible);

    /// <summary>The sheet strip / timeline splitter (<see cref="EditorRowSplitterPolicy" />).</summary>
    public bool IsSheetSplitterVisible => EditorRowSplitterPolicy.SheetSplitterVisible(IsSheetMusicVisible, IsGameplayPresentation);

    /// <summary>
    ///     The Mixer and the Riff Library are inspector TABS, so closing the
    ///     Inspector pane takes them off screen with it — their flags must stop
    ///     claiming otherwise. They did not, and the lie cost the user a
    ///     keystroke as well as a checkbox: with the Inspector closed, View ▸
    ///     Riff Library still read as CHECKED, and the first press of its
    ///     keybind only flipped the stale <c>true</c> back to <c>false</c> —
    ///     which the shell's property switch ignores, because it acts on "show
    ///     it" — so the pane came back on the SECOND press.
    /// </summary>
    partial void OnIsInspectorVisibleChanged(bool value)
    {
        if (value) return;
        IsStemMixerVisible = false;
        IsPhraseCatalogVisible = false;
    }

    [RelayCommand]
    private void ToggleStemMixer() => IsStemMixerVisible = !IsStemMixerVisible;

    [RelayCommand]
    private void TogglePhraseCatalog() => IsPhraseCatalogVisible = !IsPhraseCatalogVisible;

    /// <summary>The palette's "Chord shapes": opens the inspector on its Chord shapes tab.</summary>
    [RelayCommand]
    private void ShowChordShapes() => ShowInspectorTab(InspectorViewModel.ChordShapesTabIndex);

    /// <summary>Shows the catalog and puts the caret in its find box, so the
    /// paste-by-typed-name keybind is one gesture from anywhere.</summary>
    [RelayCommand]
    private void FocusPhraseCatalogSearch()
    {
        IsPhraseCatalogVisible = true;
        _focusPhraseSearch();
    }

    /// <summary>
    /// Raised by <see cref="ResetLayoutCommand"/>; MainWindow owns splitters
    /// and the dock, so the actual reset happens in the view layer.
    /// </summary>
    public event Action? LayoutResetRequested;

    /// <summary>
    /// Raised by <see cref="PopOutTimelineCommand"/>; MainWindow owns the
    /// timeline subtree, so the actual re-parenting happens in the view layer.
    /// </summary>
    public event Action? TimelinePopOutRequested;

    /// <summary>
    ///     Raised when a keybind asks for one of the transport bar's grouped
    ///     popovers. <c>ToolbarView</c> owns the buttons those flyouts hang off,
    ///     so the actual open happens in the view layer — same split as
    ///     <see cref="LayoutResetRequested" /> and
    ///     <see cref="TimelinePopOutRequested" />.
    /// </summary>
    public event Action<TransportPopover>? PopoverRequested;

    /// <summary>
    ///     Opens one of the transport bar's grouped popovers from a keybind.
    ///     <para>
    ///         It is a METHOD rather than three commands because
    ///         there is nothing for a command to do here: the layout holds no
    ///         popover state, and the only receiver is the view that owns the
    ///         buttons. A no-op when the toolbar is not showing (Play Mode hides
    ///         the whole chrome) — the event simply has no subscriber.
    ///     </para>
    /// </summary>
    public void RequestPopover(TransportPopover which) => PopoverRequested?.Invoke(which);

    /// <summary>
    ///     Confirms View ▸ Reset Layout before it runs. Wired by the shell
    ///     to the app-wide <c>MessageDialogViewModel</c> prompt — a MENU verb, so
    ///     the modal prompt rather than the in-place two-click latch the row
    ///     deletes use (see <c>docs/agents/ui/dialogs.md</c>).
    ///     <para>
    ///         It is a settable delegate rather than a direct
    ///         <c>Dialogs.Message</c> call for the same reason
    ///         <c>BatchLintViewModel.ConfirmOverwriteAsync</c> is: the rule
    ///         is then testable without building the whole shell graph. UNWIRED it
    ///         REFUSES — a reset throws away a hand-tuned multi-monitor layout with
    ///         no undo and nothing on disk to reopen, so "no way to ask" must mean
    ///         "do not do it", never "do it silently".
    ///     </para>
    /// </summary>
    public Func<Task<bool>>? ConfirmLayoutResetAsync { get; set; }

    /// <summary>
    ///     The rule itself, pure so it can be driven without a shell: no prompt
    ///     wired ⇒ refuse; prompt refused ⇒ <paramref name="apply" /> never runs.
    /// </summary>
    internal static async Task ResetLayoutAsync(Func<Task<bool>>? confirm, Action apply)
    {
        if (confirm == null) return;
        if (!await confirm()) return;
        apply();
    }

    [RelayCommand]
    private Task ResetLayout() => ResetLayoutAsync(ConfirmLayoutResetAsync, ApplyLayoutReset);

    internal void ApplyLayoutReset()
    {
        IsInspectorVisible = true;
        IsPreviewVisible = true;
        LayoutResetRequested?.Invoke();
    }

    [RelayCommand]
    private void PopOutTimeline() => TimelinePopOutRequested?.Invoke();

    // The 3D preview panel shows whenever the preview is on and the chart
    // editor is the visible surface. Dialogs, popups and the rig layer above it
    // like any other Avalonia content (the preview is composed, never a child
    // HWND), so nothing else collapses it — collapsing it would only cost a
    // full editor column re-flow on every open and close.
    public bool Is3DPreviewActive => IsPreviewVisible && _inputs.IsEditorSurface();

    // Column layout for the Inspector/Preview grid. A single instance of each view
    // is always mounted; we adjust Grid.Column/ColumnSpan to show/hide/stretch them.
    // ColumnDefinitions are fixed as "*, 6, 2*".
    public int InspectorColumnSpan => IsInspectorOnlyVisible ? 3 : 1;
    public int PreviewColumnStart => IsPreviewOnlyVisible ? 0 : 2;
    public int PreviewColumnSpan => IsPreviewOnlyVisible ? 3 : 1;

    [RelayCommand]
    private void ToggleStackedTracks() => IsStackedTracksVisible = !IsStackedTracksVisible;

    [RelayCommand]
    private void ToggleInspector() => IsInspectorVisible = !IsInspectorVisible;

    [RelayCommand]
    private void TogglePreview() => IsPreviewVisible = !IsPreviewVisible;

    [RelayCommand]
    private void ToggleSheetMusic() => IsSheetMusicVisible = !IsSheetMusicVisible;
}
