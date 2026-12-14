using DotCharter.Core.Domain.Project;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.State;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     The Tone designer's ticks and stars: each is one undo step through the designer's own history recorder, after any
///     tone edit still being typed is committed. An untick the chart still needs is refused and the card says why.
/// </summary>
internal sealed class ToneMarkEdits(ChartEditDialogServices edit, Action commitPending, Action<IChartAction> record,
    Func<IReadOnlyList<ProjectToneItem>> tones) : IToneMarkEditor
{
    public void SetTicked(ToneDesignerArrangementItem row, string key, bool ticked)
    {
        commitPending();
        var arrangement = row.Arrangement;
        var action = ticked ? ArrangementToneTicks.TickAction(arrangement, key) : ArrangementToneTicks.UntickAction(arrangement, key);
        row.RefusalNote = action is null && !ticked ? RefusalText(arrangement, key) : "";
        if (action is not null) record(action);
        edit.Logger.Info(AppLogCategory.Project, $"Tone designer {(ticked ? "ticked" : "unticked")} '{key}' for '{arrangement.Name}'{(action is null ? " (no change)" : "")}.");
        row.Refresh(tones(), edit.Localization);
    }

    /// <summary>Stars a tone as the arrangement's default, ticking it when it was not.</summary>
    public void SetDefault(ToneDesignerArrangementItem row, string key)
    {
        commitPending();
        row.RefusalNote = "";
        if (ArrangementToneTicks.DefaultAction(row.Arrangement, key) is { } action) record(action);
        edit.Logger.Info(AppLogCategory.Project, $"Tone designer made '{key}' the default tone of '{row.Arrangement.Name}'.");
        row.Refresh(tones(), edit.Localization);
    }

    private string RefusalText(Arrangement arrangement, string key) => ArrangementToneTicks.UntickRefusal(arrangement, key) switch
    {
        ToneUntickRefusal.UsedByToneChanges => edit.Localization.Format("Dialog_Tones_UntickUsed", key,
            arrangement.ToneChanges.Count(c => ToneKeyEdits.Same(c.ToneName, key))),
        ToneUntickRefusal.IsDefault => edit.Localization.Format("Dialog_Tones_UntickDefault", key),
        _ => ""
    };
}
