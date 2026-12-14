using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Events;
using DotCharter.Services.Editing.Selection;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     Timeline ▸ event marker over a real chart editor: the save is one undo step,
///     the phrase follows a picked section until the charter types their own,
///     empty ground repeats the last marker, and nothing a marker carries that the
///     dialog does not show (an off-list section, a foreign event code) is lost.
/// </summary>
public sealed class EventViewModelTests
{
    private const double OneSecond = 1000;

    [Fact]
    public void Saving_writes_the_marker_as_one_undo_step()
    {
        var rig = new Rig();
        var vm = rig.Open(OneSecond);

        vm.SelectedSection = Section(vm, "Chorus");
        vm.SectionStatusIndex = (int)SectionStatus.Review;
        vm.EventToggles[0].IsSelected = true;
        vm.SaveCommand.Execute(null);

        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal("chorus", marker.Section);
        Assert.Equal("chorus", marker.Phrase);
        Assert.Equal(SectionStatus.Review, marker.Status);
        Assert.Equal(RsEventCatalog.Events[0].Code, marker.Events);
        Assert.True(ChartEditHarness.Answer(vm.Result));

        rig.Chart.History.Undo();
        Assert.Empty(rig.Lead.EventPoints);
    }

    [Fact]
    public void A_picked_section_fills_the_phrase_but_never_overwrites_a_typed_one()
    {
        var vm = new Rig().Open(OneSecond);

        vm.SelectedSection = Section(vm, "Verse");
        Assert.Equal("verse", vm.PhraseName);
        vm.SelectedSection = Section(vm, "Chorus");
        Assert.Equal("chorus", vm.PhraseName);

        vm.PhraseName = "verse2";
        vm.SelectedSection = Section(vm, "Bridge");
        Assert.Equal("verse2", vm.PhraseName);
    }

    [Fact]
    public void Empty_ground_repeats_the_last_marker_and_an_existing_marker_shows_itself()
    {
        var rig = new Rig();
        var first = rig.Open(OneSecond);
        first.SelectedSection = Section(first, "Solo");
        first.SaveCommand.Execute(null);

        var next = rig.Open(3 * OneSecond);
        Assert.Equal("solo", next.SectionName);
        Assert.Equal("solo", next.PhraseName);

        rig.Lead.EventPoints.Add(new EventPoint
        { Position = TimelineMath.PositionFromMs(2 * OneSecond, rig.Chart.Project.Beats), Section = "intro", Phrase = "intro" });
        var existing = rig.Open(2 * OneSecond);
        Assert.Equal("intro", existing.SectionName);
    }

    [Fact]
    public void An_off_list_section_and_foreign_event_codes_survive_a_save()
    {
        var rig = new Rig();
        rig.Lead.EventPoints.Add(new EventPoint
        {
            Position = TimelineMath.PositionFromMs(OneSecond, rig.Chart.Project.Beats),
            Section = "customsection",
            Phrase = "p1",
            Events = "zz9"
        });

        var vm = rig.Open(OneSecond);
        Assert.True(vm.SectionNameIsUnknown);
        Assert.Contains("customsection", vm.SectionOptions[^1].Display, StringComparison.Ordinal);
        Assert.Same(vm.SectionOptions[^1], vm.SelectedSection);

        vm.ToneName = "lead";
        vm.SaveCommand.Execute(null);

        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal("customsection", marker.Section);
        Assert.Equal("zz9", marker.Events);
    }

    // A tone change a fraction of a beat before a section sits inside the
    // tone lookup window, and used to pull the whole edit onto its own spot.
    [Fact]
    public void Renaming_a_section_next_to_a_tone_change_renames_it_in_place()
    {
        var rig = new Rig();
        var (section, tone) = SectionWithToneJustBefore(rig);

        var vm = rig.Open(2 * OneSecond);
        Assert.Equal("prechorus", vm.SectionName);
        Assert.Equal("lead", vm.ToneName);
        vm.SelectedSection = Section(vm, "Solo");
        vm.SaveCommand.Execute(null);

        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal(section.Position, marker.Position);
        Assert.Equal("solo", marker.Section);
        Assert.Equal("solo", marker.Phrase);
        Assert.Same(tone, Assert.Single(rig.Lead.ToneChanges));
        Assert.Equal(new FractionalPosition(3, new Fraction(15, 16)), tone.Position);

        rig.Chart.History.Undo();
        Assert.Same(section, Assert.Single(rig.Lead.EventPoints));
        Assert.Equal("prechorus", section.Section);
        Assert.Same(tone, Assert.Single(rig.Lead.ToneChanges));
    }

    [Fact]
    public void Opening_on_the_tone_change_next_to_a_section_edits_the_tone_where_it_is()
    {
        var rig = new Rig();
        var (section, tone) = SectionWithToneJustBefore(rig);

        var vm = rig.Open(tone.Position.GetPositionMs(rig.Chart.Project.Beats));
        Assert.Equal("lead", vm.ToneName);
        vm.ToneName = "clean";
        vm.SaveCommand.Execute(null);

        var changed = Assert.Single(rig.Lead.ToneChanges);
        Assert.Equal("clean", changed.ToneName);
        Assert.Equal(tone.Position, changed.Position);
        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal(section.Position, marker.Position);
        Assert.Equal("prechorus", marker.Section);
    }

