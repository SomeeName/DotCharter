using DotCharter.Core.Domain.Events;
using DotCharter.Localization;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Presentation.Screens.Editor.Inspector;

/// <summary>
///     What a chart-steps proposal does, one short line per step in the UI language: "Copy sections and phrases from Lead
///     to Bass", "split hand shape 34.1 at 34.2+1/2". A step with no line of its own is described from its contract: its
///     name and the places it names (<see cref="ChartStepPlaces" />).
/// </summary>
public static class ChartOperationProposalText
{
    /// <summary>
    ///     How many steps the row itself spells out, one line each; the rest are counted, and the tooltip has them all.
    ///     A step that ignores a finding is always spelled out, however many come before it: the charter must see what
    ///     an AI app wants hidden before accepting it.
    /// </summary>
    public const int ShownInRow = 5;

    public static string Short(IReadOnlyList<ChartOperationStep> steps, ILocalizationService localization, IList<BeatMarker> beats)
    {
        var shown = steps.Where((s, i) => i < ShownInRow || s is IgnoreFindingStep).ToList();
        var lines = shown.Select(s => Line(s, localization, beats)).ToList();
        if (steps.Count > shown.Count)
            lines.Add(localization.Plural("Proposals_Step_MoreOne", "Proposals_Step_More", steps.Count - shown.Count));
        return string.Join(Environment.NewLine, lines);
    }

    public static string Full(IReadOnlyList<ChartOperationStep> steps, ILocalizationService localization, IList<BeatMarker> beats) =>
        string.Join(Environment.NewLine, steps.Select((s, i) => $"{i + 1}. {Line(s, localization, beats)}"));

    /// <summary>A step described from its contract: its name in words and the places it names, spelled on the grid.</summary>
    public static string FromContract(ChartOperationStep step, ILocalizationService localization, IList<BeatMarker> beats)
    {
        var words = OpWords(step.Op, localization);
        var places = ChartStepPlaces.Of(step);
        if (places.Count == 0) return words;
        var first = ChartStepPlaces.Spell(beats, places[0].Position);
        if (places.Count == 1) return localization.Format("Proposals_StepLine_At", words, first);
        var second = ChartStepPlaces.Spell(beats, places[1].Position);
        return localization.Format(places[1].Role switch
        {
            ChartStepPlaceRole.To => "Proposals_StepLine_To",
            ChartStepPlaceRole.Through => "Proposals_StepLine_Through",
            _ => "Proposals_StepLine_Inside"
        }, words, first, second);
    }

    // The editor's own names for the steps charters meet most; any other step reads its name with the dashes as spaces.
    private static string OpWords(string op, ILocalizationService localization) => op switch
    {
        SplitHandShapeStep.Name => localization["Proposals_Op_SplitHandShape"],
        MergeHandShapesStep.Name => localization["Proposals_Op_MergeHandShapes"],
        RemoveHandShapeStep.Name => localization["Proposals_Op_RemoveHandShape"],
        SetHandShapeSpanStep.Name => localization["Proposals_Op_SetHandShapeSpan"],
        SetAnchorStep.Name => localization["Proposals_Op_SetAnchor"],
        MoveAnchorStep.Name => localization["Proposals_Op_MoveAnchor"],
        RemoveAnchorStep.Name => localization["Proposals_Op_RemoveAnchor"],
        AddEventStep.Name => localization["Proposals_Op_AddEvent"],
        MoveEventStep.Name => localization["Proposals_Op_MoveEvent"],
        RemoveEventStep.Name => localization["Proposals_Op_RemoveEvent"],
        _ => op.Replace('-', ' ')
    };

    public static string StepLine(ChartOperationStep step, ILocalizationService localization, IList<BeatMarker> beats) => Line(step, localization, beats);

