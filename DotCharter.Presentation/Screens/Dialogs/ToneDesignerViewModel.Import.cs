// The Tone designer's tones from elsewhere: a package, a tone file, a DotCharter song package or project, and the tone rig; and a tone exported to a file.
using System.Windows.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Library;
using DotCharter.Services.Package.DcSong;
using DotCharter.Services.State;
using DotCharter.Services.Plugins;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Presentation.Screens.Dialogs;

public sealed partial class ToneDesignerViewModel
{
    public bool CanImportFromPackages { get; }

    public event EventHandler? ImportedTonesListed;

    public string ImportTip => _edit.Localization[CanImportFromPackages ? "Dialog_Tones_Import_Tip" : "Dialog_Tones_ImportNoPackages_Tip"];

    /// <summary>Opens the review of the closest Rocksmith tone for the rig being played (<see cref="RigImport" />).</summary>
    public ICommand ImportFromToneRigCommand => RigImporter.Command;

    public IRigToneImportReview? RigImport => RigImporter.Review;

    /// <summary>How the review runs a conversion: off the UI thread; a test runs it inline.</summary>
    internal Func<Func<RigToRsToneResult>, Task<RigToRsToneResult>> RigImportRunner { get => RigImporter.Runner; set => RigImporter.Runner = value; }

    /// <summary>"In the game": the project's tones as the game reads them, a pending edit committed first.</summary>
    public IExportPreview ToneExport => field ??= ToneExportPreviewSection.ForDesigner(_edit, _project, CommitPendingEdit);

    private ToneDesignerRigImport RigImporter => field ??= CreateRigImporter();

    private ToneDesignerRigImport CreateRigImporter()
    {
        var importer = new ToneDesignerRigImport(_edit, _preview, _project, new ToneDesignerRigImportHost(
            () => SelectedTone, () => ProjectTones.Select(t => t.Key), () => _edit.State.ActiveArrangement ?? Arrangements.FirstOrDefault()?.Arrangement,
            CommitPendingEdit, key =>
            {
                RebuildProjectTones(key);
                RebuildArrangementRows();
            }, status => ImportStatus = status));
        importer.ReviewChanged += (_, _) => OnPropertyChanged(nameof(RigImport));
        return importer;
    }

    /// <summary>One picker for every kind of tone source; the content says which it is.</summary>
    private async Task ImportAsync()
    {
        if (_project is null) return;
        var loc = _edit.Localization;
        string[] patterns = CanImportFromPackages
            ? ["*.psarc", "*.json", "*.xml", "*.rs2dlc", .. DotCharterToneFiles.Patterns]
            : ["*.json", "*.xml", "*.rs2dlc", .. DotCharterToneFiles.Patterns];
        var path = await _storage.OpenFilePickerAsync(loc["Picker_SelectToneFile"],
            [new FilePickerFilter(loc.Format("Picker_ToneFiles", string.Join(", ", patterns.Select(p => p[1..]))), patterns), FilePickerFilters.AllFiles],
            _edit.Config.StartFolder(c => c.LastToneFileDir));
        if (string.IsNullOrEmpty(path)) return;
        _edit.Config.RememberFileFolder(path, (c, d) => c.LastToneFileDir = d);

        try
        {
            // DotCharter's own files need no add-on; a .dcsong is a zip, so it is told apart before the binary check.
            if (DotCharterToneFiles.Handles(path))
            {
                TakeFound(await DotCharterToneFiles.ReadAsync(path, _edit.Logger), path);
                return;
            }

            var isPackage = await ToneFileImport.IsBinaryAsync(path);
            if (isPackage && !CanImportFromPackages)
            {
                ImportStatus = loc["Dialog_Tones_PackagesNotRead"];
                return;
            }

            IReadOnlyList<ToneDefinition> found = isPackage
                ? await Task.Run(() => PackageTones.Read(path).Select(t => new ToneDefinition { Key = t.Key, Name = t.Name, Json = t.Json }).ToList())
                : [.. (await ToneFileImport.ReadAsync(path)).Select(t => new ToneDefinition { Key = t.Key, Name = t.Name, Json = t.Json })];
            TakeFound(found, path);
        }
        catch (DcSongReadException ex)
        {
            _edit.Logger.Warning(AppLogCategory.Project, $"Tone import could not read the song package. Path='{path}'.", ex);
            ImportStatus = loc.Format("Dialog_Tones_ImportFailed", loc[ex.ResourceKey]);
        }
        catch (Exception ex)
        {
            // The package reader is a plugin: what it throws on a broken file is its own.
            _edit.Logger.Warning(AppLogCategory.Project, $"Tone import failed. Path='{path}'.", ex);
            ImportStatus = loc.Format("Dialog_Tones_ImportFailed", LibraryReadErrorText.Describe(ex, loc));
        }
    }

    /// <summary>One tone is added at once; several wait in the imported list; none says so.</summary>
    private void TakeFound(IReadOnlyList<ToneDefinition> found, string path)
    {
        _edit.Logger.Info(AppLogCategory.Project, $"Tone designer read {found.Count} tone(s) from '{path}'.");
        if (found.Count == 0) ImportStatus = _edit.Localization["Dialog_Tones_ImportNothing"];
        else if (found.Count == 1) AddDefinitions(found);
        else ListImported(found);
    }

