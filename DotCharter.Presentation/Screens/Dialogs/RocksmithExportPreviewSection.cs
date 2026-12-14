using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Charts;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Labels;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Export;
using DotCharter.Services.Export.Preview;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>One listed change, already in words.</summary>
public sealed record ExportPreviewRow(string Location, string Message) : IExportPreviewRow;

/// <summary>
///     The export dialog's "What the export changes" section: on request, a copy of the chart goes through
///     <see cref="RocksmithExportPreview" /> off the UI thread and each change becomes a row. A newer run makes an
///     older result stale, so it is dropped.
/// </summary>
public sealed partial class RocksmithExportPreviewSection : ObservableObject, IExportPreview
{
    private readonly ILocalizationService _localization;
    private readonly IAppLogger _logger;
    private readonly Func<(ChartProject Copy, RocksmithBuildOptions Options)?> _capture;
    private readonly Func<Func<IReadOnlyList<ExportChange>>, Task<IReadOnlyList<ExportChange>>> _run;
    private readonly AsyncRelayCommand _list;
    private int _request;

    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasSummary))] private string _summary = "";
    [ObservableProperty] private bool _isListing;

    public RocksmithExportPreviewSection(ILocalizationService localization, IAppLogger logger, ChartProject? project,
        Func<(ChartProject Copy, RocksmithBuildOptions Options)?> capture,
        Func<Func<IReadOnlyList<ExportChange>>, Task<IReadOnlyList<ExportChange>>>? run = null)
    {
        _localization = localization;
        _logger = logger;
        _capture = capture;
        _run = run ?? Task.Run;
        UnavailableReason = project is null ? localization["Dialog_ExportPreview_NoProject"]
            : project.Beats.Count < 2 ? localization["Dialog_ExportPreview_NoBeats"] : "";
        _list = new AsyncRelayCommand(ListAsync, () => IsAvailable && !IsListing);
    }

    public bool IsAvailable => UnavailableReason.Length == 0;
    public string UnavailableReason { get; }
    public bool HasUnavailableReason => !IsAvailable;
    public bool HasSummary => Summary.Length > 0;
    public bool HasRows => Rows.Count > 0;
    public ObservableCollection<ExportPreviewRow> Rows { get; } = [];
    IReadOnlyList<IExportPreviewRow> IExportPreview.Rows => Rows;
    public ICommand ListCommand => _list;

    /// <summary>The changes the latest run found, for tests and the log.</summary>
    internal IReadOnlyList<ExportChange> Changes { get; private set; } = [];

    partial void OnIsListingChanged(bool value) => _list.NotifyCanExecuteChanged();

    internal async Task ListAsync()
    {
        if (!IsAvailable || _capture() is not { } input) return;
        var request = ++_request;
        IsListing = true;
        Summary = _localization["Dialog_ExportPreview_Listing"];
        try
        {
            var changes = await _run(() => RocksmithExportPreview.Build(input.Copy, input.Options, _logger));
            if (request != _request) return;
            Show(changes);
            _logger.Info(AppLogCategory.Project, $"Export preview listed {changes.Count} changes.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            if (request != _request) return;
            Rows.Clear();
            OnPropertyChanged(nameof(HasRows));
            Summary = _localization.Format("Dialog_ExportPreview_Failed", ex.Message);
            _logger.Warning(AppLogCategory.Project, "Export preview failed.", ex);
        }
        finally
        {
            if (request == _request) IsListing = false;
        }
    }

    private void Show(IReadOnlyList<ExportChange> changes)
    {
        Changes = changes;
        Rows.Clear();
        foreach (var change in changes) Rows.Add(new ExportPreviewRow(Location(change), Message(_localization, change)));
        OnPropertyChanged(nameof(HasRows));
        Summary = changes.Count == 0
            ? _localization["Dialog_ExportPreview_None"]
            : _localization.Plural("Dialog_ExportPreview_Count_One", "Dialog_ExportPreview_Count_Many", changes.Count);
    }

    private string Location(ExportChange change) => change.TimeMs is { } ms
        ? _localization.Format("Dialog_ExportPreview_Location", change.Arrangement,
            (change.Measure ?? 1).ToString(CultureInfo.CurrentCulture), ElapsedTimeLabel.Format(ms, 3))
        : change.Arrangement;

    /// <summary>The change in the app's words: one resx line per kind, filled with subject, before, after, string and fret.</summary>
    internal static string Message(ILocalizationService localization, ExportChange change) =>
        localization.Format("Dialog_ExportPreview_Kind_" + change.Kind, change.Subject, change.Before, change.After,
            change.String?.ToString(CultureInfo.CurrentCulture) ?? "", change.Fret?.ToString(CultureInfo.CurrentCulture) ?? "");

    /// <summary>A copy of the project and the build options the export would run with, or null with nothing to run on.</summary>
    internal static (ChartProject Copy, RocksmithBuildOptions Options)? Capture(ChartProject? project, RocksmithBuildOptions options) =>
        project is null ? null : (ChartProjectCloner.Clone(project, retainIdentities: true), options);
}
