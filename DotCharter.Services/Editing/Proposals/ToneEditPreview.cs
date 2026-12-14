using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What a tone would look like after an edit, without changing anything. Runs the same checks a
///     <c>propose_tone_edit</c> proposal runs, so a preview and the proposal it stands for never disagree.
///     The tone clip render (<c>render_tone_clip</c>) uses it to hear an edit before the charter applies it.
/// </summary>
public static class ToneEditPreview
{
    /// <summary>
    ///     The edited tone, or null with the reason when the edit would be refused (an unknown tone, a stale
    ///     revision, gear or a knob the catalogue does not have, no change at all). Pass a copy of the project:
    ///     nothing is written, but the check reads the project's tones and their uses.
    /// </summary>
    public static ToneDefinition? After(ChartProject project, ToneProposalRequest request, out ChartProposalRejection? rejection)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(request);
        var plan = ToneProposalPlanner.Plan(project, null, ChartProposalKind.ToneEdit, request, RsGearCatalog.Shared, out rejection);
        return plan?.Edited;
    }
}
