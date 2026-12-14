using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     Place section (Shift+S) and Place phrase (Shift+P), EOF's marker dialogs, over the real chart editor. The
///     harness grid has a beat every 500 ms and a bar every four beats: bar lines at 0, 2000, 4000 and 6000 ms. The
///     marker goes on the playhead snapped by the editor's grid snap (#1467), a quarter beat (125 ms) unless a test
///     sets another.
/// </summary>
public sealed class PlaceMarkerViewModelTests
{
    private static (PlaceMarkerViewModel Vm, InlineEditRig Rig) Open(PlaceMarkerKind kind, double playheadMs, InlineEditRig? rig = null,
        int gridDivisor = 4)
    {
        rig ??= new InlineEditRig();
        rig.Chart.Transport.GridDivisor = gridDivisor;
        var vm = new PlaceMarkerViewModel(rig.Chart.Services, rig.Events);
        vm.Configure(new PlaceMarkerRequest(kind, playheadMs));
        return (vm, rig);
    }

    private static bool Answer(PlaceMarkerViewModel vm) => vm.Result.IsCompletedSuccessfully && vm.Result.Result;

    [Fact]
    public void Place_section_first_use_offers_every_section_and_places_at_the_snapped_playhead()
    {
        var (vm, rig) = Open(PlaceMarkerKind.Section, 4800, gridDivisor: 2);

        Assert.True(vm.IsSection);
        Assert.Equal(RsSectionCatalog.Names.Count, vm.Choices.Count);
        Assert.Null(vm.SelectedChoice);
        Assert.False(vm.CanPlace);
        Assert.Equal("Place section", vm.Title);
        Assert.Equal("M3 beat 2.5, Lead", vm.Subtitle);

        vm.Name = "cho";
        Assert.Equal("chorus", (vm.SelectedChoice as SectionSuggestion)?.Key);
        Assert.All(vm.Choices, c => Assert.Contains("cho", c.Display, StringComparison.OrdinalIgnoreCase));
        vm.PlaceCommand.Execute(null);

        Assert.True(Answer(vm));
        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal((new FractionalPosition(9, new Fraction(1, 2)), "chorus"), (marker.Position, marker.Section));
        Assert.Equal("chorus", rig.Events.LastSection);
        Assert.Equal(1, rig.UndoSteps());
    }

    [Fact]
    public void Place_section_preselects_the_last_section_used()
    {
        var rig = new InlineEditRig();
        rig.Events.RememberLastMarker("verse", "verse");

        var (vm, _) = Open(PlaceMarkerKind.Section, 2040, rig);

        Assert.Equal("verse", (vm.SelectedChoice as SectionSuggestion)?.Key);
        Assert.Equal(RsSectionCatalog.DisplayName("verse"), vm.Name);
        Assert.Equal(RsSectionCatalog.Names.Count, vm.Choices.Count);
        vm.PlaceCommand.Execute(null);
        Assert.Equal("verse", Assert.Single(rig.Lead.EventPoints, p => p.Position == new FractionalPosition(4)).Section);
    }

    [Fact]
    public void Place_section_on_a_spot_with_a_section_opens_it_and_renames_it_keeping_the_phrase()
    {
        var rig = new InlineEditRig();
        rig.Lead.EventPoints.Add(new EventPoint { Position = new FractionalPosition(4), Section = "verse", Phrase = "p3" });

        var (vm, _) = Open(PlaceMarkerKind.Section, 2040, rig);
        Assert.Equal("Rename section", vm.Title);
        Assert.Equal("verse", (vm.SelectedChoice as SectionSuggestion)?.Key);

        vm.Name = "bridge";
        vm.PlaceCommand.Execute(null);

        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal(("bridge", "p3"), (marker.Section, marker.Phrase));
    }

    [Fact]
    public void A_name_no_section_matches_cannot_be_placed()
    {
        var (vm, rig) = Open(PlaceMarkerKind.Section, 0);

        vm.Name = "zzz";

        Assert.Empty(vm.Choices);
        Assert.False(vm.CanPlace);
        Assert.Equal(rig.Chart.Services.Localization["Dialog_PlaceMarker_NoSection"], vm.Problem);
        Assert.False(vm.PlaceCommand.CanExecute(null));
    }

