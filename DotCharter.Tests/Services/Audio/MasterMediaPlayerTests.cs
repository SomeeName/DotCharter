using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The song source (#1755): who owns the song, which free requests still count, what a free tells the
///     transport and what an engine rebuild re-opens. Driven without an engine, so no file is ever decoded.
/// </summary>
public sealed class MasterMediaPlayerTests
{
    private readonly FakeAppLogger _logger = new();
    private readonly MasterMediaPlayer _media;
    private readonly StemPlayer _stems;
    private readonly object _gate;
    private bool _disposing;
    private int _stops;
    private int _playheadResets;

    public MasterMediaPlayerTests()
    {
        var host = new AudioEngineHost(_logger, null, FakeLocalization.KeysOnly());
        _gate = host.Gate;
        _media = new MasterMediaPlayer(host, _logger, () => _disposing, () => { }, () => _stems!,
            () => _playheadResets++, _ => { }, (_, _) => { }, () => _stops++);
        _stems = new StemPlayer(host.Gate, _media.OperationGate, _logger, () => host.Current, () => { },
            () => _media.Source, () => false, () => new StemPlayer.GroupSettings(0f, 0f, 1f), () => { },
            _media.ClearRebuildStems);
    }

    [Fact]
    public void Freeing_the_song_stops_the_transport_and_resets_the_playhead()
    {
        _media.SeedLoadedForTesting(new MediaLoadRequest("song.wav", 3));

        _media.Free();

        Assert.Equal(1, _stops);
        Assert.Equal(1, _playheadResets);
        Assert.Equal("", _media.CurrentPath);
        Assert.Null(_media.RequestedLoad.Identity);
    }

    [Fact]
    public void Freeing_only_the_master_without_stems_also_stops_the_transport()
    {
        _media.SeedLoadedForTesting(new MediaLoadRequest("song.wav", 3));

        _media.FreeMaster();

        Assert.Equal(1, _stops);
        Assert.Equal("", _media.CurrentPath);
    }

    [Fact]
    public void A_free_that_a_newer_load_overtook_leaves_the_song_alone()
    {
        _media.SeedLoadedForTesting(new MediaLoadRequest("song.wav", 3));
        var stale = _media.RequestMediaLoad(null);
        var newer = _media.RequestMediaLoad("next.wav");

        _media.FreeFor(stale);

        Assert.Equal(0, _stops);
        Assert.Same(newer, _media.RequestedLoad);
        Assert.Equal("song.wav", _media.CurrentPath);
    }

    [Fact]
    public void Nothing_is_owned_once_the_service_is_being_torn_down()
    {
        _media.SeedLoadedForTesting(new MediaLoadRequest("song.wav", 3));
        Assert.True(_media.OwnsMedia("song.wav", 3));

        _disposing = true;

        Assert.False(_media.OwnsMedia("song.wav", 3));
        Assert.False(_media.RunIfOwned("song.wav", 3, () => throw new InvalidOperationException("must not run")));
    }

    [Fact]
    public void A_rebuild_captures_the_loaded_song_with_its_own_request()
    {
        var loaded = new MediaLoadRequest("song.wav", 3);
        _media.SeedLoadedForTesting(loaded);

        MasterMediaPlayer.RebuildCapture capture;
        lock (_gate) capture = _media.CaptureForRebuildLocked();

        Assert.Equal("song.wav", capture.Path);
        Assert.Same(loaded, capture.Request);
    }
}
