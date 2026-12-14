using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Tone.UI.ViewModels.Shell;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.ViewModels.Editor;

/// <summary>What the v3 Song area edits through: the history, the playhead on the grid, the active arrangement, its
///     starting tone and the tone setup.</summary>
public sealed record SongPlaceHost(
    IHistoryService History,
    Func<double> PlayheadMs,
    Func<double, FractionalPosition> Snap,
    Func<Arrangement?> Arrangement,
    StartingToneChoice StartingTone,
    Action<string> SetUpTone);

/// <summary>
///     The v3 Song area (the design's list view): the song's sections, tone changes or phrases as one line per place, in
///     song order, over the three lists the classic Song tab shows (<see cref="SongOverviewViewModel" />). Renaming and
///     deleting a name go through those lists' own commands; adding, moving and deleting one place, and switching one
///     tone change, go through <see cref="SongPlaceEdits" />. Every edit is one undo step. The lines are rebuilt only
///     when they would read differently, so the current line and a rename being typed survive an unrelated edit; after
///     an edit the line it made or moved becomes the current one.
/// </summary>
public sealed partial class SongPlacesViewModel : ViewModelBase
{
    private const string FirstPhraseCode = "I25";
    private const string EndPhraseCode = "I26";

    private readonly MarkerGroupsViewModel _sections;
    private readonly MarkerGroupsViewModel _tones;
    private readonly Func<ChartProject?> _project;
    private readonly ILocalizationService _localization;
    private readonly SongPlaceHost _host;
    private PhrasesInspectorViewModel? _phrases;
    private InspectorIssueRows? _issues;
    private List<SongPlaceRow> _sectionRows = [];
    private List<SongPlaceRow> _toneRows = [];
    private List<SongPlaceRow> _phraseRows = [];
    private List<string> _toneNames = [];
    private (SongPlaceKind Kind, string Name, double TimeMs)? _focus;

    public SongPlacesViewModel(MarkerGroupsViewModel sections, MarkerGroupsViewModel tones, Func<ChartProject?> project,
        ILocalizationService localization, SongPlaceHost host)
    {
        _sections = sections;
        _tones = tones;
        _project = project;
        _localization = localization;
        _host = host;
        _sections.Groups.CollectionChanged += OnListChanged;
        _tones.Groups.CollectionChanged += OnListChanged;
    }

    /// <summary>The current list's lines, in song order.</summary>
    public ObservableCollection<SongPlaceRow> Rows { get; } = [];

    /// <summary>The current line's name's places (the detail's Places list).</summary>
    public ObservableCollection<SongPlaceRow> Places { get; } = [];

    /// <summary>The Sections list, for its group filter.</summary>
    public MarkerGroupsViewModel Sections => _sections;

