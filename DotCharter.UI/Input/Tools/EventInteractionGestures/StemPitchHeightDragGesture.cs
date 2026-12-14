using Avalonia;
using DotCharter.UI.Editing.Tracks;

namespace DotCharter.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     The stem pitch lane's splitter: a press on the lane's bottom edge drags its height (kept between
///     <see cref="RibbonLayout.MinStemPitchHeight" /> and <see cref="RibbonLayout.MaxStemPitchHeight" />). The ribbon
///     toggle stores it, so the main timeline remembers it like the lane's on/off. A cancel puts the old height back.
/// </summary>
public sealed class StemPitchHeightDragGesture : IEventGesture
{
    private readonly GestureDragThreshold _threshold = new();
    private double _startY;
    private double _startHeight;

    public bool IsActive { get; private set; }

    public bool HasDragged => _threshold.HasDragged;

    public TrackEditorContext? Track { get; private set; }

    public void Start(TrackEditorContext track, Point press)
    {
        Track = track;
        _startY = press.Y;
        _startHeight = RibbonLayout.ClampStemPitchHeight(track.Ribbon.StemPitchHeight);
        _threshold.Arm(press);
        IsActive = true;
    }

    public void OnMoved(ToolContext context)
    {
        if (!IsActive || Track is not { } track) return;
        _threshold.Observe(context.Position);
        track.Ribbon.StemPitchHeight = HeightFor(_startHeight, _startY, context.Position.Y);
    }

    public void Commit(ToolContext context) => End();

    public void Cancel(ToolContext context)
    {
        if (IsActive && Track is { } track && HasDragged) track.Ribbon.StemPitchHeight = _startHeight;
        End();
    }

    /// <summary>The height a drag from <paramref name="startY" /> to <paramref name="y" /> gives a lane that was <paramref name="startHeight" /> tall.</summary>
    public static double HeightFor(double startHeight, double startY, double y) =>
        Math.Round(RibbonLayout.ClampStemPitchHeight(startHeight + y - startY));

    private void End()
    {
        IsActive = false;
        Track = null;
        _threshold.Reset();
    }
}
