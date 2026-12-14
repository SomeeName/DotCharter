using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Arrangements;

/// <summary>What Arrangements ▸ Convert tuning did: the status line, and the conversion (null when nothing was made).</summary>
public sealed record TuningConversionOutcome(CommandResult Result, TuningConversionResult? Conversion);

/// <summary>
///     Arrangements ▸ Convert tuning: converts the arrangement being charted (<see cref="ITuningConversionService" />)
///     and adds the copy at the end of the list as ONE undo step (<see cref="AddArrangementAction" />, which also
///     switches the editor to it and back on undo).
/// </summary>
public sealed class ArrangementTuningConversionCommand
{
    private readonly ITuningConversionService _converter;
    private readonly IChartEditorSurface _editor;
    private readonly IHistoryService _history;
    private readonly IAppLogger _logger;
    private readonly ProjectState _state;

    public ArrangementTuningConversionCommand(ITuningConversionService converter, ProjectState state, IHistoryService history,
        IChartEditorSurface editor, IAppLogger logger)
    {
        _converter = converter;
        _state = state;
        _history = history;
        _editor = editor;
        _logger = logger;
    }

    public TuningConversionOutcome ConvertActive(TuningConversionTarget target)
    {
        var project = _state.ActiveProject;
        var source = _state.ActiveArrangement;
        if (project == null || source == null) return new(CommandResult.NothingToDo("Status_NoArrangementSelected"), null);

        try
        {
            var conversion = _converter.Convert(project, source, target);
            _history.Do(new AddArrangementAction(_editor, project.Arrangements, conversion.Arrangement));
            _editor.RequestRedraw();
            _logger.Info(AppLogCategory.Editing,
                $"Converted '{source.Name}' to '{conversion.Arrangement.Name}': {conversion.OctaveMoves} octave move(s), " +
                $"{conversion.Crossings} crossing(s). {string.Join("; ", conversion.Report.Select(n => n.Describe()))}");
            var result = CommandResult.Done("Status_ConvertTuningApplied", conversion.Arrangement.Name, conversion.OctaveMoves,
                conversion.Crossings);
            return new(result with { Severity = conversion.Report.Count == 0 ? StatusSeverity.Success : StatusSeverity.Warning },
                conversion);
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, "Converting the tuning failed.", ex);
            return new(CommandResult.Failed("Status_ConvertTuningFailed", ex.Message), null);
        }
    }
}
