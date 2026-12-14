using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>The Get Ready tuning lockup: what the guitar has to BE before the run
/// (the player's own tuning while the song is shifted to it, standard under the drop tuner).</summary>
public sealed record TuningLockup(string Label, bool NeedsAttention, string TunerTarget, string TunerCaption)
{
    public static TuningLockup Compose(bool hasPath, int capo, bool dropTuned, bool shifted, string chartTuning,
        string standardTuningName, string myTuningName, int? uniformTuningStep, ILocalizationService localization)
    {
        dropTuned &= hasPath;
        shifted &= hasPath;
        var tuning = dropTuned ? standardTuningName
            : shifted ? myTuningName
            : chartTuning;
        var label = capo > 0
            ? localization.Format("PlayMode_GetReady_TuningWithCapo", tuning, capo)
            : tuning;
        // Amber: a capo, or a non-standard tuning the song is not coming down to.
        var needsAttention = capo > 0 || (!shifted && !dropTuned && hasPath && uniformTuningStep is not 0);
        var caption = localization[dropTuned ? "PlayMode_GetReady_Tuner_DropTuner"
            : shifted ? "PlayMode_GetReady_Tuner_YourTuning"
            : "PlayMode_GetReady_Tuner_Expected"];
        return new TuningLockup(label, needsAttention, tuning, caption);
    }
}
