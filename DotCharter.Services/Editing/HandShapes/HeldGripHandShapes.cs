using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.HandShapes;

/// <summary>
///     I50: a run of single notes that clearly forms ONE held grip but has no hand shape. It is
///     the suggester's own run (<see cref="HandShapeSuggester" />), read with a lower bar: at least three
///     single notes on at least three strings, one fret per string, inside the normal four-fret span. Two
///     strings are two notes taking turns, not a grip worth a bar. Using the suggester means the
///     dashed bars on the highway and this finding always agree, and a string that plays two frets (a
///     hammer-on or pull-off on one string) is neither. The fix adds the same bar as a NORMAL hand shape,
///     the way finished charts bar a held grip, on a normal template with the same frets when the chart
///     has one; the arpeggio bar is the alternative.
/// </summary>
public static class HeldGripHandShapes
{
    /// <summary>Fewest strings a hinted grip holds, the suggester's own minimum.</summary>
    public const int MinStrings = 3;

    /// <summary>The suggester's limits for the hint: three strings make a grip, declared or not.</summary>
    public static HandShapeSuggestOptions Options { get; } = new(MinStrings: MinStrings, MinStringsAlone: MinStrings);

    /// <summary>Fewest single notes a hinted run holds.</summary>
    public const int MinNotes = 3;

    /// <summary>The runs of <paramref name="level" /> the hint names.</summary>
    public static List<SuggestedHandShape> Find(Arrangement arrangement, ChartLevel level) =>
        [.. HandShapeSuggester.Suggest(arrangement, level, Options)
            .Where(s => s.NoteCount >= MinNotes && s.Frets.Count >= MinStrings && RingsTogether(level, s))];

    /// <summary>
    ///     True when the run's notes ring together, that is each note's sustain (a let-ring note is charted
    ///     as a sustain) reaches the next note. A fast lick that merely fits one hand position holds nothing, so it
    ///     gets no hint. The last note needs no sustain.
    /// </summary>
    private static bool RingsTogether(ChartLevel level, SuggestedHandShape run)
    {
        var onsets = level.Notes.Where(n => run.Covers(n.Position)).GroupBy(n => n.Position).OrderBy(g => g.Key).ToArray();
        for (var i = 0; i + 1 < onsets.Length; i++)
        {
            if (onsets[i].Max(n => n.Position + n.Sustain) < onsets[i + 1].Key) return false;
        }

        return true;
    }

    /// <summary>The first single note of <paramref name="run" />, the one the finding sits on.</summary>
    public static GuitarNote? FirstNote(ChartLevel level, SuggestedHandShape run) =>
        level.Notes.Where(n => run.Covers(n.Position)).OrderBy(n => n.Position).FirstOrDefault();

    /// <summary>
    ///     The fix for an I50 <paramref name="issue" />: the run's normal hand shape as one undo step, or null for another
    ///     finding or a run that is gone.
    /// </summary>
    public static IChartAction? Fix(IChordNamingPolicy policy, Arrangement arrangement, ChartLevel level, ArrangementIssue issue) =>
        Bar(policy, arrangement, level, issue, arpeggio: false);

    /// <summary>The alternative fix for an I50 <paramref name="issue" />: the run's arpeggio hand shape, or null.</summary>
    public static IChartAction? ArpeggioFix(IChordNamingPolicy policy, Arrangement arrangement, ChartLevel level, ArrangementIssue issue) =>
        Bar(policy, arrangement, level, issue, arpeggio: true);

    private static IChartAction? Bar(IChordNamingPolicy policy, Arrangement arrangement, ChartLevel level, ArrangementIssue issue, bool arpeggio)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        if (issue.Type != ArrangementIssueType.HeldGripWithoutHandShape || issue.Note is not { } note) return null;
        if (!level.Notes.Contains(note)) return null;

        var run = Find(arrangement, level).FirstOrDefault(r => r.Covers(note.Position));
        if (run == null) return null;

        var plan = HandShapeSuggestionAcceptor.Plan(policy, arrangement, level, [run], arpeggio);
        return plan.IsEmpty ? null : new CompositeAction(ArrangementHandShapeGenerator.BuildActions(policy, arrangement, plan));
    }
}
