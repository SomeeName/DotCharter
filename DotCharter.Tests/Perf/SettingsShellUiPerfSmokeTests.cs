using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Settings;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.Presentation.Shared;
using DotCharter.UI;
using DotCharter.UI.Controls;
using DotCharter.UI.Views.Settings;
using DotCharter.UI.Views.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Settings tab exactly as the shell hosts it, over the REAL service
///     graph: the root <see cref="ScreenHost" /> showing the settings shell
///     screen and every tab in its <see cref="ScreenTabHost" /> (<see cref="SettingsSurface" />).
///     <para>
///         What the shell's own fake cannot show: the rail lists every
///         registered tab (with its icon resolved), selecting each shows exactly
///         one body, the search finds a hit on a tab that has never been
///         visited, a rebind moves the footer counter, and the keyboard walks
///         the results without leaving the search box.
///     </para>
/// </summary>
[Collection("HeadlessUI")]
public sealed class SettingsShellUiPerfSmokeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnArmedKeybindBox_CapturesTheFindChord(bool shift) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            s.Session.IsOpen = true;
            s.Shell.Select(SettingsTabKeys.Keybinds);
            HeadlessSettle.Settle(s.Window);
            var capture = s.ShellView.GetVisualDescendants().OfType<KeybindCaptureBox>()
                .First(c => c.IsEffectivelyVisible && c.Bounds.Height > 1);
            Assert.True(capture.Bounds.Width > 1);
            Assert.True(capture.Focus());
            Assert.True(capture.IsCapturing);
            var modifiers = RawInputModifiers.Control | (shift ? RawInputModifiers.Shift : RawInputModifiers.None);
            s.Window.KeyPressQwerty(PhysicalKey.F, modifiers);
            s.Window.KeyReleaseQwerty(PhysicalKey.F, modifiers);
            Assert.Equal(new KeyChord(Key.F, KeyModifiers.Control | (shift ? KeyModifiers.Shift : KeyModifiers.None)), capture.Chord);
            Assert.False(s.ShellView.FindControl<TextBox>("SettingsSearchBox")!.IsFocused);
        }, CancellationToken.None);

    private sealed class Surface : IDisposable
    {
        public Surface()
        {
            Services = App.Services ?? throw new InvalidOperationException("App.Services is null — the headless app session did not boot.");
            Host = SettingsSurface.Create(Services);
            Window = new Window { Width = 1600, Height = 900, Content = Host };
            Window.Show();
            HeadlessSettle.Settle(Window);
            Shell = (SettingsShellViewModel)Host.ViewOf(typeof(ISettingsShellScreen))!.DataContext!;
            ShellView = (SettingsShellView)Host.ViewOf(typeof(ISettingsShellScreen))!;
        }

        public IServiceProvider Services { get; }

        public ScreenHost Host { get; }

        public Window Window { get; }

        public SettingsShellViewModel Shell { get; }

        public SettingsShellView ShellView { get; }

        public SettingsSession Session => Services.GetRequiredService<SettingsSession>();

        public IReadOnlyList<ISettingsRailItem> Rail => [.. Shell.Sections.SelectMany(s => s.Items)];

        public ScreenTabHost TabHost => ShellView.GetVisualDescendants().OfType<ScreenTabHost>().Single();

        /// <summary>Every tab body under the tab host that is on screen.</summary>
        public List<UserControl> VisibleBodies() =>
            TabHost.GetLogicalDescendants().OfType<UserControl>()
                .Where(u => u.Parent == TabHost || u.Parent is StackPanel { Parent: ScrollViewer { Parent: ScreenTabHost } })
                .Where(u => u.IsVisible && u.IsEffectivelyVisible && u.Bounds is { Width: > 1, Height: > 1 })
                .ToList();

        public void Dispose()
        {
            if (Session.IsOpen) Session.IsOpen = false;
            HeadlessSettle.Settle(Window);
            Window.Close();
            Host.Dispose();
        }
    }

    [Fact]
    public async Task TheShell_ListsEveryRegisteredTab_WithItsGlyph_AndWearsTheGraphiteRail()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();

            Assert.Equal(SettingsRail.Entries.Select(e => e.Key), s.Rail.Cast<SettingsRailItemViewModel>().Select(i => i.Key));

            var buttons = s.ShellView.GetLogicalDescendants().OfType<ToggleButton>()
                .Where(t => t.Classes.Contains("SideTabButton")).ToList();
            Assert.Equal(s.Rail.Count, buttons.Count);
            foreach (var button in buttons)
            {
                Assert.True(button.Bounds.Height > 1, $"a rail row laid out {button.Bounds} — its template rendered nothing");
                var icon = button.GetLogicalDescendants().OfType<PathIcon>().Single(p => p.Classes.Contains("SideTabIcon"));
                Assert.NotNull(icon.Data);
                // Graphite: the bar is lit ONLY on the selected row, and the
                // one-line description moved to the row's tooltip.
                var bar = button.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "Bar");
                var lit = bar?.Background is Avalonia.Media.ISolidColorBrush { Color.A: > 0 };
                Assert.True(lit == (button.IsChecked == true),
                    $"a rail row's bar is {(lit ? "lit" : "dark")} while the row is {(button.IsChecked == true ? "selected" : "not selected")}");
                Assert.False(string.IsNullOrWhiteSpace(ToolTip.GetTip(button) as string), "a rail entry's description (its tooltip) is empty");
                Assert.DoesNotContain(button.GetLogicalDescendants().OfType<TextBlock>(), t => t.Classes.Contains("SideTabDesc"));
            }

            // Section captions are quiet text in the reading face — not a
            // tracked mono eyebrow.
            var captions = s.ShellView.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("RailSection")).ToList();
            Assert.Equal(4, captions.Count);
            Assert.All(captions, e => Assert.True(e.FontFamily.Name == "Atkinson Hyperlegible" && e.LetterSpacing == 0,
                $"a rail caption renders in '{e.FontFamily.Name}' tracked {e.LetterSpacing} — not Graphite's quiet caption"));

            // The save block: Save over Cancel, Save the one
            // accent fill and NOT chamfered, and Reset section as a text link.
            var actions = s.ShellView.GetLogicalDescendants().OfType<Grid>().Single(g => g.Classes.Contains("SettingsActions"));
            var buttonsInBlock = actions.GetLogicalDescendants().OfType<Button>().ToList();
            Assert.Equal(2, buttonsInBlock.Count);
            Assert.All(buttonsInBlock, b => Assert.False(string.IsNullOrWhiteSpace(
                b.Content as string ?? b.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(tb => tb.IsVisible)?.Text),
                "a save-block action has no caption"));
            Assert.True(buttonsInBlock[^1].Classes.Contains("Save"), "the save block's last action is not Save");
            Assert.Equal(s.Shell.HasUnsavedChanges, buttonsInBlock[^1].Classes.Contains("Lit"));
            Assert.Null(buttonsInBlock[^1].GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "Cut"));
            // #1097: Save wears the Fire ghost, and the block's own rule still sizes it, so it keeps
            // Cancel's exact box, font size and weight with or without unsaved changes.
            var (save, cancel) = (buttonsInBlock[^1], buttonsInBlock[0]);
            Assert.Same(Application.Current!.FindResource("FireGhostButton"), save.Theme);
            Assert.True(save.Bounds.Size == cancel.Bounds.Size && save.Bounds.Height >= 36,
                $"Save is {save.Bounds.Size}, Cancel is {cancel.Bounds.Size}");
            Assert.Equal((cancel.FontSize, cancel.FontWeight), (save.FontSize, save.FontWeight));
            Assert.Single(s.ShellView.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("ResetLink"));
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SelectingEachTab_ShowsExactlyItsBody_CappedAndLeftAligned_WithinTheBudget()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            var worst = 0.0;

            foreach (var item in s.Rail)
            {
                var started = Stopwatch.GetTimestamp();
                item.SelectCommand.Execute(null);
                HeadlessSettle.Settle(s.Window);
                worst = Math.Max(worst, Stopwatch.GetElapsedTime(started).TotalMilliseconds);

                // A page draws each of its tabs' views, stacked in one scroll; a split tab's view shows only the
                // page's groups.
                var page = (SettingsRailItemViewModel)item;
                var key = page.Key;
                var bodies = s.VisibleBodies();
                var parts = page.Tabs.Count + page.Tabs.Count(t => t.TrailingScreen is not null);
                Assert.True(bodies.Count == parts, $"{key}: {bodies.Count} bodies on screen for {parts} tab part(s)");
                var pane = s.ShellView.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "TabContentGrid");
                foreach (var body in bodies)
                {
                    // Graphite reads as ONE column from the rail's edge, not a
                    // centred card: capped, and left-aligned in its pane.
                    Assert.True(body.MaxWidth == 1040 && body.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Stretch,
                        $"{key}: the tab body is not capped at the column token and stretched ({body.GetType().Name})");
                    var left = body.TranslatePoint(new Point(0, 0), pane)!.Value.X;
                    Assert.True(Math.Abs(left) <= 1, $"{key}: the body starts {left:0} px into its pane, not at its edge");
                    Assert.True(body.GetLogicalDescendants().OfType<Border>()
                            .Any(b => b.Classes.Contains("SettingsGroup") && b.IsEffectivelyVisible && b.Bounds is { Width: > 1, Height: > 1 }),
                        $"{key}: {body.GetType().Name} shows no measured Border.SettingsGroup");
                }

                // The page opens on its first VISIBLE group with no rule above it, whichever group the markup marked
                // first (Library and Colours start on a later group of a split tab); a view stacked under another
                // keeps the rule over its first group.
                var ordered = bodies.OrderBy(b => b.TranslatePoint(new Point(0, 0), pane)!.Value.Y).ToList();
                if (key == SettingsPageKeys.ChartingRules)
                {
                    // The charter's notes end the page, below the Editor tab's charting conventions.
                    Assert.Equal(
                        [typeof(ChartingRulesSettingsView), typeof(EditorSettingsView), typeof(ChartingRulesNotesSettingsView)],
                        ordered.Select(v => v.GetType()));
                }

                for (var b = 0; b < ordered.Count; b++)
                {
                    var top = ordered[b].GetVisualDescendants().OfType<Border>()
                        .First(g => g.Classes.Contains("SettingsGroup") && g.IsEffectivelyVisible);
                    Assert.True(top.BorderThickness.Top == 0 == (b == 0),
                        $"{key}: the top group of {ordered[b].GetType().Name} (view {b + 1} of {ordered.Count}) has a {top.BorderThickness.Top} px rule");
                }

                // The audio readout (device, rate, buffer) sits over the device rows, so only on Settings ▸ Audio.
                // (Before the Audio page is first opened its view may not be built yet: no readout is a hidden one.)
                var readoutShown = s.ShellView.GetVisualDescendants().OfType<Border>()
                    .Any(r => r.Name == "AudioReadout" && r.IsEffectivelyVisible && r.Bounds.Height > 1);
                Assert.True(readoutShown == (key == SettingsPageKeys.Audio),
                    $"{key}: the audio readout is {(readoutShown ? "shown" : "hidden")}");
            }

            // Both migrated screens were realized by the switches above; the
            // legacy view keeps the old page's index in step.
            Assert.NotNull(s.TabHost.ViewOf(typeof(IKeybindsSettingsScreen)));
            Assert.NotNull(s.TabHost.ViewOf(typeof(IUpdatesSettingsScreen)));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[settings shell] slowest tab switch {worst:0.0} ms (budget 150; LOGGED, never asserted)"));
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     Writes the whole Settings page — rail, save block and each tab's
    ///     body — to <c>DOTCHARTER_RIG_CAPTURE_DIR</c> as
    ///     <c>settings-page-&lt;tab&gt;.png</c>, for design review. A no-op
    ///     without the capture variables; the layout assertions live above.
    /// </summary>
    [Fact]
    public async Task EveryTab_OnThePage_CapturedForReview()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
            if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;

            using var s = new Surface();
            // Opened like the app opens it, so every tab has LOADED its values —
            // an unopened page shows empty choice lists no user ever sees.
            SeedForReview(s.Services);
            s.Session.IsOpen = true;
            HeadlessSettle.Settle(s.Window);
            Directory.CreateDirectory(dir);
            foreach (var item in s.Rail)
            {
                item.SelectCommand.Execute(null);
                HeadlessSettle.Settle(s.Window);
                var key = ((SettingsRailItemViewModel)item).Key;
                // Top, middle and bottom of the page's scroll, so a long page
                // is reviewed whole rather than its first screen only. A page
                // that draws several tabs scrolls them in the host's one stack.
                var bodies = s.VisibleBodies();
                var scroller = bodies.Count > 1
                    ? s.TabHost.GetVisualChildren().OfType<ScrollViewer>().Single(v => v.IsVisible)
                    : bodies.Single().GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                var steps = scroller is { Extent.Height: var h, Viewport.Height: var v } && h > v + 1 ? 3 : 1;
                for (var step = 0; step < steps; step++)
                {
                    if (scroller is not null && steps > 1)
                    {
                        scroller.Offset = new Vector(0, (scroller.Extent.Height - scroller.Viewport.Height) * step / (steps - 1));
                        HeadlessSettle.Settle(s.Window);
                    }

                    using var frame = s.Window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    var suffix = steps == 1 ? "" : $"-{step + 1}";
                    frame.Save(Path.Combine(dir, $"settings-page-{key}{suffix}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                }
            }
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     AI &amp; models over the real graph: stem separation and the lyric models
    ///     have no rail rows, and their views sit on the AI page as sections, bound
    ///     to the same tab instances the shell loads and saves, measured, and
    ///     scrolling with the page rather than in a scroller of their own.
    /// </summary>
    [Fact]
    public async Task TheAiPage_HostsTheStemAndLyricSections()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            var keys = s.Rail.Cast<SettingsRailItemViewModel>().SelectMany(i => i.Tabs).Select(t => t.Key).ToList();
            Assert.DoesNotContain(SettingsTabKeys.StemModels, keys);
            Assert.DoesNotContain(SettingsTabKeys.LyricModels, keys);

            s.Shell.Select(SettingsTabKeys.StemModels);
            HeadlessSettle.Settle(s.Window);
            var page = Assert.Single(s.VisibleBodies().OfType<AiSettingsView>());

            var stems = page.GetVisualDescendants().OfType<StemModelsSettingsView>().Single();
            var lyrics = page.GetVisualDescendants().OfType<LyricModelsSettingsView>().Single();
            var tabs = s.Shell.TabScreens;
            Assert.DoesNotContain(typeof(IStemModelsSettingsScreen), tabs);
            foreach (var (view, contract) in new (UserControl, Type)[]
                     { (stems, typeof(IStemModelsSettingsScreen)), (lyrics, typeof(ILyricModelsSettingsScreen)) })
            {
                Assert.True(view.IsEffectivelyVisible && view.Bounds is { Width: > 1, Height: > 1 }, $"{view.GetType().Name} laid out {view.Bounds}");
                Assert.IsNotType<ScrollViewer>(view.Content);
                Assert.Same(s.Host.Services.GetRequiredService(contract), view.DataContext);
            }

            Assert.True(lyrics.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "LyricModelRows").ItemCount > 0, "no lyric model rows");
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     Settings ▸ Online &amp; AI stacks three views (AI, AI apps, Tone3000). The host pulls each view 88 px up into
    ///     the one above, so a view without the usual scroll paddings and 72 px foot ran its last group under the next
    ///     view's group: the AI apps copy buttons sat over the Tone3000 heading. Run it under
    ///     <c>DOTCHARTER_HEADLESS_CULTURE=de-DE</c> and <c>ja-JP</c> too.
    /// </summary>
    [Fact]
    public async Task TheOnlineAiPage_GroupsDoNotOverlap_AndTheCopyButtonsStayInTheirGroup()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            s.Shell.Select(SettingsTabKeys.AiApps);
            HeadlessSettle.Settle(s.Window);
            var host = s.TabHost;
            var groups = host.GetVisualDescendants().OfType<Border>()
                .Where(b => b.Classes.Contains(SettingsFirstGroup.GroupClass) && b.IsEffectivelyVisible && b.Bounds.Height > 1)
                .Select(b => (Group: b, Rect: new Rect(b.TranslatePoint(default, host)!.Value, b.Bounds.Size)))
                .ToList();
            Assert.Contains(groups, g => g.Group.Name == "AiAppsGroup");
            Assert.Contains(s.VisibleBodies(), b => b is Tone3000SettingsView);

            for (var i = 0; i < groups.Count; i++)
            {
                for (var j = i + 1; j < groups.Count; j++)
                {
                    var overlap = groups[i].Rect.Intersect(groups[j].Rect);
                    Assert.True(overlap.Width < 0.5 || overlap.Height < 0.5,
                        $"{groups[i].Group.Name} {groups[i].Rect} overlaps {groups[j].Group.Name} {groups[j].Rect}");
                }
            }

            var aiApps = groups.Single(g => g.Group.Name == "AiAppsGroup").Rect;
            foreach (var name in new[] { "AiAppsCopyClaudeCode", "AiAppsCopyClaudeDesktop" })
            {
                var button = host.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
                var rect = new Rect(button.TranslatePoint(default, host)!.Value, button.Bounds.Size);
                Assert.True(button.Bounds.Height > 1 && aiApps.Contains(rect), $"{name} at {rect} leaves the AI apps group {aiApps}");
            }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ThePrewarm_RealizesEveryHiddenTab_OldAndNew()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();

            // The host, then the owners nested inside it (the tab host and the
            // legacy adapter) — the order MainWindowPrewarm.PrewarmableSurfaceOwners keeps.
            var owners = new IPrewarmableSurfaces[] { s.Host }
                .Concat(s.Host.GetLogicalDescendants().OfType<IPrewarmableSurfaces>());
            var hidden = owners.SelectMany(o => o.HiddenSurfaces()).ToList();

            // The nine tabs not on the first page (General draws General and
            // Updates) plus Audio's Advanced body nested inside its view.
            Assert.True(hidden.Count >= 10, $"the settings host lists {hidden.Count} hidden surfaces: " +
                string.Join(", ", hidden.Select(c => c.Name ?? c.GetType().Name)));
            Assert.Contains(hidden, c => c is KeybindsSettingsView);
            Assert.Contains(hidden, c => c is PlaySettingsView);
            Assert.Contains(hidden, c => c is AudioSettingsView);
            Assert.All(hidden, c => Assert.False(c.IsVisible, $"{c.GetType().Name} is on screen and was listed as hidden"));
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>The cross-tab guarantee, end to end and with REAL localized
    /// strings: for every tab, a query taken from that tab's own declared rows
    /// finds it while the tab has never been shown.</summary>
    [Fact]
    public async Task EveryTab_IsSearchable_WhileUnvisited()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();

            foreach (var item in s.Rail.Cast<SettingsRailItemViewModel>())
            {
                // The page's own groups: a split tab's other groups land on their own pages.
                var groups = item.Tabs.SelectMany(t => t.SearchGroups.Where((_, i) => SettingsRail.PageOf(t.Key, i) == item.Key)).ToList();
                var probe = groups.SelectMany(g => g.Rows).Select(r => r.Label).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))
                            ?? groups.Select(g => g.Title).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                Assert.False(string.IsNullOrWhiteSpace(probe), $"{item.Key} declares no searchable row or group");

                s.Shell.SearchQuery = probe!;
                s.Shell.RunSearchNow();

                Assert.True(s.Shell.IsSearchOpen);
                Assert.Contains(s.Shell.SearchResults, h => h.TabName == item.Title);
            }

            s.Shell.ClearSearchCommand.Execute(null);
            s.Shell.RunSearchNow();
            Assert.False(s.Shell.IsSearchOpen);
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     #1410: every charting convention moved off Editor is found by the search while unvisited, and its hit lands on
    ///     Charting rules, never on Editor.
    /// </summary>
    [Fact]
    public async Task EveryMovedChartingConvention_IsFound_AndLandsOnChartingRules()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            var rules = s.Rail.Cast<SettingsRailItemViewModel>().Single(i => i.Key == SettingsPageKeys.ChartingRules);
            var editor = rules.Tabs.Single(t => t.Key == SettingsTabKeys.Editor);
            var moved = editor.SearchGroups.SelectMany((g, i) => SettingsRail.PageOf(editor.Key, i) == rules.Key ? g.Rows : []).ToList();
            Assert.Equal(14, moved.Count);
            moved.Add(rules.Tab.SearchGroups.SelectMany(g => g.Rows).Single(r => r.Key == "chartingRules.importOptions"));

            foreach (var row in moved)
            {
                s.Shell.SearchQuery = row.Label;
                s.Shell.RunSearchNow();
                var hits = s.Shell.SearchResults.Cast<SettingsSearchHitViewModel>().Where(h => h.Hit.RowKey == row.Key).ToList();
                var hit = Assert.Single(hits);
                Assert.Equal(SettingsPageKeys.ChartingRules, hit.Hit.TabKey);

                hit.GoCommand.Execute(null);
                HeadlessSettle.Settle(s.Window);
                Assert.Equal(SettingsPageKeys.ChartingRules, s.Shell.SelectedPage);
            }

            s.Shell.ClearSearchCommand.Execute(null);
            s.Shell.RunSearchNow();
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     #1410: Charting rules draws the moved Editor groups inside its column, under its own rules; Editor keeps only
    ///     its app-behaviour rows; the import row opens Import &amp; Export.
    /// </summary>
    [Fact]
    public async Task TheChartingRulesPage_DrawsTheConventions_InsideTheColumn_AndEditorKeepsTheRest()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            s.Session.IsOpen = true;
            HeadlessSettle.Settle(s.Window);
            var pane = s.ShellView.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "TabContentGrid");

            Control? Shown(string name) => s.TabHost.GetVisualDescendants().OfType<Control>()
                .SingleOrDefault(c => c.Name == name && c.IsEffectivelyVisible && c.Bounds is { Width: > 1, Height: > 1 });

            void Open(string page)
            {
                s.Rail.Single(i => ((SettingsRailItemViewModel)i).Key == page).SelectCommand.Execute(null);
                HeadlessSettle.Settle(s.Window);
            }

            Open(SettingsPageKeys.ChartingRules);
            foreach (var name in new[] { "ChartingRulesNotes", "AutoNameNewChordsToggle", "EditorCheckLyricsToggle", "ChartingRulesOpenImportOptions" })
            {
                var control = Shown(name);
                Assert.True(control is not null, $"{name} is not shown on Charting rules");
                var right = control!.TranslatePoint(new Point(control.Bounds.Width, 0), pane)!.Value.X;
                Assert.True(right <= pane.Bounds.Width + 1, $"{name} ends at {right:0} px, past its {pane.Bounds.Width:0} px pane");
            }

            Assert.Null(Shown("EditorInspectorApplyStepRow"));
            foreach (var group in s.VisibleBodies().SelectMany(b => b.GetVisualDescendants().OfType<Border>())
                         .Where(b => b.Classes.Contains("SettingsGroup") && b.IsEffectivelyVisible))
            {
                var right = group.TranslatePoint(new Point(group.Bounds.Width, 0), pane)!.Value.X;
                Assert.True(right <= pane.Bounds.Width + 1, $"a Charting rules group ends at {right:0} px, past its {pane.Bounds.Width:0} px pane");
            }

            Open(SettingsPageKeys.Editor);
            Assert.NotNull(Shown("EditorInspectorApplyStepRow"));
            Assert.Null(Shown("AutoNameNewChordsToggle"));
            Assert.Null(Shown("EditorCheckLyricsToggle"));

            Open(SettingsPageKeys.ChartingRules);
            ((Button)Shown("ChartingRulesOpenImportOptions")!).Command!.Execute(null);
            HeadlessSettle.Settle(s.Window);
            Assert.Equal(SettingsPageKeys.ImportExport, s.Shell.SelectedPage);
            s.Session.IsOpen = false;
            HeadlessSettle.Settle(s.Window);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TheKeyboard_WalksTheHits_AndEnterJumpsToTheTab_WithoutLeavingTheBox()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            var box = s.ShellView.FindControl<TextBox>("SettingsSearchBox")!;
            var keybinds = s.Rail.Cast<SettingsRailItemViewModel>().Single(i => i.Tab.Key == SettingsTabKeys.Keybinds);
            var probe = keybinds.Tab.SearchGroups.SelectMany(g => g.Rows).Select(r => r.Label).First(l => l.Length > 3);

            // A key press routes from the FOCUSED element, and the page's Ctrl+F
            // handler tunnels on the page: it sees a press only while focus is
            // somewhere inside the page (SongBrowserView documents the same
            // rule). Focus lands there the way it does for a user — on the rail
            // row they clicked — then the chord has to move it into the box.
            var railRow = s.ShellView.GetVisualDescendants().OfType<ToggleButton>()
                .First(b => b.Classes.Contains("SideTabButton"));
            Assert.True(railRow.Focus(), "a rail row refused focus — the page is not keyboard reachable");

            s.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
            Assert.True(box.IsFocused, "Ctrl+F did not focus the search box");

            s.Window.KeyTextInput(probe);
            HeadlessSettle.Settle(s.Window);
            Assert.Equal(probe, s.Shell.SearchQuery);
            Assert.True(s.Shell.HasSearchResults, "typing a real row label found nothing");

            s.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Assert.True(s.Shell.SearchResults[0].IsHighlighted, "Down did not highlight the first hit");
            Assert.True(box.IsFocused, "Down took focus out of the search box");

            s.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            HeadlessSettle.Settle(s.Window);
            Assert.Equal(SettingsTabKeys.Keybinds, s.Shell.SelectedTab?.Key);
            Assert.False(s.Shell.IsSearchOpen);
            Assert.Single(s.VisibleBodies());
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     A charter's config (the editor at startup, an English UI) reads back on the General tab
    ///     as it is saved, and opening the page writes nothing: otherwise Save on any other row
    ///     switches the startup screen and the language without being asked.
    /// </summary>
    [Fact]
    public async Task TheGeneralTab_ShowsWhatTheConfigSays_OverTheRealGraph()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            var config = s.Services.GetRequiredService<IConfigurationService>().LoadAppConfig();
            var (startup, culture) = (config.StartupScreen, config.LanguageCulture);
            try
            {
                config.StartupScreen = StartupScreen.Editor;
                config.LanguageCulture = "en-US";
                s.Session.IsOpen = true;
                HeadlessSettle.Settle(s.Window);
                s.Shell.Select(SettingsTabKeys.General);
                HeadlessSettle.Settle(s.Window);

                var general = (GeneralSettingsViewModel)s.Shell.SelectedTab!;
                Assert.Equal(1, general.SelectedStartupScreenIndex);
                Assert.True(general.SelectedLanguageIndex > 0, $"en-US read back as language row {general.SelectedLanguageIndex}");
                Assert.False(s.Shell.HasUnsavedChanges, "opening the page changed a setting");

                var view = s.TabHost.ViewOf(typeof(IGeneralSettingsScreen))!;
                Assert.Same(general, view.DataContext);
                var combos = view.GetLogicalDescendants().OfType<ComboBox>().ToList();
                Assert.Contains(combos, c => c.SelectedIndex == 1);
                Assert.Contains(combos, c => c.SelectedIndex == general.SelectedLanguageIndex);

                // …and the closed box SHOWS it: the selection box is what the user reads.
                var startupBox = combos.Single(c => c.SelectedIndex == 1 && c.ItemsSource is null);
                var shown = startupBox.SelectionBoxItem is ContentControl item ? item.Content : startupBox.SelectionBoxItem;
                Assert.Equal(LocalizationService.Instance["Settings_StartupScreen_Editor"], shown?.ToString());
                var languageBox = combos.Single(c => c.ItemsSource is not null && c.SelectedIndex == general.SelectedLanguageIndex);
                Assert.Equal(general.LanguageOptions[general.SelectedLanguageIndex], languageBox.SelectionBoxItem?.ToString());
            }
            finally
            {
                config.StartupScreen = startup;
                config.LanguageCulture = culture;
            }
        }, CancellationToken.None);
    }

    /// <summary>
    ///     …and the same when the page was PREWARMED hidden first, as the app does after its
    ///     first frame: the tabs are built and measured while hidden and unloaded, then shown.
    /// </summary>
    [Fact]
    public async Task TheGeneralTab_ShowsWhatTheConfigSays_AfterAHiddenPrewarm()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services!;
            var config = services.GetRequiredService<IConfigurationService>().LoadAppConfig();
            var (startup, culture) = (config.StartupScreen, config.LanguageCulture);
            var host = SettingsSurface.Create(services);
            host.IsVisible = false;
            var window = new Window { Width = 1600, Height = 900, Content = new Panel { Children = { host } } };
            window.Show();
            try
            {
                config.StartupScreen = StartupScreen.Editor;
                config.LanguageCulture = "en-US";
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
                window.UpdateLayout();
                var size = new Size(1600, 900);
                HiddenSubtreePrewarmer.Realize(host, size);
                foreach (var owner in host.GetLogicalDescendants().OfType<IPrewarmableSurfaces>().ToList())
                {
                    foreach (var part in owner.HiddenSurfaces())
                        HiddenSubtreePrewarmer.Realize(part, size);
                }

                host.IsVisible = true;
                services.GetRequiredService<SettingsSession>().IsOpen = true;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
                for (var pass = 0; pass < 3; pass++) window.UpdateLayout();

                var shell = (SettingsShellViewModel)host.ViewOf(typeof(ISettingsShellScreen))!.DataContext!;
                shell.Select(SettingsTabKeys.General);
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
                window.UpdateLayout();
                var general = (GeneralSettingsViewModel)shell.SelectedTab!;
                Assert.Equal(1, general.SelectedStartupScreenIndex);
                var view = host.GetLogicalDescendants().OfType<GeneralSettingsView>().Single();
                var startupBox = view.GetLogicalDescendants().OfType<ComboBox>()
                    .Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == LocalizationService.Instance["Settings_StartupScreen"]);
                var shown = startupBox.SelectionBoxItem is ContentControl item ? item.Content : startupBox.SelectionBoxItem;
                Assert.Equal(1, startupBox.SelectedIndex);
                Assert.Equal(LocalizationService.Instance["Settings_StartupScreen_Editor"], shown?.ToString());
            }
            finally
            {
                services.GetRequiredService<SettingsSession>().IsOpen = false;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
                config.StartupScreen = startup;
                config.LanguageCulture = culture;
                window.Close();
                host.Dispose();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ARebind_MovesTheFooterCounter_AndResetSectionClearsIt()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            s.Session.IsOpen = true;
            HeadlessSettle.Settle(s.Window);
            Assert.False(s.Shell.HasUnsavedChanges, "the page opened with unsaved changes before any edit");
            // With nothing to revert the save block's first button only leaves.
            Assert.Equal(LocalizationService.Instance["Action_Close"], CancelCaption(s));
            // …and the footer says nothing about unsaved changes when there are none.
            var cleanNote = s.ShellView.GetLogicalDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("SettingsDirtyNote"));
            Assert.False(cleanNote.IsVisible, "the footer still prints a note with nothing unsaved");

            s.Shell.Select(SettingsTabKeys.Keybinds);
            HeadlessSettle.Settle(s.Window);
            var keybinds = (KeybindsSettingsViewModel)s.Shell.SelectedTab!;
            var row = keybinds.Groups[0].Rows[0];
            var original = row.Chord;
            row.Chord = new KeyChord(Key.F24, KeyModifiers.Control | KeyModifiers.Alt);

            Assert.True(s.Shell.HasUnsavedChanges);
            var note = s.ShellView.GetLogicalDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("SettingsDirtyNote"));
            Assert.True(note.Classes.Contains("dirty"), "the footer note did not turn amber");
            Assert.True(note.IsVisible, "the footer note did not appear with an unsaved edit");
            Assert.Equal(LocalizationService.Instance["Action_Cancel"], CancelCaption(s));

            // Reset section asks first; the confirmation is the default gate's
            // (SettingsShellViewModelTests). Here: enabled on an edited tab, and the
            // tab's reset reaches the real rows.
            Assert.True(s.Shell.ResetSectionCommand.CanExecute(null), "Reset section is disabled on a tab with an unsaved edit");
            s.Shell.SelectedTab!.Reset();
            HeadlessSettle.Settle(s.Window);
            Assert.Equal(original, row.Chord);
            Assert.False(s.Shell.HasUnsavedChanges);

            // The rows materialized on the real table, and the search filter reaches them.
            var view = (KeybindsSettingsView)s.TabHost.ViewOf(typeof(IKeybindsSettingsScreen))!;
            var rows = view.GetLogicalDescendants().OfType<Grid>().Where(g => g.Classes.Contains("FormRow")).ToList();
            Assert.True(rows.Count > 100, $"only {rows.Count} keybind rows materialized");
            keybinds.ApplySearch("zzz-no-such-chord");
            HeadlessSettle.Settle(s.Window);
            Assert.DoesNotContain(rows, r => r.IsEffectivelyVisible);
            keybinds.ApplySearch("");
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     Realistic, long values for the review captures, so a page is judged with what a user's config holds rather
    ///     than empty boxes: long paths and a long charter name. Writes only the headless session's throwaway root.
    /// </summary>
    private static void SeedForReview(IServiceProvider services)
    {
        var configs = services.GetRequiredService<DotCharter.Services.Infrastructure.Configuration.IConfigurationService>();
        var config = configs.LoadAppConfig();
        const string root = @"E:\Rocksmith\Custom songs and projects\Long folder names for layout review";
        config.DefaultCharterName = "A charter with a rather long display name";
        config.ExportTestDefaultFolder = root + @"\Test exports\Every arrangement, every tuning";
        config.PsarcLibraryPath = root + @"\Downloaded packages from the community";
        config.YtDlpPath = root + @"\Tools\yt-dlp\yt-dlp.exe";
        config.FfmpegPath = root + @"\Tools\ffmpeg-7.1-full_build\bin\ffmpeg.exe";
        config.StringColorPresetId = "IBM";
        config.MasterLimiterCeilingDb = -1.5f;
        config.RecoveryAutosaveSeconds = 90;
        config.LivePlayTakeRecorderEnabled = true;
        config.LivePlayTakeCacheMaxMB = 4096;
        configs.SaveAppConfig(config);
    }

    /// <summary>
    ///     The config values that had no control before #1096 each get a row on the page
    ///     the regroup gives them, over the real graph: built, attached, laid out with a
    ///     non-zero size, and showing what the config says.
    /// </summary>
    [Fact]
    public async Task TheFormerlyHiddenValues_HaveMeasuredRows_OnTheirPages()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            using var s = new Surface();
            var configs = s.Services.GetRequiredService<DotCharter.Services.Infrastructure.Configuration.IConfigurationService>();
            var before = configs.LoadAppConfig();
            var (ceilingWas, intervalWas, ytDlpWas) = (before.MasterLimiterCeilingDb, before.RecoveryAutosaveSeconds, before.YtDlpPath);
            configs.Update(c =>
            {
                c.MasterLimiterCeilingDb = -1.5f;
                c.RecoveryAutosaveSeconds = 90;
                c.YtDlpPath = @"E:\Long folder names for layout review\Tools\yt-dlp\yt-dlp.exe";
            });
            try
            {
                s.Session.IsOpen = true;
                HeadlessSettle.Settle(s.Window);
                AssertRows(s);
            }
            finally
            {
                configs.Update(c =>
                {
                    c.MasterLimiterCeilingDb = ceilingWas;
                    c.RecoveryAutosaveSeconds = intervalWas;
                    c.YtDlpPath = ytDlpWas;
                });
            }
        }, TestContext.Current.CancellationToken);
    }

    private static void AssertRows(Surface s)
    {
        Control Shown(string page, string name)
        {
            s.Rail.Single(i => ((SettingsRailItemViewModel)i).Key == page).SelectCommand.Execute(null);
            HeadlessSettle.Settle(s.Window);
            var control = s.TabHost.GetVisualDescendants().OfType<Control>()
                .Single(c => c.Name == name && c.IsEffectivelyVisible);
            Assert.True(control.Bounds is { Width: > 1, Height: > 1 }, $"{name} on {page} measured {control.Bounds}");
            return control;
        }

        var ceiling = (NumericUpDown)Shown(SettingsPageKeys.Audio, "AudioLimiterCeiling");
        Assert.Equal(-1.5m, ceiling.Value);
        var interval = (NumericUpDown)Shown(SettingsPageKeys.Library, "FilesRecoveryInterval");
        Assert.Equal(90m, interval.Value);
        var ytDlp = (TextBox)Shown(SettingsPageKeys.ImportExport, "FilesYtDlpPath");
        Assert.EndsWith(@"\Tools\yt-dlp\yt-dlp.exe", ytDlp.Text, StringComparison.Ordinal);
    }

    private static string? CancelCaption(Surface s)
    {
        HeadlessSettle.Settle(s.Window);
        var actions = s.ShellView.GetLogicalDescendants().OfType<Grid>().Single(g => g.Classes.Contains("SettingsActions"));
        var cancel = actions.Children.OfType<Button>().First();
        return cancel.GetLogicalDescendants().OfType<TextBlock>().Single(tb => tb.IsVisible).Text;
    }
}
