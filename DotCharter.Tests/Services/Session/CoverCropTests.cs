using DotCharter.Services.Session.CoverArt;
using DotCharter.Tone.Infrastructure.Storage;
using SkiaSharp;

namespace DotCharter.Tests.Services.Session;

/// <summary>The crop step's math and the 512 × 512 PNG it writes.</summary>
public sealed class CoverCropTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-covercrop-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_dir);

    [Fact]
    public void ZoomOne_ShowsTheWholeShortSide_Centred()
    {
        var rect = CoverCrop.Rect(1600, 900, 1, 0, 0);

        Assert.Equal(new CoverCropRect(350, 0, 900), rect);
    }

    [Fact]
    public void Zoom_ShrinksTheSquareAroundTheCentre()
    {
        var rect = CoverCrop.Rect(1000, 600, 2, 0, 0);

        Assert.Equal(300, rect.Side);
        Assert.Equal(350, rect.X);
        Assert.Equal(150, rect.Y);
    }

    [Theory]
    [InlineData(1600, 900, 1, 5000, 5000)]
    [InlineData(1600, 900, 1, -5000, -5000)]
    [InlineData(300, 1200, 3.7, 400, -900)]
    [InlineData(48, 32, 8, 1e9, -1e9)]
    [InlineData(48, 32, 0.1, double.NaN, double.PositiveInfinity)]
    [InlineData(48, 32, 99, 0, 0)]
    public void EveryCrop_IsSquare_AndInsideThePicture(int width, int height, double zoom, double offsetX, double offsetY)
    {
        var rect = CoverCrop.Rect(width, height, zoom, offsetX, offsetY);

        Assert.True(rect.Side > 0);
        Assert.InRange(rect.X, 0, width - rect.Side);
        Assert.InRange(rect.Y, 0, height - rect.Side);
        Assert.InRange(rect.Side, Math.Min(width, height) / CoverCrop.MaxZoom, Math.Min(width, height));
        var (x, y, side) = CoverCrop.Pixels(width, height, rect);
        Assert.InRange(x + side, side, width);
        Assert.InRange(y + side, side, height);
    }

    [Fact]
    public void AnOffsetPastTheEdge_ClampsToTheEdge_WithNoSlack()
    {
        var (x, _) = CoverCrop.ClampOffset(1600, 900, 1, 10_000, 0);
        Assert.Equal(350, x);

        // One pixel back from the clamped offset moves the crop at once.
        var back = CoverCrop.Rect(1600, 900, 1, x - 1, 0);
        Assert.Equal(699, back.X);
    }

    [Fact]
    public void DraggingThePictureRight_MovesTheSquareLeft_ScaledToTheFrame()
    {
        // A 900 px square in a 300 px frame: one screen pixel is three source pixels.
        var (x, y) = CoverCrop.Pan(1600, 900, 1, 0, 0, 10, 0, 300);

        Assert.Equal(-30, x);
        Assert.Equal(0, y);
        Assert.Equal(320, CoverCrop.Rect(1600, 900, 1, x, y).X);
    }

    [Fact]
    public void ASquareSmallerThan512_IsUpscaled()
    {
        Assert.True(CoverCrop.IsUpscaled(CoverCrop.Rect(300, 200, 1, 0, 0)));
        Assert.False(CoverCrop.IsUpscaled(CoverCrop.Rect(1600, 900, 1, 0, 0)));
        Assert.True(CoverCrop.IsUpscaled(CoverCrop.Rect(1600, 900, 2, 0, 0)));
    }

    [Theory]
    [InlineData(1600, 900, 1.5)]
    [InlineData(120, 300, 1)]
    public void CropToPng_IsExactly512Square_FromTheChosenPart(int width, int height, double zoom)
    {
        var path = WriteHalves(width, height);
        var images = new CoverImages(null!, null!, new FakeAppLogger());
        var source = images.Load(path)!;
        Assert.Equal((width, height), (source.Width, source.Height));

        // The left edge of the picture: the left half is red.
        var rect = CoverCrop.Rect(width, height, zoom, -width, 0);
        using var png = SKBitmap.Decode(images.CropToPng(source, rect));

        Assert.Equal(CoverCrop.OutputSize, png.Width);
        Assert.Equal(CoverCrop.OutputSize, png.Height);
        Assert.True(png.GetPixel(10, 256).Red > 200, "the left edge of the picture is red");
    }

    [Fact]
    public void Load_RefusesAnythingButAnImage()
    {
        var text = Path.Combine(_dir, "notes.txt");
        File.WriteAllText(text, "not a picture");
        var fake = Path.Combine(_dir, "fake.png");
        File.WriteAllText(fake, "not a picture either");
        var images = new CoverImages(null!, null!, new FakeAppLogger());

        Assert.False(CoverImages.IsImageFile(text));
        Assert.True(CoverImages.IsImageFile("Cover.JPEG"));
        Assert.Null(images.Load(text));
        Assert.Null(images.Load(fake));
    }

    [Fact]
    public void SaveProjectCover_NeverOverwritesAnOlderCover()
    {
        var project = Path.Combine(_dir, "song.dcproj");
        File.WriteAllText(Path.Combine(_dir, "cover.png"), "older");
        var images = new CoverImages(null!, null!, new FakeAppLogger());

        Assert.Equal("cover-2.png", images.SaveProjectCover(project, [1, 2, 3]));
        Assert.Equal("older", File.ReadAllText(Path.Combine(_dir, "cover.png")));
        Assert.Null(images.SaveProjectCover(null, [1]));
    }

    /// <summary>A picture whose left half is red and right half blue.</summary>
    internal static string WriteHalves(int width, int height, string? dir = null)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, width / 2f, height, red);
        }

        var path = Path.Combine(dir ?? Directory.CreateTempSubdirectory("dotcharter-cover-").FullName, $"picture-{width}x{height}.png");
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }
}
