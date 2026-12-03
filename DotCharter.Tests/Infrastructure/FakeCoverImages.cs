using DotCharter.Services.Session.CoverArt;

namespace DotCharter.Tests.Infrastructure;

/// <summary>The real image work over a scripted picker: <see cref="NextPick" /> is what the OS picker answers.</summary>
internal sealed class FakeCoverImages : ICoverImages
{
    private readonly CoverImages _real = new(null!, null!, new FakeAppLogger());

    public string? NextPick { get; set; }

    public Task<string?> PickAsync(string title, string filterName) => Task.FromResult(NextPick);

    public CoverImage? Load(string path) => _real.Load(path);

    public byte[] CropToPng(CoverImage source, CoverCropRect crop) => _real.CropToPng(source, crop);

    public byte[]? ReadProjectCover(string? projectPath, string coverArtPath) => _real.ReadProjectCover(projectPath, coverArtPath);

    public string? SaveProjectCover(string? projectPath, byte[] png) => _real.SaveProjectCover(projectPath, png);
}
