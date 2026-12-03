using SkiaSharp;

namespace DotCharter.Services.Session.CoverArt;

/// <summary>A picture the crop step works on: the file's bytes and its size in pixels.</summary>
public sealed record CoverImage(byte[] Bytes, int Width, int Height);

/// <summary>Picking, reading, cropping and storing a project's cover. Everything that touches a file or
///     an image library lives behind this seam.</summary>
public interface ICoverImages
{
    /// <summary>The OS picker for an image; null when cancelled.</summary>
    Task<string?> PickAsync(string title, string filterName);

    /// <summary>The picture in a PNG, JPEG, WebP, BMP or GIF file; null for anything else.</summary>
    CoverImage? Load(string path);

    /// <summary>The square, scaled to <see cref="CoverCrop.OutputSize" /> on each side, as PNG bytes.</summary>
    byte[] CropToPng(CoverImage source, CoverCropRect crop);

    /// <summary>The project's current cover file, or null when there is none inside the project folder.</summary>
    byte[]? ReadProjectCover(string? projectPath, string coverArtPath);

    /// <summary>Writes the PNG beside the project file under a name no older cover uses, so an undo
    ///     can still point at the previous one. Answers the relative name, or null without a project folder.</summary>
    string? SaveProjectCover(string? projectPath, byte[] png);
}

public sealed class CoverImages(IFileStorageService storage, IConfigurationService config, IAppLogger logger) : ICoverImages
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"];

    /// <summary>Only these reach the crop step; a drop of anything else is ignored.</summary>
    public static bool IsImageFile(string? path) =>
        !string.IsNullOrEmpty(path) && Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public async Task<string?> PickAsync(string title, string filterName)
    {
        var path = await storage.OpenFilePickerAsync(title,
            [new FilePickerFilter(filterName, Extensions.Select(e => "*" + e).ToList())],
            config.LoadAppConfig().LastAlbumArtDir);
        if (!string.IsNullOrEmpty(path)) config.RememberDirectory(path, (c, d) => c.LastAlbumArtDir = d);
        return path;
    }

    public CoverImage? Load(string path)
    {
        if (!IsImageFile(path) || !File.Exists(path)) return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var codec = SKCodec.Create(new SKMemoryStream(bytes));
            return codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0
                ? null
                : new CoverImage(bytes, codec.Info.Width, codec.Info.Height);
        }
        catch (Exception ex)
        {
            logger.Warning(AppLogCategory.Project, $"Could not read the cover image '{path}'.", ex);
            return null;
        }
    }

    public byte[] CropToPng(CoverImage source, CoverCropRect crop)
    {
        using var bitmap = SKBitmap.Decode(source.Bytes) ?? throw new InvalidDataException("The cover image cannot be decoded.");
        var (x, y, side) = CoverCrop.Pixels(bitmap.Width, bitmap.Height, crop);
        var info = new SKImageInfo(CoverCrop.OutputSize, CoverCrop.OutputSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var image = SKImage.FromBitmap(bitmap);
        surface.Canvas.Clear(SKColors.Black);
        surface.Canvas.DrawImage(image, SKRect.Create(x, y, side, side), SKRect.Create(0, 0, info.Width, info.Height),
            new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public byte[]? ReadProjectCover(string? projectPath, string coverArtPath)
    {
        var dir = string.IsNullOrEmpty(projectPath) ? null : Path.GetDirectoryName(projectPath);
        var full = ProjectRelativePath.TryResolve(dir, coverArtPath);
        if (full == null) return null;
        try
        {
            return File.Exists(full) ? File.ReadAllBytes(full) : null;
        }
        catch (Exception ex)
        {
            logger.Warning(AppLogCategory.Project, $"Could not read the project cover '{full}'.", ex);
            return null;
        }
    }

    public string? SaveProjectCover(string? projectPath, byte[] png)
    {
        var dir = string.IsNullOrEmpty(projectPath) ? null : Path.GetDirectoryName(projectPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
        var name = "cover.png";
        for (var n = 2; File.Exists(Path.Combine(dir, name)); n++) name = $"cover-{n}.png";
        var full = Path.Combine(dir, name);
        File.WriteAllBytes(full, png);
        logger.Info(AppLogCategory.Project, $"Wrote cover art. path='{full}', bytes={png.Length}.");
        return name;
    }
}
