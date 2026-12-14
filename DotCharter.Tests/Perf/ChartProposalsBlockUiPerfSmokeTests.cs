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
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-proposals-{width}-{culture}");

            Assert.Equal(2, vm.Proposals.Rows.Count);
            var frame = NarrowWidthLayout.Named<Border>(issues, "ProposalsFrame");
            AssertLaidOut(frame, "the block's frame");
            AssertLaidOut(NarrowWidthLayout.Named<TextBlock>(issues, "ProposalsHeadline"), "the block's heading");
            Assert.False(NarrowWidthLayout.Named<Button>(issues, "ProposalsApplyAll").IsVisible, "Apply all shows for one proposal that fits");
            var (frameLeft, frameRight) = NarrowWidthLayout.Span(frame, issues);
            // The reason box sits inside the frame, above the rows.
            var reason = NarrowWidthLayout.Named<TextBox>(issues, "ProposalsReason");
            AssertLaidOut(reason, "the reason box");
            var (reasonLeft, reasonRight) = NarrowWidthLayout.Span(reason, issues);
            Assert.True(reasonLeft >= frameLeft && reasonRight <= frameRight + 0.5, $"the reason box spans {reasonLeft}..{reasonRight} outside the frame {frameLeft}..{frameRight}");
            Assert.True(NarrowWidthLayout.TopIn(reason, issues) + reason.Bounds.Height <= NarrowWidthLayout.TopIn(NarrowWidthLayout.Named<ItemsControl>(issues, "ProposalRows"), issues) + 0.5,
                "the reason box overlaps the rows");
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

            var ids = vm.Proposals.Rows.Select(r => r.Proposal.Id).ToList();
            vm.Proposals.Reason = "wrong grip";
            foreach (var row in vm.Proposals.Rows.ToList()) vm.Proposals.RejectCommand.Execute(row);
            HeadlessSettle.Settle(window);
            Assert.Equal(["wrong grip", null], ids.Select(id => host.List().Single(p => p.Id == id).Reason));
            Assert.Equal("", vm.Proposals.Reason);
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
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-tone-proposals-{width}-{culture}");

            Assert.Equal(4, vm.Proposals.Rows.Count);
            var (_, frameRight) = NarrowWidthLayout.Span(NarrowWidthLayout.Named<Border>(issues, "ProposalsFrame"), issues);

            // With several proposals waiting, Apply all sits right of the heading, inside the block.
            var applyAll = NarrowWidthLayout.Named<Button>(issues, "ProposalsApplyAll");
            var heading = NarrowWidthLayout.Named<TextBlock>(issues, "ProposalsHeadline");
            AssertLaidOut(applyAll, "Apply all");
            var (applyAllLeft, applyAllRight) = NarrowWidthLayout.Span(applyAll, issues);
            Assert.True(NarrowWidthLayout.Span(heading, issues).Right <= applyAllLeft + 0.5, "the heading runs into Apply all");
            Assert.True(applyAllRight <= frameRight + 0.5, "Apply all runs out of the block");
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

    /// <summary>
    ///     #1382: a chart-steps row says what each step does on its own line inside the row, and once applied the row stays
    ///     with Revert in Apply's place, which takes back exactly that proposal's change.
    /// </summary>
    [Theory]
    [InlineData("en-US", 480)]
    [InlineData("de-DE", 480)]
    [InlineData("ja-JP", 1100)]
    public async Task StepRows_ShowALinePerStep_AndAnAppliedRowOffersRevert(string culture, int width) =>
        await HeadlessSessionFixture.Dispatch(() => InCulture(culture, () => WithProposals(width, 620, (window, vm, f, host, issues) =>
        {
            var lead = new ChartArrangementTarget(0, f.Arrangement.Name);
            var before = f.Arrangement.EventPoints.Count;
            Held(host.Propose(f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision())
            {
                Operations = [new AddEventStep(lead, ChartProposalFixture.At(24), ["E3"]), new AddEventStep(lead, ChartProposalFixture.At(25), ["B0"]),
                    new AddEventStep(lead, ChartProposalFixture.At(26), ["B1"])]
            }));
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-step-lines-{width}-{culture}");

            var row = vm.Proposals.Rows.Single();
            Assert.Equal(3, row.DetailText.Split(Environment.NewLine).Length);
            var button = issues.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ProposalRow" && ReferenceEquals(b.DataContext, row));
            var detail = Inside<TextBlock>(button, "ProposalDetail");
            AssertLaidOut(detail, "the step lines");
            Assert.True(detail.Bounds.Height >= 3 * detail.FontSize, $"the three step lines do not each have a line ({detail.Bounds.Height} high at {detail.FontSize})");

            vm.Proposals.ApplyCommand.Execute(row);
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-applied-revert-{width}-{culture}");
            Assert.Equal(before + 3, f.Arrangement.EventPoints.Count);
            var applied = vm.Proposals.Rows.Single();
            Assert.True(applied is { IsApplied: true, CanRevert: true, CanApply: false });
            var appliedButton = issues.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ProposalRow" && ReferenceEquals(b.DataContext, applied));
            var line = appliedButton.GetVisualParent()!;
            var revert = Inside<Button>(line, "ProposalRevert");
            AssertLaidOut(revert, "Revert");
            AssertLaidOut(Inside<TextBlock>(appliedButton, "ProposalApplied"), "the applied note");
            Assert.False(Inside<Button>(line, "ProposalApply").IsVisible, "an applied row still offers Apply");
            Assert.False(Inside<Button>(line, "ProposalReject").IsVisible, "an applied row still offers Reject");
            var (_, frameRight) = NarrowWidthLayout.Span(NarrowWidthLayout.Named<Border>(issues, "ProposalsFrame"), issues);
            Assert.True(NarrowWidthLayout.Span(appliedButton, issues).Right <= NarrowWidthLayout.Span(revert, issues).Left + 0.5, "the row runs into Revert");
            Assert.True(NarrowWidthLayout.Span(revert, issues).Right <= frameRight + 0.5, "Revert runs out of the block");

            vm.Proposals.Reason = "the cues belong on the chorus";
            vm.Proposals.RevertCommand.Execute(applied);
            HeadlessSettle.Settle(window);
            Assert.Equal(before, f.Arrangement.EventPoints.Count);
            Assert.Equal("the cues belong on the chorus", host.List().Single(p => p.Id == applied.Proposal.Id).Reason);
            Assert.Equal("", vm.Proposals.Reason);
            Assert.False(vm.Proposals.HasRows);
        })), CancellationToken.None);

    /// <summary>
    ///     #1445: with ten applied proposals and three waiting the block stops at its share of the tab and its rows scroll inside it, so
    ///     the Findings card under it keeps a usable height and its all-clear line (or its list) ends above Refresh. Each
    ///     applied row has Dismiss, "Clear finished" empties the block, and the folded block is only its heading.
    /// </summary>
    [Theory]
    [InlineData("en-US", 480)]
    [InlineData("en-US", 1100)]
    [InlineData("de-DE", 480)]
    [InlineData("ja-JP", 480)]
    [InlineData("ja-JP", 1100)]
    public async Task ManyAppliedProposals_ScrollInsideTheBlock_AndTheIssuesListKeepsAUsableHeight(string culture, int width) =>
        await HeadlessSessionFixture.Dispatch(() => InCulture(culture, () => WithProposals(width, 520, (window, vm, f, host, issues) =>
        {
            var lead = new ChartArrangementTarget(0, f.Arrangement.Name);
            var ids = new List<string>();
            // The host keeps at most ChartProposalHost.MaxRevertable applied proposals revertable: that many applied
            // rows, and three still waiting under them.
            for (var beat = 20; beat < 20 + ChartProposalHost.MaxRevertable; beat++)
            {
                var proposal = Held(host.Propose(f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "",
                    f.Project.GetRevision())
                {
                    Operations = [new AddEventStep(lead, ChartProposalFixture.At(beat), ["E3"])]
                }));
                vm.Proposals.ApplyCommand.Execute(vm.Proposals.Rows.Single(r => r.Proposal.Id == proposal.Id));
                HeadlessSettle.Settle(window);
                Assert.Equal(ChartProposalStatus.Applied, host.List().Single(p => p.Id == proposal.Id).Status);
                ids.Add(proposal.Id);
            }

            foreach (var beat in (int[])[4, 8, 12])
            {
                Held(host.Propose(f.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "",
                    f.Project.GetRevision())
                {
                    Operations = [new AddEventStep(lead, ChartProposalFixture.At(beat), ["B0"])]
                }));
            }

            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-proposals-folded-{width}-{culture}");

            // Later events land in the earlier proposals' places, so most can no longer be reverted and fold away;
            // shown, all of them are rows: the worst case for the block's height.
            vm.Proposals.ShowEditedSince = true;
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-proposals-many-{width}-{culture}");
            Assert.Equal(ids.Count, vm.Proposals.Rows.Count(r => ids.Contains(r.Proposal.Id)));
            Assert.Equal(3, vm.Proposals.Rows.Count(r => r.IsWaiting));

            var frame = NarrowWidthLayout.Named<Border>(issues, "ProposalsFrame");
            var cards = NarrowWidthLayout.Named<Control>(issues, "IssuesCards");
            var tab = issues.Bounds.Height;
            AssertLaidOut(frame, "the block's frame");
            var frameBottom = NarrowWidthLayout.TopIn(frame, issues) + frame.Bounds.Height;
            Assert.True(frameBottom <= tab * 0.45, $"the block ends at {frameBottom} in a tab {tab} high");
            Assert.True(frameBottom <= NarrowWidthLayout.TopIn(cards, issues) + 0.5, $"the block ends at {frameBottom}, below the cards");
            Assert.True(cards.Bounds.Height >= tab * 0.5, $"the cards keep {cards.Bounds.Height} of a tab {tab} high");

            // The Findings card's content ends above Refresh: the all-clear line or the list, whichever shows.
            var refresh = NarrowWidthLayout.Named<Button>(issues, "IssuesRefresh");
            AssertLaidOut(refresh, "Refresh");
            var allClear = NarrowWidthLayout.Named<Control>(issues, "IssuesAllClear");
            var content = allClear.IsVisible ? allClear : NarrowWidthLayout.Named<Control>(issues, "IssueGroupList");
            AssertLaidOut(content, "the findings");
            var contentBottom = NarrowWidthLayout.TopIn(content, issues) + content.Bounds.Height;
            Assert.True(contentBottom <= NarrowWidthLayout.TopIn(refresh, issues) + 0.5,
                $"the findings end at {contentBottom}, over Refresh at {NarrowWidthLayout.TopIn(refresh, issues)}");

            // The rows scroll inside the block, and every applied row has Dismiss beside Revert, inside the frame.
            var scroll = NarrowWidthLayout.Named<ScrollViewer>(issues, "ProposalsScroll");
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height + 1, $"the rows ({scroll.Extent.Height}) do not scroll in {scroll.Viewport.Height}");
            var (frameLeft, frameRight) = NarrowWidthLayout.Span(frame, issues);
            var first = vm.Proposals.Rows.First(r => r.IsApplied);
            var line = issues.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ProposalRow" && ReferenceEquals(b.DataContext, first)).GetVisualParent()!;
            var revert = Inside<Button>(line, "ProposalRevert");
            var dismiss = Inside<Button>(line, "ProposalDismiss");
            AssertLaidOut(dismiss, "Dismiss");
            Assert.True(NarrowWidthLayout.Span(revert, issues).Right <= NarrowWidthLayout.Span(dismiss, issues).Left + 0.5, "Revert runs into Dismiss");
            Assert.True(NarrowWidthLayout.Span(dismiss, issues).Right <= frameRight + 0.5 && frameLeft >= 0, "Dismiss runs out of the block");
            var clear = NarrowWidthLayout.Named<Button>(issues, "ProposalsClearFinished");
            AssertLaidOut(clear, "Clear finished");
            Assert.True(NarrowWidthLayout.Span(clear, issues).Right <= frameRight + 0.5, "Clear finished runs out of the block");

            // Folded, the block is its heading only.
            vm.Proposals.ToggleExpandedCommand.Execute(null);
            HeadlessSettle.Settle(window);
            Assert.False(scroll.IsEffectivelyVisible);
            Assert.True(frame.Bounds.Height < 60, $"the folded block is {frame.Bounds.Height} high");
            vm.Proposals.ToggleExpandedCommand.Execute(null);

            vm.Proposals.ClearFinishedCommand.Execute(null);
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"issues-proposals-cleared-{width}-{culture}");
            Assert.Equal(3, vm.Proposals.Rows.Count);
            Assert.All(vm.Proposals.Rows, r => Assert.True(r.IsWaiting));
            foreach (var row in vm.Proposals.Rows.ToList()) vm.Proposals.RejectCommand.Execute(row);
            HeadlessSettle.Settle(window);
            Assert.False(vm.Proposals.HasRows);
            Assert.Equal(0, NarrowWidthLayout.Named<ChartProposalsView>(issues, "IssuesProposals").Bounds.Height);
            vm.Proposals.ShowEditedSince = false;
            Assert.All(ids, id => Assert.Equal(ChartProposalStatus.Applied, host.List().Single(p => p.Id == id).Status));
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
                FakeLocalization.English(), new TestUiDispatcher(), provider.GetRequiredService<DialogsSlot>(),
                DotCharter.Tests.Presentation.Dialogs.RecordingProxy.Create<DotCharter.Services.Editing.Maintenance.IProjectSilencePadding>().Proxy,
                DotCharter.Tests.Presentation.Dialogs.RecordingProxy.Create<DotCharter.Services.Editing.Proposals.IProjectMediaCommands>().Proxy);
            HoldTones(f, f.Host);
            var before = f.Project.ToneDefinitions.Count;
            SurfaceShowRewarmUiPerfSmokeTests.WithDialogHost(provider, (host, window) =>
            {
                _ = host.ShowAsync<IToneDesignerScreen, bool>();
                HeadlessSettle.Settle(window);
                vm.ApplyCommand.Execute(vm.Rows[0]);
                Assert.Equal(before, f.Project.ToneDefinitions.Count);
                Assert.Equal(4, vm.Rows.Count);

                host.CloseTop();
                HeadlessSettle.Settle(window);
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
            Tone = new ToneProposalRequest("") { Assignment = new ArrangementTonesProposal(Default: "crunch", Tones: ["clean", "crunch"]) }
        }));
    }

    internal static void AssertLaidOut(Control control, string what) =>
        Assert.True(control.IsEffectivelyVisible && control.Bounds is { Width: > 1, Height: > 1 }, $"{what} laid out as {control.Bounds}");

    internal static T Inside<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    internal static ChartProposal Held(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(r => $"{r.Code}: {r.Reason}")));
        return verdict.Proposal!;
    }

    internal static void InCulture(string culture, Action body)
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
    internal static void WithProposals(int width, double height,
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
            HeadlessSettle.Settle(window);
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
