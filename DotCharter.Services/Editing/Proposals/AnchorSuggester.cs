using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The answer of <see cref="AnchorSuggester" />: the anchors a range has now and the ones suggested for it, with the
///     guarded findings of the range before and after (<see cref="ChartPlayabilityScorer" />). <see cref="Action" /> makes
///     the change and has not run; it is null when nothing is suggested, and then <see cref="Code" /> and
///     <see cref="Reason" /> say why (a rejection code of <see cref="ChartProposalRejectionCodes" />).
/// </summary>
public sealed record AnchorSuggestion(
    IReadOnlyList<FretAnchor> Current,
    IReadOnlyList<FretAnchor> Suggested,
    int CurrentFindings,
    int SuggestedFindings,
    IChartAction? Action,
    string? Code,
    string? Reason)
{
    /// <summary>A refusal with nothing suggested.</summary>
    internal static AnchorSuggestion Refused(string code, string reason, IReadOnlyList<FretAnchor>? current = null) =>
        new(current ?? [], [], 0, 0, null, code, reason);
}

/// <summary>
///     The smallest set of FHP anchors for a range: the FHP generator's walk over the range
///     (<see cref="FhpGenerationCommands.PlanRange" />, which already folds repeats and bounces and keeps a hand where it
///     reaches), then the proposal gate's own rules over a copy (<see cref="ChartPlayabilityScorer" />). A suggestion that
///     would raise any guarded finding the range does not have today is refused, so it never trades a long anchor list for a
///     new finding. The chart is never touched.
/// </summary>
public static class AnchorSuggester
{
    /// <summary>
    ///     Suggests anchors for the sounds that start in <c>[from, to)</c> of level <paramref name="levelIndex" />.
    ///     Anchors from the range's first sound to its last sound's end are the ones replaced.
    /// </summary>
    public static AnchorSuggestion Suggest(Arrangement arrangement, int levelIndex, IList<BeatMarker> beats, FractionalPosition from,
        FractionalPosition to)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(beats);
        if (to <= from) return AnchorSuggestion.Refused(ChartProposalRejectionCodes.Malformed, "the range ends before it starts");
        var level = arrangement.Levels[levelIndex];
        var notes = level.Notes.Where(n => n.Position >= from && n.Position < to).ToList();
        var chords = level.Chords.Where(c => c.Position >= from && c.Position < to).ToList();
        if (notes.Count == 0 && chords.Count == 0)
            return AnchorSuggestion.Refused(ChartProposalRejectionCodes.NoChange, "there is no note or chord in that range");

        // The selection's range (FhpGenerationCommands.GetSelectedSoundRange): the first sound's start to the last one's end.
        var start = notes.Select(n => n.Position).Concat(chords.Select(c => c.Position)).Min();
        var end = FractionalPosition.Max(notes.Select(n => n.EndPosition).Concat(chords.Select(c => c.EndPosition)).Max(), start);
        var current = level.Anchors.Where(a => a.Position >= start && a.Position <= end).OrderBy(a => a.Position).Select(a => a.Clone()).ToList();
        if (FhpGenerationCommands.PlanRange(arrangement, level, start, end, new FretAnchorGenerationService()) is not var (action, generated, _))
            return AnchorSuggestion.Refused(ChartProposalRejectionCodes.NoChange, "there is no fretted sound to place a hand on", current);
        var suggested = generated.OrderBy(a => a.Position).ToList();
        if (Same(current, suggested))
            return AnchorSuggestion.Refused(ChartProposalRejectionCodes.NoChange, "the anchors there are already the generator's", current);

        var fingering = new FingeringGenerationService();
        var before = ChartPlayabilityScorer.Score(arrangement, levelIndex, beats, start, to, new PlayabilityCandidate(null, null), fingering);
        var candidate = new PlayabilityCandidate(
            [.. suggested.Where(a => a.Position < to).Select(a => new ProposalAnchor(a.Position, a.Fret, a.Width))], null);
        var after = ChartPlayabilityScorer.Score(arrangement, levelIndex, beats, start, to, candidate, fingering);
        if (after.Score is null)
        {
            return AnchorSuggestion.Refused(ChartProposalRejectionCodes.StepFailed,
                $"the suggested anchors fail the anchor check: {after.Rejections.FirstOrDefault()?.Reason}", current);
        }

        var worse = after.Findings.GroupBy(f => f.Code).Where(g => g.Count() > before.Findings.Count(f => f.Code == g.Key))
            .Select(g => g.Key).Order(StringComparer.Ordinal).ToList();
        if (worse.Count > 0)
        {
            return AnchorSuggestion.Refused(ChartProposalRejectionCodes.StepFailed,
                $"the suggested anchors would add finding {string.Join(", ", worse)}; the anchors stay as they are", current);
        }

        return new AnchorSuggestion(current, suggested, before.Findings.Count, after.Findings.Count, action, null, null);
    }

    private static bool Same(List<FretAnchor> a, List<FretAnchor> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Position == p.Second.Position && p.First.Fret == p.Second.Fret && p.First.Width == p.Second.Width);
}