    [Fact]
    public void A_marker_with_only_event_codes_is_saved()
    {
        var rig = new Rig();
        var vm = rig.Open(OneSecond);

        vm.EventToggles[^1].IsSelected = true;
        vm.SaveCommand.Execute(null);

        var marker = Assert.Single(rig.Lead.EventPoints);
        Assert.Equal("", marker.Section);
        Assert.Equal(RsEventCatalog.Events[^1].Code, marker.Events);
    }

    [Fact]
    public void A_tone_with_no_body_is_warned_about_and_still_placed()
    {
        var rig = new Rig();
        var vm = rig.Open(OneSecond);

        vm.ToneName = "never_authored";
        Assert.True(vm.ToneHasNoBody);
        vm.SaveCommand.Execute(null);

        Assert.Equal("never_authored", Assert.Single(rig.Lead.ToneChanges).ToneName);
    }

    /// <summary>#1275: the tone picker lists only the tones the arrangement uses (its default first), then "Add tone…".</summary>
    [Fact]
    public void The_tone_picker_lists_only_the_arrangements_tones_then_add_tone()
    {
        var rig = new Rig();
        rig.Lead.ToneBase = "clean";
        rig.Lead.ToneNames.Add("dist");
        rig.Chart.Project.Arrangements.Add(new Arrangement { Name = "Bass", ToneBase = "bassy" });
        rig.Chart.Project.ToneDefinitions.Add(new ToneDefinition { Key = "unused", Name = "unused", Json = "{}" });

        var vm = rig.Open(OneSecond);

        Assert.Equal(["clean", "dist", vm.AddToneOption], vm.ToneOptions);
        Assert.Equal("Add tone…", vm.AddToneOption);
    }

    /// <summary>Picking "Add tone…" adds a new tone, ticks it for the arrangement in the same undo step, and names it.</summary>
    [Fact]
    public void Picking_add_tone_adds_a_ticked_tone_as_one_undo_step_and_names_it()
    {
        var rig = new Rig();
        rig.Lead.ToneBase = "clean";
        var vm = rig.Open(OneSecond);

        vm.ToneName = vm.AddToneOption;

        var added = Assert.Single(rig.Chart.Project.ToneDefinitions);
        Assert.Equal("tone", added.Key);
        Assert.Equal("tone", vm.ToneName);
        Assert.Contains("tone", rig.Lead.ToneNames);
        Assert.Equal(["clean", "tone", vm.AddToneOption], vm.ToneOptions);
        Assert.Single(rig.Chart.History.GetUndoSteps());

        rig.Chart.History.Undo();
        Assert.Empty(rig.Chart.Project.ToneDefinitions);
        Assert.DoesNotContain("tone", rig.Lead.ToneNames);
    }

    [Fact]
    public void A_ticked_second_arrangement_gets_the_marker_too_and_the_clicked_one_cannot_be_unticked()
    {
        var rig = new Rig();
        var rhythm = new Arrangement { Name = "Rhythm" };
        rhythm.Levels.Add(new ChartLevel());
        rig.Chart.Project.Arrangements.Add(rhythm);

        var vm = rig.Open(OneSecond);
        Assert.True(vm.HasMultipleArrangements);
        Assert.True(vm.Arrangements[0].IsActive);
        Assert.False(vm.Arrangements[1].IsSelected);

        vm.Arrangements[1].IsSelected = true;
        vm.SelectedSection = Section(vm, "Intro");
        vm.SaveCommand.Execute(null);

        Assert.Single(rig.Lead.EventPoints);
        Assert.Equal("intro", Assert.Single(rhythm.EventPoints).Section);
    }

    [Fact]
    public void Cancel_answers_false_and_writes_nothing()
    {
        var rig = new Rig();
        var vm = rig.Open(OneSecond);
        vm.SelectedSection = Section(vm, "Chorus");

        vm.CancelCommand.Execute(null);

        Assert.False(ChartEditHarness.Answer(vm.Result));
        Assert.Empty(rig.Lead.EventPoints);
    }

    [Fact]
    public void Conforms_to_its_contract()
    {
        var vm = new Rig().Open(OneSecond);
        Assert.Empty(ContractConformanceTests.Violations(typeof(IEventScreen), vm));
    }

