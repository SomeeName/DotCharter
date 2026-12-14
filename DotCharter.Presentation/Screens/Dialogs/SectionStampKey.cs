using DotCharter.Core.Domain.Primitives;
using DotCharter.Core.Catalogs;
using DotCharter.Localization;
using DotCharter.Services.Editing.Events;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>The repeat-last Stamp section key (Shift+M); it says on the status line why when it cannot stamp.</summary>
public static class SectionStampKey
{
    /// <summary>Stamps the last section at <paramref name="at" />; true when the chart changed.</summary>
    public static bool Stamp(IEventEditingService events, FractionalPosition at, ProjectState state, ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(localization);
        if (string.IsNullOrWhiteSpace(events.LastSection))
        {
            state.SetMessage(localization["Status_StampSection_NothingYet"]);
            return false;
        }

        if (events.StampLastMarker(at)) return true;
        state.SetMessage(localization.Format("Status_StampSection_AlreadyThere", RsSectionCatalog.DisplayName(events.LastSection)));
        return false;
    }
}
