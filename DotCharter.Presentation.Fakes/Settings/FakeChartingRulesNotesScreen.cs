using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Settings;

namespace DotCharter.Presentation.Fakes.Settings;

/// <summary>A services-free bottom part of the Charting rules page: the charter's free-text rules.</summary>
public sealed partial class FakeChartingRulesNotesScreen : ObservableObject, IChartingRulesNotesScreen
{
    [ObservableProperty] private string _notes = "";

    private FakeChartingRulesNotesScreen()
    {
    }

    public static IReadOnlyList<FakeVariant<IChartingRulesNotesScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText),
        new(FakeVariantNames.Full, Full)
    ];

    /// <summary>No notes yet, as a new install has them.</summary>
    public static FakeChartingRulesNotesScreen Default() => new();

    /// <summary>No notes.</summary>
    public static FakeChartingRulesNotesScreen Empty() => new();

    /// <summary>Long notes in German and Japanese.</summary>
    public static FakeChartingRulesNotesScreen LongText() => new()
    {
        Notes = "Jede Phrase bekommt einen Abschnitt mit demselben Namen an derselben Stelle, außer COUNT und END.\n" +
            "フレーズは約4小節ごとに、セクションの頭から区切る。短いフレーズは自然な継ぎ目に置く。\n" +
            "Lagenwechsel am Anfang der neuen Griffform, nicht beim ersten Ton, der nicht mehr passt."
    };

    /// <summary>A few rules of the charter's own.</summary>
    public static FakeChartingRulesNotesScreen Full() => new()
    {
        Notes = "Phrases about every 4 measures from each section start.\nSlap/pop octaves: anchor on the slap fret."
    };

    public ICommand OpenImportOptionsCommand { get; } = new RelayCommand(() => { });

    public IReadOnlySet<string> HiddenKeys { get; } = new HashSet<string>();
}