    /// <summary>
    ///     In German the section and event pickers read German, a section with no German word of its own
    ///     keeps EOF's label, and the marker still stores Rocksmith's own names.
    /// </summary>
    [Fact]
    public void In_German_the_catalogue_labels_are_German_and_the_stored_names_stay_Rocksmiths()
    {
        var german = FakeLocalization.For("de-DE");
        var vm = new Rig(german).Open(OneSecond);
        var preChorus = vm.SectionOptions[1 + RsSectionCatalog.Names.ToList().IndexOf("prechorus")];
        var intro = vm.SectionOptions[1 + RsSectionCatalog.Names.ToList().IndexOf("intro")];
        var slowCrowd = vm.EventToggles[RsEventCatalog.Events.ToList().FindIndex(e => e.Code == "e0")];

        Assert.Equal(german["Dialog_SectionName_prechorus"], preChorus.Display);
        Assert.NotEqual("Pre Chorus", preChorus.Display);
        Assert.Equal("Intro", intro.Display);
        Assert.Equal(german["Dialog_EventName_e0"], slowCrowd.Display);
        Assert.NotEqual("Crowd speed slow (e0)", slowCrowd.Display);

        vm.SelectedSection = preChorus;
        Assert.Equal("prechorus", vm.SectionName);
    }

    private static IEventSectionOption Section(IEventScreen vm, string display) =>
        vm.SectionOptions.First(o => o.Display == display);

    /// <summary>A section and phrase on beat 4 and a tone change a 16th of a beat earlier, 31 ms away at 120 BPM.</summary>
    private static (EventPoint Section, ToneChange Tone) SectionWithToneJustBefore(Rig rig)
    {
        var section = new EventPoint { Position = new FractionalPosition(4), Section = "prechorus", Phrase = "prechorus" };
        var tone = new ToneChange { Position = new FractionalPosition(3, new Fraction(15, 16)), ToneName = "lead" };
        rig.Lead.EventPoints.Add(section);
        rig.Lead.ToneChanges.Add(tone);
        return (section, tone);
    }

    [Fact]
    public void In_Japanese_every_section_has_a_translated_label_and_keeps_its_key()
    {
        var japanese = FakeLocalization.For("ja-JP");
        var vm = new Rig(japanese).Open(OneSecond);
        foreach (var name in RsSectionCatalog.Names)
        {
            var option = vm.SectionOptions[1 + RsSectionCatalog.Names.ToList().IndexOf(name)];
            Assert.Equal(japanese["Dialog_SectionName_" + name], option.Display);
            Assert.NotEqual(RsSectionCatalog.DisplayName(name), option.Display);
            vm.SelectedSection = option;
            Assert.Equal(name, vm.SectionName);
        }
    }

    [Fact]
    public void From_the_phrases_row_empty_ground_starts_with_no_section_and_only_the_last_phrase()
    {
        var rig = new Rig();
        var first = rig.Open(OneSecond);
        first.SelectedSection = Section(first, "Solo");
        first.EventToggles[0].IsSelected = true;
        first.SaveCommand.Execute(null);

        var phrase = rig.Open(3 * OneSecond, fromPhrasesRow: true);
        Assert.Equal("", phrase.SectionName);
        Assert.Same(phrase.SectionOptions[0], phrase.SelectedSection);
        Assert.Equal("solo", phrase.PhraseName);
        Assert.All(phrase.EventToggles, t => Assert.False(t.IsSelected));
        Assert.True(phrase.FocusesPhrase);

        phrase.PhraseName = "riff";
        phrase.SaveCommand.Execute(null);
        var placed = rig.Lead.EventPoints.Single(p => p.Phrase == "riff");
        Assert.True(string.IsNullOrEmpty(placed.Section));
        Assert.True(string.IsNullOrEmpty(placed.Events));
        rig.Chart.History.Undo();
        Assert.DoesNotContain(rig.Lead.EventPoints, p => p.Phrase == "riff");
    }

    [Fact]
    public void From_the_sections_row_empty_ground_still_repeats_the_last_section()
    {
        var rig = new Rig();
        var first = rig.Open(OneSecond, fromPhrasesRow: true);
        first.SelectedSection = Section(first, "Verse");
        first.SaveCommand.Execute(null);

        var section = rig.Open(3 * OneSecond);
        Assert.Equal("verse", section.SectionName);
        Assert.False(section.FocusesPhrase);
    }

    [Fact]
    public void From_the_phrases_row_an_existing_marker_still_shows_its_own_section()
    {
        var rig = new Rig();
        rig.Lead.EventPoints.Add(new EventPoint
        { Position = TimelineMath.PositionFromMs(2 * OneSecond, rig.Chart.Project.Beats), Section = "intro", Phrase = "intro" });

        var existing = rig.Open(2 * OneSecond, fromPhrasesRow: true);
        Assert.Equal("intro", existing.SectionName);
    }

    private sealed class Rig
    {
        public Rig(ILocalizationService? localization = null)
        {
            Chart = new ChartEditHarness(localization);
            var selection = new SelectionService();
            Events = new EventEditingService(Chart.State, selection, Chart.History, new EditingScope(Chart.State),
                new FakeAppLogger());
        }

        public ChartEditHarness Chart { get; }

        public EventEditingService Events { get; }

        public Arrangement Lead => Chart.Project.Arrangements[0];

        public EventViewModel Open(double timeMs, bool fromPhrasesRow = false)
        {
            var vm = new EventViewModel(Chart.Services, Events);
            vm.Configure(new EventRequest(timeMs, Lead, FromPhrasesRow: fromPhrasesRow));
            return vm;
        }
    }
}