    private static string Line(ChartOperationStep step, ILocalizationService localization, IList<BeatMarker> beats) => step switch
    {
        CopyStructureStep copy => localization.Format("Proposals_Step_CopyStructure", copy.From.Name, copy.To.Name),
        CopyEditsStep edits => localization.Format("Proposals_Step_CopyEdits", edits.From.Name, edits.To.Name),
        AddSilenceStep silence => localization.Format(silence.AtStart ? "Proposals_Step_AddSilenceAtStart" : "Proposals_Step_AddSilenceAtEnd",
            silence.Seconds.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture)),
        CreateLinkStep link => localization.Format("Proposals_Step_CreateLink", Names(link.Runs)),
        LinkAllStep all => localization.Format("Proposals_Step_LinkAll", string.Join(", ", all.Arrangements.Select(a => a.Name))),
        AddLinkPlacementStep add => localization.Format("Proposals_Step_AddLinkPlacement", Names(add.Runs), add.Group.Letter),
        UnlinkStep unlink => localization.Format("Proposals_Step_Unlink", Names(unlink.Runs), unlink.Group.Letter),
        SplitLinkGroupStep split => localization.Format("Proposals_Step_SplitLinkGroup", split.Group.Letter),
        RenameLinkGroupStep rename => localization.Format("Proposals_Step_RenameLinkGroup", rename.Group.Letter, rename.NewName),
        FixChartStep fix => localization[fix.Groups switch
        {
            DotCharter.Services.Editing.Maintenance.FixChartGroups.Errors => "Proposals_Step_FixChartErrors",
            DotCharter.Services.Editing.Maintenance.FixChartGroups.Polish => "Proposals_Step_FixChartPolish",
            _ => "Proposals_Step_FixChartBoth"
        }],
        ExportFixStep export => localization.Format(export.Fix switch
        {
            DotCharter.Services.Export.Validation.ExportFixKind.FillFhp => "Proposals_Step_ExportFixFillFhp",
            DotCharter.Services.Export.Validation.ExportFixKind.GenerateStructure => "Proposals_Step_ExportFixStructure",
            _ => "Proposals_Step_ExportFixAutoFix"
        }, export.Arrangement.Name),
        GenerateHandShapesStep shapes => localization.Format("Proposals_Step_GenerateHandShapes", shapes.Arrangement.Name),
        GenerateFhpStep fhp => localization.Format("Proposals_Step_GenerateFhp", fhp.Arrangement.Name),
        GenerateLevelsStep levels => localization.Format("Proposals_Step_GenerateLevels", levels.Levels, levels.Arrangement.Name),
        GenerateFingeringsStep fingerings => localization.Format("Proposals_Step_GenerateFingerings", fingerings.Arrangement.Name),
        GenerateFhpRangeStep range => localization.Format("Proposals_Step_GenerateFhpRange", range.Span.Arrangement.Name),
        SuggestAnchorsStep suggest => localization.Format("Proposals_Step_SuggestAnchors", suggest.Span.Arrangement.Name),
        DlcBuilderFixesStep dlc => localization.Format("Proposals_Step_DlcBuilderFixes", dlc.Arrangement.Name),
        _ => FindingLine(step, localization, beats)
    };

    // The steps about one finding: fix it, ignore it, list it again; any other step goes on to the unlink lines.
    private static string FindingLine(ChartOperationStep step, ILocalizationService localization, IList<BeatMarker> beats) => step switch
    {
        FixFindingStep finding => localization.Format(finding.Alternative ? "Proposals_Step_FixFindingAlternative" : "Proposals_Step_FixFinding",
            finding.Code, finding.Ms.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture), finding.Arrangement.Name),
        IgnoreFindingStep ignore => localization.Format("Proposals_Step_IgnoreFinding",
            ignore.Code, ignore.Ms.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture), ignore.Arrangement.Name),
        UnignoreFindingStep restore => localization.Format("Proposals_Step_UnignoreFinding",
            restore.Code, restore.Ms.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture), restore.Arrangement.Name),
        _ => UnlinkAllLine(step, localization, beats)
    };

    // Unlink all: the arrangements it names, or the whole project; any other step goes on to the grip and hand-shape lines.
    private static string UnlinkAllLine(ChartOperationStep step, ILocalizationService localization, IList<BeatMarker> beats) => step switch
    {
        UnlinkAllStep { Arrangements: { Count: > 0 } named } => localization.Format("Proposals_Step_UnlinkAll", string.Join(", ", named.Select(a => a.Name))),
        UnlinkAllStep => localization["Proposals_Step_UnlinkAllProject"],
        CopyToNearRepeatsStep near => localization.Format("Proposals_Step_CopyToNearRepeats", BarAt(beats, near.Bar.BeatId), near.Arrangement.Name),
        _ => ShapeLine(step, localization, beats)
    };

    // The grip and hand-shape steps.
    private static string ShapeLine(ChartOperationStep step, ILocalizationService localization, IList<BeatMarker> beats) => step switch
    {
        PairFingeringStep pair => localization.Format(pair.Pair == DotCharter.Services.Editing.Fixing.TwoFretPair.PowerChord
            ? "Proposals_Step_PowerChordFingering"
            : "Proposals_Step_OctaveFingering", pair.Arrangement.Name),
        ChordFlagStep flag => localization.Format("Proposals_Step_ChordFlag", flag.Span.Arrangement.Name),
        GhostGemsStep ghost => localization.Format(ghost.Unghost ? "Proposals_Step_Unghost" : "Proposals_Step_GhostGems", ghost.Span.Arrangement.Name),
        TappedHarmonicStep tapped => localization.Format("Proposals_Step_TappedHarmonic", tapped.Span.Arrangement.Name),
        GenerateArpeggioStep arpeggio => localization.Format("Proposals_Step_GenerateArpeggio", arpeggio.Span.Arrangement.Name),
        AcceptSuggestedArpeggiosStep accept => localization.Format("Proposals_Step_AcceptSuggestedArpeggios", accept.Span.Arrangement.Name),
        _ => FromContract(step, localization, beats)
    };

    // The bar number (BarCount, the timeline's) of the beat at index beat.
    private static int BarAt(IList<BeatMarker> beats, int beat)
    {
        var count = DotCharter.Core.Timing.BarCount.Zero;
        for (var i = 0; i <= beat && i < beats.Count; i++) count = count.Advance(beats[i].IsMeasure);
        return count.Bar;
    }

    private static string Names(IReadOnlyList<LinkRunTarget> runs) => string.Join(", ", runs.Select(r => r.Arrangement.Name).Distinct());
}
