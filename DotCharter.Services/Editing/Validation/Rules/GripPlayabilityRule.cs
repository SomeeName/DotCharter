namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     D114 to D117: grips no hand can play, judged by <see cref="GripPlayability" />. A barre over a string
///     another finger frets lower (D114), fingers in crossed order on neighbouring strings (D115), one finger on two
///     frets (D116) and a held grip wider than a hand can stretch (D117, <see cref="GripPlayability.TooWide" />).
///     <para>
///         Both chord grips and hand-shape grips are checked; a hand shape's grip includes its ghost strings,
///         because the hand holds them too. <b>One finding per grip and fault</b>, on the first sound that uses
///         the grip: a grip repeated two hundred times is still one mistake, fixed in one place.
///     </para>
/// </summary>
public sealed class GripPlayabilityRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var arr = context.Arrangement;
        var seen = new HashSet<int>();
        foreach (var level in arr.Levels)
        {
            foreach (var hs in level.HandShapes)
            {
                if (context.HandShapeTemplate(hs) is { } template && seen.Add(template.Id))
                    Report(context, issues, template, hs.Position, null, hs);
            }

            foreach (var chord in level.Chords)
            {
                if (context.ChordTemplateFor(chord) is { } template && seen.Add(template.Id))
                    Report(context, issues, template, chord.Position, chord, null);
            }
        }
    }

    private static void Report(ArrangementValidationContext context, ICollection<ArrangementIssue> issues,
        ChordTemplate template, FractionalPosition position, Chord? chord, HandShape? handShape)
    {
        var faults = GripPlayability.Faults(template, context.Arrangement.Capo);
        if (faults.Count == 0) return;
        var timeMs = position.GetPositionMs(context.Beats);
        // One finding per kind of fault: two crossed pairs in one grip are fixed by one re-fingering.
        foreach (var fault in faults.DistinctBy(f => f.Kind))
        {
            var (type, key, args) = Describe(fault);
            issues.Add(ArrangementIssues.Make(type, key, timeMs, chord: chord, handShape: handShape, args: args));
        }
    }

    internal static (ArrangementIssueType Type, string Key, object[] Args) Describe(GripFault fault) => fault.Kind switch
    {
        GripFaultKind.BarreOverLowerFret => (ArrangementIssueType.GripBarreOverLowerFret,
            "Validation_GripBarreOverLowerFret", [fault.Finger, fault.Fret, fault.OtherFret]),
        GripFaultKind.CrossedFingers => (ArrangementIssueType.GripCrossedFingers,
            "Validation_GripCrossedFingers", [fault.Finger, fault.Fret, fault.OtherFinger, fault.OtherFret]),
        GripFaultKind.FingerOnTwoFrets => (ArrangementIssueType.GripFingerOnTwoFrets,
            "Validation_GripFingerOnTwoFrets", [fault.Finger, fault.Fret, fault.OtherFret]),
        _ => (ArrangementIssueType.GripStretchTooWide, "Validation_GripStretchTooWide", [fault.Fret, fault.OtherFret])
    };
}
