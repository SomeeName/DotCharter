using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The rule half of checking a structure proposal: each change is applied to a scratch copy of
///     the project in turn, and the quality report's merged findings run before the first and after
///     the last. The proposal is judged on where it ends, not on the steps between, so the order of its
///     changes does not matter: a section added before the phrase it needs at the same spot is fine.
///     Every finding the whole proposal adds rejects it, each listed at its own place (or, with
///     none, at the first change after which it showed). An added or moved phrase first gets the FHP anchor it
///     needs on every level (E06, <see cref="PhraseStartAnchors" />), carried in the same change, so the
///     charter's one undo step holds both. Ported from the AI chart pass's structure gate.
/// </summary>
public sealed class ChartStructureGate
{
    private readonly ChartQualityReporter _reporter;
    private readonly ChartProject _scratch;
    private readonly Arrangement _arrangement;
    private readonly IFretAnchorGenerationService _anchors;
    private readonly IChordNamingPolicy _policy;
    private readonly Dictionary<ChartProposalFindings.FindingKey, int> _before;
    private readonly List<(ChartProposalFindings.FindingKey Key, double? Ms, QualityFinding Finding)> _read;
    private readonly List<BeatMarker> _beatsBefore;
    private readonly Func<QualityFinding, string> _text;
    private readonly List<(FractionalPosition? At, Dictionary<ChartProposalFindings.FindingKey, int> After)> _steps = [];

    /// <summary>Clones <paramref name="project" /> and reads its findings once.</summary>
    public ChartStructureGate(ChartProject project, Arrangement arrangement, ChartQualityReporter reporter,
        IFretAnchorGenerationService anchors, IChordNamingPolicy policy,
        Func<QualityFinding, string>? findingText = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(arrangement);
        _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
        _anchors = anchors ?? throw new ArgumentNullException(nameof(anchors));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        var index = project.Arrangements.IndexOf(arrangement);
        if (index < 0) throw new ArgumentException("The arrangement is not one of the project's.", nameof(arrangement));
        _scratch = ChartProjectCloner.Clone(project);
        _arrangement = _scratch.Arrangements[index];
        _text = findingText ?? (f => f.Code);
        _beatsBefore = [.. _scratch.Beats];
        _read = ChartProposalFindings.Read(_reporter, _scratch);
        _before = ChartProposalFindings.Count(_read, null);
    }

    /// <summary>The chart findings the whole proposal clears, set by <see cref="TryFinish" /> when it adds none.</summary>
    public IReadOnlyList<ClearedFinding> Cleared { get; private set; } = [];

    /// <summary>Applies <paramref name="change" /> to the scratch with the anchors it needs and notes the
    /// findings after it; false only when it collides or the checks cannot run. <see cref="TryFinish" />
    /// judges the findings once every change is in.</summary>
    public bool TryAccept(ChartStructureChange change, out ChartStructureChange accepted,
        out ChartProposalRejection? rejection)
    {
        ArgumentNullException.ThrowIfNull(change);
        rejection = null;
        accepted = change;
        var action = ChartStructureApplier.Build(_arrangement, [change], out var applied, out _);
        if (action is null || applied == 0)
        {
            rejection = new(ChartProposalRejectionCodes.Conflict, "it collides with another change of the proposal", change.At);
            return false;
        }

        var withAnchors = WithAnchors(_arrangement, change, action, _anchors);
        if (!ReferenceEquals(withAnchors, change))
            action = ChartStructureApplier.Build(_arrangement, [withAnchors], out _, out _)!;
        action = PhraseStartHandShapeSplits.With(_policy, _scratch, _arrangement, [withAnchors], action);
        action.Execute();
        Dictionary<ChartProposalFindings.FindingKey, int> after;
        try
        {
            after = ChartProposalFindings.Count(_reporter, _scratch);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            action.Undo();
            rejection = new(ChartProposalRejectionCodes.Rules, "the chart checks could not run on this change: " + ex.Message, change.At);
            return false;
        }

        _steps.Add((change.At, after));
        accepted = withAnchors;
        return true;
    }

    /// <summary>
    ///     After the last change: true when the proposal as a whole adds no finding. Otherwise one rejection per finding it
    ///     adds, each at the finding's own place (the empty phrase, the note, the hand shape). A finding with no place of
    ///     its own is put at the first change after which it was there, not at one a later change cleared again.
    /// </summary>
    public bool TryFinish(out IReadOnlyList<ChartProposalRejection> rejections)
    {
        rejections = [];
        if (_steps.Count == 0) return true;
        rejections = ChartProposalFindings.Rejections(_before, _steps[^1].After, _scratch.Beats, fallback: key =>
            _steps.First(s => s.After.GetValueOrDefault(key) > _before.GetValueOrDefault(key)).At);
        if (rejections.Count == 0) Cleared = ChartProposalFindings.Cleared(_read, _steps[^1].After, null, _beatsBefore, _text);
        return rejections.Count == 0;
    }

    /// <summary>
    ///     <paramref name="change" /> with the FHP anchor an added or moved phrase needs on each level (E06), read by
    ///     running <paramref name="action" /> (the change's own write, not run yet) and undoing it again. The structure
    ///     steps use it too, so a phrase step brings the same anchors.
    /// </summary>
    internal static ChartStructureChange WithAnchors(Arrangement arrangement, ChartStructureChange change, IChartAction action,
        IFretAnchorGenerationService generator)
    {
        if (change is not { Kind: ChartStructureKind.Phrase, Op: ChartStructureOp.Add or ChartStructureOp.Move, To: { } to })
            return change;
        var anchors = new List<ChartStructureAnchor>();
        action.Execute();
        try
        {
            var phrases = PhraseMarkers.Playable(arrangement);
            var index = phrases.FindIndex(p => p.Position == to);
            if (index < 0) return change;
            for (var l = 0; l < arrangement.Levels.Count; l++)
            {
                if (PhraseStartAnchors.Needed(arrangement, arrangement.Levels[l], phrases, index, generator) is { } a)
                    anchors.Add(new ChartStructureAnchor(l, a.Position, a.Fret, a.Width));
            }
        }
        finally
        {
            action.Undo();
        }

        return anchors.Count == 0 ? change : change with { Anchors = anchors };
    }
}
