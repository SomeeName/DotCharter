using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Timing;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Editing.Events;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>One section name the quick-add popover offers: the stored key and the label shown.</summary>
public sealed record SectionSuggestion(string Key, string Display) : IMarkerNameChoice;

/// <summary>
///     The section popover on the timeline's Sections row: a name box with the known section names as
///     suggestions, Enter commits. The commit is the dialog's own edit (<see cref="EventMarkerEdit" />,
///     one <c>CompositeAction</c>), so it is one undo step and keeps whatever else the marker there carries.
///     "More..." hands the typed name to the full event dialog (<see cref="MoreRequest" />).
/// </summary>
public sealed class SectionQuickAddViewModel : ObservableObject
{
    private readonly ChartEditDialogServices _edit;
    private readonly IEventEditingService _events;
    private Arrangement? _target;
    private bool _isOpen;
    private double _placementMs;
    private string _name = "";
    private IReadOnlyList<SectionSuggestion> _suggestions = [];

    public SectionQuickAddViewModel(ChartEditDialogServices edit, IEventEditingService events)
    {
        _edit = edit;
        _events = events;
    }

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    /// <summary>The song time the popover hangs at: the snapped grid time of the click.</summary>
    public double PlacementMs
    {
        get => _placementMs;
        private set => SetProperty(ref _placementMs, value);
    }

    /// <summary>What the box says; typing narrows <see cref="Suggestions" />.</summary>
    public string Name
    {
        get => _name;
        set
        {
            if (!SetProperty(ref _name, value)) return;
            Suggestions = Filter(value);
            OnPropertyChanged(nameof(CanCommit));
        }
    }

    public IReadOnlyList<SectionSuggestion> Suggestions
    {
        get => _suggestions;
        private set => SetProperty(ref _suggestions, value);
    }

    /// <summary>True when the box names a section Enter can write.</summary>
    public bool CanCommit => Resolve(Name) != null;

    /// <summary>
    ///     Opens the popover at <paramref name="timeMs" /> of <paramref name="target" /> (the active arrangement when
    ///     null). The box starts on the marker's own section there, else the last one used: sections repeat.
    /// </summary>
    public void Begin(double timeMs, Arrangement? target)
    {
        var editor = _edit.Editor;
        var beats = editor.Beats;
        _target = target ?? editor.ActiveArrangement;
        var snapped = editor.SnapToGrid(timeMs);
        PlacementMs = snapped.GetPositionMs(beats);
        var existing = _target == null ? null : EventMarkerEdit.EventAt(_target, PlacementMs, beats);
        Name = existing?.Section is { Length: > 0 } own ? own : _events.LastSection;
        Suggestions = Filter(Name);
        OnPropertyChanged(nameof(CanCommit));
        IsOpen = true;
        _edit.Logger.Info(AppLogCategory.Events,
            $"Section quick-add opened at requestedMs={timeMs:0.###}, snappedMs={PlacementMs:0.###}, name='{Name}'.");
    }

    /// <summary>Writes the section as one undo step and closes. False (staying open) when the box names no known section.</summary>
    public bool Commit()
    {
        if (!IsOpen || Resolve(Name) is not { } key) return false;
        SectionMarkerWrite.Write(_edit, _events, _target ?? _edit.Editor.ActiveArrangement, PlacementMs, key);
        Close();
        return true;
    }

    /// <summary>Closes without writing anything.</summary>
    public void Cancel()
    {
        if (!IsOpen) return;
        _edit.Logger.Info(AppLogCategory.Events, "Section quick-add canceled.");
        Close();
    }

    /// <summary>
    ///     Closes the popover and returns the full dialog's request, carrying the typed section when it names a
    ///     known one. Nothing is written: the dialog's Save is the commit.
    /// </summary>
    public EventRequest? MoreRequest()
    {
        if (!IsOpen) return null;
        var request = new EventRequest(PlacementMs, _target, Resolve(Name));
        Close();
        return request;
    }

    private void Close()
    {
        _target = null;
        IsOpen = false;
    }

    private static string? Resolve(string text) => SectionNameSearch.Resolve(text);

    private static List<SectionSuggestion> Filter(string text) => SectionNameSearch.Filter(text);
}
