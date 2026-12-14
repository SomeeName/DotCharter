using System.ComponentModel;

namespace DotCharter.Presentation.Contracts.Settings;

/// <summary>
///     Settings ▸ Charting rules: the charter's own rules, the same for every project and never saved in one. Each
///     checked rule is a switch, off by default; while it is on, the Issues tab reports where the chart breaks it.
///     The notes are plain text for the rules no check covers; an AI app reads them with the rest over MCP. They are
///     drawn at the bottom of the page (<see cref="IChartingRulesNotesScreen" />).
/// </summary>
public interface IChartingRulesSettingsScreen : INotifyPropertyChanged
{
    bool PhraseHasSection { get; set; }

    bool EmptySectionIsNoguitar { get; set; }

    bool FhpShiftOnNote { get; set; }

    bool NoOneFretFhpShift { get; set; }

    bool NoteOutsideKey { get; set; }

    bool NearRepeatBar { get; set; }

    bool FhpOneNoteMicroshift { get; set; }

    bool LimitToneEffects { get; set; }

    /// <summary>The most pedals and racks one tone may hold, 0 to 12.</summary>
    int MaxToneEffects { get; set; }

    /// <summary>Row and group keys the current search filters OUT. Empty when there is no query.</summary>
    IReadOnlySet<string> HiddenKeys { get; }
}
