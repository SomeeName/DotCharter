using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Presentation.Dialogs;

namespace DotCharter.Presentation.Screens.Settings;

/// <summary>
///     A curated settings surface: some Settings pages, each narrowed to
///     some rows, drawn by the pages' own views over the pages' own tabs. It saves
///     the way Settings does: edits wait for Save, Cancel or closing reverts them,
///     and Reset section asks first. Play Mode's settings window is one.
/// </summary>
public sealed partial class CuratedSettingsViewModel : ObservableObject, IDisposable
{
    private readonly IReadOnlyList<ISettingsTab> _tabs;
    private readonly IReadOnlyList<CuratedSettingsSection> _sections;
    private readonly ILocalizationService _localization;
    private readonly IDialogs _dialogs;
    private readonly IDisposable? _owner;
    private readonly RelayCommand _save;
    private readonly AsyncRelayCommand _resetSection;
    private SettingsRailItemViewModel? _selected;
    private int _unsavedCount;
    private string _searchText = "";

    public CuratedSettingsViewModel(IEnumerable<ISettingsTab> tabs, IReadOnlyList<CuratedSettingsSection> sections,
        ILocalizationService localization, IDialogs dialogs, IDisposable? owner)
    {
        _owner = owner;
        _sections = sections;
        _localization = localization;
        _dialogs = dialogs;
        var byKey = tabs.Where(t => sections.Any(s => s.Rows.ContainsKey(t.Key))).ToDictionary(t => t.Key, StringComparer.Ordinal);
        _tabs = [.. byKey.Values];
        Items = [.. sections.Where(s => s.Rows.Keys.All(byKey.ContainsKey)).Select(s =>
            new SettingsRailItemViewModel(s.Entry, [.. s.Rows.Keys.Select(k => byKey[k])], localization, Select))];
        foreach (var source in _tabs.OfType<ISettingsChangeSource>()) source.PropertyChanged += OnSourceChanged;
        // Weak: the localization service outlives every app container, and a
        // window nobody disposes must not be pinned by it.
        WeakLanguageSubscription.Subscribe(_localization, this, static vm => vm.OnLanguageChanged());
        _save = new RelayCommand(Save, () => HasUnsavedChanges);
        _resetSection = new AsyncRelayCommand(ResetSectionAsync, () => SelectedUnsavedCount > 0);
        CancelCommand = new RelayCommand(Cancel);
    }

    /// <summary>Raised after Save or Cancel, so the host closes the window.</summary>
    public event EventHandler? Closed;

    public IReadOnlyList<SettingsRailItemViewModel> Items { get; }

    public string? SelectedPage => _selected?.Key;

    public string SelectedTitle => _selected?.Title ?? "";

    public string SelectedDescription => _selected?.Description ?? "";

    public bool IsPlay => SelectedPage == SettingsPageKeys.Play;

    public bool IsDisplay => SelectedPage == SettingsPageKeys.Display;

    public bool IsAudio => SelectedPage == SettingsPageKeys.Audio;

    public bool IsKeybinds => SelectedPage == SettingsPageKeys.Keybinds;

    public ISettingsTab? PlayTab => Tab(SettingsTabKeys.Play);

    public ISettingsTab? GraphicsTab => Tab(SettingsTabKeys.Graphics);

    public ISettingsTab? AppearanceTab => Tab(SettingsTabKeys.Appearance);

    public ISettingsTab? AudioTab => Tab(SettingsTabKeys.Audio);

    public ISettingsTab? KeybindsTab => Tab(SettingsTabKeys.Keybinds);

    public bool HasUnsavedChanges => _unsavedCount > 0;

    public string UnsavedChangesText => _unsavedCount == 0
        ? _localization["Settings_NothingUnsaved"]
        : _localization.Plural("Settings_UnsavedOne", "Settings_Unsaved", _unsavedCount);

