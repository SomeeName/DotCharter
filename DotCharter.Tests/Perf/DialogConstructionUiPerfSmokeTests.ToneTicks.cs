// The tone designer's arrangement cards (#1275): a tick and a star per tone, the tone count, and the notes a card can carry.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using DotCharter.UI.Views.Dialogs;

namespace DotCharter.Tests.Perf;

public sealed partial class DialogConstructionUiPerfSmokeTests
{
    /// <summary>
    ///     Lead uses clean (its default), dist and a long-named tone the project has no body for, and its tone changes switch
    ///     to dist, then the long one. Each card measures, shows its tone count, and has a tick and a star per tone that
    ///     measure and follow the arrangement, plus the slot export gives the tone. Clicking dist's tick off is refused and
    ///     the card says why, measured; starring Bass's dist ticks it and gives it Bass's base slot.
    /// </summary>
    [Fact]
    public async Task ToneDesigner_ShowsATickAndAStarPerTone_AndARefusedUntickSaysWhy()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = CreateToneDesignerViewModel(lead =>
            {
                lead.ToneBase = "clean";
                lead.ToneNames.Add("clean");
                lead.ToneNames.Add("dist");
                lead.ToneNames.Add(LongToneKey);
                lead.ToneChanges.Add(new ToneChange { ToneName = "dist" });
                lead.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(1), ToneName = LongToneKey });
            });
            var dialog = new ToneDesignerDialogView { DataContext = vm };

            WithLaidOutDialog(dialog, () =>
            {
                CaptureToneDesigner(dialog, "tone-designer-ticks.png");
                var rows = Descendants<ItemsControl>(dialog).Single(c => c.Name == "ArrangementToneRows");
                Assert.True(rows.Bounds is { Width: > 1, Height: > 1 }, $"the arrangement cards laid out as {rows.Bounds}");

                var counts = Descendants<TextBlock>(rows).Where(t => t.Name == "ArrangementToneCount").ToList();
                // The words follow the UI culture (the layout runs in de-DE and ja-JP too); ToneDesignerViewModelTests pins the English.
                Assert.Equal(vm.Arrangements.Select(a => a.ToneCountText), counts.Select(t => t.Text));
                Assert.Contains("3", counts[0].Text);
                Assert.All(counts, t => Assert.True(t.Bounds is { Width: > 1, Height: > 1 }, $"a tone count laid out as {t.Bounds}"));

                var ticks = Descendants<CheckBox>(rows).Where(c => c.Name == "ToneTick").ToList();
                var stars = Descendants<ToggleButton>(rows).Where(c => c.Name == "ToneStar").ToList();
                Assert.Equal(5, ticks.Count);
                Assert.Equal(5, stars.Count);
                Assert.All(ticks.Concat<Control>(stars), c => Assert.True(c.Bounds is { Width: > 1, Height: > 1 }, $"{c.Name} laid out as {c.Bounds}"));
                Assert.Equal([true, true, true, false, false], ticks.Select(t => t.IsChecked == true));
                Assert.Equal([true, false, false, false, false], stars.Select(s => s.IsChecked == true));

                // The slot export gives each tone, from the planner: what the old Base / A-D row showed.
                var slots = Descendants<Border>(rows).Where(b => b.Name == "ToneSlotTag" && b.IsEffectivelyVisible).ToList();
                Assert.Equal(vm.Arrangements[0].Tones.Select(m => m.SlotText), slots.Select(b => ((TextBlock)b.Child!).Text));
                Assert.Equal(3, slots.Count);
                Assert.All(slots, b => Assert.True(b.Bounds is { Width: > 1, Height: > 1 }, $"a slot tag laid out as {b.Bounds}"));
                var longName = Descendants<TextBlock>(rows).Single(t => t.Text == LongToneKey);
                var nameRight = longName.TranslatePoint(new Point(longName.Bounds.Width, 0), slots[2])!.Value.X;
                Assert.True(longName.Bounds.Width > 1 && nameRight <= 1, $"the long tone name ends {nameRight:0.#} px into its slot tag");

                // Unticking dist in Lead: tone changes still use it, so it stays ticked and the card says why.
                var lead = vm.Arrangements[0];
                ticks[1].IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                Assert.True(ticks[1].IsChecked, "a refused untick left the box cleared");
                Assert.Contains("dist", lead.Arrangement.ToneNames);
                var refusal = Descendants<Border>(rows).Single(b => b.Name == "UntickRefusalNote" && b.IsEffectivelyVisible);
                Assert.True(refusal.Bounds is { Width: > 1, Height: > 1 }, $"the refusal laid out as {refusal.Bounds}");
                Assert.Same(lead, refusal.DataContext);

                // Starring Bass's dist makes it Bass's default and ticks it.
                stars[4].IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                var bass = vm.Arrangements[1].Arrangement;
                Assert.Equal("dist", bass.ToneBase);
                Assert.Contains("dist", bass.ToneNames);
                Assert.True(ticks[4].IsChecked, "the starred tone's tick did not follow");
                var bassSlots = Descendants<Border>(rows).Where(b => b.Name == "ToneSlotTag" && b.IsEffectivelyVisible && b.DataContext is { } m
                    && vm.Arrangements[1].Tones.Contains(m)).ToList();
                Assert.Equal([vm.Arrangements[0].Tones[0].SlotText], bassSlots.Select(b => ((TextBlock)b.Child!).Text));   // "Base", like Lead's clean
                CaptureToneDesigner(dialog, "tone-designer-ticks-after.png");
            });

            vm.CloseCommand.Execute(null);
        }, CancellationToken.None);
    }

    private const string LongToneKey = "clean_rhythm_with_a_very_long_tone_key_for_the_layout";

    private static void CaptureToneDesigner(Control dialog, string file)
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir) || TopLevel.GetTopLevel(dialog) is not Window window) return;
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(dir, file), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
