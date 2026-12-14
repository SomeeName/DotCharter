using DotCharter.Services.Audio.StemSeparation.Cache;
using DotCharter.Services.Session;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Stems over MCP (#1295) never regenerate, replace or delete an archive: the app's own <see cref="ProjectMediaCommands" />
///     over a real stem cache in a temp folder refuses separation when any archive file exists for the song, even one the
///     cache marked stale or one that is garbage, and leaves that file byte for byte as it was. The menu's own separation
///     never runs here (its factory throws), and nothing touches the real stem cache.
/// </summary>
public sealed class McpStemArchiveRefusalTests : IDisposable
{
    private static readonly byte[] Garbage = [0x6E, 0x6F, 0x74, 0x20, 0x61, 0x20, 0x7A, 0x69, 0x70, 0x00, 0xFF, 0x13];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-mcp-stem-archive-" + Guid.NewGuid().ToString("N"));
    private readonly string _audio;
    private readonly StemCacheStore _store;

    public McpStemArchiveRefusalTests()
    {
        Directory.CreateDirectory(_dir);
        _audio = Path.Combine(_dir, "song.ogg");
        File.WriteAllBytes(_audio, [1, 2, 3, 4, 5, 6, 7, 8]);
        _store = new StemCacheStore(RecordingProxy.Create<IStemEncoder>().Proxy, rootOverride: Path.Combine(_dir, "cache"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task A_stale_archive_refuses_stems_and_stays_untouched()
    {
        var (archive, key) = WriteArchive();
        _store.MarkStale(key);

        await AssertRefusedAndUntouched(archive);
    }

    [Fact]
    public async Task A_corrupt_archive_refuses_stems_and_stays_untouched() => await AssertRefusedAndUntouched(WriteArchive().Path);

    [Fact]
    public void Without_an_archive_the_archive_check_refuses_nothing() =>
        // The factory throws, so reaching the running-separation check proves the archive check let it through.
        Assert.Throws<InvalidOperationException>(() => Commands().StemsRefusal());

    private async Task AssertRefusedAndUntouched(string archive)
    {
        var commands = Commands();

        var refusal = commands.StemsRefusal();
        var separated = await commands.SeparateStemsAsync();

        Assert.NotNull(refusal);
        Assert.Contains("stem archive already exists", refusal, StringComparison.Ordinal);
        Assert.Contains("Tools > Separate Stems", refusal, StringComparison.Ordinal);
        Assert.False(separated);
        Assert.Equal(Garbage, await File.ReadAllBytesAsync(archive, TestContext.Current.CancellationToken));
    }

    private (string Path, StemCacheKey Key) WriteArchive()
    {
        var key = StemCacheSource.ResolveForStore(_store, StemCacheIdentity.ForAudioFile(_audio), _audio)!.Key;
        var path = _store.ArchivePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Garbage);
        return (path, key);
    }

    private ProjectMediaCommands Commands()
    {
        var state = new ProjectState
        {
            ActiveProject = new ChartProject(),
            CurrentProjectPath = Path.Combine(_dir, "song.dcproj"),
            CurrentAudioFileName = _audio
        };
        return new ProjectMediaCommands(RecordingProxy.Create<IProjectSessionService>().Proxy, state,
            () => throw new InvalidOperationException("the menu's separation must not run"),
            new StemCacheCoordinator(_store, probeSeconds: _ => null));
    }
}
