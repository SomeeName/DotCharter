using DotCharter.Core.Linking;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D134: a bar plays a riff that other bars repeat exactly, except for one or two notes: often one transcription
///     slip. One finding per change (neighbouring differing notes, up to a beat apart, count as one), on the odd bar, naming the bars that play the riff and what they
///     play there. Only the hardest level is read (links compare only that level, and the easier levels are derived
///     from it). The matcher (<see cref="NearRepeatFinder" />) builds one index per pass and compares bars through an
///     inverted index, never note by note against every other bar.
/// </summary>
public sealed class NearRepeatRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        if (context.Arrangement.Levels.MaxBy(l => l.DifficultyIndex) is not { } level) return;
        if (level.Notes.Count + level.Chords.Count < NearRepeatFinder.MinSounds * 3) return;
        var index = new MeasureContentIndex(context.Arrangement, level, context.Beats, MeasureContentOptions.SoundsOnly);
        var groups = NearRepeatFinder.Find(index);
        if (groups.Count == 0) return;
        var bars = BarNumbers(context.Beats);
        foreach (var group in groups)
        {
            var riff = string.Join(", ", group.ReferenceMeasures.Select(m => bars[index.Measures[m].StartBeat]));
            foreach (var bar in group.Variants)
            {
                var start = index.Measures[bar.Measure].Start;
                foreach (var cluster in Clusters(bar.Differences))
                {
                    var first = cluster.FirstOrDefault(d => d.Other is not null) ?? cluster[0];
                    var at = first.Other switch { GuitarNote n => n.Position, Chord c => c.Position, _ => start + first.Beat };
                    var barNumber = bars[index.Measures[bar.Measure].StartBeat];
                    var (key, args) = cluster.Count == 1 ? Single(cluster[0], barNumber, riff, group.ReferenceMeasures.Count) : Grouped(cluster, barNumber, riff, group.ReferenceMeasures.Count);
                    issues.Add(ArrangementIssues.Make(ArrangementIssueType.NearRepeatBar, key,
                        at.GetPositionMs(context.Beats), note: first.Other as GuitarNote, chord: first.Other as Chord,
                        args: args));
                }
            }
        }
    }

    /// <summary>Differences at most a beat apart belong to one change (a held chord in place of two short ones), so they share a finding.</summary>
    private static List<List<NearRepeatNote>> Clusters(IReadOnlyList<NearRepeatNote> differences)
    {
        var clusters = new List<List<NearRepeatNote>>();
        foreach (var difference in differences)
        {
            if (clusters.Count > 0 && difference.Beat - clusters[^1][^1].Beat <= Fraction.One) clusters[^1].Add(difference);
            else clusters.Add([difference]);
        }

        return clusters;
    }

    private static (string Key, object[] Args) Single(NearRepeatNote difference, int barNumber, string riff, int copies) =>
        difference.Detail == NearRepeatDetail.None
            ? ("Validation_NearRepeatBar", [barNumber, riff, copies, NearRepeatFinder.Describe(difference.Other), NearRepeatFinder.Describe(difference.Reference)])
            : ("Validation_NearRepeatBarSameFrets", [barNumber, riff, copies, NearRepeatFinder.Describe(difference.Other), new IssueTextRef(DetailKey(difference.Detail))]);

    private static (string Key, object[] Args) Grouped(List<NearRepeatNote> cluster, int barNumber, string riff, int copies)
    {
        var parts = cluster.Select(Part).ToList();
        var text = parts[0];
        for (var i = 1; i < parts.Count; i++) text = new IssueTextRef("Validation_NearRepeatJoin", [text, parts[i]]);
        return ("Validation_NearRepeatBarGroup", [barNumber, riff, copies, text]);
    }

    private static IssueTextRef Part(NearRepeatNote difference) => difference.Detail == NearRepeatDetail.None
        ? new IssueTextRef("Validation_NearRepeatPart", [NearRepeatFinder.Describe(difference.Other), NearRepeatFinder.Describe(difference.Reference)])
        : new IssueTextRef("Validation_NearRepeatPartSameFrets", [NearRepeatFinder.Describe(difference.Other), new IssueTextRef(DetailKey(difference.Detail))]);

    private static string DetailKey(NearRepeatDetail detail) => detail switch
    {
        NearRepeatDetail.SoundKind => "Validation_NearRepeatDetail_SoundKind",
        NearRepeatDetail.ChordShape => "Validation_NearRepeatDetail_ChordShape",
        NearRepeatDetail.Technique => "Validation_NearRepeatDetail_Technique",
        NearRepeatDetail.Bend => "Validation_NearRepeatDetail_Bend",
        _ => "Validation_NearRepeatDetail_Other"
    };

    /// <summary>The bar number (<see cref="BarCount" />) at every beat, built once per pass.</summary>
    private static int[] BarNumbers(IList<BeatMarker> beats)
    {
        var numbers = new int[beats.Count + 1];
        var count = BarCount.Zero;
        for (var i = 0; i < beats.Count; i++)
        {
            count = count.Advance(beats[i].IsMeasure);
            numbers[i] = count.Bar;
        }

        numbers[beats.Count] = count.Bar;
        return numbers;
    }
}
