using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Export.Preview;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     The Tone designer's "In the game" section: on request, every project tone goes through
///     <see cref="ToneExportPreview" /> and becomes rows: the game gear each piece maps to, gear the game does not
///     have, knobs clipped or dropped and the tone volume. Read-only; the export dialog's section style
///     (<see cref="IExportPreview" />). Greyed with its reason when there is no project or no gear catalogue.
/// </summary>
public sealed class ToneExportPreviewSection : ObservableObject, IExportPreview
{
    private readonly ILocalizationService _localization;
    private readonly IAppLogger _logger;
    private readonly Func<IReadOnlyList<ToneDefinition>> _tones;
    private readonly RsGearCatalog _catalog;
    private string _summary = "";

    /// <param name="localization">The app's strings.</param>
    /// <param name="logger">The app log.</param>
    /// <param name="project">The open project, or null.</param>
    /// <param name="tones">The project's tones as they would be exported (the designer commits a pending edit first).</param>
    /// <param name="catalog">The game's gear catalogue; null for the shared one.</param>
    public ToneExportPreviewSection(ILocalizationService localization, IAppLogger logger, ChartProject? project,
        Func<IReadOnlyList<ToneDefinition>> tones, RsGearCatalog? catalog = null)
    {
        _localization = localization;
        _logger = logger;
        _tones = tones;
        _catalog = catalog ?? RsGearCatalog.Shared;
        UnavailableReason = project is null ? localization["Dialog_ToneExport_NoProject"]
            : _catalog.Count(RsGearType.Amp) == 0 ? localization["Dialog_ToneExport_NoCatalog"] : "";
        ListCommand = new RelayCommand(List, () => IsAvailable);
    }

    /// <summary>The Tone designer's section: the project's tones as they stand once <paramref name="commitPending" /> has run.</summary>
    internal static ToneExportPreviewSection ForDesigner(ChartEditDialogServices edit, ChartProject? project, Action commitPending) =>
        new(edit.Localization, edit.Logger, project, () =>
        {
            commitPending();
            return project is null ? [] : [.. project.ToneDefinitions];
        });

    public bool IsAvailable => UnavailableReason.Length == 0;
    public string UnavailableReason { get; }
    public bool HasUnavailableReason => !IsAvailable;

    public string Summary
    {
        get => _summary;
        private set
        {
            if (SetProperty(ref _summary, value)) OnPropertyChanged(nameof(HasSummary));
        }
    }

    public bool HasSummary => Summary.Length > 0;
    public bool HasRows => Rows.Count > 0;
    public ObservableCollection<ExportPreviewRow> Rows { get; } = [];
    IReadOnlyList<IExportPreviewRow> IExportPreview.Rows => Rows;
    public ICommand ListCommand { get; }

    /// <summary>The tones the latest run read, for tests and the log.</summary>
    internal IReadOnlyList<ToneExportPreviewEntry> Entries { get; private set; } = [];

    internal void List()
    {
        if (!IsAvailable) return;
        var entries = ToneExportPreview.Build(_tones(), _catalog);
        Entries = entries;
        Rows.Clear();
        foreach (var entry in entries)
        {
            foreach (var row in RowsFor(_localization, entry)) Rows.Add(row);
        }

        OnPropertyChanged(nameof(HasRows));
        var problems = entries.Sum(e => e.ProblemCount);
        Summary = entries.Count == 0 ? _localization["Dialog_ToneExport_NoTones"]
            : problems == 0 ? _localization["Dialog_ToneExport_None"]
            : _localization.Plural("Dialog_ToneExport_Count_One", "Dialog_ToneExport_Count_Many", problems);
        _logger.Info(AppLogCategory.Project, $"Tone export preview: {entries.Count} tones, {problems} problems.");
    }

    /// <summary>One tone's rows: its volume, then each piece of gear with what it maps to and its knob changes.</summary>
    internal static IEnumerable<ExportPreviewRow> RowsFor(ILocalizationService loc, ToneExportPreviewEntry entry)
    {
        var tone = entry.Name.Length > 0 ? entry.Name : entry.Key;
        if (!entry.IsReadable)
        {
            yield return new ExportPreviewRow(tone, loc["Dialog_ToneExport_Unreadable"]);
            yield break;
        }

        yield return new ExportPreviewRow(tone, entry.IsVolumeClipped
            ? loc.Format("Dialog_ToneExport_VolumeClipped", Db(entry.VolumeDb), Db(entry.GameVolumeDb))
            : loc.Format("Dialog_ToneExport_Volume", Db(entry.GameVolumeDb)));
        foreach (var gear in entry.Gear)
        {
            var where = loc.Format("Dialog_ToneExport_Location", tone, Slot(loc, gear));
            yield return new ExportPreviewRow(where, gear.IsMapped
                ? loc.Format("Dialog_ToneExport_Mapped", gear.GearKey, gear.GameGearName ?? "")
                : loc.Format("Dialog_ToneExport_Unmapped", gear.GearKey));
            foreach (var knob in gear.KnobChanges)
            {
                var name = knob.KnobName ?? knob.KnobKey;
                yield return new ExportPreviewRow(where, knob.Kind == ToneKnobChangeKind.Clipped
                    ? loc.Format("Dialog_ToneExport_KnobClipped", name, Num(knob.Value), Num(knob.GameValue ?? 0f),
                        Num(knob.Min ?? 0f), Num(knob.Max ?? 0f))
                    : loc.Format("Dialog_ToneExport_KnobDropped", name, Num(knob.Value)));
            }
        }
    }

    private static string Slot(ILocalizationService loc, ToneGearMapping gear) => gear.Role switch
    {
        RsGearRole.Amp => loc["Dialog_ToneExport_Slot_Amp"],
        RsGearRole.Cabinet => loc["Dialog_ToneExport_Slot_Cabinet"],
        RsGearRole.Rack => loc.Format("Dialog_ToneExport_Slot_Rack", gear.SlotIndex.ToString(CultureInfo.CurrentCulture)),
        RsGearRole.PostPedal => loc.Format("Dialog_ToneExport_Slot_PostPedal", gear.SlotIndex.ToString(CultureInfo.CurrentCulture)),
        _ => loc.Format("Dialog_ToneExport_Slot_PrePedal", gear.SlotIndex.ToString(CultureInfo.CurrentCulture))
    };

    private static string Db(float value) => value.ToString("0.0", CultureInfo.CurrentCulture);

    private static string Num(float value) => value.ToString("0.##", CultureInfo.CurrentCulture);
}
