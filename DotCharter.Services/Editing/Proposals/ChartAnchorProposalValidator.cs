using DotCharter.Services.Editing.Anchors;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The structural check of an anchor proposal. The client must echo every note and chord of the
///     span as the chart has it now; the anchors replace those inside the span, the first one at its
///     start. Free chord fingerings follow the new anchors when it is applied (as the AI chart pass's
///     "FHP only" did).
/// </summary>
public static class ChartAnchorProposalValidator
{
    /// <summary>The widest anchor a proposal may set.</summary>
    public const int MaxWidth = 12;

    /// <summary>
    ///     Checks an anchor request against the level: a plan, or null with a rejection in <paramref name="rejections" />
    ///     for every bad note, chord and anchor (each at its own position), not only the first.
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
        var span = new ChartSoundPlan(request.Start!.Value, request.End, null, []);
        var templates = new Dictionary<int, ChordTemplate>();
        foreach (var t in arrangement.ChordTemplates) templates.TryAdd(t.Id, t);
        EchoesNotes(request.Notes!, level, span, rejections);
        EchoesChords(request.Chords!, arrangement, level, span, templates, rejections);
        CheckAnchors(request.Anchors!, span, arrangement.Capo, rejections);
        if (rejections.Count > failed) return false;

        var shown = ChartSoundFacts.AnchorsIn(level, span);
        if (shown.SequenceEqual(request.Anchors!))
        {
            rejections.Add(new(ChartProposalRejectionCodes.NoChange, "the anchors are the chart's own", span.Start));
            return false;
        }

        // The follower re-fingers the span's free chords from the new anchors, so the plan depends
        // on those chords being what the client saw.
        var guards = level.Chords.Select((c, i) => (Chord: c, Index: i))
            .Where(x => span.Contains(x.Chord.Position) && templates.ContainsKey(x.Chord.TemplateId))
            .Select(x => new ChartChordGuard(x.Index, x.Chord.Position,
                ChartSoundFacts.Signature(templates[x.Chord.TemplateId]), x.Chord.TemplateId))
            .ToList();
        plan = span with
        {
            Anchors = [.. request.Anchors!],
            SeenNotes = ChartSoundFacts.NotesIn(level, span),
            FingersFollowAnchors = true,
            Guards = guards,
            SeenAnchors = shown
        };
        return true;
    }

    private static void EchoesNotes(IReadOnlyList<ProposalNote> echoed, ChartLevel level, ChartSoundPlan span,
        List<ChartProposalRejection> rejections)
    {
        var live = ChartSoundFacts.NotesIn(level, span).ToDictionary(n => (n.Position, n.StringIndex), n => n.Fret);
        var seen = new HashSet<(FractionalPosition, int)>();
        foreach (var n in echoed)
        {
            if (!live.TryGetValue((n.Position, n.StringIndex), out var fret))
                rejections.Add(new(ChartProposalRejectionCodes.UnknownSound, $"there is no note on string {n.StringIndex} here", n.Position));
            else if (!seen.Add((n.Position, n.StringIndex)))
                rejections.Add(new(ChartProposalRejectionCodes.Duplicate, $"the note on string {n.StringIndex} is listed twice", n.Position));
            else if (fret != n.Fret)
                rejections.Add(new(ChartProposalRejectionCodes.FretsChanged, $"the note on string {n.StringIndex} is on fret {fret}, not {n.Fret}", n.Position));
        }

        // Each note left out is named at its own spot, so the client can add exactly those.
        foreach (var missing in live.Keys.Where(k => !seen.Contains(k)).OrderBy(k => k.Position).ThenBy(k => k.StringIndex))
        {
            rejections.Add(new(ChartProposalRejectionCodes.SoundMissing,
                $"the note on string {missing.StringIndex} is missing from the proposal", missing.Position));
        }
    }

    private static void EchoesChords(IReadOnlyList<ProposalChord> echoed, Arrangement arrangement, ChartLevel level,
        ChartSoundPlan span, Dictionary<int, ChordTemplate> templates, List<ChartProposalRejection> rejections)
    {
        var strings = ChartSoundFacts.StringCount(arrangement);
        var live = new Dictionary<FractionalPosition, int[]>();
        foreach (var c in level.Chords.Where(c => span.Contains(c.Position)))
        {
            live.TryAdd(c.Position, templates.TryGetValue(c.TemplateId, out var t)
                ? ChartSoundFacts.FretArray(t, strings)
                : []);
        }

        var seen = new HashSet<FractionalPosition>();
        foreach (var c in echoed)
        {
            if (!live.TryGetValue(c.Position, out var frets))
                rejections.Add(new(ChartProposalRejectionCodes.UnknownSound, "there is no chord here", c.Position));
            else if (!seen.Add(c.Position))
                rejections.Add(new(ChartProposalRejectionCodes.Duplicate, "this chord is listed twice", c.Position));
            else if (!c.Frets.SequenceEqual(frets))
                rejections.Add(FretsChanged(c, frets));
        }

        foreach (var missing in live.Keys.Where(p => !seen.Contains(p)).OrderBy(p => p))
            rejections.Add(new(ChartProposalRejectionCodes.SoundMissing, "this chord is missing from the proposal", missing));
    }

    private static ChartProposalRejection FretsChanged(ProposalChord c, int[] frets) =>
        new(ChartProposalRejectionCodes.FretsChanged,
            $"frets [{string.Join(",", c.Frets)}] are not the chart's [{string.Join(",", frets)}]", c.Position);

    private static ChartProposalRejection BelowCapo(ProposalAnchor a, int floor, int capo) =>
        new(ChartProposalRejectionCodes.AnchorBelowCapo,
            $"fret {a.Fret} is below the lowest legal anchor fret {floor} (capo {capo}, L02)", a.Position);

    private static void CheckAnchors(IReadOnlyList<ProposalAnchor> anchors, ChartSoundPlan span, int capo,
        List<ChartProposalRejection> rejections)
    {
        if (anchors.Count == 0 || anchors[0].Position != span.Start)
            rejections.Add(new(ChartProposalRejectionCodes.AnchorAtStart, "the first anchor is not at the span's start", span.Start));

        for (var i = 0; i < anchors.Count; i++)
        {
            var a = anchors[i];
            if (!span.Contains(a.Position) || (i > 0 && a.Position <= anchors[i - 1].Position))
                rejections.Add(new(ChartProposalRejectionCodes.AnchorPlacement, "the anchor is outside the span or not after the one before it", a.Position));
            else if (CheckFrets(a, capo) is { } bad)
                rejections.Add(bad);
        }
    }

    /// <summary>
    ///     Why one anchor's fret and width cannot be: below the capo (L02) or off the neck. Null when they are fine.
    ///     The per-anchor steps use the same check (<see cref="SetAnchorStep" />).
    /// </summary>
    internal static ChartProposalRejection? CheckFrets(ProposalAnchor a, int capo)
    {
        var floor = AnchorFretSuggester.MinFret(capo);
        if (a.Fret < floor) return BelowCapo(a, floor, capo);
        return a.Fret > FretLimits.MaxFret || a.Width < 1 || a.Width > MaxWidth || a.Fret + Math.Max(a.Width, 4) - 1 > FretLimits.MaxFret
            ? new(ChartProposalRejectionCodes.AnchorRange, $"fret {a.Fret} width {a.Width} is off the neck", a.Position)
            : null;
    }
}
