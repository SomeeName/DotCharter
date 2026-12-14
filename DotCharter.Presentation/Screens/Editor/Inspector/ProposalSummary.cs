using System.Windows.Input;
using DotCharter.Core.Domain.Events;
using DotCharter.Core.Domain.Primitives;
using DotCharter.Localization;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Presentation.Screens.Editor.Inspector;

/// <summary>What part of the chart a proposed change is about; the proposal detail groups its changes by this.</summary>
public enum ProposalChangeKind
{
    Fhp,
    ChordTemplates,
    Chords,
    HandShapes,
    Sections,
    Events,
    Notes,
    TempoMap,
    Lyrics,
    Tones,
    Links,
    Findings,
    Other
}

/// <summary>One proposed change: its kind, where it is (null for a change over a whole arrangement) and that place's measure.</summary>
public sealed record ProposalChange(ProposalChangeKind Kind, FractionalPosition? At, int? Measure);

/// <summary>The changes of one kind: how many, the measures they span and the earliest place.</summary>
public sealed record ProposalChangeGroup(ProposalChangeKind Kind, int Count, int? FirstMeasure, int? LastMeasure, FractionalPosition? First);

/// <summary>A line of the proposal detail, a group or one change; a click goes to <see cref="At" /> when there is one.</summary>
public sealed record ProposalLine(string Text, FractionalPosition? At)
{
    public ICommand? Jump { get; init; }

    public bool CanJump => At is not null;
}

/// <summary>
///     The proposal detail's readable summary: the changes grouped by kind, each with how many and the measures they
///     span ("FHP anchors: 12 changes in m. 17–55"), in the order the kinds first appear.
/// </summary>
public static class ProposalSummary
{
    // Words in an op name and the kind they mean; the first row with a word in the name wins, so the narrower come first.
    private static readonly (ProposalChangeKind Kind, string[] Words)[] OpWords =
    [
        (ProposalChangeKind.ChordTemplates, ["chord-template"]),
        (ProposalChangeKind.Fhp, ["anchor", "fhp"]),
        (ProposalChangeKind.HandShapes, ["hand-shape", "grip", "arpeggio"]),
        (ProposalChangeKind.Tones, ["tone"]),
        (ProposalChangeKind.Chords, ["chord", "fingering"]),
        (ProposalChangeKind.Sections, ["section", "phrase", "structure"]),
        (ProposalChangeKind.Events, ["event"]),
        (ProposalChangeKind.Lyrics, ["lyric", "vocal"]),
        (ProposalChangeKind.Links, ["link"]),
        (ProposalChangeKind.Findings, ["finding", "fix"]),
        (ProposalChangeKind.TempoMap, ["beat", "tempo", "measure", "grid", "silence", "bpm"]),
        (ProposalChangeKind.Notes, ["note", "refret", "slide", "time", "ghost", "harmonic"])
    ];

    /// <summary>The kind a chart step's op name is about.</summary>
    public static ProposalChangeKind KindOf(string op) =>
        OpWords.FirstOrDefault(row => row.Words.Any(w => op.Contains(w, StringComparison.Ordinal)), (ProposalChangeKind.Other, [])).Kind;

    /// <summary>The kind of a whole proposal that is not a list of chart steps.</summary>
    public static ProposalChangeKind KindOf(ChartProposalKind kind) => kind switch
    {
        ChartProposalKind.Anchors => ProposalChangeKind.Fhp,
        ChartProposalKind.Fingering or ChartProposalKind.ChordNames => ProposalChangeKind.Chords,
        ChartProposalKind.Structure => ProposalChangeKind.Sections,
        _ when kind.IsTone() => ProposalChangeKind.Tones,
        _ => ProposalChangeKind.Other
    };

    /// <summary>One change per step, at the first place the step names.</summary>
    public static IReadOnlyList<ProposalChange> Changes(IReadOnlyList<ChartOperationStep> steps, IList<BeatMarker> beats) =>
        [.. steps.Select(s => Change(KindOf(s.Op), ChartStepPlaces.Of(s) is [var first, ..] ? first.Position : null, beats))];

    public static ProposalChange Change(ProposalChangeKind kind, FractionalPosition? at, IList<BeatMarker> beats) =>
        new(kind, at, at is { } place && beats.Count > 0 ? MeasureOf(beats, place.BeatId) : null);

