using DotCharter.Services.Audio.StemSeparation;
using DotCharter.Services.Audio.StemSeparation.Cache;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     #1246: a re-separation kept two old stems made from padded audio (1 s longer) and
///     stored them in the cache under the new audio's key, so every later run was a cache
///     hit that brought the wrong pair back. Lengths come from a fake header probe keyed on
///     the file name, so no native decoder and no real audio are needed.
/// </summary>
public sealed class StemCacheLengthMismatchTests : IDisposable
{
    private const double SongSeconds = 254.195;
    private const double PaddedSeconds = 255.195;

    private readonly string _tmp = Directory.CreateTempSubdirectory("dotcharter-stem-length-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_tmp);

    /// <summary>Any file whose name says "padded" is the old, 1 s longer stem.</summary>
    private static double? Probe(string path) =>
        Path.GetFileName(path).Contains("padded", StringComparison.OrdinalIgnoreCase) ? PaddedSeconds : SongSeconds;

    private StemCacheStore NewStore(FakeAppLogger? logger = null) =>
        new(new CopyEncoder(), logger, Path.Combine(_tmp, "cache"), probeSeconds: Probe);

    private string Write(string name, byte fill)
    {
        var path = Path.Combine(_tmp, name);
        File.WriteAllBytes(path, Enumerable.Repeat(fill, 256).ToArray());
        return path;
    }

    private (StemCacheIdentity Id, StemAudioSignature Sig, StemCacheKey Key, string Audio) Song()
    {
        var audio = Write("song.wav", 3);
        var id = StemCacheIdentity.ForAudioFile(audio);
        var sig = StemAudioSignature.ComputeFile(audio);
        return (id, sig, StemCacheKey.Derive(id, sig), audio);
    }

    [Fact]
    public async Task A_save_with_its_source_audio_skips_stems_of_another_length()
    {
        var logger = new FakeAppLogger();
        var store = NewStore(logger);
        var (id, sig, key, audio) = Song();
        StemTrack[] stems =
        [
            new() { Name = "drums", Path = Write("drums.wav", 1) },
            new() { Name = "guitar", Path = Write("guitar-padded.wav", 2) },
        ];

        await store.SaveAsync(key, id, sig, stems, "", "", TestContext.Current.CancellationToken,
            sourceAudioPath: audio);

        Assert.True(store.TryGetManifest(key, out var manifest));
        Assert.Equal(["drums"], manifest.Stems.Select(s => s.Name));
        Assert.Contains(logger.Entries, e => e.Message.Contains("guitar", StringComparison.Ordinal) &&
                                             e.Message.Contains("do not match", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_entry_whose_stems_disagree_with_the_audio_is_a_miss_and_the_next_save_replaces_it()
    {
        var logger = new FakeAppLogger();
        var store = NewStore(logger);
        var (id, sig, key, audio) = Song();
        // The archive an older build wrote: fresh drums beside a kept, padded guitar.
        StemTrack[] bad =
        [
            new() { Name = "drums", Path = Write("drums.wav", 1) },
            new() { Name = "guitar-padded", Path = Write("guitar-padded.wav", 2) },
        ];
        await store.SaveAsync(key, id, sig, bad, "", "", TestContext.Current.CancellationToken);
        var archive = store.ArchivePath(key);
        Assert.True(File.Exists(archive));

        var coordinator = new StemCacheCoordinator(store, logger, Probe);
        var play = Path.Combine(_tmp, "play");
        var miss = await coordinator.TryLoadCachedAsync(id, audio, play, TestContext.Current.CancellationToken);

        Assert.Null(miss);
        Assert.True(File.Exists(archive), "a mismatched archive is never deleted");
        Assert.False(coordinator.HasArchive(id, audio), "the archive must not block the separation that heals it");
        Assert.Contains(logger.Entries, e => e.Level == "WARN" || e.Message.Contains("treating it as a miss", StringComparison.Ordinal));

        StemTrack[] fresh =
        [
            new() { Name = "drums", Path = Write("drums2.wav", 4) },
            new() { Name = "guitar", Path = Write("guitar.wav", 5) },
        ];
        await store.SaveAsync(key, id, sig, fresh, "", "", TestContext.Current.CancellationToken, sourceAudioPath: audio);

        Assert.True(store.TryGetManifest(key, out var manifest));
        Assert.Equal(["drums", "guitar"], manifest.Stems.Select(s => s.Name).Order(StringComparer.Ordinal));
        var hit = await coordinator.TryLoadCachedAsync(id, audio, play, TestContext.Current.CancellationToken);
        Assert.NotNull(hit);
        Assert.True(coordinator.HasArchive(id, audio));
    }

    [Fact]
    public async Task An_entry_that_matches_its_audio_is_still_a_hit_and_is_never_replaced()
    {
        var store = NewStore();
        var (id, sig, key, audio) = Song();
        await store.SaveAsync(key, id, sig, [new StemTrack { Name = "drums", Path = Write("drums.wav", 1) }], "", "",
            TestContext.Current.CancellationToken);
        var before = File.ReadAllBytes(store.ArchivePath(key));

        var hit = await new StemCacheCoordinator(store, probeSeconds: Probe)
            .TryLoadCachedAsync(id, audio, Path.Combine(_tmp, "play"), TestContext.Current.CancellationToken);
        await store.SaveAsync(key, id, sig, [new StemTrack { Name = "bass", Path = Write("bass.wav", 6) }], "", "",
            TestContext.Current.CancellationToken);

        Assert.NotNull(hit);
        Assert.Equal(before, File.ReadAllBytes(store.ArchivePath(key)));
    }

    [Fact]
    public void The_header_probe_reads_a_wav_length_and_calls_anything_else_unknown()
    {
        var wav = Path.Combine(_tmp, "one-and-a-half.wav");
        const int rate = 48000;
        var data = rate * 2 * 3 / 2;
        using (var w = new BinaryWriter(File.Create(wav)))
        {
            w.Write("RIFF"u8);
            w.Write(36 + data);
            w.Write("WAVE"u8);
            w.Write("fmt "u8);
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(rate);
            w.Write(rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write("data"u8);
            w.Write(data);
            w.Write(new byte[data]);
        }

        Assert.Equal(1.5, StemLengthCheck.ProbeSeconds(wav));
        Assert.Null(StemLengthCheck.ProbeSeconds(Write("garbage.wav", 7)));
    }

    private sealed class CopyEncoder : IStemEncoder
    {
        public StemCodec PreferredCodec => StemCodec.Opus;
        public bool IsExternalEncoderAvailable => true;

        public Task<string> EncodeAsync(string wavPath, string destNoExt, StemCodec target, CancellationToken ct = default)
        {
            var dest = destNoExt + "." + target.FileExtension();
            File.Copy(wavPath, dest, overwrite: true);
            return Task.FromResult(dest);
        }

        public Task<string> DecodeToWavAsync(string encodedPath, StemCodec c, string destWavPath, CancellationToken ct = default)
        {
            File.Copy(encodedPath, destWavPath, overwrite: true);
            return Task.FromResult(destWavPath);
        }
    }
}