    /// <summary>True while a search hides every row of every section.</summary>
    public bool HasNoResults { get; private set; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value ?? "")) return;
            ApplySearch();
        }
    }

    public ICommand SaveCommand => _save;

    public ICommand CancelCommand { get; }

    public ICommand ResetSectionCommand => _resetSection;

    private int SelectedUnsavedCount => _selected is null ? 0 : Unsaved(_selected).Count();

    /// <summary>Loads every tab from disk, takes the baseline and shows the first section.</summary>
    public void Open()
    {
        foreach (var tab in _tabs)
        {
            (tab as ISettingsPagedTab)?.ShowPageGroups(new HashSet<int>());
            tab.Load();
            (tab as ISettingsChangeSource)?.Rebaseline();
        }

        _searchText = "";
        OnPropertyChanged(nameof(SearchText));
        HasNoResults = false;
        OnPropertyChanged(nameof(HasNoResults));
        if (Items.Count > 0) Select(_selected ?? Items[0]);
        Recount();
    }

    /// <summary>Opens a section by its page key.</summary>
    public void Select(string pageKey)
    {
        if (Items.FirstOrDefault(i => i.Key == pageKey) is { } item) Select(item);
    }

    public void Dispose()
    {
        foreach (var source in _tabs.OfType<ISettingsChangeSource>()) source.PropertyChanged -= OnSourceChanged;
        _owner?.Dispose();
    }

    private ISettingsTab? Tab(string key) => _tabs.FirstOrDefault(t => t.Key == key);

    private CuratedSettingsSection SectionOf(SettingsRailItemViewModel item) => _sections.First(s => s.PageKey == item.Key);

    private void Select(SettingsRailItemViewModel item)
    {
        if (_selected is { } previous && !ReferenceEquals(previous, item)) previous.IsSelected = false;
        _selected = item;
        item.IsSelected = true;
        foreach (var (key, rows) in SectionOf(item).Rows)
            (Tab(key) as ISettingsCuratedTab)?.ShowOnly(rows ?? AllRows(Tab(key)!));
        string[] changed = [nameof(SelectedPage), nameof(SelectedTitle), nameof(SelectedDescription),
            nameof(IsPlay), nameof(IsDisplay), nameof(IsAudio), nameof(IsKeybinds)];
        foreach (var name in changed) OnPropertyChanged(name);
        _resetSection.NotifyCanExecuteChanged();
    }

    private static HashSet<string> AllRows(ISettingsTab tab) =>
        tab.SearchGroups.SelectMany(g => g.Rows).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>The section's rows, as the search groups of its tabs.</summary>
    private IEnumerable<(SettingsSearchGroup Group, SettingsSearchRow Row)> Rows(CuratedSettingsSection section) =>
        section.Rows.SelectMany(kv => Tab(kv.Key)!.SearchGroups.SelectMany(g => g.Rows
            .Where(r => kv.Value is null || kv.Value.Contains(r.Key)).Select(r => (g, r))));

    private bool Matches(CuratedSettingsSection section, string query) =>
        query.Length == 0 || Rows(section).Any(x => SettingsSearch.GroupMatches(x.Group, query) || SettingsSearch.RowMatches(x.Row, query));

    private void ApplySearch()
    {
        var query = _searchText.Trim();
        foreach (var tab in _tabs) tab.ApplySearch(query);
        var hits = Items.Where(i => Matches(SectionOf(i), query)).ToList();
        HasNoResults = hits.Count == 0;
        OnPropertyChanged(nameof(HasNoResults));
        if (hits.Count > 0 && (_selected is null || !hits.Contains(_selected))) Select(hits[0]);
    }

    /// <summary>The unsaved settings of a section's tabs, as <c>tab.Setting</c> keys.</summary>
    private IEnumerable<string> Unsaved(SettingsRailItemViewModel item) =>
        item.Tabs.OfType<ISettingsChangeSource>().SelectMany(s => s.UnsavedSettings);

    private void Save()
    {
        if (!HasUnsavedChanges) return;
        foreach (var tab in _tabs) tab.Save();
        if (_tabs.FirstOrDefault(t => t.HasSaveError) is { } failed)
        {
            if (Items.FirstOrDefault(i => i.Tabs.Contains(failed)) is { } item) Select(item);
            Recount();
            return;
        }

        foreach (var source in _tabs.OfType<ISettingsChangeSource>()) source.Rebaseline();
        Recount();
        Close();
    }

    private void Cancel()
    {
        foreach (var tab in _tabs) tab.Revert();
        Recount();
        Close();
    }

    /// <summary>Leaves every tab unnarrowed, so Settings shows its whole pages again.</summary>
    private void Close()
    {
        foreach (var tab in _tabs)
        {
            (tab as ISettingsCuratedTab)?.ShowOnly(null);
            tab.ApplySearch("");
        }

        Closed?.Invoke(this, EventArgs.Empty);
    }

    private async Task ResetSectionAsync()
    {
        var item = _selected;
        var count = SelectedUnsavedCount;
        if (item is null || count == 0) return;

        var confirmed = await _dialogs.MessageAsync(
            _localization["Settings_ResetSectionConfirmTitle"],
            _localization.Plural("Settings_ResetSectionConfirmOne", "Settings_ResetSectionConfirm", count, item.Title),
            isConfirmation: true);
        if (!confirmed || !ReferenceEquals(item, _selected)) return;

        foreach (var (key, rows) in SectionOf(item).Rows)
        {
            var tab = Tab(key)!;
            if (rows is not null && tab is ISettingsPagedTab paged)
            {
                var groups = tab.SearchGroups;
                paged.ResetGroups(Enumerable.Range(0, groups.Count).Where(i => groups[i].Rows.Any(r => rows.Contains(r.Key))).ToHashSet());
            }
            else
            {
                tab.Reset();
            }
        }

        Recount();
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(ISettingsChangeSource.UnsavedSettings)) Recount();
    }

    private void OnLanguageChanged()
    {
        foreach (var item in Items) item.Refresh();
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedDescription));
        OnPropertyChanged(nameof(UnsavedChangesText));
    }

    private void Recount()
    {
        _unsavedCount = _tabs.OfType<ISettingsChangeSource>().Sum(s => s.UnsavedSettings.Count);
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(UnsavedChangesText));
        _save.NotifyCanExecuteChanged();
        _resetSection.NotifyCanExecuteChanged();
    }
}
