using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>What the Sound view's edits go through, so the shape table writes the same staged values as the board and keys.</summary>
public interface ISoundShapeEdits
{
    void StepFret(int stringIndex, int delta);
    void SetFinger(int stringIndex, int? finger);
    void FocusString(int stringIndex);
    void PlaceFrets(IReadOnlyList<int?> frets);
    void ToggleGhost(int stringIndex);
    void ApplyFix(SoundFix fix);

    /// <summary>Makes several edits one change: written together, as one undo step, once the last is made.</summary>
    void AsOneEdit(Action edits) => edits();
}

/// <summary>The staged values one refresh of the shape table reads.</summary>
public sealed record SoundShapeValues(IReadOnlyList<int?> Frets, IReadOnlyList<int?> Fingers, IReadOnlyList<bool> Ghosts,
    IReadOnlyList<bool> Staged, IReadOnlyList<string> Techniques, int FocusString);

/// <summary>
///     The v3 design's sections over one sound: the per-string shape table (lowest string first, as the design lists it),
///     the strings filter in the head, the section summaries and the findings' counts. It is rebuilt for each sound and
///     refreshed from the staged values, so a change shows at once in every layout.
/// </summary>
public sealed partial class InspectorSoundShape : ObservableObject
{
    public const int FingerNone = -1;

    private readonly ILocalizationService _loc;
    private readonly ISoundShapeEdits _edits;
    private SoundSnapshot _sound = SoundSnapshot.Nothing;

    [ObservableProperty] private IReadOnlyList<SoundShapeRow> _rows = [];
    [ObservableProperty] private IReadOnlyList<SoundChoice> _maskChoices = [];
    [ObservableProperty] private string _code = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _techniqueSummary = "";
    [ObservableProperty] private bool _isTechniqueEmpty = true;
    [ObservableProperty] private string _findingsLine = "";
    [ObservableProperty] private string _findingsBadge = "";
    [ObservableProperty] private bool _hasFindingsBadge;

    /// <summary>"Fix all (n)", n the findings with a fix that edits the sound; hidden at none.</summary>
    [ObservableProperty] private string _fixAllText = "";

    [ObservableProperty] private bool _canFixAll;

    /// <summary>"+N more" beside the strip's finding.</summary>
    [ObservableProperty] private string _moreFindings = "";