    /// <summary>Several tones wait in the imported list for the user to choose. A key already listed takes the new body and is named.</summary>
    internal void ListImported(IReadOnlyList<ToneDefinition> found, IReadOnlyDictionary<string, string>? details = null)
    {
        var loc = _edit.Localization;
        var updated = new List<string>();
        foreach (var tone in found)
        {
            var at = _memory.ImportedTones.FindIndex(t => ToneKeyEdits.Same(t.Key, tone.Key));
            var item = new ImportedToneItem { Key = tone.Key, Name = tone.Name, Detail = details?.GetValueOrDefault(tone.Key) ?? "" };
            if (at < 0)
            {
                _memory.ImportedTones.Add(tone);
                ImportedTones.Add(item);
                continue;
            }

            updated.Add(tone.Key);
            _memory.ImportedTones[at] = tone;
            ImportedTones[at] = item;
        }

        OnPropertyChanged(nameof(HasImportedTones));
        ImportedTonesListed?.Invoke(this, EventArgs.Empty);
        var text = loc.Plural("Dialog_Tones_ImportResultOne", "Dialog_Tones_ImportResult", found.Count);
        ImportStatus = updated.Count == 0 ? text : text + " " + loc.Format("Dialog_Tones_ListUpdated", string.Join(", ", updated));
    }

    /// <summary>Adds every tone whose key the project does not own, verbatim and as ONE undo step; the status line names the added and the skipped.</summary>
    private void AddDefinitions(IReadOnlyList<ToneDefinition> tones)
    {
        var loc = _edit.Localization;
        CommitPendingEdit();
        var taken = new HashSet<string>(ProjectTones.Select(t => t.Key.Trim()), StringComparer.OrdinalIgnoreCase);
        var added = new List<ToneDefinition>();
        var skipped = new List<string>();
        foreach (var tone in tones)
        {
            if (taken.Add(tone.Key.Trim())) added.Add(new ToneDefinition { Key = tone.Key, Name = tone.Name, Json = tone.Json });
            else skipped.Add(tone.Key);
        }

        if (added.Count > 0)
        {
            var actions = added.Select(d => (IChartAction)new UpsertToneDefinitionAction(_project!, null, d)).ToList();
            Record(actions.Count == 1 ? actions[0] : new CompositeAction(actions) { LabelKey = "History_ImportToneFile" });
            foreach (var d in added) ProjectTones.Add(new ProjectToneItem(d.Key, d.Name, d.Json));
            OnTonesChanged();
            SelectedTone = ProjectTones[^1];
        }

        var parts = new List<string>();
        if (added.Count > 0) parts.Add(loc.Format("Dialog_Tones_FileAdded", string.Join(", ", added.Select(d => d.Key))));
        if (skipped.Count > 0) parts.Add(loc.Format("Dialog_Tones_FileSkipped", string.Join(", ", skipped)));
        ImportStatus = string.Join(" ", parts);
        _edit.Logger.Info(AppLogCategory.Project, $"Tone designer added {added.Count} imported tone(s), skipped {skipped.Count} already in the project.");
    }

    private void AddImportedToProject(IImportedTone? item)
    {
        if (item is null || _project is null) return;
        if ((_memory.ImportedTones.FirstOrDefault(t => t.Key == item.Key) ?? ((ToneDesignerProjectSearch)ProjectSearch).Find(item.Key)) is { } found) AddDefinitions([found]);
    }

    private void AddAllImported()
    {
        if (_project is not null && _memory.ImportedTones.Count > 0) AddDefinitions([.. _memory.ImportedTones]);
    }

    /// <summary>The selected tone to a file, buffered edits included. The file name's extension picks JSON or XML.</summary>
    private async Task ExportToneAsync()
    {
        CommitPendingEdit();
        if (SelectedTone is not { } tone) return;
        var loc = _edit.Localization;
        var path = await _storage.SaveFilePickerAsync(loc["Picker_SaveToneFile"], tone.Key + ToneFileExport.JsonExtension,
            [new FilePickerFilter(loc["Picker_ToneJson"], ["*" + ToneFileExport.JsonExtension]), new FilePickerFilter(loc["Picker_ToneXml"], ["*" + ToneFileExport.XmlExtension])],
            _edit.Config.StartFolder(c => c.LastToneFileDir));
        if (string.IsNullOrEmpty(path)) return;
        _edit.Config.RememberFileFolder(path, (c, d) => c.LastToneFileDir = d);
        try
        {
            var written = await ToneFileExport.WriteAsync(path, tone.Json);
            ImportStatus = loc.Format("Dialog_Tones_Exported", tone.Key, Path.GetFileName(written));
            _edit.Logger.Info(AppLogCategory.Project, $"Tone designer exported tone '{tone.Key}' to '{written}'.");
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            _edit.Logger.Warning(AppLogCategory.Project, $"Tone export failed. Path='{path}'.", ex);
            ImportStatus = loc.Format("Dialog_Tones_ExportFailed", ex.Message);
        }
    }
}
