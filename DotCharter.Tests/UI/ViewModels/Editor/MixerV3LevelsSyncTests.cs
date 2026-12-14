using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The v3 Mixer's Levels strips and the Mix popover are two homes for the same transport levels (#1517). These pin
///     that both drive the SAME view-model properties: a fader move in the v3 strip is the value the popover shows, and a
///     popover move repaints the strip. They also pin the fader's dB layout (0 dB at a fixed spot of a silent…+6 dB scale) and the master's switched-off Solo.
/// </summary>
public sealed class MixerV3LevelsSyncTests
{
    [Fact]
    public void AStripMove_IsTheValueThePopoverBinds()
    {
        var (mixer, transport, _) = Build();
        var master = Strip(mixer, "Toolbar_Master");

        master.Value = -6;

        Assert.Equal(0.5, transport.Volume, 2); // −6 dB is half the gain, snapped to the transport's 0.05 steps
        Assert.Equal(MixerV3ViewModel.Db(transport.Volume), master.DbText);
        Assert.StartsWith("−6", master.DbText, StringComparison.Ordinal);
    }

    [Fact]
    public void APopoverMove_RepaintsTheStrip()
    {
        var (mixer, transport, state) = Build();
        var input = Strip(mixer, "MixerLevels_Guitar");
        var raised = new List<string?>();
        input.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        transport.InputVolume = 0.5;
        transport.IsInputMuted = true;

        Assert.Contains(nameof(MixerV3Channel.Value), raised);
        Assert.Equal(20 * Math.Log10(0.5), input.Value, 3);
        Assert.True(input.IsMuted);
    }

    /// <summary>One fader kind: how to read the gain the engine was handed.</summary>
    public static TheoryData<string> FaderKinds => ["MixerLevels_Recording", "MixerLevels_Chart", "MixerLevels_Guitar", "Toolbar_Master", "stem"];

    /// <summary>#1631: every fader goes above and below 0 dB, and the label and the gain the engine plays both follow.</summary>
    [Theory]
    [MemberData(nameof(FaderKinds))]
    public void EveryFader_BoostsAndCuts_LabelAndAppliedGainFollow(string kind)
    {
        var (mixer, transport, _, audio, track) = BuildWithStem();
        var strip = kind == "stem" ? MixerV3Channel.Stem(track) : Strip(mixer, kind);
        double Applied() => kind switch
        {
            "MixerLevels_Recording" => audio.SongVolume,
            "MixerLevels_Chart" => transport.MidiVolume,
            "MixerLevels_Guitar" => audio.InputVolume,
            "Toolbar_Master" => audio.Volume,
            _ => audio.StemVolumes[track.Name]
        };

        strip.Position = MixerV3Channel.DbToPosition(6);
        Assert.Equal(2.0, Applied(), 2);
        Assert.Equal(MixerV3ViewModel.SignedDb(6), strip.DbText);

        strip.Position = MixerV3Channel.DbToPosition(3);
        Assert.Equal(Math.Pow(10, 3 / 20.0), Applied(), 2);
        Assert.Equal(MixerV3ViewModel.SignedDb(3), strip.DbText);

        strip.Position = MixerV3Channel.DbToPosition(-12);
        Assert.Equal(Math.Pow(10, -12 / 20.0), Applied(), 3);
        Assert.Equal(MixerV3ViewModel.SignedDb(-12), strip.DbText);

        strip.Position = MixerV3Channel.PositionMinimum;
        Assert.Equal(0, Applied(), 6);
        Assert.Equal("−∞ dB", strip.DbText);

        strip.Position = MixerV3Channel.ZeroDbPosition;
        Assert.Equal(1.0, Applied(), 6);
        Assert.Equal(MixerV3ViewModel.SignedDb(0), strip.DbText);
    }