    [ObservableProperty] private bool _hasMoreFindings;
    [ObservableProperty] private string _findingsTone = "gn";
    [ObservableProperty] private string _pillText = "";
    [ObservableProperty] private string _anchorText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstFindingRow), nameof(HasFindingRows), nameof(HasNoFindingRows))]
    private IReadOnlyList<SoundFindingRow> _findingRows = [];
    [ObservableProperty] private int _boardPage;
    [ObservableProperty] private int _boardCount = 4;
    [ObservableProperty] private string _pagerText = "";
    [ObservableProperty] private bool _canPagePrevious;
    [ObservableProperty] private bool _canPageNext;

    /// <summary>The board shows the whole neck (the design's "Full board") instead of the paged close-up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullBoardText))]
    private bool _isFullBoard;

    /// <summary>The close-up is paged away from the frets the shape fits: "Fit shape" brings it back.</summary>
    [ObservableProperty] private bool _canFit;
    private InspectorBoardState _board = InspectorBoardState.Empty;

    public InspectorSoundShape(ILocalizationService loc, ISoundShapeEdits edits)
    {
        _loc = loc;
        _edits = edits;
        SetMaskCommand = new RelayCommand<int>(_edits.FocusString);
        PagePreviousCommand = new RelayCommand(() => BoardPage--);
        PageNextCommand = new RelayCommand(() => BoardPage++);
        FitCommand = new RelayCommand(() => BoardPage = 0);
        ToggleFullBoardCommand = new RelayCommand(() =>
        {
            BoardPage = 0;
            IsFullBoard = !IsFullBoard;
        });
    }

    public IRelayCommand FitCommand { get; }

    public IRelayCommand ToggleFullBoardCommand { get; }

    /// <summary>"Full board", or "Close-up" while the whole neck shows.</summary>
    public string FullBoardText => _loc[IsFullBoard ? "InspectorV2_CloseUp" : "InspectorV2_FullBoard"];

    public IRelayCommand<int> SetMaskCommand { get; }

    /// <summary>The finding the slim strip of layouts B, C and D shows.</summary>
    public SoundFindingRow? FirstFindingRow => FindingRows.FirstOrDefault();

    public bool HasFindingRows => FindingRows.Count > 0;

    public bool HasNoFindingRows => FindingRows.Count == 0;
    public IRelayCommand PagePreviousCommand { get; }
    public IRelayCommand PageNextCommand { get; }

    /// <summary>Follows the board the view model drew, so the pager names the frets on screen.</summary>
    public void ShowBoard(InspectorBoardState board)
    {
        _board = board;
        UpdatePager();
    }

    partial void OnBoardPageChanged(int value) => UpdatePager();

    partial void OnBoardCountChanged(int value) => UpdatePager();

    partial void OnIsFullBoardChanged(bool value) => UpdatePager();

    private void UpdatePager()
    {
        var first = IsFullBoard ? 1 : InspectorBoardWindow.First(_board, BoardCount, BoardPage);
        var last = IsFullBoard ? 24 : first + BoardCount - 1;
        PagerText = _loc.Format("InspectorV2_FretWindow", first, last);
        CanPagePrevious = !IsFullBoard && first > 1;
        CanPageNext = !IsFullBoard && last < 24;
        CanFit = !IsFullBoard && first != InspectorBoardWindow.First(_board, BoardCount, 0);
    }

    /// <summary>The chord's name as the Name field shows it.</summary>
    public string Name => _sound.Name;

    /// <summary>The sound's place in the queue ("10 / 240").</summary>
    public string Position => _sound.Position;

    /// <summary>The Bends section's summary: "Bend" and the strings that bend, else "none set".</summary>
    [ObservableProperty] public partial string BendsSummary { get; private set; } = "";

    /// <summary>Nothing bends and nothing is staged there, so the Bends section closes when the panel is short.</summary>
    [ObservableProperty] public partial bool IsBendsEmpty { get; private set; } = true;

    /// <summary>Shows the Bends section's summary and whether it is empty.</summary>
    public void ShowBends(string summary, bool empty)
    {
        BendsSummary = summary;
        IsBendsEmpty = empty;
    }

    /// <summary>Reads a typed shape ("x02210", or "x 7 9 9 8 x" above fret 9), lowest string first; false when it does not fit.</summary>
    public bool TypeCode(string text)
    {
        if (_sound.Kind != SoundKind.Chord || ParseShape(text, _sound.Strings.Count) is not { } frets) return false;
        _edits.PlaceFrets(frets);
        return true;
    }

    /// <summary>The Frets field's Enter: a typed shape that does not fit leaves the frets as they are.</summary>
    [RelayCommand]
    private void TypeFrets(string? code)
    {
        if (code is not null && code.Trim() != Code) TypeCode(code.Trim());
    }

    /// <summary>"x02210", with spaces between the frets once one is above 9.</summary>
    public static string CodeOf(IReadOnlyList<int?> frets) =>
        string.Join(frets.Any(f => f > 9) ? " " : "", frets.Select(f => f is { } v ? v.ToString(CultureInfo.InvariantCulture) : "x"));

    /// <summary>The frets of a typed shape for <paramref name="count" /> strings, or null when it is not one.</summary>
    public static IReadOnlyList<int?>? ParseShape(string text, int count)
    {
        var raw = text.Trim().ToLowerInvariant();
        var tokens = raw.Any(c => c is ' ' or ',')
            ? raw.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
            : raw.Select(c => c.ToString()).ToArray();
        if (tokens.Length != count) return null;
        var frets = new List<int?>();
        foreach (var token in tokens)
        {
            if (token is "x" or "-" or "–" or "×") frets.Add(null);
            else if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var fret) && fret <= 24) frets.Add(fret);
            else return null;
        }
        return frets;
    }

    /// <summary>Builds the rows and the strings filter for a new sound.</summary>
    public void Load(SoundSnapshot sound)
    {
        _sound = sound;
        BoardPage = 0;
        IsFullBoard = false;
        var n = sound.Strings.Count;
        Rows = Enumerable.Range(0, n).Select(i => Row(i, n)).ToList();
        MaskChoices = new[] { new SoundChoice(InspectorSoundViewModel.AllStrings, _loc["InspectorV2_All"], SetMaskCommand) }
            .Concat(Enumerable.Range(0, n).Select(i => new SoundChoice(i, sound.Strings[i].Label, SetMaskCommand)))
            .ToList();
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Position));
    }

    /// <summary>Shows the staged values and the findings worked out from them.</summary>
    /// <summary>"Fix all": each finding's first real fix, re-checked after every step (moving the anchor can settle
    ///     E04 too).</summary>
    [RelayCommand]
    private void FixAll() => _edits.AsOneEdit(() =>
    {
        for (var i = 0; i < 4; i++)
        {
            if (_findings.FirstOrDefault()?.Fixes.FirstOrDefault(f => f.Kind != SoundFixKind.Details) is not { } fix) return;
            _edits.ApplyFix(fix);
        }
    });

    private IReadOnlyList<SoundFinding> _findings = [];

    public void Refresh(SoundShapeValues values, IReadOnlyList<SoundFinding> findings)
    {
        _findings = findings;
        foreach (var row in Rows)
        {
            var fret = values.Frets[row.Index];
            row.FretText = fret is { } f ? f.ToString(CultureInfo.CurrentCulture) : "–";
            row.IsUnplayed = fret is null;
            row.Pitch = fret is { } p && _sound.Pitch is { } pitch ? pitch(row.Index, p) : "–";
            row.IsGhost = values.Ghosts[row.Index];
            row.CanGhost = _sound.Kind == SoundKind.Chord && fret is > 0;
            row.IsStaged = values.Staged[row.Index];
            var finger = fret is > 0 ? values.Fingers[row.Index] ?? FingerNone : FingerNone;
            foreach (var choice in row.Fingers) choice.IsSelected = choice.Value == finger;
        }
        foreach (var choice in MaskChoices) choice.IsSelected = choice.Value == values.FocusString;
        Code = CodeOf(values.Frets);
        Summary = _sound.Name.Length > 0
            ? _loc.Format("InspectorV2_ShapeSummary", Code, _sound.Name, _sound.Uses)
            : _loc.Format("InspectorV2_ShapeSummaryNoName", Code, _sound.Uses);
        var set = Enumerable.Range(0, values.Techniques.Count).Where(i => values.Techniques[i].Length > 0).ToList();
        IsTechniqueEmpty = set.Count == 0;
        TechniqueSummary = IsTechniqueEmpty
            ? _loc["InspectorV2_NoneSet"]
            : string.Join(" · ", set.Select(i => values.Techniques[i] + " " + _sound.Strings[i].Label));
        RefreshFindings(findings);
        FindingRows = findings.Select(f => new SoundFindingRow(
            f.Codes.Select(c => new SoundCodeTag(c, c == f.Code && f.Blocks ? "r" : "o")).ToList(), f.Text, f.Also,
            f.Fixes.Select(x => new SoundFixRow(x.Label, x.Primary, x.Kind == SoundFixKind.Details, new RelayCommand(() => _edits.ApplyFix(x)))).ToList()))
            .ToList();
    }

    private void RefreshFindings(IReadOnlyList<SoundFinding> findings)
    {
        var codes = findings.SelectMany(f => f.Codes).ToList();
        var blocking = findings.Where(f => f.Blocks).Sum(f => 1);
        var warnings = codes.Count - blocking;
        FindingsBadge = codes.Count.ToString(CultureInfo.CurrentCulture);
        HasFindingsBadge = codes.Count > 0;
        var fixable = findings.Count(f => f.Fixes.Any(x => x.Kind != SoundFixKind.Details));
        FixAllText = _loc.Format("InspectorV2_FixAll", fixable);
        // As the design: Fix all shows only when it does more than the one card's own first fix would.
        CanFixAll = fixable > 1;
        HasMoreFindings = findings.Count > 1;
        MoreFindings = _loc.Format("InspectorV2_MoreFindings", findings.Count - 1);
        FindingsTone = findings.Any(f => f.Blocks) ? "r" : findings.Count > 0 ? "o" : "gn";
        FindingsLine = codes.Count == 0
            ? _loc["InspectorV2_None"]
            : string.Join(" · ", new[]
            {
                blocking > 0 ? _loc.Format("InspectorV2_Findings_Blocks", blocking) : "",
                warnings > 0 ? _loc.Plural("InspectorV2_Findings_Warning", "InspectorV2_Findings_Warnings", warnings) : ""
            }.Where(t => t.Length > 0));
        PillText = codes.Count == 0 ? _loc["InspectorV2_Pill_None"]
            : codes.Count == findings.Count ? _loc.Plural("InspectorV2_Findings_One", "InspectorV2_Findings_Many", findings.Count)
            : _loc.Format(findings.Count == 1 ? "InspectorV2_Pill_OneRules" : "InspectorV2_Pill_ManyRules", findings.Count, codes.Count);
        AnchorText = _sound.AnchorFret is { } a ? _loc.Format("InspectorV2_AnchorText", a, a, a + _sound.AnchorWidth - 1) : "–";
    }

    private SoundShapeRow Row(int i, int n)
    {
        var fingers = new[] { FingerNone, 0, 1, 2, 3, 4 }
            .Select(f => new SoundChoice(f, FingerCaption(f), new RelayCommand<int>(v => _edits.SetFinger(i, v == FingerNone ? null : v))) { IsNone = f == FingerNone })
            .ToList();
        return new SoundShapeRow(i, (n - i).ToString(CultureInfo.InvariantCulture) + " " + _sound.Strings[i].Label,
            new RelayCommand(() => _edits.StepFret(i, -1)), new RelayCommand(() => _edits.StepFret(i, 1)), fingers)
        {
            GhostName = _loc.Format("InspectorV2_GhostName", _sound.Strings[i].Label),
            GhostCommand = new RelayCommand(() => _edits.ToggleGhost(i))
        };
    }

    private static string FingerCaption(int finger) => finger switch
    {
        FingerNone => "–",
        0 => "T",
        _ => finger.ToString(CultureInfo.InvariantCulture)
    };
}

