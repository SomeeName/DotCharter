using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 Issues area over <see cref="IssuesV3ViewModel" />. The detail stands beside the list on a wide bottom dock,
///     else under the current line (<see cref="InspectorV3DetailPlacer" />). The inspector's chart proposals are a group of
///     lines above the findings; the picked line, a proposal or a finding, has the detail (<see cref="ShowsProposal" />).
///     The list takes three fifths of the width beside the detail; a short panel folds the head (<see cref="Fit" />) and a
///     narrow list puts each finding's place under its words.
/// </summary>
public partial class InspectorV3IssuesView : UserControl
{
    /// <summary>A panel shorter than this folds the export box to badges and keeps the chips on one sideways row.</summary>
    internal const double CompactBelow = 600;

    /// <summary>A list narrower than this puts each finding's place under its words.</summary>
    internal const double NarrowListBelow = 360;

    /// <summary>The open summary (by code and by section) takes at most this share of the panel, then scrolls.</summary>
    internal const double SummaryShare = 0.4;

    private readonly InspectorV3IssueDetailView _detail = new();
    private readonly InspectorV3ProposalDetailView _proposalDetail = new();
    private readonly InspectorV3DetailPlacer _placer;
    private IssuesV3ViewModel? _issues;
    private ChartProposalsViewModel? _proposals;
    private bool _proposalPicked;
    private string? _shownProposal;
    private bool _exportOpen;

    public InspectorV3IssuesView()
    {
        InitializeComponent();
        _placer = new InspectorV3DetailPlacer(this, V3IssuesScroll, V3IssuesListScroll, V3IssuesDetailScroll,
            V3IssuesRows, "V3IssueInlineHost", V3IssuesDetailCard, V3IssuesBesideHost, _detail,
            () => ShowsProposal ? _proposals!.SelectedRow : _issues?.Current, (0.4, 200))
        {
            InlineHost = line => line is ChartProposalRow ? V3IssuesProposalInlineHost : null
        };
        SizeChanged += (_, _) => Fit();
        V3IssuesListCard.SizeChanged += (_, _) => Fit();
        _placer.Placed += () =>
        {
            V3IssuesHeadTools.HorizontalAlignment = _placer.IsSideDock ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            V3IssuesProposalInlineHost.IsVisible = ReferenceEquals(V3IssuesProposalInlineHost.Content, _proposalDetail);
        };
    }

    internal InspectorV3IssueDetailView Detail => _detail;

    /// <summary>True while the detail shows the picked proposal rather than the current finding.</summary>
    internal bool ShowsProposal => _proposalPicked && _proposals?.SelectedRow is not null;

    internal bool IsBeside => _placer.IsBeside;

    /// <summary>True while the head is folded: the export box as badges, the chips on one row.</summary>
    internal bool IsCompact { get; private set; }

    /// <summary>
    ///     Fits the head and the lines to the room: below <see cref="CompactBelow" /> the export box shows as one line of
    ///     badges (a badge opens the whole box) and the chips keep one row that scrolls sideways; a list narrower than
    ///     <see cref="NarrowListBelow" /> puts each finding's place under its words.
    /// </summary>
    private void Fit()
    {
        IsCompact = Bounds.Height is > 0 and < CompactBelow;
        V3IssuesBadges.IsVisible = IsCompact;
        V3IssuesExport.IsVisible = !IsCompact || _exportOpen;
        V3IssuesChipsScroll.HorizontalScrollBarVisibility = IsCompact ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        V3IssuesRows.Classes.Set("narrow", V3IssuesListCard.Bounds.Width is > 0 and < NarrowListBelow);
    }

    private void OnBadge(object? sender, RoutedEventArgs e)
    {
        _exportOpen = !_exportOpen;
        Fit();
    }

