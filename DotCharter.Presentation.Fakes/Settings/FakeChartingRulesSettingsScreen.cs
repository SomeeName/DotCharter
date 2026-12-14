using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Presentation.Contracts.Settings;

namespace DotCharter.Presentation.Fakes.Settings;

/// <summary>A services-free Charting rules tab in every state the screen can be in.</summary>
public sealed partial class FakeChartingRulesSettingsScreen : ObservableObject, IChartingRulesSettingsScreen
{
    [ObservableProperty] private bool _phraseHasSection;
    [ObservableProperty] private bool _emptySectionIsNoguitar;
    [ObservableProperty] private bool _fhpShiftOnNote;
    [ObservableProperty] private bool _noOneFretFhpShift;
    [ObservableProperty] private bool _noteOutsideKey;
    [ObservableProperty] private bool _nearRepeatBar;
    [ObservableProperty] private bool _fhpOneNoteMicroshift;
    [ObservableProperty] private bool _limitToneEffects;
    [ObservableProperty] private int _maxToneEffects = 4;

    private FakeChartingRulesSettingsScreen()
    {
    }

    public static IReadOnlyList<FakeVariant<IChartingRulesSettingsScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText),
        new(FakeVariantNames.Full, Full)
    ];

    /// <summary>Every rule off, as a new install has them.</summary>
    public static FakeChartingRulesSettingsScreen Default() => new();

    /// <summary>Every rule off and no effect limit.</summary>
    public static FakeChartingRulesSettingsScreen Empty() => new() { MaxToneEffects = 0 };

    /// <summary>Every rule on, with the largest effect limit; the long notes are on the notes fake.</summary>
    public static FakeChartingRulesSettingsScreen LongText() => new()
    {
        PhraseHasSection = true,
        EmptySectionIsNoguitar = true,
        FhpShiftOnNote = true,
        NoOneFretFhpShift = true,
        NoteOutsideKey = true,
        NearRepeatBar = true,
        FhpOneNoteMicroshift = true,
        LimitToneEffects = true,
        MaxToneEffects = 12
    };

    /// <summary>Every rule on.</summary>
    public static FakeChartingRulesSettingsScreen Full() => new()
    {
        PhraseHasSection = true,
        EmptySectionIsNoguitar = true,
        FhpShiftOnNote = true,
        NoOneFretFhpShift = true,
        NoteOutsideKey = true,
        NearRepeatBar = true,
        FhpOneNoteMicroshift = true,
        LimitToneEffects = true,
        MaxToneEffects = 3
    };

    public IReadOnlySet<string> HiddenKeys { get; } = new HashSet<string>();
}
