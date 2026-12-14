using DotCharter.Services.Editing.Anchors;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The structural check of a fingering or chord-name proposal: every listed chord must quote the
///     position and frets the chart has now. A bad proposal is rejected with every bad chord listed, never repaired. Ported from
///     the AI chart pass's validator.
/// </summary>
public static class ChartChordProposalValidator
{
    /// <summary>The longest chord name a proposal may set.</summary>
    public const int MaxNameLength = ChordNameLimit.MaxBytes;

    /// <summary>
    ///     Checks a fingering or chord-name request against the level: a plan, or null with a rejection in
    ///     <paramref name="rejections" /> for every bad chord (each at its own position), not only the first.
    /// </summary>
    public static bool TryPlan(ChartProposalRequest request, Arrangement arrangement, ChartLevel level,
        out ChartSoundPlan? plan, List<ChartProposalRejection> rejections)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(rejections);
        plan = null;
        var failed = rejections.Count;
        var templates = new Dictionary<int, ChordTemplate>();
        foreach (var t in arrangement.ChordTemplates) templates.TryAdd(t.Id, t);
        var byPosition = new Dictionary<FractionalPosition, int>();
        for (var i = 0; i < level.Chords.Count; i++) byPosition.TryAdd(level.Chords[i].Position, i);
        var seen = new HashSet<FractionalPosition>();
        var changes = new List<ChartChordChange>();
        foreach (var pc in request.Chords!)
        {
            if (!TryChord(request.Kind, pc, arrangement, level, templates, byPosition, seen, out var change, out var rejection))
                rejections.Add(rejection!);
            else if (change is not null)
                changes.Add(change);
        }

        if (rejections.Count > failed) return false;
        if (changes.Count == 0)
        {
            rejections.Add(new ChartProposalRejection(ChartProposalRejectionCodes.NoChange,
                "every listed chord already has what the proposal sets"));
            return false;
        }