    // Caps the open summary before the grid measures it, so the list keeps the rest.
    protected override Size MeasureOverride(Size availableSize)
    {
        var summaryCap = double.IsFinite(availableSize.Height) ? Math.Floor(availableSize.Height * SummaryShare) : double.PositiveInfinity;
        if (!V3IssuesSummaryScroll.MaxHeight.Equals(summaryCap)) V3IssuesSummaryScroll.MaxHeight = summaryCap;
        return base.MeasureOverride(availableSize);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as IssuesV3ViewModel);
        // The proposals never inherit the Issues view model: they show only when the Inspector hands them over.
        FollowProposals((this.FindAncestorOfType<InspectorView>()?.DataContext as InspectorViewModel)?.Proposals);
        _placer.Attach();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        FollowProposals(null);
        _placer.Detach();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null) Follow(DataContext as IssuesV3ViewModel);
        _placer.Request();
    }

    private void Follow(IssuesV3ViewModel? issues)
    {
        if (ReferenceEquals(issues, _issues)) return;
        _issues?.PropertyChanged -= OnChanged;
        _issues = issues;
        _issues?.PropertyChanged += OnChanged;
        _detail.DataContext = issues;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IssuesV3ViewModel.Current)) _placer.Request();
    }

    private void FollowProposals(ChartProposalsViewModel? proposals)
    {
        if (ReferenceEquals(proposals, _proposals)) return;
        _proposals?.PropertyChanged -= OnProposalsChanged;
        _proposals = proposals;
        _proposals?.PropertyChanged += OnProposalsChanged;
        _proposalDetail.DataContext = proposals;
        V3IssuesProposals.DataContext = proposals;
        // A proposal waiting when the area opens is what the charter is asked about first.
        _proposalPicked = proposals?.SelectedRow is { IsWaiting: true };
        Mark();
    }

    // A new proposal is picked when it arrives; the last one handled gives the detail back to the findings.
    private void OnProposalsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(ChartProposalsViewModel.SelectedRow) or nameof(ChartProposalsViewModel.HasRows))) return;
        if (e.PropertyName is nameof(ChartProposalsViewModel.SelectedRow) && _proposals?.SelectedRow is { IsWaiting: true } row && row.Proposal.Id != _shownProposal)
            _proposalPicked = true;
        Mark();
    }

    // Puts the picked line's detail in the card and marks which group's line is current.
    private void Mark()
    {
        V3IssuesProposals.IsVisible = _proposals is { HasRows: true };
        var proposal = ShowsProposal;
        _shownProposal = _proposals?.SelectedRow?.Proposal.Id;
        V3IssuesProposalRows.Classes.Set("away", !proposal);
        V3IssuesRows.Classes.Set("away", proposal);
        _placer.Detail = proposal ? _proposalDetail : _detail;
        _placer.Request();
    }

    private void OnProposal(object? sender, RoutedEventArgs e)
    {
        if (_proposals is null || sender is not StyledElement { DataContext: ChartProposalRow row }) return;
        _proposals.ReviewCommand.Execute(row);
        _proposalPicked = true;
        Mark();
    }

    private void OnFinding(object? sender, RoutedEventArgs e)
    {
        _proposalPicked = false;
        Mark();
    }

    private void OnChip(object? sender, RoutedEventArgs e)
    {
        if (_issues is not null && sender is Button { Tag: string tag } && Enum.TryParse<IssueChip>(tag, out var chip)) _issues.Chip = chip;
    }

    private void OnSummary(object? sender, RoutedEventArgs e) => _issues?.IsSummaryOpen = !_issues.IsSummaryOpen;

    private void OnPickCode(object? sender, RoutedEventArgs e)
    {
        if (_issues is not null && sender is StyledElement { DataContext: IssuesSummaryChip chip }) _issues.PickCodeCommand.Execute(chip);
    }

    // A sample spot: from a code chip's context menu or a section's row.
    private void OnSpot(object? sender, RoutedEventArgs e)
    {
        if (_issues is null) return;
        var first = (sender as StyledElement)?.DataContext switch
        {
            IssuesSummaryChip chip => chip.First,
            IssuesSummarySection section => section.First,
            _ => null
        };
        _issues.JumpToSpotCommand.Execute(first);
    }

    private void OnScope(object? sender, RoutedEventArgs e)
    {
        if (_issues is not null && sender is Button { Tag: string tag }) _issues.IsProject = tag == "1";
    }

    private void OnCheckExport(object? sender, RoutedEventArgs e)
    {
        if (_issues is null) return;
        _issues.CheckExport();
    }
}
