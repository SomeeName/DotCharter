using DotCharter.Core.Linking;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D90: a note or chord sustain that ends closer to the next note or chord than the user's
///     minimum note distance setting (1/64 measure by default). D91: a note sustain shorter than
///     5 ms, too short to see or hear. What the next sound is, the gap and both fixes are
///     <see cref="ChartSpacingFix" />'s.
///     <para>
///         The gap is the setting and nothing more (read on every run; <see cref="SpacingGap.AppDefault" />
///         without a configuration service), the same gap the spacing clean-up the editor runs after
///         each change and before export (<c>ChartSpacingEnforcer</c>) leaves, so a sustain it spaced
///         is never reported. The message names the setting (<see cref="MinNoteDistanceText" />) and
///         the fix reads it back from there. A sound that starts less than one gap before the next
///         one is never reported (a fast strum keeps its strike sustain), nor is a Link-Next note, a
///         slide (its sustain is the slide's length), a chord with either, or a chord that lets other
///         notes pass.
///     </para>
///     <para>
///         Judged per level, reported once per position and code across levels, on the sound of the
///         level with the greatest <c>DifficultyIndex</c> (the Issues tab hides easier levels by default).
///     </para>
/// </summary>
public sealed class SustainSpacingRule : IArrangementRule
{
    private const string GapKey = "Validation_SustainTooCloseToNext";
    private const string ShortKey = "Validation_SustainUnderFiveMs";

    private readonly IConfigurationService? _config;

    public SustainSpacingRule()
    {
    }

    public SustainSpacingRule(IConfigurationService config) => _config = config;

    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var beats = context.Beats;
        var spacing = _config == null ? SpacingGap.AppDefault : ChartSpacingEnforcer.SpacingGapOf(_config.LoadAppConfig());
        var setting = MinNoteDistanceText.Of(spacing);
        var found = new SortedDictionary<(FractionalPosition, ArrangementIssueType), (ArrangementIssue Issue, int Difficulty)>();
        foreach (var level in context.Arrangement.Levels)
        {
            var positions = ChartSpacingFix.SoundPositions(level);
            foreach (var note in level.Notes)
            {
                if (note.LinkNext || note.Sustain <= FractionalPosition.Zero) continue;
                var slides = note.SlideTo.HasValue || note.UnpitchedSlide;
                var issue = ChartSpacingFix.IsUnderFiveMs(note.Position, note.Sustain, beats)
                    ? ArrangementIssues.Note(ArrangementIssueType.SustainUnderFiveMs, note, note.Position.GetPositionMs(beats), ShortKey)
                    : !slides && TooClose(positions, note.Position, note.Sustain, beats, spacing)
                        ? ArrangementIssues.Note(ArrangementIssueType.SustainTooCloseToNext, note,
                            note.Position.GetPositionMs(beats), GapKey, args: [setting])
                        : null;
                Keep(found, note.Position, issue, level.DifficultyIndex);
            }

            foreach (var chord in level.Chords)
            {
                if (chord.PassOtherNotes || chord.ChordNotes.Any(cn => cn.LinkNext || cn.SlideTo.HasValue || cn.UnpitchedSlide))
                    continue;
                if (!TooClose(positions, chord.Position, chord.EndPosition - chord.Position, beats, spacing)) continue;
                Keep(found, chord.Position, ArrangementIssues.Chord(ArrangementIssueType.SustainTooCloseToNext, chord,
                    chord.Position.GetPositionMs(beats), GapKey, args: [setting]), level.DifficultyIndex);
            }
        }

        foreach (var (issue, _) in found.Values) issues.Add(issue);
    }

    /// <summary>Whether the sustain ends closer to the next sound than the gap, with room for one.</summary>
    private static bool TooClose(FractionalPosition[] positions, FractionalPosition position, FractionalPosition sustain,
        IList<BeatMarker> beats, SpacingGap spacing) =>
        sustain > FractionalPosition.Zero && ChartSpacingFix.After(positions, position) is { } next &&
        ChartSpacingFix.LongestSustain(position, next, beats, spacing) is { } longest && sustain > longest;

    private static void Keep(SortedDictionary<(FractionalPosition, ArrangementIssueType), (ArrangementIssue Issue, int Difficulty)> found,
        FractionalPosition position, ArrangementIssue? issue, int difficulty)
    {
        if (issue == null) return;
        var key = (position, issue.Type);
        if (found.TryGetValue(key, out var seen) && seen.Difficulty > difficulty) return;
        found[key] = (issue, difficulty);
    }
}
