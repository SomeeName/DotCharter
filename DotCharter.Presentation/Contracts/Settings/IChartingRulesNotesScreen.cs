using System.ComponentModel;
using System.Windows.Input;

namespace DotCharter.Presentation.Contracts.Settings;

/// <summary>
///     The bottom of Settings ▸ Charting rules: the charter's free-text rules and the link to the import options.
///     The Charting rules tab draws this part after every other group on its page, so the notes sit below the
///     Editor tab's charting conventions rather than between them and the checked rules.
/// </summary>
public interface IChartingRulesNotesScreen : INotifyPropertyChanged
{
    /// <summary>The charter's other rules, one per line.</summary>
    string Notes { get; set; }

    /// <summary>Opens the Import &amp; Export page, where the import options stay.</summary>
    ICommand OpenImportOptionsCommand { get; }

    /// <summary>Row and group keys the current search filters OUT. Empty when there is no query.</summary>
    IReadOnlySet<string> HiddenKeys { get; }
}
