using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using DotCharter.UI;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Panels;
using Microsoft.Extensions.DependencyInjection;
using static DotCharter.Tests.Perf.NoteSectionStripUiPerfSmokeTests;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #953 through the real view: a chord's Technique page carries the "Chord techniques" card
///     (<c>SoundChordAllStringsView.axaml</c>), constructed, attached and laid out with every row measured
///     non-zero; one click on its Full mute mutes every string of the chord in one undo step, and undo restores.
///     With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> it writes PNGs to <c>TestResults/note-section-strip/</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ChordAllStringsTechniqueUiPerfSmokeTests
{
    [Fact]
    public async Task TheChordTechniquesCard_LaysOut_AndOneClickMutesEveryString_InOneUndo() =>
        await HeadlessSessionFixture.Dispatch(() => WithPane(600, 524, pane =>
        {
            var history = App.Services!.GetRequiredService<IHistoryService>();
            var chord = MostUsedShapeChord(pane);
            Select(pane, chord);
            Open(pane, SoundSection.Technique);
            pane.Vm.ChordTemplateEditor.ChooseApplyRungCommand.Execute(ChordApplyRung.Selected);
            HeadlessSettle.Settle(pane.Window);
            var sound = Sound(pane);
            Named<ColumnFlowPanel>(sound, "NoteCards").ShowPage(Named<ColumnFlowCard>(sound, "NoteChordAllStringsCard"));
            HeadlessSettle.Settle(pane.Window);

            foreach (var name in new[] { "ChordAllTechniqueRows", "ChordAllMuteRow", "ChordAllHopoRow", "ChordAllHarmonicRow", "ChordAllPickingRow", "ChordAllSlideInRow" })
            {
                var part = Named<Control>(sound, name);
                Assert.True(part.IsEffectivelyVisible && part.Bounds is { Width: > 0, Height: > 0 }, $"'{name}' is not laid out");
            }

            Assert.True(Named<ToggleButton>(sound, "ChordAllTremoloToggle").Bounds.Height > 0, "the tremolo toggle has no size");
            Capture(pane, "chord-all-strings-before-600");

            var steps = history.GetUndoSteps().Count;
            var before = chord.ChordNotes.Select(n => n.Mute).ToList();
            var fullMute = Named<WrapPanel>(sound, "ChordAllMuteRow").Children.OfType<ToggleButton>()
                .Single(b => Equals(b.CommandParameter, "1"));
            fullMute.Command!.Execute(fullMute.CommandParameter);
            HeadlessSettle.Settle(pane.Window);
            var apply = Named<Button>(sound, "NoteFooterApplyButton");
            if (pane.Vm.Staged.Engine.ApplyStep) ApplyStaged(pane, apply);

            Assert.All(chord.ChordNotes, n => Assert.Equal(MuteType.Full, n.Mute));
            Assert.Equal(steps + 1, history.GetUndoSteps().Count);
            Assert.True(fullMute.IsChecked, "the row does not light Full mute after the click");
            Capture(pane, "chord-all-strings-after-600");

            history.Undo();
            HeadlessSettle.Settle(pane.Window);
            Assert.Equal(before, chord.ChordNotes.Select(n => n.Mute).ToList());

            // #1423: the Slide-in row marks every string of the chord in one click and one undo step.
            var fromBelow = Named<WrapPanel>(sound, "ChordAllSlideInRow").Children.OfType<ToggleButton>()
                .Single(b => Equals(b.CommandParameter, "1"));
            fromBelow.Command!.Execute(fromBelow.CommandParameter);
            HeadlessSettle.Settle(pane.Window);
            if (pane.Vm.Staged.Engine.ApplyStep) ApplyStaged(pane, apply);
            Assert.All(chord.ChordNotes, n => Assert.Equal(SlideInDirection.FromBelow, n.SlideIn));
            Assert.True(fromBelow.IsChecked, "the row does not light From below after the click");
            history.Undo();
            HeadlessSettle.Settle(pane.Window);
            Assert.All(chord.ChordNotes, n => Assert.Equal(SlideInDirection.None, n.SlideIn));

            // #1424: the Pick slide toggle marks every string of the chord in one click and one undo step.
            var scrape = Named<ToggleButton>(sound, "ChordAllPickScrapeToggle");
            Assert.True(scrape.Bounds is { Width: > 1, Height: > 1 }, $"ChordAllPickScrapeToggle laid out as {scrape.Bounds}");
            var stepsBefore = history.GetUndoSteps().Count;
            scrape.Command!.Execute(null);
            HeadlessSettle.Settle(pane.Window);
            if (pane.Vm.Staged.Engine.ApplyStep) ApplyStaged(pane, apply);
            Assert.All(chord.ChordNotes, n => Assert.True(n.PickScrape, $"string {n.StringIndex} is not marked"));
            Assert.Equal(stepsBefore + 1, history.GetUndoSteps().Count);
            Assert.True(scrape.IsChecked, "the toggle does not light after the click");
            history.Undo();
            HeadlessSettle.Settle(pane.Window);
            Assert.All(chord.ChordNotes, n => Assert.False(n.PickScrape));
        }), CancellationToken.None);
}
