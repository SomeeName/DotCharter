using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

// tick steps of a held chart-steps proposal, accept the rest, leave a note on the others.
public sealed partial class ChartProposalsViewModel
{
    private readonly Dictionary<string, ProposalStepChoices> _choices = new(StringComparer.Ordinal);

    // The choices of a held, current proposal of several chart steps; null for any other (silence and audio commands cannot be split).
    private ProposalStepChoices? ChoicesFor(ChartProposal proposal, IList<BeatMarker> beats)
    {
        if (proposal is not { Status: ChartProposalStatus.Held, Revert: null, Operations: { Steps.Count: > 1 } operations } ||
            ChartProposalHost.AddsSilence(proposal) || ChartProposalHost.RunsMedia(proposal) is not null)
        {
            return null;
        }

        if (_choices.TryGetValue(proposal.Id, out var known)) return known;
        var made = new ProposalStepChoices([.. operations.Steps.Select((s, i) => new ProposalStepChoice(i + 1, ChartOperationProposalText.StepLine(s, _localization, beats)))],
            (kept, all) => _localization.Format("Proposals_AcceptSelected", kept, all));
        _choices[proposal.Id] = made;
        return made;
    }

    /// <summary>True while the change list, the steps or the pictures are open; the Issues tab then lifts the block's height cap.</summary>
    public bool IsChoosingSteps => ShowAllChanges || _choices.Values.Any(c => c.IsChoosing) || _strips.AnyOpen;

    private void ForgetChoices(IEnumerable<ChartProposal> waiting)
    {
        var ids = waiting.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _choices.Keys.Where(id => !ids.Contains(id)).ToList()) _choices.Remove(gone);
    }

    private void ToggleSteps(ChartProposalRow? row)
    {
        if (row?.Choices is not { } choices) return;
        choices.IsChoosing = !choices.IsChoosing;
        OnPropertyChanged(nameof(IsChoosingSteps));
    }

    /// <summary>"Accept selected": writes the ticked steps as one undo step; the status line says what happened.</summary>
    private void ApplySelected(ChartProposalRow? row)
    {
        if (row?.Choices is not { } choices || row.IsStale || _projectState.ActiveProject is not { } project) return;
        var kept = choices.Kept;
        if (kept.Count == 0)
        {
            _projectState.MainDisplayMessage = _localization["Proposals_Status_NoStepTicked"];
            return;
        }

        if (_reviewing == row.Proposal.Id) ClearReview();
        var result = _host.ApplySelected(row.Proposal.Id, project, _history, kept, choices.Notes);
        _projectState.MainDisplayMessage = result.Result switch
        {
            ChartProposalApplyResult.Applied => kept.Count == choices.Steps.Count
                ? _localization["Proposals_Status_Applied"]
                : _localization.Format("Proposals_Status_AppliedPartly", kept.Count, choices.Steps.Count),
            ChartProposalApplyResult.Stale => _localization["Proposals_Status_Stale"],
            ChartProposalApplyResult.BaseNotApplied => _localization["Proposals_Stale_BaseWaiting"],
            _ => _localization.Format("Proposals_Status_PartialRefused", result.Refusal ?? "")
        };
    }
}
