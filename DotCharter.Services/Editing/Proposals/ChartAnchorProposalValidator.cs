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

    /// <summary>Checks an anchor request against the level; a plan, or why not.</summary>
    public static bool TryPlan(ChartProposalRequest request, Arrangement arrangement, ChartLevel level,
        out ChartSoundPlan? plan, out ChartProposalRejection? rejection)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        plan = null;
        var span = new ChartSoundPlan(request.Start!.Value, request.End, null, []);
        var templates = new Dictionary<int, ChordTemplate>();
        foreach (var t in arrangement.ChordTemplates) templates.TryAdd(t.Id, t);
        if (!EchoesNotes(request.Notes!, level, span, out rejection) ||
            !EchoesChords(request.Chords!, arrangement, level, span, templates, out rejection) ||
            !TryAnchors(request.Anchors!, span, arrangement.Capo, out rejection))
        {
            return false;
        }

        var shown = ChartSoundFacts.AnchorsIn(level, span);
        if (shown.SequenceEqual(request.Anchors!))
        {
            rejection = new(ChartProposalRejectionCodes.NoChange, "the anchors are the chart's own", span.Start);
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

    private static bool EchoesNotes(IReadOnlyList<ProposalNote> echoed, ChartLevel level, ChartSoundPlan span,
        out ChartProposalRejection? rejection)
    {
        rejection = null;
        var live = ChartSoundFacts.NotesIn(level, span).ToDictionary(n => (n.Position, n.StringIndex), n => n.Fret);
        var seen = new HashSet<(FractionalPosition, int)>();
        foreach (var n in echoed)
        {
            if (!live.TryGetValue((n.Position, n.StringIndex), out var fret))
                rejection = new(ChartProposalRejectionCodes.UnknownSound, $"there is no note on string {n.StringIndex} here", n.Position);
            else if (!seen.Add((n.Position, n.StringIndex)))
                rejection = new(ChartProposalRejectionCodes.Duplicate, $"the note on string {n.StringIndex} is listed twice", n.Position);
            else if (fret != n.Fret)
                rejection = new(ChartProposalRejectionCodes.FretsChanged, $"the note on string {n.StringIndex} is on fret {fret}, not {n.Fret}", n.Position);
            if (rejection is not null) return false;
        }

        var missing = live.Keys.FirstOrDefault(k => !seen.Contains(k));
        if (seen.Count == live.Count) return true;
        rejection = new(ChartProposalRejectionCodes.SoundMissing,
            $"{live.Count - seen.Count} note(s) of the span are missing from the proposal", missing.Position);
        return false;
    }

    private static bool EchoesChords(IReadOnlyList<ProposalChord> echoed, Arrangement arrangement, ChartLevel level,
        ChartSoundPlan span, Dictionary<int, ChordTemplate> templates, out ChartProposalRejection? rejection)
    {
        rejection = null;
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
                rejection = new(ChartProposalRejectionCodes.UnknownSound, "there is no chord here", c.Position);
            else if (!seen.Add(c.Position))
                rejection = new(ChartProposalRejectionCodes.Duplicate, "this chord is listed twice", c.Position);
            else if (!c.Frets.SequenceEqual(frets))
                rejection = FretsChanged(c, frets);
            if (rejection is not null) return false;
        }

        if (seen.Count == live.Count) return true;
        rejection = new(ChartProposalRejectionCodes.SoundMissing,
            $"{live.Count - seen.Count} chord(s) of the span are missing from the proposal",
            live.Keys.First(p => !seen.Contains(p)));
        return false;
    }

    private static ChartProposalRejection FretsChanged(ProposalChord c, int[] frets) =>
        new(ChartProposalRejectionCodes.FretsChanged,
            $"frets [{string.Join(",", c.Frets)}] are not the chart's [{string.Join(",", frets)}]", c.Position);

    private static ChartProposalRejection BelowCapo(ProposalAnchor a, int floor, int capo) =>
        new(ChartProposalRejectionCodes.AnchorBelowCapo,
            $"fret {a.Fret} is below the lowest legal anchor fret {floor} (capo {capo}, L02)", a.Position);

    private static bool TryAnchors(IReadOnlyList<ProposalAnchor> anchors, ChartSoundPlan span, int capo,
        out ChartProposalRejection? rejection)
    {
        rejection = null;
        if (anchors.Count == 0 || anchors[0].Position != span.Start)
        {
            rejection = new(ChartProposalRejectionCodes.AnchorAtStart, "the first anchor is not at the span's start", span.Start);
            return false;
        }

        var floor = AnchorFretSuggester.MinFret(capo);
        for (var i = 0; i < anchors.Count; i++)
        {
            var a = anchors[i];
            if (!span.Contains(a.Position) || (i > 0 && a.Position <= anchors[i - 1].Position))
                rejection = new(ChartProposalRejectionCodes.AnchorPlacement, "the anchor is outside the span or not after the one before it", a.Position);
            else if (a.Fret < floor)
                rejection = BelowCapo(a, floor, capo);
            else if (a.Fret > FretLimits.MaxFret || a.Width < 1 || a.Width > MaxWidth || a.Fret + Math.Max(a.Width, 4) - 1 > FretLimits.MaxFret)
                rejection = new(ChartProposalRejectionCodes.AnchorRange, $"fret {a.Fret} width {a.Width} is off the neck", a.Position);
            if (rejection is not null) return false;
        }

        return true;
    }
}