    /// <summary>The changes grouped by kind, in the order each kind first appears.</summary>
    public static IReadOnlyList<ProposalChangeGroup> Group(IEnumerable<ProposalChange> changes)
    {
        var groups = new List<ProposalChangeGroup>();
        foreach (var change in changes)
        {
            var index = groups.FindIndex(g => g.Kind == change.Kind);
            if (index < 0)
            {
                groups.Add(new ProposalChangeGroup(change.Kind, 1, change.Measure, change.Measure, change.At));
                continue;
            }

            var group = groups[index];
            groups[index] = group with
            {
                Count = group.Count + 1,
                FirstMeasure = Pick(group.FirstMeasure, change.Measure, Math.Min),
                LastMeasure = Pick(group.LastMeasure, change.Measure, Math.Max),
                First = group.First is { } known && (change.At is not { } at || known.CompareTo(at) <= 0) ? known : change.At
            };
        }

        return groups;
    }

    /// <summary>"FHP anchors: 12 changes in m. 17–55", in the UI language.</summary>
    public static string Text(ProposalChangeGroup group, ILocalizationService localization)
    {
        var name = localization[KindKey(group.Kind)];
        var count = localization.Plural("Proposals_Change", "Proposals_Changes", group.Count);
        return group switch
        {
            { FirstMeasure: { } first, LastMeasure: { } last } when last > first => localization.Format("Proposals_Group_LineSpan", name, count, first, last),
            { FirstMeasure: { } only } => localization.Format("Proposals_Group_LineOne", name, count, only),
            _ => localization.Format("Proposals_Group_Line", name, count)
        };
    }

    /// <summary>The summary lines of <paramref name="groups" />, each going to its earliest place on a click.</summary>
    public static IReadOnlyList<ProposalLine> Lines(IReadOnlyList<ProposalChangeGroup> groups, ILocalizationService localization, ICommand jump) =>
        [.. groups.Select(g => new ProposalLine(Text(g, localization), g.First) { Jump = jump })];

    /// <summary>One line per step, the step's own words, going to the step's first place on a click.</summary>
    public static IReadOnlyList<ProposalLine> StepLines(IReadOnlyList<ChartOperationStep> steps, ILocalizationService localization,
        IList<BeatMarker> beats, ICommand jump) =>
        [.. steps.Select(s => new ProposalLine(ChartOperationProposalText.StepLine(s, localization, beats),
            ChartStepPlaces.Of(s) is [var first, ..] ? first.Position : null) { Jump = jump })];

    /// <summary>The 1-based measure the beat <paramref name="beatIndex" /> falls in.</summary>
    public static int MeasureOf(IList<BeatMarker> beats, int beatIndex)
    {
        var measure = beats.Count > 0 && !beats[0].IsMeasure ? 1 : 0;
        var last = Math.Min(beatIndex, beats.Count - 1);
        for (var i = 0; i <= last; i++)
        {
            if (beats[i].IsMeasure) measure++;
        }

        return Math.Max(1, measure);
    }

    private static int? Pick(int? known, int? next, Func<int, int, int> pick) =>
        known is { } a ? next is { } b ? pick(a, b) : a : next;

    private static string KindKey(ProposalChangeKind kind) => kind switch
    {
        ProposalChangeKind.Fhp => "Proposals_Group_Fhp",
        ProposalChangeKind.ChordTemplates => "Proposals_Group_ChordTemplates",
        ProposalChangeKind.Chords => "Proposals_Group_Chords",
        ProposalChangeKind.HandShapes => "Proposals_Group_HandShapes",
        ProposalChangeKind.Sections => "Proposals_Group_Sections",
        ProposalChangeKind.Events => "Proposals_Group_Events",
        ProposalChangeKind.Notes => "Proposals_Group_Notes",
        ProposalChangeKind.TempoMap => "Proposals_Group_TempoMap",
        ProposalChangeKind.Lyrics => "Proposals_Group_Lyrics",
        ProposalChangeKind.Tones => "Proposals_Group_Tones",
        ProposalChangeKind.Links => "Proposals_Group_Links",
        ProposalChangeKind.Findings => "Proposals_Group_Findings",
        _ => "Proposals_Group_Other"
    };
}