        plan = PlanFor(request.Kind, level, changes);
        return true;
    }

    private static ChartSoundPlan PlanFor(ChartProposalKind kind, ChartLevel level, List<ChartChordChange> changes)
    {
        var first = changes.Min(c => c.Position);
        if (kind == ChartProposalKind.ChordNames) return new ChartSoundPlan(first, null, null, changes);

        // A fingering is checked against the anchors that govern its chords (E04): the span runs from
        // the anchor in force at the first chord to the next anchor after the last one, and a proposal
        // held for review is stale once the charter moves one of them.
        var last = changes.Max(c => c.Position);
        var start = ArrangementValidationContext.FindActiveAnchor(level, first)?.Position ?? first;
        var next = level.Anchors.Where(a => a.Position > last).OrderBy(a => a.Position).FirstOrDefault()?.Position;
        var span = new ChartSoundPlan(start, next, null, changes);
        return span with { SeenAnchors = ChartSoundFacts.AnchorsIn(level, span) };
    }

    private static bool TryChord(ChartProposalKind kind, ProposalChord pc, Arrangement arrangement, ChartLevel level,
        Dictionary<int, ChordTemplate> templates, Dictionary<FractionalPosition, int> byPosition,
        HashSet<FractionalPosition> seen, out ChartChordChange? change, out ChartProposalRejection? rejection)
    {
        change = null;
        rejection = null;
        if (!byPosition.TryGetValue(pc.Position, out var index) ||
            !templates.TryGetValue(level.Chords[index].TemplateId, out var template))
        {
            rejection = new(ChartProposalRejectionCodes.UnknownSound, "there is no chord at this position", pc.Position);
            return false;
        }

        if (!seen.Add(pc.Position))
        {
            rejection = new(ChartProposalRejectionCodes.Duplicate, "this chord is listed twice", pc.Position);
            return false;
        }

        var strings = ChartSoundFacts.StringCount(arrangement);
        var frets = ChartSoundFacts.FretArray(template, strings);
        if (!pc.Frets.SequenceEqual(frets))
        {
            rejection = new(ChartProposalRejectionCodes.FretsChanged,
                $"frets [{string.Join(",", pc.Frets)}] are not the chart's [{string.Join(",", frets)}]", pc.Position);
            return false;
        }

        return kind == ChartProposalKind.Fingering
            ? TryFingering(pc, index, template, frets, arrangement.Capo, level, out change, out rejection)
            : TryName(pc, index, template, out change, out rejection);
    }

    private static bool TryFingering(ProposalChord pc, int index, ChordTemplate template, int[] frets, int capo,
        ChartLevel level, out ChartChordChange? change, out ChartProposalRejection? rejection)
    {
        change = null;
        if (!TryFingers(pc.Fingers!, frets, capo, out var code, out var reason))
        {
            rejection = new(code!, reason!, pc.Position);
            return false;
        }

        rejection = null;
        if (pc.Fingers!.SequenceEqual(ChartSoundFacts.FingerArray(template, frets.Length))) return true;
        var fingers = FingersFor(template, pc.Fingers!);

        // The anchors are fixed: a fingering whose index finger is off the anchor's fret is
        // the disagreement inspector rule E04 reports, and it rejects the proposal.
        var proposed = template.Clone();
        proposed.Fingers = fingers;
        var anchor = ArrangementValidationContext.FindActiveAnchor(level, pc.Position);
        if (IndexFingerPosition.Disagrees(proposed, anchor, capo))
        {
            rejection = new(ChartProposalRejectionCodes.AnchorContradicted,
                $"{IndexFingerPosition.Find(proposed, capo)!.Value.Describe()}, but the anchor is on fret {anchor!.Fret} (E04)",
                pc.Position);
            return false;
        }

        change = new ChartChordChange(index, pc.Position, ChartSoundFacts.Signature(template), template.Id, fingers,
            template.Name);
        return true;
    }

    private static bool TryName(ProposalChord pc, int index, ChordTemplate template, out ChartChordChange? change,
        out ChartProposalRejection? rejection)
    {
        change = null;
        rejection = null;
        var name = pc.Name!;
        if (ChordNameLimit.Exceeds(name) || name.Any(char.IsControl) || name != name.Trim())
        {
            rejection = new(ChartProposalRejectionCodes.NameInvalid, $"\"{name}\" is not a usable chord name", pc.Position);
            return false;
        }

        if (string.Equals(name, template.Name, StringComparison.Ordinal)) return true;
        change = new ChartChordChange(index, pc.Position, ChartSoundFacts.Signature(template), template.Id,
            new Dictionary<int, int>(template.Fingers), name);
        return true;
    }

    private static bool TryFingers(IReadOnlyList<int> fingers, int[] frets, int capo, out string? code, out string? reason)
    {
        code = null;
        reason = null;
        if (fingers.Count != frets.Length || fingers.Any(f => f is < -1 or > 4))
        {
            (code, reason) = (ChartProposalRejectionCodes.FingerInvalid,
                $"fingers [{string.Join(",", fingers)}] are not one of -1..4 per string");
            return false;
        }

        for (var s = 0; s < frets.Length; s++)
        {
            if (frets[s] < 0 && fingers[s] != -1)
                (code, reason) = (ChartProposalRejectionCodes.FingerInvalid, $"a finger on the unused string {s}");
            else if (frets[s] >= 0 && frets[s] <= capo && fingers[s] != -1)
                (code, reason) = (ChartProposalRejectionCodes.FingerOnOpenString, $"a finger on the open string {s} (L06)");
            else if (frets[s] > capo && fingers[s] < 0)
                (code, reason) = (ChartProposalRejectionCodes.FingerMissing, $"no finger on the fretted string {s} (L07)");
            if (code is not null) return false;
        }

        return true;
    }

    private static Dictionary<int, int> FingersFor(ChordTemplate template, IReadOnlyList<int> fingers)
    {
        var result = new Dictionary<int, int>(template.Fingers);
        foreach (var s in template.Frets.Keys)
        {
            if (s >= fingers.Count) continue;
            if (fingers[s] >= 0) result[s] = fingers[s];
            else if (result.ContainsKey(s)) result[s] = -1;
        }

        return result;
    }
}
