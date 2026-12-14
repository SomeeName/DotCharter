using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tests.Analysis;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The stem pitch-track cache every stem check shares: a second read of the same stem file with the same options is a
///     lookup (no decode), other options or a rewritten file are read again.
/// </summary>
public sealed class StemPitchTrackStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dc-stem-track-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public StemPitchTrackStoreTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void The_second_read_is_a_lookup_and_other_options_or_a_new_file_read_again()
    {
        var path = Path.Combine(_folder, "bass.wav");
        File.WriteAllBytes(path, [1, 2, 3]);
        var decodes = 0;
        var store = new StemPitchTrackStore(_ =>
        {
            decodes++;
            return (StemNoteCheckTests.Plucks([40, 45]), AnalysisTestSignals.SampleRate);
        });

        var first = store.Read(path, cancellationToken: Ct);
        var second = store.Read(path, cancellationToken: Ct);
        Assert.Same(first, second);
        Assert.Equal(1, decodes);

        // The plucks and the fine pitch come from the same cached read: a note check, a probe and a gap search decode once.
        var analysis = store.ReadAnalysis(path, cancellationToken: Ct);
        Assert.Same(first, analysis.Pitch);
        Assert.Same(analysis, store.ReadAnalysis(path, StemPitchTrackOptions.Default, Ct));
        Assert.NotEmpty(analysis.Plucks(0, 2000));
        Assert.Equal(1, decodes);

        // The rhythm and sound reads (#1594, #1581) come from that same cached read too: the drum hits, the sound profile
        // and a sound summary need no second decode.
        Assert.Same(analysis.Sound, store.ReadAnalysis(path, cancellationToken: Ct).Sound);
        Assert.True(analysis.Sound.FrameCount > 0);
        Assert.NotNull(analysis.SoundOf(0, 2000));
        Assert.NotEmpty(analysis.DrumHits(0, 2000));
        Assert.Equal(1, decodes);

        var other = store.Read(path, new StemPitchTrackOptions(HopMs: 20), Ct);
        Assert.NotSame(first, other);
        Assert.Equal(2, decodes);
        Assert.Same(first, store.Read(path, StemPitchTrackOptions.Default, Ct));
        Assert.Equal(2, decodes);

        File.WriteAllBytes(path, [1, 2, 3, 4]);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        Assert.NotSame(first, store.Read(path, cancellationToken: Ct));
        Assert.Equal(3, decodes);
    }
}