    [Fact]
    public void TheFaderScale_KeepsZeroAtAFixedSpot_AndRoundTrips()
    {
        Assert.Equal(0, MixerV3Channel.PositionToDb(MixerV3Channel.ZeroDbPosition));
        Assert.Equal(MixerV3Channel.ZeroDbPosition, MixerV3Channel.DbToPosition(0), 9);
        Assert.Equal(MixerV3Channel.MaximumDb, MixerV3Channel.PositionToDb(MixerV3Channel.PositionMaximum), 9);
        foreach (var db in new[] { -40.0, -12, -3, 1, 4.5 })
            Assert.Equal(db, MixerV3Channel.PositionToDb(MixerV3Channel.DbToPosition(db)), 6);
    }

    [Fact]
    public void ResetLevel_PutsAnyFaderBackAtZeroDb()
    {
        var (mixer, transport, _) = Build();
        var master = Strip(mixer, "Toolbar_Master");
        master.Position = MixerV3Channel.DbToPosition(5);

        master.ResetLevel();

        Assert.Equal(1.0, transport.Volume, 6);
        Assert.Equal(MixerV3ViewModel.SignedDb(0), master.DbText);
    }

    [Fact]
    public void TheMaster_HasASwitchedOffSolo_WithItsReason()
    {
        var (mixer, _, _) = Build();
        var master = Strip(mixer, "Toolbar_Master");
        var song = Strip(mixer, "MixerLevels_Chart");

        Assert.False(master.CanSolo);
        Assert.Equal("InspectorV3_Mixer_MasterSoloTip", master.SoloTip);
        Assert.True(song.CanSolo);
        Assert.Equal("Inspector_Solo", song.SoloTip);
    }

    [Fact]
    public void TheSongStrip_OffersAttachAudio_UntilTheProjectHasAudio_ThenIsAFader()
    {
        var (mixer, transport, state) = Build();
        Assert.True(mixer.Channels[0].IsUnattached);
        Assert.False(mixer.Channels[0].HasFader);
        Assert.Equal(["MixerLevels_Recording", "MixerLevels_Chart", "MixerLevels_Guitar", "Toolbar_Master"], mixer.Channels.Select(c => c.Name));
        Assert.Same(mixer.Channels[0], mixer.Recording);
        Assert.Empty(mixer.RecordingRows);

        state.CurrentAudioFileName = "song.ogg";

        Assert.True(mixer.HasSongAudio);
        Assert.False(mixer.Channels[0].IsUnattached);
        Assert.True(mixer.Channels[0].CanSolo);
        Assert.Same(mixer.Channels[0], mixer.Recording);
        Assert.Equal("MixerLevels_Recording_Tip", mixer.Recording.Tip);
    }

    /// <summary>#1632: the Recording group's Original / Stems switch writes the stem mixer's playback source, the setting
    ///     the old Playback source box wrote, and the group then shows only the side that plays.</summary>
    [Fact]
    public void TheRecordingSwitch_DrivesThePlaybackSource_AndShowsOnlyTheSideThatPlays()
    {
        var state = new ProjectState { ActiveProject = new ChartProject(), CurrentAudioFileName = "song.ogg" };
        var audio = new FakeAudioPlaybackService();
        var loc = FakeLocalization.KeysOnly();
        var transport = new TransportViewModel(audio, state, new FakeConfigurationService(), loc);
        var stems = new StemMixerViewModel(state, audio, loc);
        var playStyle = new ChartSynthPlayStyleViewModel(state, new HistoryService(new FakeAppLogger()), loc);
        var mixer = new MixerV3ViewModel(transport, state, stems, loc, playStyle);
        stems.Tracks.Add(new StemTrackViewModel(audio, "Original", true, loc));
        stems.Tracks.Add(new StemTrackViewModel(audio, new Stem { Name = "drums" }, loc));
        stems.Tracks.Add(new StemTrackViewModel(audio, new Stem { Name = "bass" }, loc));
        stems.HasStems = true;

        Assert.True(mixer.HasStems);
        Assert.True(mixer.PlaysStems);
        var stemNames = stems.Tracks.Where(t => !t.IsMasterMix).Select(t => t.DisplayName).ToList();
        Assert.Equal(stemNames, mixer.RecordingRows.Select(r => r.Name));
        Assert.Equal($"MixerLevels_Stem_Tip({stemNames[0]})", mixer.RecordingRows[0].Tip);

        mixer.PlayOriginal();

        Assert.Equal(StemPlaybackSource.OriginalMix, stems.PlaybackSource);
        Assert.Equal(StemPlaybackSource.OriginalMix, stems.PlaybackChoice!.Source);
        Assert.True(mixer.PlaysOriginal);
        Assert.Equal([stems.Tracks[0].DisplayName], mixer.RecordingRows.Select(r => r.Name));
        Assert.False(mixer.RecordingRows[0].CanSolo);

        mixer.PlayStems();

        Assert.Equal(StemPlaybackSource.Stems, stems.PlaybackSource);
        Assert.True(mixer.PlaysStems);
        Assert.Equal(stemNames, mixer.RecordingRows.Select(r => r.Name));
    }

