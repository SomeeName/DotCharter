using System.Buffers.Binary;
using System.Xml.Linq;
using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Tests.Audio.Tonelab;

/// <summary>
///     The build gate end to end over real files: fake <c>Rocksmith2014.exe</c> heads in a temp folder,
///     the real header reader and probe, and the launcher over fakes. The September 2022 and the
///     Learn &amp; Play build start; an unknown build and an exe that can't be read are refused before
///     anything is started or injected, with a message that names both supported builds and points to
///     the DotCharter rig (#1092). Never touches a real game folder.
/// </summary>
public sealed class RocksmithBuildGateTests : IDisposable
{
    private const int PeOffset = 0x80;

    private readonly string _gameDir = Directory.CreateTempSubdirectory("dotcharter-buildgate-").FullName;
    private readonly MemoryTonelabFileSystem _files = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string ExePath => Path.Combine(_gameDir, TonelabGameMirror.ExeName);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_gameDir, true);
        }
        catch (IOException)
        {
        }
    }

    private static byte[] PeHead(uint checkSum)
    {
        var head = new byte[1024];
        head[0] = (byte)'M';
        head[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(0x3C), PeOffset);
        head[PeOffset] = (byte)'P';
        head[PeOffset + 1] = (byte)'E';
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(PeOffset + 4 + 20 + 64), checkSum);
        return head;
    }

    private (TonelabGameLauncher Launcher, FakeRocksmith Game, FakeMirrorStarter Mirror, FakeHelperRunner Runner) Launcher()
    {
        var game = new FakeRocksmith();
        var runner = FakeHelperRunner.Ok();
        var mirror = new FakeMirrorStarter(RocksmithStart.Running(5150), game);
        var probe = new RocksmithBuildProbe(FileExeHeaderReader.Instance, () => _gameDir, _ => ExePath);
        var launcher = new TonelabGameLauncher(new TonelabInjectHelper(@"C:\DC\tools\tonelab\tonelab-launch.exe", @"C:\DC\tools\tonelab\tonelab.dll", runner),
            [mirror, game], game, new RsAsioIniGuard(_files, () => game.Running, _gameDir), new FakeAppLogger(), probe, (_, _) => Task.CompletedTask)
        {
            QuitGrace = TimeSpan.FromMilliseconds(200)
        };
        return (launcher, game, mirror, runner);
    }

    [Theory]
    [InlineData(RocksmithBuildClassifier.September2022CheckSum)]
    [InlineData(RocksmithBuildClassifier.LearnAndPlayCheckSum)]
    public async Task ASupportedExe_Starts_AndIsInjected(uint checkSum)
    {
        await File.WriteAllBytesAsync(ExePath, PeHead(checkSum), Ct);
        var (launcher, _, mirror, runner) = Launcher();

        Assert.NotNull(await launcher.LaunchAsync(Ct));
        Assert.Equal(GameToneLaunchFailure.None, launcher.LastFailure);
        Assert.Equal(1, mirror.Starts);
        Assert.Single(runner.Calls);
    }

    [Theory]
    [InlineData(0x12345678u)]
    [InlineData(0u)]
    public async Task AnUnknownBuild_IsRefused_WithoutStartingOrInjecting(uint checkSum)
    {
        await File.WriteAllBytesAsync(ExePath, PeHead(checkSum), Ct);
        await AssertRefusedAsync(GameToneLaunchFailure.UnknownGameBuild);
    }

    [Fact]
    public async Task AMissingExe_IsRefusedAsUnknown() => await AssertRefusedAsync(GameToneLaunchFailure.UnknownGameBuild);

    [Fact]
    public async Task AnExeThatCannotBeRead_IsRefusedAsUnknown()
    {
        await File.WriteAllBytesAsync(ExePath, PeHead(RocksmithBuildClassifier.September2022CheckSum), Ct);
        using var locked = new FileStream(ExePath, FileMode.Open, FileAccess.Read, FileShare.None);
        await AssertRefusedAsync(GameToneLaunchFailure.UnknownGameBuild);
    }

    [Fact]
    public async Task ARunningUnknownGame_IsNotAttached()
    {
        await File.WriteAllBytesAsync(ExePath, PeHead(0x12345678u), Ct);
        var (launcher, game, mirror, runner) = Launcher();
        game.RunByUser();

        Assert.Null(await launcher.LaunchAsync(Ct));
        Assert.Equal(GameToneLaunchFailure.UnknownGameBuild, launcher.LastFailure);
        Assert.Empty(runner.Calls);
        Assert.Equal(0, mirror.Starts);
        Assert.Equal(0, game.Kills);
    }

    [Fact]
    public void TheRefusalMessage_SaysWhatWasFound_NamesBothSupportedBuilds_AndTheRig()
    {
        var english = Strings("Resources.resx");
        var key = GameToneLaunchFailureText.ResourceKey(GameToneLaunchFailure.UnknownGameBuild);
        Assert.NotNull(key);
        var text = english[key];
        Assert.Contains("doesn't know", text, StringComparison.Ordinal);
        Assert.Contains("September 2022", text, StringComparison.Ordinal);
        Assert.Contains("Learn & Play", text, StringComparison.Ordinal);
        Assert.Contains(english["Dialog_Tones_PreviewTargetClone"], text, StringComparison.Ordinal);

        foreach (var culture in new[] { "Resources.de-DE.resx", "Resources.ja-JP.resx" })
        {
            var local = Strings(culture);
            Assert.Contains(local["Dialog_Tones_PreviewTargetClone"], local[key], StringComparison.Ordinal);
            Assert.Contains("Learn", local[key], StringComparison.Ordinal);
        }
    }

    private async Task AssertRefusedAsync(GameToneLaunchFailure failure)
    {
        var (launcher, game, mirror, runner) = Launcher();

        Assert.Null(await launcher.LaunchAsync(Ct));
        Assert.Equal(failure, launcher.LastFailure);
        Assert.Equal(0, mirror.Starts);
        Assert.Equal(0, game.Starts);
        Assert.Empty(runner.Calls);
        Assert.False(game.Running);
        Assert.Null(launcher.Current);
    }

    private static Dictionary<string, string> Strings(string file) =>
        XDocument.Load(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", file)).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => d.Element("value")!.Value);
}
