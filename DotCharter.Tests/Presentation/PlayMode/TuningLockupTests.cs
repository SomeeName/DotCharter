using DotCharter.Localization;
using DotCharter.Presentation.Screens.PlayMode;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary><see cref="TuningLockup" />: what the Get Ready screen says the guitar has to be.</summary>
public sealed class TuningLockupTests
{
    private static readonly ILocalizationService Loc = LocalizationService.Instance;

    private static TuningLockup Lockup(bool hasPath = true, int capo = 0, bool dropTuned = false, bool shifted = false,
        int? step = 0) =>
        TuningLockup.Compose(hasPath, capo, dropTuned, shifted, "Drop D", "E Standard", "Eb Standard", step, Loc);

    [Fact]
    public void ChartTuning_IsTheTarget_AndAnOffStandardTuningIsAmber()
    {
        var lockup = Lockup(step: -1);

        Assert.Equal("Drop D", lockup.Label);
        Assert.Equal("Drop D", lockup.TunerTarget);
        Assert.True(lockup.NeedsAttention);
        Assert.Equal(Loc["PlayMode_GetReady_Tuner_Expected"], lockup.TunerCaption);
        Assert.False(Lockup(step: 0).NeedsAttention);
        Assert.True(Lockup(step: null).NeedsAttention);
    }

    [Fact]
    public void DropTuner_AimsAtStandard_AndWinsOverTheShift()
    {
        var lockup = Lockup(dropTuned: true, shifted: true, step: -2);

        Assert.Equal("E Standard", lockup.TunerTarget);
        Assert.False(lockup.NeedsAttention);
        Assert.Equal(Loc["PlayMode_GetReady_Tuner_DropTuner"], lockup.TunerCaption);
    }

    [Fact]
    public void ShiftedSong_AimsAtThePlayersOwnTuning()
    {
        var lockup = Lockup(shifted: true, step: -1);

        Assert.Equal("Eb Standard", lockup.TunerTarget);
        Assert.False(lockup.NeedsAttention);
        Assert.Equal(Loc["PlayMode_GetReady_Tuner_YourTuning"], lockup.TunerCaption);
    }

    [Fact]
    public void Capo_IsInTheLabel_AndAlwaysAmber()
    {
        var lockup = Lockup(capo: 3, shifted: true);

        Assert.Equal(Loc.Format("PlayMode_GetReady_TuningWithCapo", "Eb Standard", 3), lockup.Label);
        Assert.True(lockup.NeedsAttention);
    }

    [Fact]
    public void NoPath_IgnoresTheTunerToggles()
    {
        var lockup = Lockup(hasPath: false, dropTuned: true, shifted: true);

        Assert.Equal("Drop D", lockup.TunerTarget);
        Assert.False(lockup.NeedsAttention);
        Assert.Equal(Loc["PlayMode_GetReady_Tuner_Expected"], lockup.TunerCaption);
    }
}
