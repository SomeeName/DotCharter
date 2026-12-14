using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Editing.Arrangements;
using DotCharter.Services.State;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>
///     Arrangements ▸ Convert tuning: one row per target tuning for the instrument being charted, each running
///     <see cref="ArrangementTuningConversionCommand" /> (one undo step). The status bar says what was added; when
///     anything had to change (an octave move, a slide or hammer-on that now crosses strings) the report opens in the
///     text-document dialog. Exposed as <c>ShellDialogsViewModel.ConvertTuning</c>.
/// </summary>
public sealed class ConvertTuningMenu : IDisposable
{
    private readonly ArrangementTuningConversionCommand _command;
    private readonly IDialogs _dialogs;
    private readonly ILocalizationService _localization;
    private readonly IAppLogger _logger;
    private readonly ProjectState _state;
    private bool? _bass;

    public ConvertTuningMenu(ArrangementTuningConversionCommand command, ProjectState state, IDialogs dialogs,
        ILocalizationService localization, IAppLogger logger)
    {
        _command = command;
        _state = state;
        _dialogs = dialogs;
        _localization = localization;
        _logger = logger;
        _state.PropertyChanged += OnStateChanged;
        Refresh();
    }

    /// <summary>The submenu's rows, for the instrument of the arrangement being charted.</summary>
    public ObservableCollection<ConvertTuningTarget> Targets { get; } = [];

    public void Dispose() => _state.PropertyChanged -= OnStateChanged;

    /// <summary>Converts the arrangement being charted; returns what the command did.</summary>
    public TuningConversionOutcome Convert(TuningConversionTarget target)
    {
        var outcome = _command.ConvertActive(target);
        _state.Show(outcome.Result, _localization);
        if (outcome.Conversion is { Report.Count: > 0 } conversion)
        {
            var request = new TextDocumentRequest(_localization["ConvertTuning_ReportTitle"],
                _localization.Format("ConvertTuning_ReportSubtitle", conversion.Arrangement.Name),
                string.Join(Environment.NewLine, ReportLines(conversion, _localization)), "");
            _dialogs.ShowAsync(request).Observe(_logger, "tuning conversion report");
        }

        return outcome;
    }

    /// <summary>The report, one localized line per entry, in chart order.</summary>
    public static IEnumerable<string> ReportLines(TuningConversionResult conversion, ILocalizationService localization) =>
        conversion.Report.Select(note => note.Kind switch
        {
            TuningConversionNoteKind.OctaveUp => localization.Format("ConvertTuning_Report_OctaveUp", note.Measure, note.Count, note.Semitones),
            TuningConversionNoteKind.OctaveDown => localization.Format("ConvertTuning_Report_OctaveDown", note.Measure, note.Count, note.Semitones),
            TuningConversionNoteKind.SlideCrossesStrings => localization.Format("ConvertTuning_Report_Slide", note.Measure),
            TuningConversionNoteKind.LegatoCrossesStrings => localization.Format("ConvertTuning_Report_Legato", note.Measure),
            _ => localization.Format("ConvertTuning_Report_Dropped", note.Measure)
        });

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectState.ActiveArrangement)) Refresh();
    }

    private void Refresh()
    {
        var bass = _state.ActiveArrangement?.ArrangementType == ArrangementType.Bass;
        if (_bass == bass) return;
        _bass = bass;
        Targets.Clear();
        foreach (var target in TuningConversionTarget.Presets(bass))
        {
            var label = _localization.Format("Menu_ConvertTuningTarget", target.StringCount, target.OpenStrings);
            Targets.Add(new ConvertTuningTarget(label, new RelayCommand(() => Convert(target))));
        }
    }
}

/// <summary>One row of Arrangements ▸ Convert tuning.</summary>
public sealed class ConvertTuningTarget(string label, IRelayCommand command)
{
    public string Label { get; } = label;
    public IRelayCommand Command { get; } = command;
}
