using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The one-click repair of I31 (a hammer-on or pull-off onto the fret its string is already on):
///     take the hammer-on or pull-off off the note, one undo step. The note itself stays where it is,
///     so a slide that ends on that fret now simply rings into it.
/// </summary>
public static class HopoSameFretFix
{
    public static IChartAction? For(ArrangementIssue issue, ChartLevel level) =>
        issue.Type == ArrangementIssueType.HopoIntoSameNote
        && issue.Note is { Hopo: HopoType.HammerOn or HopoType.PullOff } note
        && level.Notes.Contains(note)
            ? new MutateNotesAction(level.Notes, [note], n => n.Hopo = HopoType.None)
            : null;
}
