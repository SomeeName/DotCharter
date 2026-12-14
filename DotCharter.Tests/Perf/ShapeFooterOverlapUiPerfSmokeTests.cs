using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Panels;
using static DotCharter.Tests.Perf.NoteSectionStripUiPerfSmokeTests;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1190: in Note ▸ Shape, with an "Apply to" rung that marks changes on the timeline, the marked-changes strip
///     (<c>NoteApplyPreviewStrip</c>) stood over the footer's scope row (the queue filter, the rung picker, its reach and
///     the Save buttons): in a short pane the Sound tab's rows ran past the pane's foot, so only the tops of the footer
///     showed under the strip. At the dock's floor and typical widths, at short and typical heights, in en-US, de-DE and
///     ja-JP: the strip and the footer are laid out non-zero, the part of the strip that shows ends where the footer
///     starts, nothing in the footer lies under it and the footer sits on the pane's foot.
///     With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> it writes PNGs to <c>TestResults/note-section-strip/</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ShapeFooterOverlapUiPerfSmokeTests
{
    private static readonly string[] Cultures = ["en-US", "de-DE", "ja-JP"];

    [Theory]
    [InlineData(320, 300, false)]
    [InlineData(400, 300, false)]
    [InlineData(480, 370, false)]
    [InlineData(530, 370, false)]
    [InlineData(320, 300, true)]
    [InlineData(400, 300, true)]
    [InlineData(480, 370, true)]
    [InlineData(530, 370, true)]
    [InlineData(700, 420, true)]
    [InlineData(530, 220, true)]
    [InlineData(530, 160, true)]
    [InlineData(530, 120, true)]
    [InlineData(400, 200, false)]
    [InlineData(320, 140, false)]
    public async Task TheMarkedChangesStrip_StacksOverTheShapeFooter_WithoutCoveringIt(int width, int height, bool handShape) =>
        await HeadlessSessionFixture.Dispatch(() => InEveryCulture(culture => WithPane(width, height, pane =>
        {
            var at = $"at {width}x{height} ({culture}, {(handShape ? "a hand shape" : "a chord")})";
            var editor = pane.Vm.ChordTemplateEditor;
            var chord = MostUsedShapeChord(pane);
            if (handShape)
            {
                // The owner's case: a hand shape over its chord, "this hand shape" marks both.
                // The fixture binds only its chords to templates: bind the hand shape over the chord to the chord's.
                var shape = pane.Level.HandShapes.First(h => h.Position.CompareTo(chord.Position) <= 0 && chord.Position.CompareTo(h.EndPosition) < 0);
                shape.TemplateId = chord.TemplateId;
                pane.Selection.ClearSelections();
                pane.Selection.SelectedHandShapes.Add(shape);
                HeadlessSettle.Settle(pane.Window);
            }
            else
            {
                Select(pane, chord);
            }

            Open(pane, SoundSection.Shape);
            editor.ChooseApplyRungCommand.Execute(handShape ? ChordApplyRung.ThisChord : ChordApplyRung.EveryUse);
            HeadlessSettle.Settle(pane.Window);
            Capture(pane, $"shape-footer-{width}x{height}-{(handShape ? "hs" : "chord")}-{culture}");

            var sound = Sound(pane);
            Assert.True(editor.Preview.IsActive, $"{at} the rung marks nothing - this case tests nothing");
            var strip = Named<Border>(sound, "NoteApplyPreviewStrip");
            var footer = Named<Border>(sound, "NoteFooter");
            var rail = Named<FooterRail>(sound, "NoteFooterRail");
            var scope = Named<Border>(sound, "SoundApplyBar");
            foreach (var (name, part) in new (string, Control)[] { ("the strip", strip), ("the footer", footer), ("the rail", rail), ("the scope row", scope) })
                Assert.True(part.IsEffectivelyVisible && part.Bounds is { Width: > 1, Height: > 1 }, $"{at} {name} laid out as {part.Bounds}");

            // What of the strip SHOWS: in a short pane its scroller gives it less than its height.
            var stripBox = Box(strip, pane.Window).Intersect(Visible(strip, pane.Window));
            var footerBox = Box(footer, pane.Window);
            var railBox = Box(rail, pane.Window);
            Assert.True(stripBox.Height > 1, $"{at} no part of the strip {Box(strip, pane.Window)} shows");
            Assert.True(stripBox.Bottom <= footerBox.Top + 0.5, $"{at} the strip {stripBox} covers the footer {footerBox}");
            Assert.True(footerBox.Contains(railBox.TopLeft) && railBox.Bottom <= footerBox.Bottom + 0.5,
                $"{at} the footer's rail {railBox} spills out of the footer {footerBox}");
            Assert.True(Math.Abs(pane.Window.Bounds.Height - footerBox.Bottom) <= 1,
                $"{at} the footer {footerBox} does not sit on the pane's foot ({pane.Window.Bounds.Height})");

            // Every part of the footer (the scope row among them) lies inside the rail and none lies under the strip.
            foreach (var child in rail.Children.Where(c => c.IsVisible).Append(scope))
            {
                var box = Box(child, pane.Window);
                Assert.True(box.Top >= railBox.Top - 0.5 && box.Bottom <= railBox.Bottom + 0.5,
                    $"{at} the rail's {child.Name} {box} leaves the rail {railBox}");
                Assert.False(box.Intersects(stripBox) && box.Intersect(stripBox).Height > 0.5,
                    $"{at} the rail's {child.Name} {box} lies under the strip {stripBox}");
            }
        })), CancellationToken.None);

    private static Rect Box(Visual v, Visual root) => new(v.TranslatePoint(default, root)!.Value, v.Bounds.Size);

    /// <summary>The part of the window <paramref name="v" />'s clipping ancestors (a scroller among them) let through.</summary>
    private static Rect Visible(Visual v, Visual root)
    {
        var visible = root.Bounds.WithX(0).WithY(0);
        for (var p = v.GetVisualParent(); p is not null && p != root; p = p.GetVisualParent())
            if (p.ClipToBounds) visible = visible.Intersect(Box(p, root));

        return visible;
    }

    private static void InEveryCulture(Action<string> body)
    {
        var restore = LocalizationService.Instance.ConfiguredCulture;
        try
        {
            foreach (var culture in Cultures)
            {
                LocalizationService.Instance.SetConfiguredCulture(culture);
                body(culture);
            }
        }
        finally
        {
            LocalizationService.Instance.SetConfiguredCulture(restore);
            CultureInfo.CurrentUICulture = LocalizationService.Instance.Culture;
        }
    }
}
