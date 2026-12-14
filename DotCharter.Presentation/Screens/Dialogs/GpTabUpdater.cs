using DotCharter.Core.Domain.Project;
using DotCharter.Localization;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.State;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     "Update tab" on an arrangement: pick a newer Guitar Pro file, store it as the next version of the arrangement's
///     tab and replace the arrangement's notes from the same track. After any re-import, offers the same update to the other
///     arrangements that still read an older version of that file.
/// </summary>
public sealed class GpTabUpdater(
    IDialogs dialogs,
    GpFilePicker picker,
    ProjectState state,
    GpImportApplier applier,
    IAppLogger logger,
    ILocalizationService localization,
    GpImporterFactory importers)
{
    /// <summary>Picks the newer file and re-imports <paramref name="arrangement" /> from it; true when its notes were replaced.</summary>
    public async Task<bool> UpdateAsync(Arrangement arrangement)
    {
        if (state.ActiveProject is not { } project || !project.Arrangements.Contains(arrangement)) return false;
        var link = ProjectTabStore.LinkOf(project, arrangement);
        var file = await picker.PickAsync();
        if (file == null) return false;
        return await ReplaceAsync(arrangement, file, link?.TrackId, link?.TabId);
    }

    /// <summary>Asks, per arrangement the last re-import left on an older version, whether to update it too.</summary>
    public async Task OfferOthersAsync()
    {
        if (applier.TakeTabOffer() is not { } offer || state.ActiveProject is not { } project) return;
        foreach (var link in offer.Others)
        {
            var target = project.Arrangements.FirstOrDefault(a => a.Id == link.ArrangementId);
            var newest = ProjectTabStore.ResolveNewest(project, state.CurrentProjectPath, offer.FromArrangement);
            if (target == null || newest == null) continue;
            var yes = await dialogs.MessageAsync(localization["Dialog_TabUpdate_AlsoTitle"],
                localization.Format("Dialog_TabUpdate_AlsoMessage", target.Name, offer.FileName), isConfirmation: true);
            if (yes) await ReplaceAsync(target, newest.Path, link.TrackId, offer.TabId);
        }
    }

    private async Task<bool> ReplaceAsync(Arrangement target, string file, int? trackId, string? tabId)
    {
        try
        {
            var settings = importers.Settings();
            var parsed = await Task.Run(() =>
            {
                var importer = importers.Create();
                var tracks = importer.GetAvailableTracks(file);
                // The linked track when the file still has it, else the track named like the arrangement, else the only one.
                var track = (trackId is { } id ? tracks.FirstOrDefault(t => t.Id == id) : null) ??
                            tracks.FirstOrDefault(t => string.Equals(t.Name, target.Name, StringComparison.OrdinalIgnoreCase)) ??
                            (tracks.Count == 1 ? tracks[0] : null);
                return track == null ? default : (Track: track, Result: importer.ImportTracksWithMetadata(file, [track.Id], settings));
            });
            if (parsed.Track == null)
            {
                state.SetMessage(localization.Format("Status_TabUpdate_NoTrack", Path.GetFileName(file), target.Name), StatusSeverity.Warning);
                return false;
            }

            applier.Apply(GpImportMode.ReplaceNotes, file, [new GpTrackTarget(parsed.Track.Id, parsed.Track.Name, target)], parsed.Result, null,
                false, keepTabCopy: true, allowLargeTabCopy: false, intoTabId: tabId);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.Error(AppLogCategory.Import, $"Tab update failed. File='{file}', arrangement='{target.Name}'.", ex);
            state.SetMessage(localization.Format("Status_GpImportFailed", ex.Message), StatusSeverity.Error);
            return false;
        }
    }
}
