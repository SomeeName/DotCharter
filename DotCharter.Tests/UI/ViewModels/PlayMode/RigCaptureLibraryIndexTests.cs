using DotCharter.Tone.Online;
using DotCharter.Tone.Online.Tone3000;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>The rig's read of the local capture library: the lookup the
/// faceplate names a capture from, read ONCE per sync, and throw-free.</summary>
public sealed class RigCaptureLibraryIndexTests
{
    private static NamCaptureEntry Entry(string path, string title) =>
        new(new NamCaptureManifest(
                ToneId: 1, ModelId: 1, Title: title, Author: "capturist", GearType: "amp",
                Format: "nam", SizeTier: "standard", License: "CC-BY", LicenseUrl: "",
                AttributionUrl: "", FileName: Path.GetFileName(path), Sha256: "00",
                FileBytes: 5, DownloadedUtc: DateTimeOffset.UnixEpoch),
            path);

    [Fact]
    public void Lookup_FindsTheManifestByPath_IgnoringCase_AndNothingForAStrayFile()
    {
        var library = new CountingLibrary { Entries = { Entry(@"X:\nam\plexi.nam", "Plexi") } };
        var index = new RigCaptureLibraryIndex(library);

        Assert.Equal("Plexi", index.Lookup(@"x:\NAM\plexi.nam")?.Title);
        Assert.Null(index.Lookup(@"D:\elsewhere\plexi.nam"));
        Assert.Null(index.Lookup(""));
    }

    [Fact]
    public void TheLibraryIsReadOncePerSync_AndAgainAfterInvalidate()
    {
        var library = new CountingLibrary { Entries = { Entry(@"X:\nam\a.nam", "A") } };
        var index = new RigCaptureLibraryIndex(library);

        index.Lookup(@"X:\nam\a.nam");
        index.ListChoices("*.nam");
        Assert.Equal(1, library.Reads);

        library.Entries.Add(Entry(@"X:\nam\b.nam", "B")); // downloaded meanwhile
        index.Invalidate();
        Assert.Equal(["A", "B"], index.ListChoices("*.nam").Select(c => c.Title));
        Assert.Equal(2, library.Reads);
    }

    [Fact]
    public void ABrokenLibrary_IsAnEmptyIndex_NeverAThrow()
    {
        var index = new RigCaptureLibraryIndex(new CountingLibrary { Throws = true });

        Assert.Null(index.Lookup(@"X:\nam\a.nam"));
        Assert.Empty(index.ListChoices("*.nam"));
    }

    private sealed class CountingLibrary : INamCaptureLibrary
    {
        public List<NamCaptureEntry> Entries { get; } = [];
        public bool Throws { get; init; }
        public int Reads { get; private set; }

        public string RootDirectory => @"X:\nam";

        public event EventHandler? Changed { add { } remove { } }

        public IReadOnlyList<NamCaptureEntry> GetAll()
        {
            Reads++;
            if (Throws) throw new IOException("unreadable library");
            return Entries.ToList();
        }

        public bool IsModelDownloaded(long modelId) => false;

        public bool IsToneDownloaded(long toneId) => false;

        public Task<OnlineResult<NamCaptureEntry>> DownloadAsync(
            Tone3000Tone tone, Tone3000Model model,
            IProgress<double>? progress = null, CancellationToken ct = default)
            => throw new NotSupportedException("these tests never download");

        public bool Delete(long modelId) => false;

        public int MigrateFileExtensions() => 0;

        public bool ImportBundled(string sourceFilePath, BundledNamCapture meta) => false;
    }
}
