using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.UI.Views.Editor;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf.InspectorCapture;

/// <summary>
///     #1517's review captures: the real <see cref="InspectorView" /> in an Inspector v2 layout over a real project, to put
///     next to the v3 design file at the same size. Opt-in: <c>DOTCHARTER_INSPECTOR_V3_CAPTURE=1</c>,
///     <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> and <c>DOTCHARTER_INSPECTOR_V3_PROJECT</c> (a .dcproj; it is copied first and
///     never written). <c>DOTCHARTER_INSPECTOR_V3_LAYOUTS</c> lists dock/key pairs (<c>Bottom-A,Side-B</c>, default
///     <c>Bottom-A</c>), <c>DOTCHARTER_INSPECTOR_CAPTURE_SIZES</c> the sizes (default 600x524) and
///     <c>DOTCHARTER_INSPECTOR_V3_SELECTIONS</c> what is selected (<c>chord,note,nothing,several</c>, <c>shapes</c> for the Chord area, <c>chord-scrolled</c> (the page scrolled down on one chord, then the next chord picked), <c>mixer-stems</c>, <c>mixer-stems12</c> (twelve stems), <c>mixer-eq</c>, <c>mixer-chart</c>, <c>riffs</c>, or an area: <c>song,song-tones,song-phrases,lyrics,issues,annot</c>; <c>issues-ignored</c> and <c>issues-ignored-open</c> ignore findings first and show the Ignored chip off and on; default chord). The PNGs land in
///     <c>DOTCHARTER_INSPECTOR_CAPTURE_OUT</c> as <c>app-&lt;dock&gt;-&lt;key&gt;-&lt;selection&gt;-&lt;W&gt;x&lt;H&gt;-&lt;culture&gt;.png</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3CaptureUiPerfSmokeTests
{
    private static bool Enabled =>
        Environment.GetEnvironmentVariable("DOTCHARTER_INSPECTOR_V3_CAPTURE") == "1" && UiSweepRunner.CaptureEnabled;

    [Fact]
    public async Task CaptureTheV2Layouts_OverARealProject() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            Assert.SkipUnless(Enabled, "review capture; set DOTCHARTER_INSPECTOR_V3_CAPTURE=1, DOTCHARTER_UI_SWEEP_DUMP=1 and DOTCHARTER_INSPECTOR_V3_PROJECT");
            var source = Environment.GetEnvironmentVariable("DOTCHARTER_INSPECTOR_V3_PROJECT") ?? "";
            Assert.SkipUnless(File.Exists(source), $"no project at '{source}'");
            var copy = Path.Combine(Path.GetTempPath(), "dc-v3-capture-" + Guid.NewGuid().ToString("N"), "project.dcproj");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(source, copy);
            var project = new RscpChartSerializer().Load(copy);
            SeedAnnotations(project);

            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var selection = services.GetRequiredService<ISelectionService>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var culture = HeadlessSessionFixture.SweptCulture;
            try
            {
                state.ActiveProject = project;
                state.ActiveArrangement = project.Arrangements[0];
                var level = project.Arrangements[0].Levels.OrderByDescending(l => l.Chords.Count).First();
                foreach (var (width, height) in Sizes())
                {
                    var view = new InspectorView { DataContext = vm };
                    var window = InspectorCaptureFixture.NewWindow(width, height, view);
                    window.Show();
                    try
                    {
                        foreach (var (dock, key) in Layouts())
                        {
                            layouts.SetDock(dock);
                            layouts.Selected = layouts.Options.Single(o => o.Key == key);
                            foreach (var pick in Selections())
                            {
                                selection.ClearSelections();
                                vm.SelectedTabIndex = 0;
                                var area = AreaOf(pick);
                                Select(selection, level, pick is "shapes" or "chord-scrolled" || area is not null || MixerSectionOf(pick) is not null ? "chord" : pick, () => vm.SoundV2.Sound.Findings.Count > 0);
                                if (pick == "chord-scrolled") ScrollThenNextChord(window, view, selection, level);
                                if (pick == "shapes") vm.SelectedTabIndex = DotCharter.UI.ViewModels.Editor.InspectorViewModel.ChordShapesTabIndex;
                                // Capturing riffs selects runs of the chart, which turns the inspector to Sound: seed before the area opens.
                                if (pick == "riffs") InspectorCaptureFixture.SeedRiffs(vm, selection, level);
                                if (area is var (tab, songTab))
                                {
                                    vm.SelectedTabIndex = tab;
                                    vm.SongOverview.Places.Tab = songTab;
                                }
                                if (pick.StartsWith("issues", StringComparison.Ordinal)) AwaitChecks(vm);
                                if (pick.StartsWith("issues-ignored", StringComparison.Ordinal)) IgnoreFindings(vm, project, pick.EndsWith("-open", StringComparison.Ordinal));
                                if (MixerSectionOf(pick) is { } mixer)
                                {
                                    vm.SelectedTabIndex = DotCharter.UI.ViewModels.Editor.InspectorViewModel.MixerTabIndex;
                                    vm.MixerSections.ChooseCommand.Execute(mixer);
                                }
                                var stems = pick == "mixer-stems12" ? AddStems(vm, 12) : [];
                                vm.Queue.Refresh();
                                HeadlessSettle.Settle(window);
                                window.FocusManager?.Focus(null);
                                HeadlessSettle.Settle(window);
                                var name = $"app-{dock.ToString().ToLowerInvariant()}-{key}-{pick}-{width:0}x{height:0}-{culture}";
                                InspectorCaptureFixture.Save(window, "", name);
                                foreach (var stem in stems) vm.MixerSections.V3!.RecordingRows.Remove(stem);
                                if (pick.StartsWith("issues-ignored", StringComparison.Ordinal)) vm.Issues.V3.Chip = DotCharter.UI.ViewModels.Editor.Inspector.IssueChip.All;
                            }
                        }
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            }
            finally
            {
                selection.ClearSelections();
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>The rail area a pick opens (song, song-tones, song-phrases, lyrics, issues, annot) and the Song list it shows; null for a selection.</summary>
    private static (int Tab, int SongTab)? AreaOf(string pick) => pick switch
    {
        "song" => (2, 0),
        "song-tones" => (2, 1),
        "song-phrases" => (2, 2),
        "lyrics" => (3, 0),
        "issues" or "issues-ignored" or "issues-ignored-open" => (4, 0),
        "annot" => (5, 0),
        "riffs" => (DotCharter.UI.ViewModels.Editor.InspectorViewModel.RiffLibraryTabIndex, 0),
        _ => null
    };

    /// <summary>Selects what <paramref name="pick" /> names. A chord is the first full one with a finding, as the design shows.</summary>
    private static void Select(ISelectionService selection, ChartLevel level, string pick, Func<bool> hasFinding)
    {
        var chords = level.Chords.Where(c => c.ChordNotes.Count >= 3).ToList();
        var chord = chords.Skip(9).FirstOrDefault() ?? level.Chords.First();
        switch (pick)
        {
            case "chord":
                foreach (var candidate in chords)
                {
                    selection.ClearSelections();
                    selection.SelectedChords.Add(candidate);
                    if (hasFinding()) return;
                }
                ShiftAnchorOffChord(level, chord);
                selection.ClearSelections();
                selection.SelectedChords.Add(chord);
                break;
            case "note":
                selection.SelectedNotes.Add(level.Notes.Skip(9).First(n => n.Fret > 0));
                break;
            case "several":
                selection.SelectedChords.Add(chord);
                selection.SelectedNotes.Add(level.Notes.First());
                break;
        }
    }

    /// <summary>
    ///     When no chord of the (copied) project has a finding, moves the anchor at <paramref name="chord" /> one fret above
    ///     its lowest fret, so the capture shows the findings the design draws. Only the in-memory copy changes.
    /// </summary>
    private static void ShiftAnchorOffChord(ChartLevel level, Chord chord)
    {
        var lowest = chord.ChordNotes.Where(n => n.Fret > 0).Select(n => n.Fret).DefaultIfEmpty(1).Min();
        var here = level.Anchors.FirstOrDefault(a => a.Position == chord.Position);
        if (here is not null)
        {
            here.Fret = lowest + 1;
            return;
        }
        var index = level.Anchors.TakeWhile(a => a.Position < chord.Position).Count();
        level.Anchors.Insert(index, new FretAnchor(chord.Position, lowest + 1));
    }

    private static IEnumerable<(double Width, double Height)> Sizes() =>
        Environment.GetEnvironmentVariable("DOTCHARTER_INSPECTOR_CAPTURE_SIZES") is { Length: > 0 }
            ? InspectorCaptureFixture.Sizes
            : [(600, 524)];

    private static IEnumerable<(InspectorDock Dock, string Key)> Layouts() =>
        (Environment.GetEnvironmentVariable("DOTCHARTER_INSPECTOR_V3_LAYOUTS") is { Length: > 0 } list ? list : "Bottom-A")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(p => p.Split('-'))
        .Select(p => (Enum.Parse<InspectorDock>(p[0], ignoreCase: true), p[1]));

    /// <summary>The Mixer tab a pick opens: <c>mixer-stems</c>, <c>mixer-eq</c> or <c>mixer-chart</c>.</summary>
    private static DotCharter.UI.ViewModels.Editor.Inspector.MixerSection? MixerSectionOf(string pick) => pick switch
    {
        "mixer-stems" or "mixer-stems12" => DotCharter.UI.ViewModels.Editor.Inspector.MixerSection.Stems,
        "mixer-eq" => DotCharter.UI.ViewModels.Editor.Inspector.MixerSection.Eq,
        "mixer-chart" => DotCharter.UI.ViewModels.Editor.Inspector.MixerSection.Midi,
        _ => null
    };

    /// <summary>Scrolls the Sound page 160 px down on the selected chord, then picks the next full chord, as the owner did.</summary>
    private static void ScrollThenNextChord(Window window, InspectorView view, ISelectionService selection, ChartLevel level)
    {
        HeadlessSettle.Settle(window);
        var page = view.GetVisualDescendants().OfType<DotCharter.UI.Views.Editor.InspectorV2.InspectorV2Host>().Single().GetVisualDescendants()
            .OfType<ScrollViewer>().FirstOrDefault(s => s.IsEffectivelyVisible && s.TemplatedParent is null && s.Extent.Height > s.Viewport.Height);
        page?.Offset = new Avalonia.Vector(0, Math.Min(160, page.Extent.Height - page.Viewport.Height));
        HeadlessSettle.Settle(window);
        var current = selection.SelectedChords.First();
        var next = level.Chords.Where(c => c.ChordNotes.Count >= 3 && c.Position > current.Position).OrderBy(c => c.Position).First();
        selection.ClearSelections();
        selection.SelectedChords.Add(next);
    }

    /// <summary>Puts <paramref name="count" /> stem rows under the Recording group, as a song separated into that many stems shows them.</summary>
    private static List<DotCharter.UI.ViewModels.Editor.Inspector.MixerV3Channel> AddStems(DotCharter.UI.ViewModels.Editor.InspectorViewModel vm, int count)
    {
        string[] names = ["Original", "Bass", "Drums", "Other", "Vocals", "Lead", "Rhythm", "Piano", "Crowd", "Guitar", "Keys", "Strings"];
        var added = names.Take(count).Select(n => DotCharter.UI.ViewModels.Editor.Inspector.MixerV3Channel.Stem(
            new DotCharter.UI.ViewModels.Editor.StemTrackViewModel(new FakeAudioPlaybackService(), new Stem { Name = n, Volume = 1 },
                DotCharter.Localization.LocalizationService.Instance))).ToList();
        foreach (var stem in added) vm.MixerSections.V3!.RecordingRows.Add(stem);
        return added;
    }

    private static IEnumerable<string> Selections() =>
        (Environment.GetEnvironmentVariable("DOTCHARTER_INSPECTOR_V3_SELECTIONS") is { Length: > 0 } list ? list : "chord")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The design's six annotations, one resolved, when the project has none: an empty list hides the list's layout.</summary>
    private static void SeedAnnotations(ChartProject project)
    {
        if (project.Annotations.Count > 0) return;
        (double Ms, string Text, bool Resolved)[] notes =
        [
            (4000, "Check the bend release here - the original drops a quarter tone before the slide into the chorus", false),
            (13500, "Re-time the chorus phrase against the drums", false),
            (23000, "Harmonics at fret 12 sound flat, check the tuning", false),
            (32500, "Verse 2 riff matches verse 1, copy the fingering", true),
            (42000, "Tone change for the solo", false),
            (51500, "Mark", false)
        ];
        foreach (var (ms, text, resolved) in notes) project.Annotations.Add(new ChartAnnotation { TimeMs = ms, Text = text, Resolved = resolved });
    }

    /// <summary>Waits for the Issues tab's pass and the whole-project check its activation started, so the capture shows their findings.</summary>
    /// <summary>
    ///     The ignored-findings capture: on the copy, the arrangement's I43 findings ignored over MCP (a slide that needs a finger change is
    ///     made first when the chart has none; entries the project already holds stay as they are, from an older file with
    ///     no who and when) and three other warnings ignored by the charter, then the Ignored chip set.
    /// </summary>
    private static void IgnoreFindings(DotCharter.UI.ViewModels.Editor.InspectorViewModel vm, ChartProject project, bool open)
    {
        if (!project.IgnoredFindings.Any(f => f.By != DotCharter.Core.Domain.Validation.IgnoredFindingSource.Unknown))
        {
            if (!vm.Issues.Items.Any(i => i.Code == "I43") && vm.Issues.IgnoredIssueCount == 0)
                InspectorCaptureFixture.MakeSlideFingerChanges(project.Arrangements[0].Levels.OrderByDescending(l => l.Notes.Count).First());
            vm.Issues.RecomputeIssues();
            AwaitChecks(vm);
            var at = new DateTimeOffset(2026, 12, 10, 13, 2, 0, TimeSpan.Zero);
            foreach (var slide in vm.Issues.Items.Where(i => i.Code == "I43").ToList())
                project.IgnoredFindings.Add(FindingIgnores.EntryFor(slide, project, DotCharter.Core.Domain.Validation.IgnoredFindingSource.Mcp, at));
            foreach (var warning in vm.Issues.Items.Where(i => i.Code != "I43" && FindingIgnores.IsIgnorable(i) && !DotCharter.UI.ViewModels.Editor.Inspector.InspectorIssueFieldMap.BlocksExport(i.Type)).Take(3).ToList())
                project.IgnoredFindings.Add(FindingIgnores.EntryFor(warning, project, DotCharter.Core.Domain.Validation.IgnoredFindingSource.Charter, at.AddMinutes(40)));
            vm.Issues.RecomputeIssues();
            AwaitChecks(vm);
        }

        vm.Issues.V3.Chip = open ? DotCharter.UI.ViewModels.Editor.Inspector.IssueChip.Ignored : DotCharter.UI.ViewModels.Editor.Inspector.IssueChip.All;
        AwaitChecks(vm);
    }

    private static void AwaitChecks(DotCharter.UI.ViewModels.Editor.InspectorViewModel vm)
    {
        var until = DateTime.UtcNow.AddSeconds(60);
        while ((!vm.Issues.Pending.IsCompleted || !vm.ExportReadiness.ProjectReportPending.IsCompleted) && DateTime.UtcNow < until)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}