    [Fact]
    public void Place_phrase_first_use_fills_in_p1_and_places_it_at_the_snapped_playhead()
    {
        var (vm, rig) = Open(PlaceMarkerKind.Phrase, 4900);

        Assert.False(vm.IsSection);
        Assert.Empty(vm.Choices);
        Assert.Equal("p1", vm.Name);
        Assert.True(vm.CanPlace);
        vm.PlaceCommand.Execute(null);

        Assert.True(Answer(vm));
        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal((new FractionalPosition(9, new Fraction(3, 4)), "p1", ""), (marker.Position, marker.Phrase, marker.Section));
    }

    [Fact]
    public void Place_phrase_takes_the_next_automatic_name_or_the_one_typed()
    {
        var rig = new InlineEditRig();
        rig.Lead.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Phrase = "p4" });

        var (vm, _) = Open(PlaceMarkerKind.Phrase, 2000, rig);
        Assert.Equal("p5", vm.Name);
        vm.Name = "solo";
        vm.PlaceCommand.Execute(null);

        Assert.Equal("solo", Assert.Single(rig.Lead.EventPoints, p => p.Position == new FractionalPosition(4)).Phrase);
    }

    [Fact]
    public void Place_phrase_on_a_spot_with_a_phrase_renames_it_and_adds_none()
    {
        var rig = new InlineEditRig();
        rig.Lead.EventPoints.Add(new EventPoint { Position = new FractionalPosition(4), Section = "verse", Phrase = "verse" });

        var (vm, _) = Open(PlaceMarkerKind.Phrase, 2040, rig);
        Assert.Equal("Rename phrase", vm.Title);
        Assert.Equal("Rename", vm.PlaceLabel);
        Assert.Equal("verse", vm.Name);

        vm.Name = "verse2";
        vm.PlaceCommand.Execute(null);

        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal(("verse", "verse2"), (marker.Section, marker.Phrase));
        Assert.Equal(1, rig.UndoSteps());
    }

    [Fact]
    public void An_empty_phrase_name_cannot_be_placed_and_cancel_writes_nothing()
    {
        var (vm, rig) = Open(PlaceMarkerKind.Phrase, 0);

        vm.Name = "  ";
        Assert.False(vm.CanPlace);
        Assert.Equal(rig.Chart.Services.Localization["Dialog_PlaceMarker_NoName"], vm.Problem);

        vm.CancelCommand.Execute(null);
        Assert.False(Answer(vm));
        Assert.Empty(rig.Lead.EventPoints);
    }

    [Fact]
    public void Nothing_can_be_placed_without_an_arrangement_or_a_beat_grid()
    {
        var rig = new InlineEditRig();
        Assert.Null(PlaceMarkerViewModel.UnplaceableReason(rig.Lead, rig.Chart.Editor.Beats));
        Assert.Equal("Status_MarkerKey_NoArrangement", PlaceMarkerViewModel.UnplaceableReason(null, rig.Chart.Editor.Beats));
        Assert.Equal("Status_MarkerKey_NoBars", PlaceMarkerViewModel.UnplaceableReason(rig.Lead, []));

        rig.Chart.Editor.Beats.Clear();
        var (vm, _) = Open(PlaceMarkerKind.Phrase, 0, rig);
        Assert.False(vm.CanPlace);
        vm.PlaceCommand.Execute(null);
        Assert.Empty(rig.Lead.EventPoints);
    }

    [Fact]
    public void Place_phrase_from_the_phrases_row_goes_to_the_clicked_arrangement_as_one_undo_step()
    {
        var rig = new InlineEditRig();
        var rhythm = new Arrangement { Name = "Rhythm" };
        rhythm.Levels.Add(new ChartLevel { DifficultyIndex = 0 });
        rig.Chart.Project.Arrangements.Add(rhythm);
        var vm = new PlaceMarkerViewModel(rig.Chart.Services, rig.Events);
        vm.Configure(new PlaceMarkerRequest(PlaceMarkerKind.Phrase, 2030, rhythm));

        Assert.Equal("M2 beat 1, Rhythm", vm.Subtitle);
        vm.Name = "riff";
        vm.PlaceCommand.Execute(null);

        Assert.True(Answer(vm));
        Assert.Empty(rig.Lead.EventPoints);
        var marker = Assert.Single(rhythm.EventPoints);
        Assert.Equal((new FractionalPosition(4), "riff"), (marker.Position, marker.Phrase));
        Assert.True(string.IsNullOrEmpty(marker.Section));
        Assert.Equal(1, rig.UndoSteps());
    }

    [Theory]
    [InlineData(1, 5, 0, 1)]
    [InlineData(2, 4, 1, 2)]
    [InlineData(4, 4, 1, 2)]
    [InlineData(8, 4, 5, 8)]
    [InlineData(3, 4, 2, 3)]
    public void The_marker_goes_on_the_playhead_snapped_to_the_grid_snap(int divisor, int beat, int numerator, int denominator)
    {
        var (vm, rig) = Open(PlaceMarkerKind.Phrase, 2290, gridDivisor: divisor);

        vm.PlaceCommand.Execute(null);

        Assert.Equal(new FractionalPosition(beat, new Fraction(numerator, denominator)), Assert.Single(rig.Lead.EventPoints).Position);
    }

    [Fact]
    public void A_note_start_nearer_than_the_grid_line_wins_and_a_farther_one_does_not()
    {
        // A quintuplet note at 2400 ms, off the eighth-note grid (lines at 2250 and 2500 ms).
        var note = new FractionalPosition(4, new Fraction(4, 5));
        var rig = new InlineEditRig();
        rig.Chart.Editor.PlacedNotes.Add(new GuitarNote { Position = note, StringIndex = 0, Fret = 3 });

        var (onNote, _) = Open(PlaceMarkerKind.Phrase, 2380, rig, gridDivisor: 2);
        onNote.PlaceCommand.Execute(null);
        Assert.Equal(note, Assert.Single(rig.Lead.EventPoints).Position);
        Assert.Equal("M2 beat 1.8, Lead", onNote.Subtitle);

        var (onGrid, _) = Open(PlaceMarkerKind.Phrase, 2480, rig, gridDivisor: 2);
        onGrid.PlaceCommand.Execute(null);
        Assert.Contains(rig.Lead.EventPoints, p => p.Position == new FractionalPosition(5));
    }

    [Fact]
    public void Only_a_marker_on_the_same_snapped_spot_opens_for_renaming()
    {
        var rig = new InlineEditRig();
        var spot = new FractionalPosition(9, new Fraction(1, 2));
        rig.Lead.EventPoints.Add(new EventPoint { Position = spot, Phrase = "pickup" });

        var (same, _) = Open(PlaceMarkerKind.Phrase, 4790, rig, gridDivisor: 2);
        Assert.Equal(("Rename phrase", "pickup"), (same.Title, same.Name));

        var (sameBar, _) = Open(PlaceMarkerKind.Phrase, 4510, rig, gridDivisor: 2);
        Assert.Equal("Place phrase", sameBar.Title);
        sameBar.PlaceCommand.Execute(null);

        Assert.Equal(2, rig.Lead.EventPoints.Count);
        Assert.Contains(rig.Lead.EventPoints, p => p.Position == new FractionalPosition(9) && p.Phrase == "p1");
        Assert.Equal("pickup", Assert.Single(rig.Lead.EventPoints, p => p.Position == spot).Phrase);
    }

    [Fact]
    public void A_phrase_and_a_section_placed_on_one_triplet_spot_share_one_marker()
    {
        var rig = new InlineEditRig();
        var (phrase, _) = Open(PlaceMarkerKind.Phrase, 2340, rig, gridDivisor: 3);
        phrase.PlaceCommand.Execute(null);
        var (section, _) = Open(PlaceMarkerKind.Section, 2330, rig, gridDivisor: 3);
        Assert.Equal("Place section", section.Title);
        Assert.Equal("M2 beat 1.667, Lead", section.Subtitle);
        section.Name = "verse";
        section.PlaceCommand.Execute(null);

        // One position for both, so "every phrase starts a section" (D118) and "a section starts at a phrase" (D83) see them together.
        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal((new FractionalPosition(4, new Fraction(2, 3)), "verse", "p1"), (marker.Position, marker.Section, marker.Phrase));
    }

    [Fact]
    public void A_section_lands_on_the_exact_grid_spot_even_where_milliseconds_would_round()
    {
        var (vm, rig) = Open(PlaceMarkerKind.Section, 2290, gridDivisor: 5);
        vm.Name = "verse";
        vm.PlaceCommand.Execute(null);

        Assert.Equal(new FractionalPosition(4, new Fraction(3, 5)), Assert.Single(rig.Lead.EventPoints).Position);
    }
}
