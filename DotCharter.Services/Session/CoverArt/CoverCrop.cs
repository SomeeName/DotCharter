namespace DotCharter.Services.Session.CoverArt;

/// <summary>A square in source pixels: the part of the picture that becomes the cover.</summary>
public readonly record struct CoverCropRect(double X, double Y, double Side);

/// <summary>
///     The crop step's math, free of any image library. The view shows a fixed square frame; the
///     zoom says how much of the picture's short side fills it (1 = all of it), and the offset moves
///     the frame's centre away from the picture's centre, in source pixels. Every answer is square
///     and lies inside the picture.
/// </summary>
public static class CoverCrop
{
    public const int OutputSize = 512;
    public const double MinZoom = 1;
    public const double MaxZoom = 8;

    public static double ClampZoom(double zoom) =>
        double.IsFinite(zoom) ? Math.Clamp(zoom, MinZoom, MaxZoom) : MinZoom;

    public static CoverCropRect Rect(int width, int height, double zoom, double offsetX, double offsetY)
    {
        if (width <= 0 || height <= 0) return new CoverCropRect(0, 0, 0);
        var side = Math.Min(width, height) / ClampZoom(zoom);
        var x = Math.Clamp(width / 2.0 + Finite(offsetX) - side / 2, 0, width - side);
        var y = Math.Clamp(height / 2.0 + Finite(offsetY) - side / 2, 0, height - side);
        return new CoverCropRect(x, y, side);
    }

    /// <summary>The offset after clamping: what <see cref="Rect" /> actually shows, so a drag past the
    ///     edge does not build up slack the user has to drag back first.</summary>
    public static (double X, double Y) ClampOffset(int width, int height, double zoom, double offsetX, double offsetY)
    {
        var rect = Rect(width, height, zoom, offsetX, offsetY);
        return (rect.X + rect.Side / 2 - width / 2.0, rect.Y + rect.Side / 2 - height / 2.0);
    }

    /// <summary>Dragging the picture by a distance on screen moves the frame the other way, scaled from
    ///     the on-screen frame to the source square.</summary>
    public static (double X, double Y) Pan(int width, int height, double zoom, double offsetX, double offsetY,
        double dragX, double dragY, double frameSize)
    {
        if (frameSize <= 0) return ClampOffset(width, height, zoom, offsetX, offsetY);
        var perPixel = Rect(width, height, zoom, offsetX, offsetY).Side / frameSize;
        return ClampOffset(width, height, zoom, offsetX - (Finite(dragX) * perPixel), offsetY - (Finite(dragY) * perPixel));
    }

    /// <summary>A square smaller than the output is upscaled, so the cover may look soft.</summary>
    public static bool IsUpscaled(CoverCropRect rect) => rect.Side is > 0 and < OutputSize;

    /// <summary>The crop in whole pixels for an encoder; still square and inside the picture.</summary>
    public static (int X, int Y, int Side) Pixels(int width, int height, CoverCropRect rect)
    {
        var side = Math.Clamp((int)Math.Round(rect.Side), 1, Math.Max(1, Math.Min(width, height)));
        var x = Math.Clamp((int)Math.Round(rect.X), 0, Math.Max(0, width - side));
        var y = Math.Clamp((int)Math.Round(rect.Y), 0, Math.Max(0, height - side));
        return (x, y, side);
    }

    private static double Finite(double value) => double.IsFinite(value) ? value : 0;
}
