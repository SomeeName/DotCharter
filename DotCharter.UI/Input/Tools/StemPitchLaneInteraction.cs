using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.UI.Input.Tools;

/// <summary>
///     The pointer on the stem pitch lane, asked by <see cref="EventInteractionTool" /> for a press inside it:
///     its bottom edge drags its height; its chip picks the next stem on disk; a mark selects its chart note (a pluck
///     with no note seeks to its spot); anywhere else seeks the song (and so the stem) there. Hovering shows the pitch
///     under the pointer and the stem's measured pitch.
/// </summary>
public sealed class StemPitchLaneInteraction(IAppLogger logger)
{
    /// <summary>The height drag, active between a press on the splitter and the release.</summary>
    public StemPitchHeightDragGesture Gesture { get; } = new();

    /// <summary>Handles a press in the lane. Always true: nothing under the lane falls through.</summary>
    public bool Press(ToolContext context)
    {
        var vm = context.ViewModel;
        var lane = vm.ChartEditor.StemPitchLane;
        if (!context.Properties.IsLeftButtonPressed) return true;
        var ribbon = context.Viewport.TopRibbon;
        if (ribbon.IsOnStemPitchSplitter(context.Position.Y))
        {
            Gesture.Start(context.Track, context.Position);
            return true;
        }

        if (lane.Chip.Contains(context.Position))
        {
            if (lane.PickNext()) logger.Info(AppLogCategory.Input, $"Stem pitch lane now reads the {lane.StemName} stem.");
            return true;
        }

        var mark = lane.MarkAt(context.Position);
        if (mark >= 0)
        {
            if (lane.SelectMark(mark, vm.ChartEditor.Selection))
            {
                logger.Info(AppLogCategory.Input, $"Stem pitch lane: selected the note of a {lane.Marks[mark].Kind} mark at {lane.Marks[mark].Ms:0} ms.");
                return true;
            }

            vm.ChartEditor.ExecuteSeek(lane.Marks[mark].Ms);
            return true;
        }

        vm.ChartEditor.ExecuteSeek(Math.Max(0, context.ExactTimeMs));
        return true;
    }

    /// <summary>The pointer moved: the lane's readout and hovered mark, or none when the pointer is off the lane.</summary>
    public static void Hover(ToolContext context, bool inLane)
    {
        var lane = context.ViewModel.ChartEditor.StemPitchLane;
        if (inLane) lane.Hover(context.Position);
        else lane.ClearHover();
    }
}
