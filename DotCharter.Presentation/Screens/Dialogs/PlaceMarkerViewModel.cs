using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Events;
using DotCharter.Core.Domain.Primitives;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Catalogs;
using DotCharter.Core.Timing;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Events;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     Place section (Shift+S) and Place phrase (Shift+P), EOF's two marker dialogs: the playhead (or the clicked spot)
///     snapped to the editor's grid the way a note snaps, a name, Enter. A note start nearer than the grid line wins, so a
///     phrase can start on a pickup note. A spot that already has that kind of marker opens with its name, so Enter
///     renames it. One instance per open.
/// </summary>
public sealed class PlaceMarkerViewModel : DialogViewModel<bool>, IPlaceMarkerScreen, IDialogSetup<PlaceMarkerRequest>
{
    private readonly ChartEditDialogServices _edit;
    private readonly IEventEditingService _events;
    private readonly RelayCommand _place;
    private Arrangement? _arrangement;
    private FractionalPosition _position;
    private double _positionMs;
    private EventPoint? _existing;
    private bool _isSection = true;
    private bool _configuring;
    private string _title = "";
    private string _subtitle = "";
    private string _placeLabel = "";
    private string _name = "";
    private IReadOnlyList<IMarkerNameChoice> _choices = [];
    private IMarkerNameChoice? _selected;

    public PlaceMarkerViewModel(ChartEditDialogServices edit, IEventEditingService events)
    {
        _edit = edit;
        _events = events;
        _placeLabel = edit.Localization["Dialog_PlaceMarker_Place"];
        _place = new RelayCommand(Place, () => CanPlace);
        CancelCommand = new RelayCommand(() => Close(false));
    }

    public bool IsSection
    {
        get => _isSection;
        private set => SetProperty(ref _isSection, value);
    }

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Subtitle
    {
        get => _subtitle;
        private set => SetProperty(ref _subtitle, value);
    }

    public string PlaceLabel
    {
        get => _placeLabel;
        private set => SetProperty(ref _placeLabel, value);
    }

    public string Name
    {
        get => _name;
        set
        {
            if (!SetProperty(ref _name, value ?? "")) return;
            if (IsSection && !_configuring)
            {
                Choices = SectionNameSearch.Filter(_name);
                SelectedChoice = Choices.FirstOrDefault();
            }

            Refresh();
        }
    }

    public IReadOnlyList<IMarkerNameChoice> Choices
    {
        get => _choices;
        private set => SetProperty(ref _choices, value);
    }

