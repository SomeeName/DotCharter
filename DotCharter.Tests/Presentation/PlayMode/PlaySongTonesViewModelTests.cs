using DotCharter.Presentation.Screens.PlayMode;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary>The Get Ready tones card on its own: the conversion summary,
/// the per-song preference and the edit chips, without a play-mode view model.</summary>
public sealed class PlaySongTonesViewModelTests
{
    private readonly FakeConfigurationService _config = new();
    private string? _identity = "song-a";

    private PlaySongTonesViewModel Create(Func<SongToneChip, bool>? editTone = null) =>
        new(_config, new FakeDspTonePresetService(), FakeLocalization.KeysOnly(), new FakeAppLogger(),
            null, () => new PlaySongToneContext(null, _identity, null, false), editTone);

    private static RsToneConversionSummary Summary(bool approximated, bool canSave = false) =>
        new(true, true, 2, approximated ? 1 : 0, 0, approximated ? ["Wah folded into EQ"] : [])
        {
            ToneNames = ["Clean", "Lead"],
            EditedToneNames = ["lead"],
            CanSaveToneEdits = canSave
        };

    [Fact]
    public void ApplyToneSummary_FillsTheCard()
    {
        var tones = Create();

        tones.ApplyToneSummary(Summary(approximated: true));

        Assert.True(tones.HasInGameTones);
        Assert.Equal(["Clean", "Lead"], tones.ToneChips.Select(c => c.Name));
        Assert.Equal([false, true], tones.ToneChips.Select(c => c.IsEdited));
        Assert.True(tones.HasToneApproximations);
        Assert.Equal(["Wah folded into EQ"], tones.ToneApproximationNotes);
        Assert.NotEmpty(tones.InGameToneSummary);
        // No editor was given, so the chips are not edit buttons.
        Assert.False(tones.CanEditSongTones);
        Assert.Equal("", tones.SongToneEditNote);
    }

    [Fact]
    public void Review_ExpandsAndASummaryWithoutApproximationsCollapses()
    {
        var tones = Create();
        tones.ApplyToneSummary(Summary(approximated: true));

        tones.ReviewToneApproximationsCommand.Execute(null);
        Assert.True(tones.AreToneApproximationsExpanded);

        tones.ApplyToneSummary(Summary(approximated: false));
        Assert.False(tones.AreToneApproximationsExpanded);
        Assert.Empty(tones.ToneApproximationNotes);
    }

    [Fact]
    public void EditChip_GoesToTheEditorOnlyWhenTheTonesCanBeSaved()
    {
        var opened = new List<string>();
        var tones = Create(chip =>
        {
            opened.Add(chip.Name);
            return true;
        });

        tones.ApplyToneSummary(Summary(approximated: false));
        Assert.False(tones.EditSongToneCommand.CanExecute(tones.ToneChips[0]));

        // Without a native rig there is nothing to open a tone on, even if the tones could be saved.
        tones.ApplyToneSummary(Summary(approximated: false, canSave: true) with { DspAvailable = false });
        Assert.False(tones.CanEditSongTones);
        Assert.Equal("", tones.SongToneEditNote);

        tones.ApplyToneSummary(Summary(approximated: false, canSave: true));
        Assert.True(tones.CanEditSongTones);
        Assert.NotEmpty(tones.SongToneEditNote);
        tones.EditSongToneCommand.Execute(tones.ToneChips[1]);
        Assert.Equal(["Lead"], opened);
    }

    [Fact]
    public void Preference_IsSavedPerSongAndLoadedBack()
    {
        var tones = Create();
        tones.LoadSongPreference();
        Assert.Equal(0, tones.SongTonePreferenceIndex);

        tones.SongTonePreferenceIndex = 1;
        Assert.Equal(SongTonePreference.InGameMode, _config.AppConfig.SongTonePreferences["song-a"].Mode);

        // Another song starts on the global setting; the first keeps its choice.
        _identity = "song-b";
        tones.LoadSongPreference();
        Assert.Equal(0, tones.SongTonePreferenceIndex);
        _identity = "song-a";
        tones.LoadSongPreference();
        Assert.Equal(1, tones.SongTonePreferenceIndex);

        // Back to the global setting removes the entry instead of saving a no-op.
        tones.SongTonePreferenceIndex = 0;
        Assert.False(_config.AppConfig.SongTonePreferences.ContainsKey("song-a"));
    }

    [Fact]
    public void Preference_WithoutASongIsNeverSaved()
    {
        _identity = null;
        var tones = Create();

        tones.SongTonePreferenceIndex = 2;

        Assert.Empty(_config.AppConfig.SongTonePreferences);
        Assert.True(tones.IsMyToneSelected);
    }

    [Fact]
    public async Task Refresh_WithoutACoordinator_ShowsNoTonesAndNoBadge()
    {
        var tones = Create();
        tones.ApplyToneSummary(Summary(approximated: true));

        await tones.RefreshAsync();

        Assert.False(tones.HasInGameTones);
        Assert.False(tones.InGameTonesLoading);
        Assert.Empty(tones.ToneChips);
    }
}
