using DotCharter.Localization;
using DotCharter.Tests.Core;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>
///     <see cref="RunBackingMix" />: which stems stand in for the player's part,
///     the run-scoped mutes on them and arming the duck follower. No Avalonia:
///     the tracks are plain stem view models over a fake engine.
/// </summary>
public sealed class RunBackingMixTests
{
    private static List<StemTrackViewModel> Tracks(params string[] names)
    {
        var audio = new FakeAudioPlaybackService();
        var tracks = new List<StemTrackViewModel> { new(audio, "Original", false, LocalizationService.Instance) };
        tracks.AddRange(names.Select(n => new StemTrackViewModel(audio, new Stem { Name = n, Volume = 1 },
            LocalizationService.Instance)));
        return tracks;
    }

    private static RunBackingMix Mix(List<StemTrackViewModel> tracks) =>
        new(tracks, new StemDuckFollower(new FakeAudioPlaybackService(), driveWithTimer: false), new FakeAppLogger());

    private static string[] Muted(IEnumerable<StemTrackViewModel> tracks) =>
        tracks.Where(t => t.IsMuted).Select(t => t.Name).ToArray();

    [Fact]
    public void SixStemSplit_MutesOnlyTheGuitar_AndRestoreGivesItBack()
    {
        var tracks = Tracks("guitar", "other", "bass", "drums");
        var mix = Mix(tracks);

        mix.ApplyMutes(muteMyInstrument: true, GuitarPathBassShapes.GuitarRhythm());

        Assert.Equal(["guitar"], Muted(tracks));
        Assert.Equal(["guitar"], mix.MutedForRun.Select(t => t.Name));

        mix.RestoreMutes();

        Assert.Empty(Muted(tracks));
        Assert.Empty(mix.MutedForRun);
    }

    [Fact]
    public void FourStemSplit_MutesOther_ForAGuitarPart()
    {
        var tracks = Tracks("other", "bass", "drums", "vocals");

        Mix(tracks).ApplyMutes(true, GuitarPathBassShapes.GuitarRhythm());

        Assert.Equal(["other"], Muted(tracks));
    }

    [Fact]
    public void BassPart_MutesTheBassStem()
    {
        var tracks = Tracks("guitar", "bass", "drums");

        Mix(tracks).ApplyMutes(true, GuitarPathBassShapes.BassPath());

        Assert.Equal(["bass"], Muted(tracks));
    }

    [Fact]
    public void GuitarRoles_FollowBothGuitarStems_AndNeverTheMasterMix()
    {
        var tracks = Tracks("guitar lead", "guitar rhythm", "bass");

        var stems = Mix(tracks).ResolveInstrumentStems(GuitarPathBassShapes.GuitarRhythm());

        Assert.Equal(["guitar lead", "guitar rhythm"], stems.Select(t => t.Name));
    }

    [Fact]
    public void OffPreference_MutesNothing_AndAStemTheUserMutedStaysTheirs()
    {
        var tracks = Tracks("guitar", "bass");
        var mix = Mix(tracks);

        mix.ApplyMutes(muteMyInstrument: false, GuitarPathBassShapes.GuitarRhythm());
        Assert.Empty(Muted(tracks));

        tracks.Single(t => t.Name == "guitar").IsMuted = true;
        mix.ApplyMutes(muteMyInstrument: true, GuitarPathBassShapes.GuitarRhythm());
        Assert.Empty(mix.MutedForRun);
        mix.RestoreMutes();
        Assert.Equal(["guitar"], Muted(tracks));
    }

    [Fact]
    public void Duck_ArmsOnlyWithTheFeatureOn_AnAudibleStem_AndALiveRun()
    {
        var mix = Mix(Tracks("guitar", "bass"));
        var part = GuitarPathBassShapes.GuitarRhythm();

        mix.StartDuck(dynamicMix: false, muteMyInstrument: false, part, () => 0);
        Assert.False(mix.IsDucking);
        mix.StartDuck(dynamicMix: true, muteMyInstrument: true, part, () => 0);
        Assert.False(mix.IsDucking);
        mix.StartDuck(dynamicMix: true, muteMyInstrument: false, part, streak: null);
        Assert.False(mix.IsDucking);

        mix.StartDuck(dynamicMix: true, muteMyInstrument: false, part, () => 0);
        Assert.True(mix.IsDucking);

        mix.StopDuck();
        Assert.False(mix.IsDucking);
    }

    [Fact]
    public void NoMixer_ResolvesNothing() =>
        Assert.Empty(new RunBackingMix(null, new StemDuckFollower(null, driveWithTimer: false), new FakeAppLogger())
            .ResolveInstrumentStems(GuitarPathBassShapes.GuitarRhythm()));
}
