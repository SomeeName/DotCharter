using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     The Tone designer's search over the tones of the other recent projects. The projects are read only (parsed, never opened
///     and never written); what matches is listed in its own section (apart from the imported tone definitions), each tone with its song, its
///     chain and who uses it, and is added from there. The result count says itself once, in that section. A key several projects share is listed once, from the first project.
/// </summary>
public sealed class ToneDesignerProjectSearch : ObservableObject, IToneProjectSearch
{
    private readonly ChartEditDialogServices _edit;
    private readonly Dictionary<string, ToneDefinition> _found = new(StringComparer.OrdinalIgnoreCase);
    private string _status = "";

    public ToneDesignerProjectSearch(ChartEditDialogServices edit)
    {
        _edit = edit;
        Command = new RelayCommand(Search);
    }

    public ObservableCollection<IImportedTone> Results { get; } = [];

    public bool HasResults => Results.Count > 0;

    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(HasStatus));
        }
    }

    public bool HasStatus => _status.Length > 0;

    /// <summary>The definition behind a listed result, for adding it to the project; null when the key is not in the results.</summary>
    internal ToneDefinition? Find(string key) => _found.GetValueOrDefault(key);

    public string Text { get; set; } = "";

    public ICommand Command { get; }

    private void Search()
    {
        if (_edit.State.ActiveProject is null) return;
        var loc = _edit.Localization;
        var known = _edit.Config.LoadAppConfig().RecentProjects.Select(r => new KnownProject(r.Path, r.DisplayName)).ToList();
        var text = Text.Trim();
        var open = _edit.State.CurrentProjectPath;
        var byName = OtherProjectToneSearch.Search(known, text, null, open, _edit.Logger);
        var bySound = OtherProjectToneSearch.Search(known, null, text, open, _edit.Logger);
        var hits = byName.Hits.Concat(bySound.Hits)
            .DistinctBy(h => h.Tone.Key.ToUpperInvariant())
            .OrderBy(h => known.FindIndex(k => k.Path == h.ProjectPath))
            .ToList();

        _found.Clear();
        Results.Clear();
        foreach (var hit in hits)
        {
            _found[hit.Tone.Key] = hit.Tone;
            Results.Add(new ImportedToneItem { Key = hit.Tone.Key, Name = hit.Tone.Name, Detail = Detail(hit, loc) });
        }

        OnPropertyChanged(nameof(HasResults));
        var status = hits.Count == 0 ? loc["Dialog_Tones_SearchNone"] : loc.Plural("Dialog_Tones_SearchFoundOne", "Dialog_Tones_SearchFound", hits.Count);
        var skipped = byName.Notes.Select(n => $"{n.ProjectPath} ({n.Reason})").ToList();
        if (skipped.Count > 0) status += " " + loc.Format("Dialog_Tones_SearchSkipped", string.Join(", ", skipped));
        Status = status;
        _edit.Logger.Info(AppLogCategory.Project, $"Tone designer searched {known.Count} project(s): {hits.Count} tone(s) found, {skipped.Count} skipped.");
    }

    private static string Detail(ToneSearchHit hit, ILocalizationService loc)
    {
        var parts = new List<string> { hit.Song };
        if (hit.Chain.Length > 0) parts.Add(hit.Chain);
        if (hit.UsedBy.Count > 0) parts.Add(loc.Format("Dialog_Tones_SearchUsedBy", string.Join(", ", hit.UsedBy)));
        return string.Join(" · ", parts);
    }
}