    [Fact]
    public void TheReadouts_PrintDecibels_AndTheSummaries()
    {
        var (mixer, transport, _) = Build();

        Assert.Equal("−∞ dB", MixerV3ViewModel.Db(0));
        Assert.StartsWith("+0", MixerV3ViewModel.Db(1), StringComparison.Ordinal);
        // The EQ trim prints like the faders: signed even at 0 dB, a real minus below it.
        Assert.StartsWith("+0", MixerV3ViewModel.SignedDb(0), StringComparison.Ordinal);
        Assert.StartsWith("−3", MixerV3ViewModel.SignedDb(-3), StringComparison.Ordinal);
        Assert.Equal("InspectorV3_Mixer_MasterSummary(" + MixerV3ViewModel.Db(transport.Volume) + ")", mixer.LevelsSummary);
        Assert.Equal("InspectorV3_Mixer_PlayStyleDefault", mixer.PlayStyleSummary);
    }

    /// <summary>The app's localization lives as long as the process. Before Dispose let go of it, every headless app's
    ///     Inspector stayed reachable from it, and with it the whole container: test hosts grew by gigabytes (#1632).</summary>
    [Fact]
    public void ADisposedMixer_IsNotKeptAliveByTheLocalization()
    {
        var loc = FakeLocalization.KeysOnly();
        var mixer = DisposedMixer(loc);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(mixer.IsAlive, "the localization still holds the disposed mixer");
        GC.KeepAlive(loc);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference DisposedMixer(FakeLocalization loc) => BuildMixer(loc, dispose: true);

    /// <summary>Most headless tests never dispose their Inspector, so the process-wide localization must not keep a
    ///     mixer nobody disposed alive either (#1632: one test host still grew to 16 GB).</summary>
    [Fact]
    public void AMixerNobodyDisposed_IsStillCollectedWhileTheLocalizationLives()
    {
        var loc = FakeLocalization.KeysOnly();
        var mixer = BuildMixer(loc, dispose: false);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(mixer.IsAlive, "the localization pins a mixer that was never disposed");
        GC.KeepAlive(loc);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference BuildMixer(FakeLocalization loc, bool dispose)
    {
        var state = new ProjectState { ActiveProject = new ChartProject() };
        var audio = new FakeAudioPlaybackService();
        var other = FakeLocalization.KeysOnly();
        var transport = new TransportViewModel(audio, state, new FakeConfigurationService(), other);
        var stems = new StemMixerViewModel(state, audio, other);
        var playStyle = new ChartSynthPlayStyleViewModel(state, new HistoryService(new FakeAppLogger()), other);
        var mixer = new MixerV3ViewModel(transport, state, stems, loc, playStyle);
        if (dispose) mixer.Dispose();
        return new WeakReference(mixer);
    }

    /// <summary>#1677: every rebuild makes new stem rows over the SAME long-lived stem tracks; the rows of an earlier
    ///     build must not stay on the tracks' event lists, or each language switch or track change leaks a set.</summary>
    [Fact]
    public void RebuildingTheRows_ManyTimes_LetsTheOldRowsBeCollected()
    {
        var state = new ProjectState { ActiveProject = new ChartProject(), CurrentAudioFileName = "song.ogg" };
        var audio = new FakeAudioPlaybackService();
        var loc = FakeLocalization.KeysOnly();
        var transport = new TransportViewModel(audio, state, new FakeConfigurationService(), loc);
        var stems = new StemMixerViewModel(state, audio, loc);
        var playStyle = new ChartSynthPlayStyleViewModel(state, new HistoryService(new FakeAppLogger()), loc);
        var mixer = new MixerV3ViewModel(transport, state, stems, loc, playStyle);
        stems.Tracks.Add(new StemTrackViewModel(audio, "Original", true, loc));
        stems.Tracks.Add(new StemTrackViewModel(audio, new Stem { Name = "drums" }, loc));
        stems.HasStems = true;
        var extra = new StemTrackViewModel(audio, new Stem { Name = "extra" }, loc);

        var old = RebuildAndCollectOldRows(mixer, stems, extra);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Equal(60, old.Count); // 20 rounds: one row, then two
        Assert.All(old, r => Assert.False(r.IsAlive, "an old stem row is still hooked to its stem track"));
        Assert.Single(mixer.RecordingRows);
        GC.KeepAlive(mixer);
        GC.KeepAlive(stems);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static List<WeakReference> RebuildAndCollectOldRows(MixerV3ViewModel mixer, StemMixerViewModel stems, StemTrackViewModel extra)
    {
        var old = new List<WeakReference>();
        for (var i = 0; i < 20; i++)
        {
            old.AddRange(mixer.RecordingRows.Select(r => new WeakReference(r)));
            stems.Tracks.Add(extra);
            old.AddRange(mixer.RecordingRows.Select(r => new WeakReference(r)));
            stems.Tracks.Remove(extra);
        }

        return old;
    }

    private static MixerV3Channel Strip(MixerV3ViewModel mixer, string name) => mixer.Channels.Single(c => c.Name == name);

    private static (MixerV3ViewModel Mixer, TransportViewModel Transport, ProjectState State, FakeAudioPlaybackService Audio, StemTrackViewModel Track) BuildWithStem()
    {
        var state = new ProjectState { ActiveProject = new ChartProject(), CurrentAudioFileName = "song.ogg" };
        var audio = new FakeAudioPlaybackService();
        var loc = FakeLocalization.KeysOnly();
        var transport = new TransportViewModel(audio, state, new FakeConfigurationService(), loc);
        var stems = new StemMixerViewModel(state, audio, loc);
        var playStyle = new ChartSynthPlayStyleViewModel(state, new HistoryService(new FakeAppLogger()), loc);
        var track = new StemTrackViewModel(audio, new Stem { Name = "drums" }, loc);
        return (new MixerV3ViewModel(transport, state, stems, loc, playStyle), transport, state, audio, track);
    }

    private static (MixerV3ViewModel Mixer, TransportViewModel Transport, ProjectState State) Build()
    {
        var state = new ProjectState { ActiveProject = new ChartProject() };
        var audio = new FakeAudioPlaybackService();
        var loc = FakeLocalization.KeysOnly();
        var transport = new TransportViewModel(audio, state, new FakeConfigurationService(), loc);
        var stems = new StemMixerViewModel(state, audio, loc);
        var playStyle = new ChartSynthPlayStyleViewModel(state, new HistoryService(new FakeAppLogger()), loc);
        return (new MixerV3ViewModel(transport, state, stems, loc, playStyle), transport, state);
    }
}
