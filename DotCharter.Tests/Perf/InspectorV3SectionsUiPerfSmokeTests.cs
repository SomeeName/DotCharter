using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1517, the v3 Song, Lyrics, Issues and Annotations areas inside the real Inspector, on both docks over a seeded
///     chart: each area shows (and the classic tab does not) while a v2 layout is picked, measures non-zero, and a list
///     area's detail stands in its card: beside its list on the bottom dock, under the list on the tall side dock (#1543).
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3SectionsUiPerfSmokeTests
{
    public static TheoryData<string, InspectorDock> Areas() => new()
    {
        { "SongV3", InspectorDock.Bottom }, { "SongV3", InspectorDock.Side },
        { "LyricsV3", InspectorDock.Bottom }, { "LyricsV3", InspectorDock.Side },
        { "IssuesV3", InspectorDock.Bottom }, { "IssuesV3", InspectorDock.Side },
        { "AnnotationsV3", InspectorDock.Bottom }, { "AnnotationsV3", InspectorDock.Side }
    };

    [Theory]
    [MemberData(nameof(Areas))]
    public async Task EachArea_ShowsOnBothDocks_MeasuresNonZero_AndPlacesItsDetail(string area, InspectorDock dock) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            HeadlessIssuePass.Refresh(vm);
            var (width, height) = dock == InspectorDock.Bottom ? (600, 524) : (460, 795);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = area switch
                {
                    "SongV3" => InspectorViewModel.SongTabIndex,
                    "LyricsV3" => InspectorViewModel.LyricsTabIndex,
                    "IssuesV3" => InspectorViewModel.IssuesTabIndex,
                    _ => 5 // Annotations: the tab after Issues on the rail (InspectorView.axaml)
                };
                HeadlessSettle.Settle(window);

                var shown = view.GetVisualDescendants().OfType<UserControl>().Single(c => c.Name == area);
                Assert.True(shown.IsEffectivelyVisible, $"{area} is hidden on the {dock} dock");
                Assert.True(shown.Bounds is { Width: > 1, Height: > 1 }, $"{area} measured {shown.Bounds} on the {dock} dock");
                var classic = shown.GetVisualParent()!.GetVisualChildren().OfType<Control>().Where(c => !ReferenceEquals(c, shown));
                Assert.All(classic, c => Assert.False(c.IsVisible, $"the classic {c.GetType().Name} shows beside {area}"));

                var (detail, beside) = shown switch
                {
                    InspectorV3SongView song => ((Control)song.Detail, song.IsBeside),
                    InspectorV3IssuesView issues => (issues.Detail, issues.IsBeside),
                    InspectorV3AnnotationsView annotations => (annotations.Detail, annotations.IsBeside),
                    _ => (null, false)
                };
                if (detail is null)
                {
                    var sections = shown.GetVisualDescendants().OfType<DotCharter.UI.Controls.InspectorV3.InspectorV3Section>().ToList();
                    Assert.Equal(3, sections.Count);
                    Assert.All(sections, s => Assert.True(s.Bounds is { Width: > 1, Height: > 1 }, $"{s.Name} measured {s.Bounds}"));
                    return;
                }

                Assert.Equal(dock == InspectorDock.Bottom, beside);
                Assert.True(detail.IsEffectivelyVisible && detail.Bounds is { Width: > 1, Height: > 1 },
                    $"{area}'s detail measured {detail.Bounds} on the {dock} dock");
                var host = detail.FindAncestorOfType<ContentControl>();
                // Both docks here have room for the card: beside the list on the bottom dock, under it on the side (#1543).
                Assert.True(host?.Name?.EndsWith("BesideHost", StringComparison.Ordinal) == true, $"{area}'s detail stands in {host?.Name}");
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>
    ///     With I43 findings ignored, the Issues area's export box warns that DLC Builder still reports them, the
    ///     Ignored chip carries the count, an ignored line says who ignored it and when, and the Export readiness section
    ///     on the Sound tab warns too; each measures non-zero on both docks.
    /// </summary>
    [Theory]
    [InlineData(InspectorDock.Bottom)]
    [InlineData(InspectorDock.Side)]
    public async Task IgnoredFindings_ShowTheirCount_WhoAndWhen_AndTheDlcBuilderWarning(InspectorDock dock) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var level = InspectorCaptureFixture.Seed(state);
            InspectorCaptureFixture.MakeSlideFingerChanges(level);
            HeadlessIssuePass.Refresh(vm);
            var slides = vm.Issues.Items.Where(i => i.Code == "I43").ToList();
            Assert.NotEmpty(slides);
            foreach (var slide in slides) vm.Issues.IgnoreIssue(slide);
            HeadlessIssuePass.Await(vm.Issues);
            var (width, height) = dock == InspectorDock.Bottom ? (600, 524) : (460, 795);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.IssuesTabIndex;
                HeadlessSettle.Settle(window);
                var area = view.GetVisualDescendants().OfType<InspectorV3IssuesView>().Single();

                if (area.IsCompact)
                {
                    // A short panel folds the export box to badges (#1543): the warning is a badge, and the badge opens the box.
                    AssertMeasured(area, "V3IssuesDlcBuilderBadge", dock);
                    var badge = area.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "V3IssuesDlcBuilderBadge");
                    Assert.Contains(badge.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == slides.Count.ToString(CultureInfo.CurrentCulture));
                    badge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    HeadlessSettle.Settle(window);
                }

                AssertMeasured(area, "V3IssuesDlcBuilderIgnored", dock);
                var chip = area.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "V3IssuesIgnoredChip");
                Assert.Equal(vm.Issues.V3.IgnoredCaption, chip.Content);
                Assert.Contains(slides.Count.ToString(CultureInfo.CurrentCulture), vm.Issues.V3.IgnoredCaption, StringComparison.Ordinal);
                Assert.DoesNotContain(area.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "V3IssueIgnoredBy" && t.IsEffectivelyVisible);

                vm.Issues.V3.Chip = IssueChip.Ignored;
                HeadlessIssuePass.Await(vm.Issues);
                HeadlessSettle.Settle(window);
                AssertMeasured(area, "V3IssueIgnoredBy", dock);

                vm.Issues.V3.Chip = IssueChip.All;
                vm.SelectedTabIndex = 0;
                HeadlessSettle.Settle(window);
                AssertMeasured(view, "V3ReadinessDlcBuilderIgnored", dock);
            }
            finally
            {
                vm.Issues.V3.Chip = IssueChip.All;
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>
    ///     #1569: the finding's detail has a reason box (measured, for a warning not yet ignored), and an ignore made
    ///     with a reason shows it under who and when on the ignored row.
    /// </summary>
    [Fact]
    public async Task IgnoreReason_HasABox_AndShowsOnTheIgnoredRow() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var level = InspectorCaptureFixture.Seed(state);
            InspectorCaptureFixture.MakeSlideFingerChanges(level);
            HeadlessIssuePass.Refresh(vm);
            var slides = vm.Issues.Items.Where(i => i.Code == "I43").ToList();
            Assert.True(slides.Count > 1);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(460, 795, view);
            try
            {
                layouts.SetDock(InspectorDock.Side);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.IssuesTabIndex;
                HeadlessSettle.Settle(window);
                var v3 = vm.Issues.V3;
                HeadlessIssuePass.Await(vm.Issues);
                HeadlessSettle.Settle(window);
                v3.Current = v3.Lines.First(l => l.Row is { IsIgnored: false, HasIgnore: true });
                HeadlessSettle.Settle(window);
                Assert.True(v3.CanGiveReason);
                AssertMeasured(view, "V3IssueIgnoreReason", InspectorDock.Side);
                SaveReview(window, "a-empty-reason-box");

                const string longReason = "the tab has this run, and the slide is played from the open string by the original recording, "
                    + "so the engraved fret is correct even though the finger change looks odd on the page";
                vm.Issues.IgnoreReason = longReason;
                HeadlessSettle.Settle(window);
                Assert.True(v3.CanGiveReason, "typing a reason kept the finding selected: " + v3.Current?.Message);
                SaveReview(window, "b-long-reason-typed");
                vm.Issues.IgnoreIssue(slides[0]);
                HeadlessIssuePass.Await(vm.Issues);
                v3.Chip = IssueChip.Ignored;
                HeadlessIssuePass.Await(vm.Issues);
                HeadlessSettle.Settle(window);
                var shown = v3.Lines.Single(l => l.HasIgnoredBy);
                Assert.Contains("the tab has this run", shown.IgnoredBy, StringComparison.Ordinal);
                AssertMeasured(view, "V3IssueIgnoredBy", InspectorDock.Side);
                SaveReview(window, "c-ignored-row-long-reason");
            }
            finally
            {
                vm.Issues.V3.Chip = IssueChip.All;
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>Review PNG for the PR (#1569): written to the temp folder, never asserted on.</summary>
    private static void SaveReview(Window window, string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dc-1569");
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
    }

    private static void AssertMeasured(Control root, string name, InspectorDock dock)
    {
        var shown = root.GetVisualDescendants().OfType<Control>().Where(c => c.Name == name && c.IsEffectivelyVisible).ToList();
        Assert.True(shown.Count > 0, $"no visible {name} on the {dock} dock");
        Assert.All(shown, c => Assert.True(c.Bounds is { Width: > 1, Height: > 1 }, $"{name} measured {c.Bounds} on the {dock} dock"));
    }

    [Fact]
    public async Task IssuesChips_FilterTheFindings_AndTheIgnoredChipShowsTheIgnoredOnes() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            try
            {
                InspectorCaptureFixture.Seed(state);
                // The list follows the findings while the Issues tab is the one shown, as the v3 area is.
                vm.SelectedTabIndex = InspectorViewModel.IssuesTabIndex;
                HeadlessIssuePass.Refresh(vm);
                vm.ExportReadiness.RefreshChartReport();
                AwaitTask(vm.ExportReadiness.ProjectReportPending);
                var issues = vm.Issues.V3;
                issues.Rebuild();
                List<IssuesV3Line> Findings() => [.. issues.Lines.Where(l => l.IsFinding)];

                var all = Findings();
                Assert.True(all.Count > 0, $"no findings: items {vm.Issues.Items.Count}, rows {vm.Issues.Rows.Items.Count}, count {vm.Issues.IssueCount}, lines {issues.Lines.Count}, arrangement {state.ActiveArrangement?.Name}");
                Assert.Equal(vm.Issues.Rows.Items.Count(r => !r.IsMember && !r.IsIgnored), all.Count);
                Assert.Equal(all.Count(l => l.IsBlocking), issues.BlockingCount);

                issues.Chip = IssueChip.Blocking;
                Assert.All(Findings(), l => Assert.True(l.IsBlocking));
                Assert.Equal(issues.BlockingCount, Findings().Count);
                issues.Chip = IssueChip.Warnings;
                Assert.All(Findings(), l => Assert.False(l.IsBlocking));
                Assert.Equal(all.Count - issues.BlockingCount, Findings().Count);
                issues.Chip = IssueChip.AutoFixable;
                Assert.All(Findings(), l => Assert.True(l.Row!.HasFix));
                Assert.Equal(all.Count(l => l.Row!.HasFix), Findings().Count);

                // Ignore one, then the Ignored chip lists it, and leaving the chip puts the tab's own switch back.
                var ignorable = all.Select(l => l.Row!).First(r => r is { HasIgnore: true, IsGroup: false });
                vm.Issues.IgnoreIssue(ignorable.Issue);
                HeadlessIssuePass.Await(vm.Issues);
                Assert.False(vm.Issues.ShowIgnoredIssues);
                issues.Chip = IssueChip.Ignored;
                HeadlessIssuePass.Await(vm.Issues);
                Assert.True(vm.Issues.ShowIgnoredIssues);
                // Each pass builds its findings anew, so the ignored one is found by what it says.
                bool IsIgnoredOne(IssuesV3Line l) => l.Code == ignorable.Issue.Code && l.Message == ignorable.Message && l.Tail == ignorable.Stamp;
                Assert.Contains(Findings(), IsIgnoredOne);
                Assert.All(Findings(), l => Assert.True(l.Row!.IsIgnored));
                issues.Chip = IssueChip.All;
                HeadlessIssuePass.Await(vm.Issues);
                Assert.False(vm.Issues.ShowIgnoredIssues);
                Assert.DoesNotContain(Findings(), IsIgnoredOne);

                // The whole project lists the whole-project check's findings.
                issues.IsProject = true;
                AwaitTask(vm.ExportReadiness.ProjectReportPending);
                Assert.All(Findings(), l => Assert.NotNull(l.Project));
                Assert.Equal(vm.ExportReadiness.ProjectFindings.Items.Count, Findings().Count);
                issues.IsProject = false;
            }
            finally
            {
                vm.SelectedTabIndex = 0;
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    [Fact]
    public async Task LyricsSteps_SayWhereTheRawTextTheSyllablesAndThePickedSyllableStand() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            try
            {
                InspectorCaptureFixture.Seed(state);
                // The editor picks the vocal track when a project opens; the seed only sets the project.
                services.GetRequiredService<ChartEditorViewModel>().ActiveVocalTrack = state.ActiveProject!.VocalTracks[0];
                vm.SelectedTabIndex = InspectorViewModel.LyricsTabIndex;
                var lyrics = vm.Lyrics.V3;
                lyrics.Lyrics.Syllables.Refresh();
                var total = lyrics.Lyrics.Syllables.TotalCount;
                Assert.True(total > 1, $"the seeded chart has no syllables: tracks {state.ActiveProject?.VocalTracks.Count}, rows {lyrics.Lyrics.Syllables.Rows.Count}");
                // The words follow the swept culture, so the count is what is checked.
                Assert.Contains(total.ToString(CultureInfo.InvariantCulture), lyrics.HeadText, StringComparison.Ordinal);
                Assert.Equal(lyrics.HeadText, lyrics.ReviewSummary);

                lyrics.Lyrics.RawLyrics = "";
                var noneSet = lyrics.RawSummary;
                Assert.False(string.IsNullOrEmpty(noneSet));
                Assert.False(lyrics.HasRawText);
                lyrics.Lyrics.RawLyrics = "first line\n\nsecond line";
                Assert.Contains("2", lyrics.RawSummary, StringComparison.Ordinal);
                Assert.NotEqual(noneSet, lyrics.RawSummary);
                Assert.True(lyrics.HasRawText);

                lyrics.Lyrics.Syllables.FilterIndex = LyricSyllableList.ShowAll;
                Assert.True(lyrics.IsShowingAll);
                lyrics.Lyrics.Syllables.SelectedRow = lyrics.Lyrics.Syllables.Rows[1];
                Dispatcher.UIThread.RunJobs();
                Assert.True(lyrics.Lyrics.HasSelectedLyric);
                Assert.Equal(lyrics.Lyrics.SelectedLyricText, lyrics.EditSummary);
                lyrics.Lyrics.Syllables.FilterIndex = LyricSyllableList.ShowNeedsReview;
                Assert.True(lyrics.IsShowingUnreviewed);
            }
            finally
            {
                vm.Lyrics.RawLyrics = "";
                vm.Lyrics.Syllables.FilterIndex = LyricSyllableList.ShowAll;
                vm.SelectedTabIndex = 0;
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    [Fact]
    public async Task IssuesDetail_FollowsTheCurrentLine_AcrossRecycledRowsAndDockSwitches() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(460, 795, view);
            try
            {
                // Each dock keeps its own layout, and an earlier class in the same process can leave the bottom dock on Classic,
                // which hides the v3 Issues area there: pick a v2 layout on both docks.
                foreach (var dock in new[] { InspectorDock.Bottom, InspectorDock.Side })
                {
                    layouts.SetDock(dock);
                    layouts.Selected = layouts.Options.First(o => o.Key == "A");
                }

                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.IssuesTabIndex;
                HeadlessIssuePass.Refresh(vm);
                HeadlessSettle.Settle(window);
                var area = view.GetVisualDescendants().OfType<InspectorV3IssuesView>().Single();
                var findings = vm.Issues.V3.Lines.Where(l => l.IsFinding).ToList();
                Assert.True(findings.Count > 30, $"the seeded chart has only {findings.Count} findings; the list must scroll to recycle rows");

                // Far down (its row realized, the first ones recycled), back to the top, then each dock in turn, each
                // followed by a fresh check: the one detail moves every time, never left behind in a row the list put away.
                foreach (var (line, dock) in new[]
                         {
                             (findings[^1], InspectorDock.Side), (findings[0], InspectorDock.Side), (findings[1], InspectorDock.Bottom),
                             (findings[^2], InspectorDock.Side)
                         })
                {
                    layouts.SetDock(dock);
                    Assert.True(layouts.IsV2, $"the {dock} dock shows Classic, so the v3 Issues area is hidden");
                    vm.Issues.V3.Current = line;
                    HeadlessSettle.Settle(window);
                    // A fresh pass builds every line anew, so the list hands the current one a new row.
                    HeadlessIssuePass.Refresh(vm);
                    HeadlessSettle.Settle(window);
                    Assert.True(area.Detail.IsEffectivelyVisible && area.Detail.Bounds is { Width: > 1, Height: > 1 },
                        $"the detail measured {area.Detail.Bounds} (shown: {area.Detail.IsEffectivelyVisible}) for line {findings.IndexOf(line)} on the {dock} dock");
                }
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    [Fact]
    public async Task SongDetail_MovesBetweenRecycledRows_WhenTheListSwitchesOnTheSideDock() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(460, 795, view);
            var places = vm.SongOverview.Places;
            try
            {
                layouts.SetDock(InspectorDock.Side);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.SongTabIndex;
                HeadlessSettle.Settle(window);
                var area = view.GetVisualDescendants().OfType<InspectorV3SongView>().Single();

                // Sections, Tones, Phrases and back: each switch hands the list new lines in rows it reuses, and the one
                // detail must move to the new current line, never be added while a reused row still holds it.
                foreach (var tab in new[] { 0, 1, 2, 0, 1 })
                {
                    places.Tab = tab;
                    HeadlessSettle.Settle(window);
                    if (places.Current is null) continue;
                    Assert.True(area.Detail.IsEffectivelyVisible && area.Detail.Bounds is { Width: > 1, Height: > 1 },
                        $"the detail measured {area.Detail.Bounds} on list {tab}");
                }
            }
            finally
            {
                places.Tab = 0;
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>Review finding 17: before any whole-project check, Issues files the findings the export refuses under Blocking, as Export readiness counts them.</summary>
    [Fact]
    public async Task IssuesBlocking_AgreesWithExportReadiness_BeforeAnyExportCheck() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(600, 524, view);
            try
            {
                layouts.SetDock(InspectorDock.Bottom);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.IssuesTabIndex;
                HeadlessIssuePass.Refresh(vm);
                HeadlessSettle.Settle(window);
                vm.Queue.Refresh();
                var issues = vm.Issues.V3;
                Assert.True(vm.Queue.BlocksExportCount > 0, "the seeded chart has no sound that blocks the export; the check needs one");
                var findings = issues.Lines.Where(l => l.IsFinding).ToList();
                Assert.True(issues.IsExportBlocked, $"Readiness counts {vm.Queue.BlocksExportCount} blocking sounds, Issues says nothing blocks the export "
                    + $"(codes {string.Join(",", findings.Select(l => l.Code).Distinct())})");
                Assert.All(findings.Where(l => l.Row is { } row && InspectorIssueFieldMap.BlocksExport(row.Issue.Type)),
                    l => Assert.True(l.IsBlocking, $"{l.Code} blocks the export but is filed under Warnings"));
                Assert.Equal(findings.Count(l => l.IsBlocking), issues.BlockingCount);

                // Review finding 21: the detail of a blocking finding on a chord carries the "Blocks the export" tag and
                // says which sound it is: "Sound 10 of 240 · chord Am · arrangement Lead".
                var onChord = findings.First(l => l.IsBlocking && l.Row?.Issue.Chord is not null);
                issues.Current = onChord;
                HeadlessSettle.Settle(window);
                var chord = onChord.Row!.Issue.Chord!;
                var level = state.ActiveArrangement!.Levels.Single(l => l.Chords.Contains(chord));
                var index = level.Notes.Count(n => n.Position < chord.Position) + level.Chords.Count(c => c.Position < chord.Position) + 1;
                var localization = DotCharter.Localization.LocalizationService.Instance;
                var name = state.ActiveArrangement.ChordTemplates.FirstOrDefault(t => t.Id == chord.TemplateId)?.Name ?? "";
                var kind = name.Length > 0 ? localization.Format("InspectorV3_Issues_WhereChord", name) : localization["InspectorV3_Issues_WhereChordUnnamed"];
                Assert.Equal(localization.Format("InspectorV3_Issues_WhereSound", index, level.Notes.Count + level.Chords.Count, kind, state.ActiveArrangement.Name),
                    issues.Where);
                var area = view.GetVisualDescendants().OfType<InspectorV3IssuesView>().Single();
                var tag = area.Detail.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == localization["InspectorV3_Issues_BlocksExport"]);
                Assert.True(tag.IsEffectivelyVisible && tag.Bounds.Width > 1, "the blocking finding's detail has no \"Blocks the export\" tag");
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>Review finding 11: with four tones on a narrow dock, "Switch to" wraps its segments and every name shows whole.</summary>
    [Theory]
    [InlineData(InspectorDock.Side, 460, 795)]
    [InlineData(InspectorDock.Bottom, 600, 524)]
    public async Task SongSwitchTo_ShowsEveryToneNameWhole_WithFourTones(InspectorDock dock, int width, int height) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            string[] names = ["Overdriven crunch", "Clean arpeggio", "Clean chorus", "Bass boost"];
            var changes = state.ActiveArrangement!.ToneChanges;
            for (var i = 0; i < changes.Count; i++) changes[i].ToneName = names[i % names.Length];
            foreach (var name in names) state.ActiveProject!.ToneDefinitions.Add(new ToneDefinition { Key = name, Name = name, Json = "{}" });
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            var places = vm.SongOverview.Places;
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.SongTabIndex;
                vm.SongOverview.TonesPanel.Refresh();
                places.Rebuild();
                places.Tab = 1;
                HeadlessSettle.Settle(window);
                HeadlessSettle.Settle(window);
                Assert.Equal(names.Length, places.ToneChoices.Count);

                var detail = view.GetVisualDescendants().OfType<InspectorV3SongView>().Single().Detail;
                var buttons = detail.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is SongToneChoice).ToList();
                Assert.Equal(names.Length, buttons.Count);
                foreach (var button in buttons)
                {
                    var text = button.GetVisualDescendants().OfType<TextBlock>().Single();
                    var full = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                    full.Measure(Avalonia.Size.Infinity);
                    Assert.True(text.Bounds.Width + 0.5 >= full.DesiredSize.Width,
                        $"'{text.Text}' is cut to {text.Bounds.Width} of {full.DesiredSize.Width} px on the {dock} dock");
                }
            }
            finally
            {
                places.Tab = 0;
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>Pumps the UI thread until <paramref name="task" /> lands; 60 s is a deadlock detector, not a budget.</summary>
    private static void AwaitTask(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "the check did not land in 60 s (the box was starved)");
        Dispatcher.UIThread.RunJobs();
    }
}
