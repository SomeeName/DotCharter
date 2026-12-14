using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.UI;

/// <summary>
///     Registers every <see cref="IArrangementRule" /> the Issues tab runs. DI injects them as one IEnumerable in
///     registration order, which is the order their findings come in for the same time, so keep them in one list.
/// </summary>
internal static class AppArrangementRules
{
    public static IServiceCollection AddArrangementRules(this IServiceCollection services) =>
        services
            .AddSingleton<IArrangementRule, PhraseRule>()
            .AddSingleton<IArrangementRule, NoteRule>()
            .AddSingleton<IArrangementRule, ChordRule>()
            .AddSingleton<IArrangementRule, SongEndAudioRule>()
            .AddSingleton<IArrangementRule, AnchorRule>()
            .AddSingleton<IArrangementRule, HandShapeRule>()
            .AddSingleton<IArrangementRule, LinkNextRule>()
            .AddSingleton<IArrangementRule, CapoAnchorRangeRule>()
            .AddSingleton<IArrangementRule, SlideTechniqueRule>()
            .AddSingleton<IArrangementRule, TemplateAndOverlapRule>()
            .AddSingleton<IArrangementRule, ToneSilenceAndPhraseRule>()
            .AddSingleton<IArrangementRule, IndexFingerAnchorRule>()
            .AddSingleton<IArrangementRule, GripPlayabilityRule>()
            .AddSingleton<IArrangementRule, HandShapeContentRule>()
            .AddSingleton<IArrangementRule, PhraseAnchorRule>()
            .AddSingleton<IArrangementRule, OpenNoteBendRule>()
            .AddSingleton<IArrangementRule, ChordOutsideHandShapeRule>()
            .AddSingleton<IArrangementRule, ShowlightRule>()
            .AddSingleton<IArrangementRule, DifficultyLevelRule>()
            .AddSingleton<IArrangementRule, HandShapeGapRule>()
            .AddSingleton<IArrangementRule, SectionNameVarietyRule>()
            .AddSingleton<IArrangementRule, BoundaryCrossingRule>()
            .AddSingleton<IArrangementRule, ToneConventionRule>()
            .AddSingleton<IArrangementRule, CustomTuningRule>()
            .AddSingleton<IArrangementRule, UnnamedTemplateCopyRule>()
            .AddSingleton<IArrangementRule, ChordNameLengthRule>()
            .AddSingleton<IArrangementRule, BassAgainstChordRule>()
            .AddSingleton<IArrangementRule, NoteOutsideKeyRule>()
            .AddSingleton<IArrangementRule, NearRepeatRule>()
            .AddSingleton<IArrangementRule, PhraseStructureRule>()
            .AddSingleton<IArrangementRule, FretHandPositionRule>()
            .AddSingleton<IArrangementRule, SlideHandShiftRule>()
            .AddSingleton<IArrangementRule, FingerRunRule>()
            .AddSingleton<IArrangementRule, FhpChangeRule>()
            .AddSingleton<IArrangementRule, HeldGripWithoutHandShapeRule>()
            .AddSingleton<IArrangementRule, HandShiftTimingRule>()
            .AddSingleton<IArrangementRule, OffGridRule>()
            .AddSingleton<IArrangementRule, LeadInRule>()
            .AddSingleton<IArrangementRule, TechniqueCombinationRule>()
            .AddSingleton<IArrangementRule, TempoMapRule>()
            .AddSingleton<IArrangementRule, SustainSpacingRule>()
            .AddSingleton<IArrangementRule, AudioCheckRule>()
            .AddSingleton<IArrangementRule, ChartingRulesRule>();
}
