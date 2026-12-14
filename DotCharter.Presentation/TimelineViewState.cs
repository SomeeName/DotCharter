namespace DotCharter.Presentation;

/// <summary>What the 2D timeline view knows about itself and Services must not: the pointer time and the viewport width.</summary>
public sealed class TimelineViewState
{
    public double LastPointerTimeMs { get; set; }

    public double TimelineViewportWidthPx { get; set; }
}
