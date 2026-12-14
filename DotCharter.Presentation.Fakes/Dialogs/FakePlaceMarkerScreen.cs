using System.Windows.Input;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Fakes.Dialogs;

/// <summary>A services-free <see cref="IPlaceMarkerScreen" />; Place answers true, Cancel false.</summary>
public sealed class FakePlaceMarkerScreen : FakeDialog<bool>, IPlaceMarkerScreen
{
    private static readonly string[] Sections = ["Intro", "Verse", "Pre-chorus", "Chorus", "Bridge", "Solo", "Breakdown", "Outro"];

    private FakePlaceMarkerScreen(bool isSection, string title, string subtitle, string name, IReadOnlyList<IMarkerNameChoice> choices,
        string problem)
    {
        IsSection = isSection;
        Title = title;
        Subtitle = subtitle;
        Name = name;
        Choices = choices;
        SelectedChoice = choices.FirstOrDefault(c => c.Display == name) ?? choices.FirstOrDefault();
        Problem = problem;
        PlaceCommand = Answer(true);
        CancelCommand = Answer(false);
    }

    public static IReadOnlyList<FakeVariant<IPlaceMarkerScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText),
        new(FakeVariantNames.Full, Full),
        new(FakeVariantNames.Error, Error)
    ];

    /// <summary>Place section on bar 9, the last-used Verse preselected.</summary>
    public static FakePlaceMarkerScreen Default() =>
        new(true, "Place section", "Bar 9 of Lead", "Verse", ChoicesOf(Sections), "");

    /// <summary>Place phrase: a text field with the next automatic name.</summary>
    public static FakePlaceMarkerScreen Empty() => new(false, "Place phrase", "Bar 1 of Lead", "p1", [], "");

    /// <summary>German and Japanese labels, a long arrangement name and a long phrase name.</summary>
    public static FakePlaceMarkerScreen LongText() =>
        new(false, "Phrase umbenennen フレーズ名を変更", "Takt 128 von Leadgitarre mit sehr langem Namen 小節 128",
            "Gitarrensolo nach der zweiten Bridge", [], "");

    /// <summary>Every section name in the list.</summary>
    public static FakePlaceMarkerScreen Full() =>
        new(true, "Rename section", "Bar 33 of Rhythm", "Chorus",
            ChoicesOf([.. Sections, "Hook", "Interlude", "Modulation", "Post-chorus", "Pre-verse", "Riff", "Silence", "Transition", "Vamp", "Variation", "Tapping", "Ambient"]), "");

    /// <summary>A typed text no section matches.</summary>
    public static FakePlaceMarkerScreen Error() =>
        new(true, "Place section", "Bar 9 of Lead", "Refrain", [], "No Rocksmith section matches that name.");

    public bool IsSection { get; }

    public string Title { get; }

    public string Subtitle { get; }

    public string Name { get; set; }

    public IReadOnlyList<IMarkerNameChoice> Choices { get; }

    public IMarkerNameChoice? SelectedChoice { get; set; }

    public string Problem { get; }

    public bool CanPlace => Problem.Length == 0;

    public string PlaceLabel => Title.StartsWith("Place", StringComparison.Ordinal) ? "Place" : "Rename";

    public ICommand PlaceCommand { get; }

    public ICommand CancelCommand { get; }

    private static IReadOnlyList<IMarkerNameChoice> ChoicesOf(IEnumerable<string> names) =>
        [.. names.Select(n => new Choice(n))];

    private sealed record Choice(string Display) : IMarkerNameChoice;
}
