using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.Inspector;

/// <summary>
///     The Issues tab in inspector design D: three cards in a <see cref="ColumnFlowPanel" />. The code-behind keeps
///     the panel's pager and <see cref="IssuesSectionsViewModel" /> in step, both ways: a page pick opens its
///     section, a section opened from outside shows its card, and a finding clicked in the list shows the Fixes card.
/// </summary>
public partial class IssuesInspectorView : UserControl
{
    private InspectorViewModel? _vm;

    public IssuesInspectorView()
    {
        InitializeComponent();
        IssuesCards.Pager.PagePicked += OnPagePicked;
        IssuesList.FindingOpened += OnFindingOpened;
    }

    /// <summary>
    ///     The card a section opens. Findings is the list card at every width: where the list keeps the left column the
    ///     pager falls back to its first page (Fixes), and in a Tiny pane the list is the page. Never a choice by the
    ///     panel's tier, which is still the default before the first measure and would pin the Fixes page.
    /// </summary>
    internal Control CardFor(IssuesSection section) => section switch
    {
        IssuesSection.Project => IssuesProjectCard,
        _ => IssuesFindingsCard
    };

    /// <summary>
    ///     The share of the tab's height the "AI proposals" block may take. Past it the block's rows scroll inside
    ///     the block, so the cards under it always keep the rest.
    /// </summary>
    internal const double ProposalsShare = 0.4;

    /// <summary>The block's cap when the tab is measured without a height bound (it never is in the inspector).</summary>
    internal const double ProposalsUnboundedCap = 320;

    /// <summary>
    ///     The block's height cap: a share of the tab, but while a row has its steps open the whole tab, so every step shows
    ///     and only the block's one scroll handles a list longer than the tab.
    /// </summary>
    internal static double ProposalsCap(double availableHeight, bool choosingSteps) =>
        !double.IsFinite(availableHeight) ? ProposalsUnboundedCap
        : choosingSteps ? Math.Floor(availableHeight)
        : Math.Floor(availableHeight * ProposalsShare);

    // Caps the proposals block before the DockPanel measures it, from the height this measure pass offers.
    protected override Size MeasureOverride(Size availableSize)
    {
        var cap = ProposalsCap(availableSize.Height, IssuesProposals.DataContext is ChartProposalsViewModel { IsChoosingSteps: true });
        if (!IssuesProposals.MaxHeight.Equals(cap)) IssuesProposals.MaxHeight = cap;
        return base.MeasureOverride(availableSize);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as InspectorViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (VisualRoot is not null) Follow(DataContext as InspectorViewModel);
    }

    // The sections model outlives a redocked view: subscribe only while attached.
    private void Follow(InspectorViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        _vm?.IssuesSections.PropertyChanged -= OnSectionsChanged;
        _vm = vm;
        if (vm is null) return;
        vm.IssuesSections.PropertyChanged += OnSectionsChanged;
        IssuesCards.ShowPage(CardFor(vm.IssuesSections.Section));
    }

    private void OnSectionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IssuesSectionsViewModel.Section) && _vm is { } vm) IssuesCards.ShowPage(CardFor(vm.IssuesSections.Section));
    }

    private void OnPagePicked(Control card)
    {
        var section = ReferenceEquals(card, IssuesProjectCard) ? IssuesSection.Project : IssuesSection.Findings;
        _vm?.IssuesSections.ChooseCommand.Execute(section);
        IssuesCards.ShowPage(card);
    }

    private void OnFindingOpened()
    {
        _vm?.IssuesSections.ChooseCommand.Execute(IssuesSection.Findings);
        IssuesCards.ShowPage(IssuesFixesCard);
    }
}
