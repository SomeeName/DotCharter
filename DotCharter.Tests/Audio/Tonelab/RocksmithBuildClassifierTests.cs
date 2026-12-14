using System.Buffers.Binary;
using System.Xml.Linq;
using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Tests.Audio.Tonelab;

/// <summary>
///     The build check reads the PE header's CheckSum: the September 2022 and the Learn &amp; Play
///     exe go on to tonelab; anything else is refused (#1092).
/// </summary>
public sealed class RocksmithBuildClassifierTests
{
    private const int PeOffset = 0x80;

    /// <summary>A minimal PE head: "MZ", e_lfanew, "PE\0\0", a COFF header, then the optional header's CheckSum at offset 64.</summary>
    private static byte[] PeHead(uint checkSum, int length = 512)
    {
        var head = new byte[length];
        head[0] = (byte)'M';
        head[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(0x3C), PeOffset);
        head[PeOffset] = (byte)'P';
        head[PeOffset + 1] = (byte)'E';
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(PeOffset + 4 + 20 + 64), checkSum);
        return head;
    }

    [Theory]
    [InlineData(0x00B13D7Cu, RocksmithBuild.September2022)]
    [InlineData(0x0176EC34u, RocksmithBuild.LearnAndPlay)]
    [InlineData(0x12345678u, RocksmithBuild.Unknown)]
    [InlineData(0u, RocksmithBuild.Unknown)]
    public void TheCheckSum_NamesTheBuild(uint checkSum, RocksmithBuild build)
    {
        Assert.Equal(checkSum, RocksmithBuildClassifier.ReadCheckSum(PeHead(checkSum)));
        Assert.Equal(build, RocksmithBuildClassifier.Classify(PeHead(checkSum)));
    }

    [Fact]
    public void ATruncatedOrNonPeFile_IsUnknown()
    {
        var full = PeHead(RocksmithBuildClassifier.September2022CheckSum);
        Assert.Null(RocksmithBuildClassifier.ReadCheckSum(full[..(PeOffset + 40)]));
        Assert.Null(RocksmithBuildClassifier.ReadCheckSum([]));
        Assert.Null(RocksmithBuildClassifier.ReadCheckSum("just some text, not an exe at all"u8.ToArray()));
        Assert.Equal(RocksmithBuild.Unknown, RocksmithBuildClassifier.Classify(full[..(PeOffset + 40)]));

        var noPe = (byte[])full.Clone();
        noPe[PeOffset] = (byte)'X';
        Assert.Null(RocksmithBuildClassifier.ReadCheckSum(noPe));

        var farOffset = (byte[])full.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(farOffset.AsSpan(0x3C), int.MaxValue);
        Assert.Equal(RocksmithBuild.Unknown, RocksmithBuildClassifier.Classify(farOffset));
    }

    [Fact]
    public void TheProbe_ReadsOnlyTheHeaderOfTheGameFoldersExe()
    {
        var reader = new FakeHeaderReader(PeHead(RocksmithBuildClassifier.LearnAndPlayCheckSum));
        var probe = new RocksmithBuildProbe(reader, () => @"C:\Games\Rocksmith2014", _ => @"D:\Other\Rocksmith2014.exe");

        Assert.Equal(RocksmithBuild.LearnAndPlay, probe.ForGameFolder().Build);
        var read = Assert.Single(reader.Reads);
        Assert.Equal(Path.Combine(@"C:\Games\Rocksmith2014", "Rocksmith2014.exe"), read.Path);
        Assert.Equal(RocksmithBuildClassifier.HeaderBytes, read.Count);

        Assert.Equal(RocksmithBuild.LearnAndPlay, probe.ForProcess(7).Build);
        Assert.Equal(@"D:\Other\Rocksmith2014.exe", reader.Reads[1].Path);
    }

    [Fact]
    public void TheProbe_WithoutAFolderOrAnImage_FindsNoExe_AndAnUnreadableFileIsUnknown()
    {
        var probe = new RocksmithBuildProbe(new FakeHeaderReader(null), () => null, _ => null);
        Assert.Same(RocksmithBuildCheck.NoExe, probe.ForGameFolder());
        Assert.Equal(RocksmithBuild.Unknown, probe.ForProcess(7).Build);

        var unreadable = new RocksmithBuildProbe(new FakeHeaderReader(null), () => @"C:\Games\Rocksmith2014", _ => null);
        var check = unreadable.ForGameFolder();
        Assert.Equal(RocksmithBuild.Unknown, check.Build);
        Assert.Null(check.CheckSum);
    }

    [Theory]
    [InlineData("Resources.resx")]
    [InlineData("Resources.de-DE.resx")]
    [InlineData("Resources.ja-JP.resx")]
    public void TheRefusalMessages_AreLocalized_AndNameTheSupportedBuild(string file)
    {
        var path = Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", file);
        var data = XDocument.Load(path).Root!.Elements("data").ToDictionary(d => (string)d.Attribute("name")!, d => d.Element("value")!.Value);
        Assert.False(data.ContainsKey("Dialog_Tones_InGameLearnAndPlay"), $"Learn & Play is supported now; its refusal is gone from {file}");
        Assert.True(data.TryGetValue("Dialog_Tones_InGameUnknownBuild", out var value), $"Dialog_Tones_InGameUnknownBuild is missing from {file}");
        Assert.Contains("2022", value, StringComparison.Ordinal);
        Assert.Contains("Learn", value, StringComparison.Ordinal);
        Assert.DoesNotContain("??", value, StringComparison.Ordinal);
    }

    private sealed class FakeHeaderReader(byte[]? head) : IExeHeaderReader
    {
        public List<(string Path, int Count)> Reads { get; } = [];

        public byte[]? ReadHead(string path, int count)
        {
            Reads.Add((path, count));
            return head;
        }
    }
}