    public IMarkerNameChoice? SelectedChoice
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value)) Refresh();
        }
    }

    public string Problem => BlockingReason() is { } key ? _edit.Localization[key] : "";

    public bool CanPlace => BlockingReason() == null;

    public ICommand PlaceCommand => _place;

    public ICommand CancelCommand { get; }

    /// <summary>The status-line key that says why neither key can place anything here, or null when it can.</summary>
    public static string? UnplaceableReason(Arrangement? arrangement, IList<BeatMarker> beats)
    {
        ArgumentNullException.ThrowIfNull(beats);
        if (arrangement == null) return "Status_MarkerKey_NoArrangement";
        return beats.Count == 0 ? "Status_MarkerKey_NoBars" : null;
    }

    public void Configure(PlaceMarkerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var editor = _edit.Editor;
        var beats = editor.Beats;
        _arrangement = request.Target ?? editor.ActiveArrangement;
        if (beats.Count > 0) (_position, _positionMs) = Spot(editor, _arrangement, request.PlayheadMs);
        else _arrangement = null;

        _configuring = true;
        IsSection = request.Kind == PlaceMarkerKind.Section;
        if (IsSection) ConfigureSection(beats);
        else ConfigurePhrase();
        _configuring = false;

        var rename = _existing != null;
        Title = _edit.Localization[(IsSection, rename) switch
        {
            (true, false) => "Dialog_PlaceMarker_PlaceSection",
            (true, true) => "Dialog_PlaceMarker_RenameSection",
            (false, false) => "Dialog_PlaceMarker_PlacePhrase",
            _ => "Dialog_PlaceMarker_RenamePhrase"
        }];
        PlaceLabel = _edit.Localization[rename ? "Dialog_PlaceMarker_Rename" : "Dialog_PlaceMarker_Place"];
        var (bar, beat) = BarAndBeat(beats, _position);
        Subtitle = _arrangement == null ? "" : _edit.Localization.Format("Dialog_PlaceMarker_Where", bar, beat, _arrangement.Name);
        Refresh();
        _edit.Logger.Info(AppLogCategory.Events,
            $"Place {request.Kind} dialog opened at {_position} ({_positionMs:0.###} ms, playhead {request.PlayheadMs:0.###} ms). Name='{Name}', rename={rename}.");
    }

    /// <summary>
    ///     Where the marker goes: <paramref name="timeMs" /> snapped by the editor's own grid snap, the one notes use
    ///     (a note start nearer than the grid line wins). A marker already within a few ms of that spot gives its exact
    ///     position, so Enter renames or extends it instead of adding a second one beside it.
    /// </summary>
    private static (FractionalPosition Position, double Ms) Spot(IChartEditorSurface editor, Arrangement? arrangement, double timeMs)
    {
        var beats = editor.Beats;
        var snapped = editor.SnapToGrid(Math.Max(timeMs, beats[0].Time));
        var ms = snapped.GetPositionMs(beats);
        if (arrangement != null && EventMarkerEdit.EventAt(arrangement, ms, beats) is { } there) snapped = there.Position;
        return (snapped, snapped.GetPositionMs(beats));
    }

    /// <summary>
    ///     The bar number and the beat inside it for the dialog's "where" line: bar 21 and "2.5" for the second half
    ///     of beat 2. Bars are counted the way the timeline numbers them (<see cref="BarCount" />).
    /// </summary>
    internal static (int Bar, string Beat) BarAndBeat(IReadOnlyList<BeatMarker> beats, FractionalPosition position)
    {
        ArgumentNullException.ThrowIfNull(beats);
        var count = BarCount.Zero.AdvanceThrough(beats, 0, position.BeatId);
        var past = Math.Max(0, position.BeatId - (beats.Count - 1));
        var beat = count.BeatInBar + past + position.Fraction.DoubleValue;
        return (count.Bar, beat.ToString("0.###", CultureInfo.InvariantCulture));
    }

    private void ConfigureSection(IList<BeatMarker> beats)
    {
        var marker = _arrangement == null ? null : EventMarkerEdit.EventAt(_arrangement, _positionMs, beats);
        _existing = string.IsNullOrWhiteSpace(marker?.Section) ? null : marker;
        var key = _existing?.Section ?? _events.LastSection;
        Choices = SectionNameSearch.Filter("");
        SelectedChoice = Choices.OfType<SectionSuggestion>().FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));
        Name = SelectedChoice?.Display ?? (string.IsNullOrWhiteSpace(key) ? "" : RsSectionCatalog.DisplayName(key));
    }

    private void ConfigurePhrase()
    {
        Choices = [];
        _existing = _arrangement?.EventPoints.FirstOrDefault(p => p.Position == _position && !string.IsNullOrEmpty(p.Phrase));
        Name = _existing?.Phrase ?? (_arrangement == null ? "" : PhraseMarkerEdits.NextAutoName(_arrangement.EventPoints));
    }

    private string? BlockingReason()
    {
        if (_arrangement == null) return UnplaceableReason(_edit.Editor.ActiveArrangement, _edit.Editor.Beats) ?? "Status_MarkerKey_NoBars";
        if (IsSection) return SectionKey() == null ? "Dialog_PlaceMarker_NoSection" : null;
        return string.IsNullOrWhiteSpace(Name) ? "Dialog_PlaceMarker_NoName" : null;
    }

    private string? SectionKey() => (SelectedChoice as SectionSuggestion)?.Key ?? SectionNameSearch.Resolve(Name);

    private void Refresh()
    {
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(CanPlace));
        _place.NotifyCanExecuteChanged();
    }

    private void Place()
    {
        if (!CanPlace || _arrangement == null || IsClosed) return;
        Close(IsSection ? PlaceSection() : PlacePhrase());
    }

    private bool PlaceSection() =>
        SectionKey() is { } key && SectionMarkerWrite.Write(_edit, _events, _arrangement, _positionMs, key, _position);

    private bool PlacePhrase()
    {
        var points = _arrangement!.EventPoints;
        var name = Name.Trim();
        var action = _existing != null
            ? PhraseMarkerEdits.Rename(points, _position, name)
            : PhraseMarkerEdits.Place(points, _position, name).Action;
        if (action == null || !_edit.History.Do(action)) return false;
        _edit.Editor.RequestRedraw();
        _edit.Logger.Info(AppLogCategory.Events, $"Phrase '{name}' {(_existing != null ? "renamed" : "placed")} at {_position}.");
        return true;
    }
}