/// <summary>One string's line in the v3 shape table: its name, sounding note, fret stepper, finger buttons and ghost box.</summary>
public sealed partial class SoundShapeRow : ObservableObject
{
    [ObservableProperty] private string _fretText = "";
    [ObservableProperty] private string _pitch = "";
    [ObservableProperty] private bool _isUnplayed;
    [ObservableProperty] private bool _isGhost;
    [ObservableProperty] private bool _canGhost;
    [ObservableProperty] private bool _isStaged;

    public SoundShapeRow(int index, string name, IRelayCommand decrease, IRelayCommand increase, IReadOnlyList<SoundChoice> fingers)
    {
        Index = index;
        Name = name;
        DecreaseCommand = decrease;
        IncreaseCommand = increase;
        Fingers = fingers;
    }

    public int Index { get; }

    /// <summary>"6 E": the string's number and tuning name.</summary>
    public string Name { get; }

    public IRelayCommand DecreaseCommand { get; }
    public IRelayCommand IncreaseCommand { get; }

    /// <summary>– (none), T, 1, 2, 3, 4.</summary>
    public IReadOnlyList<SoundChoice> Fingers { get; }

    /// <summary>The ghost check box's accessible name ("Ghost, string E").</summary>
    public string GhostName { get; init; } = "";

    public IRelayCommand? GhostCommand { get; init; }
}

/// <summary>One finding code as the design tags it: red when it blocks the export, orange when it warns.</summary>
public sealed record SoundCodeTag(string Code, string Tone)
{
    public bool IsBlocking => Tone == "r";
}

/// <summary>One finding card: its codes, what is wrong, what else it causes and the fixes it offers.</summary>
public sealed record SoundFindingRow(IReadOnlyList<SoundCodeTag> Codes, string Text, string Also, IReadOnlyList<SoundFixRow> Fixes)
{
    public bool HasAlso => Also.Length > 0;

    /// <summary>The slim strip's fixes: the first one and Details.</summary>
    public IReadOnlyList<SoundFixRow> StripFixes => Fixes.Where((f, i) => i == 0 || f.IsDetails).ToList();
}

/// <summary>One fix button: <c>IsPrimary</c> fills it, <c>IsDetails</c> makes it the quiet "Details ›" link.</summary>
public sealed record SoundFixRow(string Label, bool IsPrimary, bool IsDetails, IRelayCommand Command)
{
    public bool IsPlain => !IsPrimary && !IsDetails;
}
