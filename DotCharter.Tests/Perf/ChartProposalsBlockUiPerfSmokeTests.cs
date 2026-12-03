using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Selection;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.Inspector;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1125: the Issues tab's "AI proposals" block in the real <see cref="InspectorView" /> over the app's own view
///     models and its <see cref="ChartProposalHost" />. With nothing waiting the block takes no height and the cards
///     start where they always did; with a held and a stale proposal its frame, rows, Apply and Reject construct,
///     attach and lay out with a size, sit inside the tab's width, side by side without overlapping, and the block
///     ends above the cards. Checked in English, German and Japanese, at a narrow and a wide pane.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ChartProposalsBlockUiPerfSmokeTests
{
    private static readonly int[] PowerCBarre = [-1, 1, 3, 3, -1, -1];

    [Theory]
    [InlineData("en-US", 480)]
    [InlineData("en-US", 1100)]
    [InlineData("de-DE", 480)]
    [InlineData("de-DE", 1100)]
    [InlineData("ja-JP", 480)]
    [InlineData("ja-JP", 1100)]
    public async Task TheBlock_TakesNoSpaceWhenEmpty_AndLaysOutHeldAndStaleRowsAboveTheCards(string culture, int width) =>
        await HeadlessSessionFixture.Dispatch(() => InCulture(culture, () => WithProposals(width, 520, (window, vm, f, host, issues) =>
        {
            var block = NarrowWidthLayout.Named<ChartProposalsView>(issues, "IssuesProposals");
            var cards = NarrowWidthLayout.Named<Control>(issues, "IssuesCards");
            NarrowWidthLayout.Capture(window, $"issues-proposals-none-{width}-{culture}");
            Assert.False(vm.Proposals.HasRows);
            Assert.Equal(0, block.Bounds.Height);
            var cardsTopEmpty = NarrowWidthLayout.TopIn(cards, issues);

            var stale = Held(host.Propose(f.Project, f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] }));
            Held(host.Propose(f.Project, f.Request(ChartProposalKind.ChordNames) with { Chords = [f.Chord(24, name: "Em")] }));
            f.ChordAt(8).TemplateId = ChartProposalFixture.PowerG;
            vm.Proposals.ApplyCommand.Execute(vm.Proposals.Rows.Single(r => r.Proposal.Id == stale.Id));
            NarrowWidthLayout.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-proposals-{width}-{culture}");

            Assert.Equal(2, vm.Proposals.Rows.Count);
            var frame = NarrowWidthLayout.Named<Border>(issues, "ProposalsFrame");
            AssertLaidOut(frame, "the block's frame");
            AssertLaidOut(NarrowWidthLayout.Named<TextBlock>(issues, "ProposalsHeadline"), "the block's heading");
            var (frameLeft, frameRight) = NarrowWidthLayout.Span(frame, issues);
            Assert.True(frameLeft >= 0 && frameRight <= issues.Bounds.Width + 0.5,
                $"the block spans {frameLeft}..{frameRight} in a tab {issues.Bounds.Width} wide");
            var frameBottom = NarrowWidthLayout.TopIn(frame, issues) + frame.Bounds.Height;
            Assert.True(frameBottom <= NarrowWidthLayout.TopIn(cards, issues) + 0.5,
                $"the block ends at {frameBottom}, below the cards' top {NarrowWidthLayout.TopIn(cards, issues)}");
            Assert.True(NarrowWidthLayout.TopIn(cards, issues) > cardsTopEmpty, "the cards did not move down under the block");

            foreach (var row in vm.Proposals.Rows)
            {
                var rowButton = issues.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.Name == "ProposalRow" && ReferenceEquals(b.DataContext, row));
                var line = rowButton.GetVisualParent()!;
                var reject = Inside<Button>(line, "ProposalReject");
                AssertLaidOut(rowButton, "a proposal row");
                AssertLaidOut(reject, "Reject");
                var (rowLeft, rowRight) = NarrowWidthLayout.Span(rowButton, issues);
                var (rejectLeft, rejectRight) = NarrowWidthLayout.Span(reject, issues);
                Assert.True(rowLeft >= frameLeft && rejectRight <= frameRight + 0.5,
                    $"a row spans {rowLeft}..{rejectRight} outside the frame {frameLeft}..{frameRight}");
                var apply = Inside<Button>(line, "ProposalApply");
                if (row.IsStale)
                {
                    Assert.False(apply.IsVisible, "a stale row still offers Apply");
                    AssertLaidOut(Inside<TextBlock>(rowButton, "ProposalStale"), "the stale reason");
                    Assert.True(rowRight <= rejectLeft + 0.5, $"the row ({rowRight}) runs into Reject ({rejectLeft})");
                    continue;
                }

                AssertLaidOut(apply, "Apply");
                var (applyLeft, applyRight) = NarrowWidthLayout.Span(apply, issues);
                Assert.True(rowRight <= applyLeft + 0.5, $"the row ({rowRight}) runs into Apply ({applyLeft})");
                Assert.True(applyRight <= rejectLeft + 0.5, $"Apply ({applyRight}) runs into Reject ({rejectLeft})");
                Assert.Equal(apply.Bounds.Height, reject.Bounds.Height, 1);
            }

            foreach (var row in vm.Proposals.Rows.ToList()) vm.Proposals.RejectCommand.Execute(row);
            NarrowWidthLayout.Settle(window);
            Assert.Equal(0, block.Bounds.Height);
            Assert.Equal(cardsTopEmpty, NarrowWidthLayout.TopIn(cards, issues), 1);
        })), CancellationToken.None);

    /// <summary>#1144: tone rows say what changes, under their summary and inside the row, and leave the buttons their place.</summary>
    [Theory]
    [InlineData("en-US", 480)]
    [InlineData("en-US", 1100)]
    [InlineData("de-DE", 480)]
    [InlineData("de-DE", 1100)]
    [InlineData("ja-JP", 480)]
    [InlineData("ja-JP", 1100)]
    public async Task ToneRows_SpellOutWhatChanges_InsideTheRow(string culture, int width) =>
        await HeadlessSessionFixture.Dispatch(() => InCulture(culture, () => WithProposals(width, 620, (window, vm, f, host, issues) =>
        {
            HoldTones(f, host);
            NarrowWidthLayout.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-tone-proposals-{width}-{culture}");

            Assert.Equal(4, vm.Proposals.Rows.Count);
            var (_, frameRight) = NarrowWidthLayout.Span(NarrowWidthLayout.Named<Border>(issues, "ProposalsFrame"), issues);
            foreach (var row in vm.Proposals.Rows)
            {
                var button = issues.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.Name == "ProposalRow" && ReferenceEquals(b.DataContext, row));
                var summary = Inside<TextBlock>(button, "ProposalSummary");
                var detail = Inside<TextBlock>(button, "ProposalDetail");
                AssertLaidOut(detail, $"what {row.Summary} changes");
                Assert.True(NarrowWidthLayout.TopIn(detail, button) >= NarrowWidthLayout.TopIn(summary, button) + summary.Bounds.Height - 0.5,
                    "the changes run into the summary");
                Assert.True(NarrowWidthLayout.TopIn(detail, button) + detail.Bounds.Height <= button.Bounds.Height + 0.5,
                    "the changes run out of the row");
                var apply = Inside<Button>(button.GetVisualParent()!, "ProposalApply");
                Assert.True(NarrowWidthLayout.Span(detail, issues).Right <= NarrowWidthLayout.Span(apply, issues).Left + 0.5,
                    "the changes run into Apply");
                Assert.True(NarrowWidthLayout.Span(Inside<Button>(button.GetVisualParent()!, "ProposalReject"), issues).Right <= frameRight + 0.5,
                    "Reject runs out of the block");
            }
        })), CancellationToken.None);

    /// <summary>#1144: the app's own dialog host is what tells the block that the Tone Designer is open.</summary>
    [Fact]
    public async Task WhileTheRealDialogHostShowsTheToneDesigner_ATonesApplyWaits() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var app = App.Services!;
            var f = new ChartProposalFixture();
            var state = new ProjectState { ActiveProject = f.Project };
            var services = new ServiceCollection();
            services.AddSingleton<DialogsSlot>();
            services.AddScoped<IToneDesignerScreen>(_ => SurfaceShowRewarmUiPerfSmokeTests.ToneDesigner(f.Project));
            using var provider = services.BuildServiceProvider();
            using var vm = new ChartProposalsViewModel(f.Host, state, app.GetRequiredService<ChartEditorViewModel>(), f.History,
                FakeLocalization.English(), new TestUiDispatcher(), provider.GetRequiredService<DialogsSlot>());
            HoldTones(f, f.Host);
            var before = f.Project.ToneDefinitions.Count;
            SurfaceShowRewarmUiPerfSmokeTests.WithDialogHost(provider, (host, window) =>
            {
                _ = host.ShowAsync<IToneDesignerScreen, bool>();
                NarrowWidthLayout.Settle(window);
                vm.ApplyCommand.Execute(vm.Rows[0]);
                Assert.Equal(before, f.Project.ToneDefinitions.Count);
                Assert.Equal(4, vm.Rows.Count);

                host.CloseTop();
                NarrowWidthLayout.Settle(window);
                vm.ApplyCommand.Execute(vm.Rows[0]);
                Assert.Equal(before + 1, f.Project.ToneDefinitions.Count);
            });
        }, CancellationToken.None);

    /// <summary>A new tone, an edit of five things, a rename with its uses, and new tone slots.</summary>
    private static void HoldTones(ChartProposalFixture f, ChartProposalHost host)
    {
        var crunch = ToneProposalFixture.AddTone(f.Project, "crunch");
        var clean = ToneProposalFixture.AddTone(f.Project, "clean");
        f.Arrangement.ToneBase = "clean";
        f.Arrangement.ToneA = "crunch";
        var create = ToneProposalFixture.Of(ChartProposalKind.ToneCreate, crunch);
        Held(host.Propose(f.Project, create with
        {
            Tone = new ToneProposalRequest("solo_lead")
            {
                Name = "Solo",
                VolumeDb = -10,
                Descriptors = ["$[35724]LEAD"],
                Gear =
                [
                    new ToneGearProposal("Amp", ToneProposalFixture.OtherAmp.Key),
                    new ToneGearProposal("Cabinet", RsToneJsonParser.DefaultCabinetKey),
                    new ToneGearProposal("PrePedal1", ToneProposalFixture.Pedal.Key)
                ]
            }
        }));
        var edit = ToneProposalFixture.Edit(crunch);
        Held(host.Propose(f.Project, edit with
        {
            Tone = edit.Tone! with
            {
                VolumeDb = -9,
                Descriptors = ["$[27156]CRUNCH", "$[35724]LEAD"],
                Gear =
                [
                    new ToneGearProposal("Amp", Knobs: [ToneProposalFixture.OtherAmpKnob(crunch)]),
                    new ToneGearProposal("PrePedal2", Remove: true),
                    new ToneGearProposal("Rack1", ToneProposalFixture.Rack.Key)
                ]
            }
        }));
        var rename = ToneProposalFixture.Of(ChartProposalKind.ToneRename, clean);
        Held(host.Propose(f.Project, rename with { Tone = rename.Tone! with { NewKey = "clean_verse" } }));
        Held(host.Propose(f.Project, f.Request(ChartProposalKind.ToneSlots) with
        {
            Tone = new ToneProposalRequest("") { Slots = new ToneSlotsProposal(Base: "crunch", A: "clean") }
        }));
    }

    private static void AssertLaidOut(Control control, string what) =>
        Assert.True(control.IsEffectivelyVisible && control.Bounds is { Width: > 1, Height: > 1 }, $"{what} laid out as {control.Bounds}");

    private static T Inside<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static ChartProposal Held(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(r => $"{r.Code}: {r.Reason}")));
        return verdict.Proposal!;
    }

    private static void InCulture(string culture, Action body)
    {
        var localization = LocalizationService.Instance;
        var restore = localization.ConfiguredCulture;
        try
        {
            localization.SetConfiguredCulture(culture);
            body();
        }
        finally
        {
            localization.SetConfiguredCulture(restore);
            CultureInfo.CurrentUICulture = localization.Culture;
        }
    }

    /// <summary>The proposal fixture's chart in the real inspector, on the Issues tab, with the app's own host.</summary>
    private static void WithProposals(int width, double height,
        Action<Window, InspectorViewModel, ChartProposalFixture, ChartProposalHost, IssuesInspectorView> body)
    {
        var services = App.Services ?? throw new InvalidOperationException("the headless app session did not boot.");
        var state = services.GetRequiredService<ProjectState>();
        var vm = services.GetRequiredService<InspectorViewModel>();
        var host = services.GetRequiredService<ChartProposalHost>();
        var previousProject = state.ActiveProject;
        var previousArrangement = state.ActiveArrangement;
        var previousTab = vm.SelectedTabIndex;
        Window? window = null;
        try
        {
            var f = new ChartProposalFixture();
            state.ActiveProject = f.Project;
            state.ActiveArrangement = f.Arrangement;
            services.GetRequiredService<ISelectionService>().ClearSelections();
            var view = new InspectorView { DataContext = vm };
            window = NarrowWidthLayout.NewWindow(width, height, view);
            window.Show();
            vm.SelectedTabIndex = InspectorViewModel.IssuesTabIndex;
            vm.IssuesSections.Open(IssuesSection.Findings);
            NarrowWidthLayout.Settle(window);
            body(window, vm, f, host, view.GetVisualDescendants().OfType<IssuesInspectorView>().Single());
        }
        finally
        {
            foreach (var row in vm.Proposals.Rows.ToList()) vm.Proposals.RejectCommand.Execute(row);
            vm.SelectedTabIndex = previousTab;
            window?.Close();
            state.ActiveProject = previousProject;
            state.ActiveArrangement = previousArrangement;
        }
    }
}
