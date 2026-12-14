using System.Collections.ObjectModel;
using DotCharter.Services.Editing.Events;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     The Place phrase key (EOF's Shift+P): what the phrase is called (the next pN) and the one-phrase-per-spot rule.
///     Where it goes (the playhead on the grid snap) is pinned by <c>PlaceMarkerViewModelTests</c>.
/// </summary>
public sealed class PhraseMarkerEditsTests
{
    [Fact]
    public void The_name_is_one_past_the_highest_automatic_name()
    {
        Assert.Equal("p1", PhraseMarkerEdits.NextAutoName([]));
        Assert.Equal("p8", PhraseMarkerEdits.NextAutoName(
        [
            new EventPoint { Phrase = "p2" }, new EventPoint { Phrase = "verse" }, new EventPoint { Phrase = "p7" },
            new EventPoint { Phrase = "pX" }, new EventPoint { Phrase = "p" }, new EventPoint { Phrase = "" }
        ]));
    }

    [Fact]
    public void An_empty_bar_gets_a_new_automatically_named_phrase_as_one_undo_step()
    {
        var points = new ObservableCollection<EventPoint> { new() { Position = new FractionalPosition(0), Phrase = "p1", Section = "intro" } };

        var placed = PhraseMarkerEdits.Place(points, new FractionalPosition(4));

        Assert.Null(placed.Existing);
        Assert.Equal("p2", placed.Name);
        Assert.True(new HistoryService(new FakeAppLogger()).Do(placed.Action!));
        var added = Assert.Single(points, p => p.Position == new FractionalPosition(4));
        Assert.Equal("p2", added.Phrase);
        Assert.Equal("", added.Section);
    }

    [Fact]
    public void A_typed_name_is_used_instead_of_the_automatic_one()
    {
        var points = new ObservableCollection<EventPoint>();

        var placed = PhraseMarkerEdits.Place(points, new FractionalPosition(4), "solo");

        Assert.Equal("solo", placed.Name);
        Assert.True(new HistoryService(new FakeAppLogger()).Do(placed.Action!));
        Assert.Equal("solo", Assert.Single(points).Phrase);
    }

    [Fact]
    public void A_bar_with_a_phrase_gets_no_second_one_and_answers_the_one_there()
    {
        var there = new EventPoint { Position = new FractionalPosition(4), Phrase = "verse", Section = "verse" };
        var points = new ObservableCollection<EventPoint> { there };

        var placed = PhraseMarkerEdits.Place(points, new FractionalPosition(4));

        Assert.Same(there, placed.Existing);
        Assert.Equal("verse", placed.Name);
        Assert.Null(placed.Action);
        Assert.Single(points);
    }

    [Fact]
    public void A_bar_with_only_a_section_keeps_it_and_gains_the_phrase()
    {
        var points = new ObservableCollection<EventPoint>
        {
            new() { Position = new FractionalPosition(4), Section = "chorus", Events = "e1" }
        };

        var placed = PhraseMarkerEdits.Place(points, new FractionalPosition(4));
        Assert.True(new HistoryService(new FakeAppLogger()).Do(placed.Action!));

        var marker = Assert.Single(points);
        Assert.Equal(("chorus", "p1", "e1"), (marker.Section, marker.Phrase, marker.Events));
    }

    [Fact]
    public void A_rename_keeps_the_section_and_is_nothing_when_the_name_is_the_same()
    {
        var points = new ObservableCollection<EventPoint>
        {
            new() { Position = new FractionalPosition(4), Section = "chorus", Phrase = "p1" }
        };

        Assert.Null(PhraseMarkerEdits.Rename(points, new FractionalPosition(4), "p1"));
        Assert.Null(PhraseMarkerEdits.Rename(points, new FractionalPosition(8), "solo"));
        Assert.True(new HistoryService(new FakeAppLogger()).Do(PhraseMarkerEdits.Rename(points, new FractionalPosition(4), "solo")!));

        var marker = Assert.Single(points);
        Assert.Equal(("chorus", "solo"), (marker.Section, marker.Phrase));
    }
}
