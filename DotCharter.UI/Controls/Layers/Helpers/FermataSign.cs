namespace DotCharter.UI.Controls.Layers.Helpers;

/// <summary>
///     The fermata sign the beat strip draws on a held beat: an arc open at the bottom with a dot under its middle,
///     just right of the beat line and under the anchor marker, so both fit. Pure geometry: the layer draws the segments.
/// </summary>
public static class FermataSign
{
    /// <summary>How many straight pieces the arc is drawn with.</summary>
    public const int Segments = 8;

    /// <summary>The arc's radius, in pixels.</summary>
    public const float Radius = 5f;

    /// <summary>The sign's centre (the dot) for a beat line at <paramref name="beatX" /> on a strip whose top is <paramref name="top" />.</summary>
    public static (float X, float Y) Centre(float beatX, float top) => (beatX + Radius + 3f, top + 9f + Radius);

    /// <summary>Point <paramref name="index" /> (0 to <see cref="Segments" />) of the arc around <paramref name="centre" />,
    ///     from its left end over the top to its right end.</summary>
    public static (float X, float Y) ArcPoint((float X, float Y) centre, int index)
    {
        var angle = Math.PI * index / Segments;
        return (centre.X - Radius * (float)Math.Cos(angle), centre.Y - Radius * (float)Math.Sin(angle));
    }
}
