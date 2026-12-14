using DotCharter.Services.Audio.Coordination;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>The editor mixer's gain staging (#1764): the solo/mute matrix and the shared level snap.</summary>
public sealed class TransportGainStageTests
{
    private static TransportMix Mix(bool songSolo = false, bool inputMuted = false, bool masterMuted = false,
        bool midiSolo = false) =>
        new(0.8, masterMuted, 0.7, false, songSolo, 0.6, inputMuted, false, 0.5, false, midiSolo);

    [Fact]
    public void ASolo_SilencesEveryChannelThatIsNotSoloed()
    {
        var audio = new FakeAudioPlaybackService();
        new TransportGainStage(audio).Apply(Mix(songSolo: true), hasInstrumentVst: false);

        Assert.Equal(0.8, audio.Volume);
        Assert.Equal(0.7, audio.SongVolume);
        Assert.Equal(0, audio.InputVolume);
        Assert.Equal(0, audio.VstInstrumentVolume);
    }

    [Fact]
    public void MuteAndMasterMute_SilenceOnlyTheirOwnChannel()
    {
        var audio = new FakeAudioPlaybackService();
        new TransportGainStage(audio).Apply(Mix(inputMuted: true, masterMuted: true), hasInstrumentVst: false);

        Assert.Equal(0, audio.Volume);
        Assert.Equal(0.7, audio.SongVolume);
        Assert.Equal(0, audio.InputVolume);
        Assert.Equal(0.5, audio.VstInstrumentVolume);
        Assert.False(Mix(inputMuted: true).AnySoloed);
        Assert.True(Mix(midiSolo: true).AnySoloed);
    }

    [Fact]
    public void AnAttachedButSilentPlugin_KeepsAtMostUnityGain()
    {
        var audio = new FakeAudioPlaybackService();
        var stage = new TransportGainStage(audio);

        stage.ApplyInstrumentVolume(1.6, hasInstrumentVst: true);
        Assert.Equal(1.0, audio.VstInstrumentVolume);

        audio.IsVstInstrumentEnabled = true;
        stage.ApplyInstrumentVolume(1.6, hasInstrumentVst: true);
        Assert.Equal(1.6, audio.VstInstrumentVolume);
    }

    [Fact]
    public void Snap_ChangesRenotifiesOrDoesNothing()
    {
        Assert.Equal(LevelSnap.Changed, TransportGainStage.Snap(1.0, 1.01, 2, out var speed));
        Assert.Equal(1.01, speed);
        Assert.Equal(LevelSnap.Renotify, TransportGainStage.Snap(1.0, 1.004, 2, out var gain));
        Assert.Equal(1.0, gain);
        Assert.Equal(LevelSnap.Unchanged, TransportGainStage.Snap(0.5, 0.5, 3, out _));
    }
}
