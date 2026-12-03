using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Tones;

/// <summary>Declares a tone key in an arrangement's A–D slots, as one undoable edit: a tone no slot names is one the game cannot switch to.</summary>
public static class ToneSlotDeclaration
{
    /// <summary>
    ///     Folds direct slot writes into ONE undoable node and re-derives <c>ToneNames</c>, keeping
    ///     <c>StartingTone</c>. Restores <paramref name="before" /> first, so the action's own
    ///     <c>Execute</c> applies the result; null when nothing moved.
    /// </summary>
    public static IChartAction? BuildSlotAssignmentAction(Arrangement arrangement, ToneSlotAssignment before)
    {
        var after = ToneSlotAssignment
            .FromSlots(arrangement.ToneBase, arrangement.ToneA, arrangement.ToneB, arrangement.ToneC, arrangement.ToneD)
            with
        { StartingTone = before.StartingTone };
        if (before.SameAs(after)) return null;
        before.ApplyTo(arrangement);
        return new AssignArrangementTonesAction(arrangement, before, after);
    }

    /// <summary>The first free A–D slot; occupied slots are left alone, and past four the tone still exists in the project.</summary>
    public static void DeclareInAFreeSlot(Arrangement arrangement, string toneName)
    {
        if (ChartToneNames.IsDeclared(arrangement, toneName)) return;
        if (string.IsNullOrWhiteSpace(arrangement.ToneA)) arrangement.ToneA = toneName;
        else if (string.IsNullOrWhiteSpace(arrangement.ToneB)) arrangement.ToneB = toneName;
        else if (string.IsNullOrWhiteSpace(arrangement.ToneC)) arrangement.ToneC = toneName;
        else if (string.IsNullOrWhiteSpace(arrangement.ToneD)) arrangement.ToneD = toneName;
    }
}
