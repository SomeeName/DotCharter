using System.Globalization;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The rule half of checking a structure proposal: each change is applied to a scratch copy of
///     the project in turn, and the quality report's merged findings run before and after. A change
///     that adds a finding rejects the proposal. An added or moved phrase first gets the FHP anchor it
///     needs on every level (E06, <see cref="PhraseStartAnchors" />), carried in the same change, so the
///     charter's one undo step holds both. Ported from the AI chart pass's structure gate.
/// </summary>
public sealed class ChartStructureGate
{
    private readonly ChartQualityReporter _reporter;
    private readonly ChartProject _scratch;
    private readonly Arrangement _arrangement;
    private readonly IFretAnchorGenerationService _anchors;
    private Dictionary<FindingKey, int> _current;

    /// <summary>Clones <paramref name="project" /> and reads its findings once.</summary>
    public ChartStructureGate(ChartProject project, Arrangement arrangement, ChartQualityReporter reporter,
        IFretAnchorGenerationService anchors)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(arrangement);
        _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
        _anchors = anchors ?? throw new ArgumentNullException(nameof(anchors));
        var index = project.Arrangements.IndexOf(arrangement);
        if (index < 0) throw new ArgumentException("The arrangement is not one of the project's.", nameof(arrangement));
        _scratch = ChartProjectCloner.Clone(project);
        _arrangement = _scratch.Arrangements[index];
        _current = Findings(_reporter, _scratch);
    }

    /// <summary>Applies <paramref name="change" /> to the scratch with the anchors it needs; keeps it
    /// when it adds no finding, otherwise undoes it and says why.</summary>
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

        var withAnchors = WithAnchors(change, action);
        if (!ReferenceEquals(withAnchors, change))
            action = ChartStructureApplier.Build(_arrangement, [withAnchors], out _, out _)!;
        action.Execute();
        Dictionary<FindingKey, int> after;
        try
        {
            after = Findings(_reporter, _scratch);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            action.Undo();
            rejection = new(ChartProposalRejectionCodes.Rules, "the chart checks could not run on this change: " + ex.Message, change.At);
            return false;
        }

        var added = after.Where(kv => kv.Value > _current.GetValueOrDefault(kv.Key))
            .Select(kv => kv.Key.Code).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (added.Count > 0)
        {
            action.Undo();
            rejection = new(ChartProposalRejectionCodes.Rules, string.Create(CultureInfo.InvariantCulture,
                $"it adds {added.Count} chart finding(s): {string.Join(" ", added)}"), change.At);
            return false;
        }

        _current = after;
        accepted = withAnchors;
        return true;
    }

    private ChartStructureChange WithAnchors(ChartStructureChange change, IChartAction action)
    {
        if (change is not { Kind: ChartStructureKind.Phrase, Op: ChartStructureOp.Add or ChartStructureOp.Move, To: { } to })
            return change;
        var anchors = new List<ChartStructureAnchor>();
        action.Execute();
        try
        {
            var phrases = PhraseMarkers.Playable(_arrangement);
            var index = phrases.FindIndex(p => p.Position == to);
            if (index < 0) return change;
            for (var l = 0; l < _arrangement.Levels.Count; l++)
            {
                if (PhraseStartAnchors.Needed(_arrangement, _arrangement.Levels[l], phrases, index, _anchors) is { } a)
                    anchors.Add(new ChartStructureAnchor(l, a.Position, a.Fret, a.Width));
            }
        }
        finally
        {
            action.Undo();
        }

        return anchors.Count == 0 ? change : change with { Anchors = anchors };
    }

    private static Dictionary<FindingKey, int> Findings(ChartQualityReporter reporter, ChartProject project)
    {
        var report = reporter.Build(project);
        var counts = new Dictionary<FindingKey, int>();
        foreach (var f in report.Findings)
        {
            var arrangement = f.Arrangement is null ? -1 : project.Arrangements.IndexOf(f.Arrangement);
            var level = f.Level is null || f.Arrangement is null ? -1 : f.Arrangement.Levels.IndexOf(f.Level);
            var key = new FindingKey(f.Code, arrangement, level, f.TimeMs is { } ms ? (long)Math.Round(ms) : long.MinValue);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        return counts;
    }

    private readonly record struct FindingKey(string Code, int Arrangement, int Level, long Ms);
}
