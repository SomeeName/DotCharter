using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The stem player on its own, with no engine and no device: the mix flags that decide whether the original
///     song is heard, the clear generation a rebuild checks, and the snapshot merge a partial recovery relies on
///     (#1755).
/// </summary>
public sealed class StemPlayerTests
{
    private readonly object _gate = new();
    private int _gainApplied;
    private int _cleared;

    private StemPlayer NewPlayer() =>
        new(_gate, new object(), null, () => null, () => { }, () => null, () => false, () => default,
            () =>
            {
                Assert.True(Monitor.IsEntered(_gate), "ApplyGain must run under the playback gate.");
                _gainApplied++;
            },
            () => _cleared++);

    [Fact]
    public void A_solo_or_the_user_toggle_silences_the_original_mix()
    {
        var player = NewPlayer();
        player.AddUnopenedForTesting("drums", "drums.wav", 0);
        player.AddUnopenedForTesting("bass", "bass.wav", 0);
        lock (_gate) Assert.False(player.SilencesMasterLocked);

        player.SetSolo("drums", true);
        lock (_gate) Assert.True(player.SilencesMasterLocked);

        player.SetSolo("drums", false);
        player.SetMasterMixMuted(true);
        lock (_gate) Assert.True(player.SilencesMasterLocked);
        Assert.Equal(3, _gainApplied);
    }

    [Fact]
    public void Clearing_unmutes_the_original_mix_and_moves_the_clear_generation()
    {
        var player = NewPlayer();
        player.AddUnopenedForTesting("drums", "drums.wav", 0);
        player.SetMasterMixMuted(true);
        long before;
        lock (_gate) before = player.ClearGenerationLocked;

        player.Clear();

        lock (_gate)
        {
            Assert.False(player.HasStemsLocked);
            Assert.False(player.SilencesMasterLocked);
            Assert.True(player.IsClearNewerLocked(before), "A rebuild snapshot taken before the clear must not restore.");
            Assert.False(player.IsClearNewerLocked(player.ClearGenerationLocked));
            Assert.False(player.IsClearNewerLocked(null));
        }
        Assert.Equal(1, _cleared);
        Assert.Null(player.SnapshotLocked());
    }

    [Fact]
    public void The_snapshot_carries_the_user_mix_and_the_master_toggle()
    {
        var player = NewPlayer();
        player.AddUnopenedForTesting("drums", "drums.wav", 125);
        player.SetVolume("drums", 9.0, songVolume: 1.0);
        player.SetMute("drums", true, songVolume: 1.0);
        player.SetMasterMixMuted(true);

        StemPlayer.MixerSnapshot? snapshot;
        lock (_gate) snapshot = player.SnapshotLocked();

        var drums = Assert.Single(snapshot!.Stems);
        Assert.Equal(("drums", "drums.wav", 4.0, true, false, 125.0), drums);
        Assert.True(snapshot.MasterMixMuted);
        Assert.Empty(player.SnapshotSources());
    }

    [Fact]
    public void Merging_keeps_retained_stems_and_takes_the_current_edits()
    {
        var retained = new StemPlayer.MixerSnapshot(
            [("drums", "d.wav", 0.5, false, false, 0), ("vocals", "v.wav", 0.7, true, false, 0)], MasterMixMuted: true);
        var current = new StemPlayer.MixerSnapshot([("DRUMS", "d.wav", 0.9, true, true, 0)], MasterMixMuted: false);

        var merged = StemPlayer.MergeSnapshots(retained, current);

        Assert.False(merged.MasterMixMuted);
        Assert.Equal(2, merged.Stems.Count);
        Assert.Equal(0.9, merged.Stems.Single(s => s.Name.Equals("drums", StringComparison.OrdinalIgnoreCase)).Volume);
        Assert.Equal(0.7, merged.Stems.Single(s => s.Name == "vocals").Volume);
    }
}