    /// <summary>0 Sections, 1 Tones, 2 Phrases.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSections), nameof(IsTones), nameof(IsPhrases), nameof(AddLabel), nameof(ToneChoices), nameof(HasEndFinding))]
    private int _tab;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent), nameof(CurrentGroup), nameof(CurrentPhrase), nameof(DeletePlaceLabel),
        nameof(CurrentWarning), nameof(HasCurrentWarning), nameof(ToneChoices), nameof(CanMove), nameof(CanDeleteChange),
        nameof(PhraseFinding), nameof(HasPhraseFinding))]
    private SongPlaceRow? _current;

    [ObservableProperty] private string _sectionsCaption = "";
    [ObservableProperty] private string _tonesCaption = "";
    [ObservableProperty] private string _phrasesCaption = "";

    /// <summary>The Starts at box; Enter moves the current place there.</summary>
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasStartsAtError))] private string _startsAtText = "";

    /// <summary>The Starts at box holds no time this panel can read.</summary>
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasStartsAtError))] private bool _startsAtInvalid;

    /// <summary>The I26 finding (no END phrase): the Phrases list's box with its fix.</summary>
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasEndFinding))] private IssueListRow? _endFinding;

    private IssueListRow? _firstPhraseFinding;

    public bool IsSections => Tab == 0;
    public bool IsTones => Tab == 1;
    public bool IsPhrases => Tab == 2;

    public bool HasRows => Rows.Count > 0;
    public bool HasCurrent => Current is not null;
    public bool HasStartsAtError => StartsAtInvalid;

    /// <summary>The head's add verb for the list on show.</summary>
    public string AddLabel => _localization[Tab switch
    {
        1 => "InspectorV3_Song_AddTone",
        2 => "InspectorV3_Song_AddPhrase",
        _ => "InspectorV3_Song_AddSection"
    }];

    /// <summary>Why the list is empty.</summary>
    public string EmptyText => Tab switch
    {
        1 => _tones.EmptyText,
        2 => _localization["Inspector_Phrases_Empty"],
        _ => _sections.EmptyText
    };

    public MarkerGroupRow? CurrentGroup => Current?.Group;
    public PhraseGroupRow? CurrentPhrase => Current?.Phrase;

    /// <summary>A place can move: every place but an arrangement's starting tone, which has no time of its own.</summary>
    public bool CanMove => Current is { IsStart: false };

    public bool CanDeleteChange => Current is { Kind: SongPlaceKind.Tone, IsStart: false };

    public string DeletePlaceLabel => _localization.Format("InspectorV3_Song_DeletePlace", Current?.Ordinal ?? 0);

    /// <summary>"Renaming changes all 3 places at once.", or nothing for a name with one place.</summary>
    public string RenameNote => Places.Count switch
    {
        < 2 => "",
        2 => _localization["InspectorV3_Song_RenameBoth"],
        var n => _localization.Format("InspectorV3_Song_RenameAll", n)
    };

    public bool HasRenameNote => RenameNote.Length > 0;

    public string CurrentWarning => Current?.Warning ?? "";
    public bool HasCurrentWarning => CurrentWarning.Length > 0;

    /// <summary>The tones the project sets up, which the current tone change can switch to (the detail's "Switch to").</summary>
    public IReadOnlyList<SongToneChoice> ToneChoices =>
        IsTones ? _toneNames.Select(n => new SongToneChoice(n, string.Equals(n, Current?.Name, StringComparison.OrdinalIgnoreCase))).ToList() : [];

    /// <summary>The I25 finding (the first phrase holds notes) when the current line is that phrase.</summary>
    public IssueListRow? PhraseFinding => Current is { Kind: SongPlaceKind.Phrase, Finding: FirstPhraseCode } ? _firstPhraseFinding : null;

    public bool HasPhraseFinding => PhraseFinding is not null;

    public bool HasEndFinding => IsPhrases && EndFinding is not null;

    /// <summary>The Phrases list; set once by the Song tab when its inspector hands it one.</summary>
    public PhrasesInspectorViewModel? Phrases
    {
        get => _phrases;
        set
        {
            if (ReferenceEquals(_phrases, value)) return;
            _phrases?.Phrases.CollectionChanged -= OnListChanged;
            _phrases = value;
            _phrases?.Phrases.CollectionChanged += OnListChanged;
            Rebuild();
        }
    }

    /// <summary>The Issues tab's finding lines, which the phrases' I25 and I26 findings are read from; set once by the inspector.</summary>
    public InspectorIssueRows? Issues
    {
        get => _issues;
        set
        {
            if (ReferenceEquals(_issues, value)) return;
            _issues?.Items.CollectionChanged -= OnListChanged;
            _issues = value;
            _issues?.Items.CollectionChanged += OnListChanged;
            Rebuild();
        }
    }

    partial void OnTabChanged(int value) => Show();

    partial void OnCurrentChanged(SongPlaceRow? oldValue, SongPlaceRow? newValue)
    {
        oldValue?.IsCurrent = false;
        newValue?.IsCurrent = true;
        Places.Clear();
        if (newValue is not null)
        {
            foreach (var row in Rows.Where(r => r.Name == newValue.Name)) Places.Add(row);
        }

        StartsAtText = newValue?.TimeText ?? "";
        StartsAtInvalid = false;
        OnPropertyChanged(nameof(RenameNote));
        OnPropertyChanged(nameof(HasRenameNote));
    }

    private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    /// <summary>Re-reads the three lists and the phrase findings; publishes the lines on show only when they would read differently.</summary>
    public void Rebuild()
    {
        var end = SongEndMs();
        ReadFindings();
        _sectionRows = FromGroups(SongPlaceKind.Section, _sections.Groups, end, _ => "");
        _toneRows = FromGroups(SongPlaceKind.Tone, _tones.Groups, end, g => g.HasWarning ? g.Warning : "");
        _phraseRows = FromPhrases(end);
        SectionsCaption = _localization.Format("InspectorV3_Song_SectionsTab", _sectionRows.Count);
        TonesCaption = _localization.Format("InspectorV3_Song_TonesTab", _toneRows.Count);
        PhrasesCaption = _localization.Format("InspectorV3_Song_PhrasesTab", _phraseRows.Count);
        var names = _tones.Groups.Where(g => !g.HasWarning).Select(g => g.Name).ToList();
        if (!_toneNames.SequenceEqual(names, StringComparer.Ordinal))
        {
            _toneNames = names;
            OnPropertyChanged(nameof(ToneChoices));
        }

        Show();
        OnPropertyChanged(nameof(PhraseFinding));
        OnPropertyChanged(nameof(HasPhraseFinding));
    }

    /// <summary>The I25 and I26 lines of the Issues tab, if it lists them.</summary>
    private void ReadFindings()
    {
        var rows = _issues?.Items.Where(r => !r.IsMember && !r.IsIgnored).ToList() ?? [];
        _firstPhraseFinding = rows.FirstOrDefault(r => r.Issue.Code == FirstPhraseCode);
        EndFinding = rows.FirstOrDefault(r => r.Issue.Code == EndPhraseCode);
    }

    /// <summary>Puts the list on show into <see cref="Rows" />, keeping the current line (or the one an edit made) where it exists.</summary>
    private void Show()
    {
        var rows = Tab switch
        {
            1 => _toneRows,
            2 => _phraseRows,
            _ => _sectionRows
        };
        var same = rows.Count == Rows.Count && rows.Zip(Rows).All(p => p.First.SameAs(p.Second));
        if (!same)
        {
            var keep = Current;
            Rows.Clear();
            foreach (var row in rows) Rows.Add(row);
            Current = Rows.FirstOrDefault(r => keep is not null && r.Kind == keep.Kind && r.Name == keep.Name && r.Ordinal == keep.Ordinal)
                      ?? Rows.FirstOrDefault();
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(EmptyText));
        }
        else if (Current is null || !Rows.Contains(Current))
        {
            Current = Rows.FirstOrDefault();
        }

        if (_focus is var (kind, name, time) && Rows.FirstOrDefault(r => r.Kind == kind && r.Name == name && Math.Abs(r.TimeMs - time) < 1) is { } made)
        {
            _focus = null;
            Current = made;
        }
    }

    private double SongEndMs() => _project()?.Beats is { Count: > 0 } beats ? beats[^1].Time : 0;

    private List<SongPlaceRow> FromGroups(SongPlaceKind kind, IEnumerable<MarkerGroupRow> groups, double songEnd,
        Func<MarkerGroupRow, string> warning)
    {
        var places = groups.SelectMany((group, colour) => group.Occurrences.Select((place, i) => (group, place, i, colour)))
            .OrderBy(p => p.place.TimeMs).ToList();
        return places.Select((p, i) =>
        {
            var end = i + 1 < places.Count ? places[i + 1].place.TimeMs : Math.Max(songEnd, p.place.TimeMs);
            return new SongPlaceRow(kind, p.group.Name, p.place.TimeMs, end, p.i + 1, p.colour)
            {
                Group = p.group,
                Occurrence = p.place,
                IsStart = p.place.IsStart,
                Warning = warning(p.group),
                LengthText = Length(end - p.place.TimeMs)
            };
        }).ToList();
    }

    private List<SongPlaceRow> FromPhrases(double songEnd)
    {
        if (_phrases is null) return [];
        var places = _phrases.Phrases.SelectMany((phrase, colour) => phrase.Iterations.Select((it, i) => (phrase, it, i, colour)))
            .OrderBy(p => p.it.TimeMs).ToList();
        var firstAt = _firstPhraseFinding?.Issue.TimeMs ?? places.FirstOrDefault().it?.TimeMs;
        return places.Select((p, i) =>
        {
            var end = i + 1 < places.Count ? places[i + 1].it.TimeMs : Math.Max(songEnd, p.it.TimeMs);
            return new SongPlaceRow(SongPlaceKind.Phrase, p.phrase.Name, p.it.TimeMs, end, p.i + 1, p.colour)
            {
                Phrase = p.phrase,
                Iteration = p.it,
                LengthText = Length(end - p.it.TimeMs),
                Finding = _firstPhraseFinding is not null && firstAt is { } at && Math.Abs(p.it.TimeMs - at) < 1 ? FirstPhraseCode : ""
            };
        }).ToList();
    }

    private string Length(double ms) => _localization.Format("InspectorV3_Song_Seconds", (int)Math.Round(ms / 1000));

    /// <summary>Runs one edit as one undo step and makes the line at <paramref name="focus" /> current once the lists have it.</summary>
    private void Run(IChartAction? action, (SongPlaceKind, string, double)? focus = null)
    {
        if (action is null) return;
        _focus = focus;
        if (_host.History.Do(action)) Rebuild();
        else _focus = null;
    }

    [RelayCommand]
    private void Select(SongPlaceRow? row)
    {
        if (row is not null) Current = row;
    }

    /// <summary>Moves the editor to the place passed, or to the current line's.</summary>
    [RelayCommand]
    private void Jump(SongPlaceRow? row)
    {
        row ??= Current;
        if (row?.Occurrence is { } place) (row.Kind == SongPlaceKind.Tone ? _tones : _sections).JumpToCommand.Execute(place);
        else if (row?.Iteration is { } iteration) _phrases?.JumpToCommand.Execute(iteration);
    }

    /// <summary>Renames the current line's name to what its rename box holds (one undo step, every place at once).</summary>
    [RelayCommand]
    private void Rename()
    {
        if (Current?.Group is { } group) (Current.Kind == SongPlaceKind.Tone ? _tones : _sections).RenameCommand.Execute(group);
        else if (Current?.Phrase is { } phrase) _phrases?.RenamePhraseCommand.Execute(phrase);
    }

    /// <summary>Esc in the rename box: back to the name.</summary>
    [RelayCommand]
    private void CancelRename()
    {
        Current?.Group?.EditName = Current.Group.Name;
        Current?.Phrase?.EditName = Current.Phrase.Name;
    }

    /// <summary>Deletes the current line's name everywhere it is used (one undo step).</summary>
    [RelayCommand]
    private void DeleteName()
    {
        if (Current?.Group is { } group) (Current.Kind == SongPlaceKind.Tone ? _tones : _sections).DeleteCommand.Execute(group);
        else if (Current?.Phrase is { } phrase) _phrases?.DeletePhraseCommand.Execute(phrase);
    }

    /// <summary>
    ///     The head's add verb, at the playhead on the grid: a section with a name no arrangement uses (in every
    ///     arrangement), a change in the active arrangement to the first set-up tone that is not already playing there, or
    ///     a phrase with the next automatic name in the active arrangement. The new line becomes the current one.
    /// </summary>
    [RelayCommand]
    private void Add()
    {
        if (_project() is not { } project) return;
        var at = _host.Snap(_host.PlayheadMs());
        var atMs = at.GetPositionMs(project.Beats);
        switch (Tab)
        {
            case 0:
            {
                var name = SongPlaceEdits.NewSectionName(project);
                Run(SongPlaceEdits.AddSection(project, at, name), (SongPlaceKind.Section, name, atMs));
                break;
            }
            case 1 when _host.Arrangement() is { } arrangement:
            {
                var playing = arrangement.ToneChanges.LastOrDefault(c => c.Position.GetPositionMs(project.Beats) <= atMs)?.ToneName
                              ?? arrangement.StartingTone;
                var tone = _toneNames.FirstOrDefault(n => !string.Equals(n, playing?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? _toneNames.FirstOrDefault();
                if (tone is not null) Run(SongPlaceEdits.AddToneChange(arrangement, at, tone), (SongPlaceKind.Tone, tone, atMs));
                break;
            }
            case 2 when _host.Arrangement() is { } arrangement:
            {
                var placement = PhraseMarkerEdits.Place(arrangement.EventPoints, at);
                Run(placement.Action, (SongPlaceKind.Phrase, placement.Name, atMs));
                _phrases?.EnsureCurrent();
                break;
            }
        }
    }

    /// <summary>Enter in Starts at: moves the current place to the time typed, on the grid.</summary>
    [RelayCommand]
    private void MoveToTyped()
    {
        if (!SongTimeText.TryParse(StartsAtText, out var ms))
        {
            StartsAtInvalid = true;
            return;
        }

        MoveTo(ms);
    }

    /// <summary>To playhead: moves the current place to the playhead, on the grid.</summary>
    [RelayCommand]
    private void MoveToPlayhead() => MoveTo(_host.PlayheadMs());

    private void MoveTo(double ms)
    {
        if (_project() is not { } project || Current is not { IsStart: false } row) return;
        var to = _host.Snap(ms);
        var toMs = to.GetPositionMs(project.Beats);
        var action = row.Kind switch
        {
            SongPlaceKind.Section => SongPlaceEdits.MoveSection(project, row.Name, row.TimeMs, to),
            SongPlaceKind.Tone => SongPlaceEdits.MoveToneChange(project, row.Name, row.TimeMs, to),
            _ => _host.Arrangement() is { } arrangement ? SongPlaceEdits.MovePhrase(arrangement, project.Beats, row.Name, row.TimeMs, to) : null
        };
        if (action is null) StartsAtText = row.TimeText;
        Run(action, (row.Kind, row.Name, toMs));
        if (row.Kind == SongPlaceKind.Phrase) _phrases?.EnsureCurrent();
    }

    /// <summary>Delete place #n: the current section leaves this one place, in every arrangement.</summary>
    [RelayCommand]
    private void DeletePlace()
    {
        if (_project() is { } project && Current is { Kind: SongPlaceKind.Section } row)
            Run(SongPlaceEdits.DeleteSectionPlace(project, row.Name, row.TimeMs));
    }

    /// <summary>Delete change: the current tone change goes, in every arrangement that has it.</summary>
    [RelayCommand]
    private void DeleteChange()
    {
        if (_project() is { } project && Current is { Kind: SongPlaceKind.Tone, IsStart: false } row)
            Run(SongPlaceEdits.DeleteToneChange(project, row.Name, row.TimeMs));
    }

    /// <summary>Switch to: the current tone change (or the starting tone) plays <paramref name="tone" /> instead.</summary>
    [RelayCommand]
    private void SwitchTone(string? tone)
    {
        if (tone is null || _project() is not { } project || Current is not { Kind: SongPlaceKind.Tone } row) return;
        if (row.IsStart)
        {
            var index = _host.StartingTone.Options.IndexOf(tone);
            if (index >= 0) _host.StartingTone.SelectedIndex = index;
            _focus = (SongPlaceKind.Tone, tone, row.TimeMs);
            Rebuild();
            return;
        }

        Run(SongPlaceEdits.SwitchToneChange(project, row.Name, row.TimeMs, tone), (SongPlaceKind.Tone, tone, row.TimeMs));
    }

    /// <summary>Set up tone…: opens the tone setup with a new tone under the current change's name.</summary>
    [RelayCommand]
    private void SetUpTone()
    {
        if (Current is { Kind: SongPlaceKind.Tone, HasWarning: true } row) _host.SetUpTone(row.Name);
    }
}

/// <summary>One tone a tone change can switch to; <see cref="IsOn" /> for the one it switches to now.</summary>
public sealed record SongToneChoice(string Name, bool IsOn);

/// <summary>Reads a time typed into the Song area: "1:04.5", "0:32", "1:02:03.25" or plain seconds ("32.5").</summary>
public static class SongTimeText
{
    public static bool TryParse(string? text, out double ms)
    {
        ms = 0;
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length is < 1 or > 3 || parts.Any(p => p.Length == 0)) return false;
        double total = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) return false;
            if (!last && value != Math.Floor(value)) return false;
            if (i > 0 && value >= 60) return false;
            total = total * 60 + value;
        }

        ms = total * 1000;
        return true;
    }
}
