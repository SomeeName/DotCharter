namespace DotCharter.Services.Editing.FretAnchors;

/// <summary>
///     The generator's last word on pitched slides: after the walk and its post-passes, a slide that moves the hand
///     while the generated FHP stays on the same fret gets the FHPs <see cref="SlideHandShift.Plan" /> places, the same
///     placement the D123 fix makes. The walk plants a landing FHP (P2), but a later note that reaches back below it
///     pulls that FHP down again (the group descend), which leaves the slide with no shift.
/// </summary>
internal static class SlideLandingPass
{
    public static void Apply(List<FretAnchor> anchors, ChartLevel level, int capo, FractionalPosition? rangeStart,
        FractionalPosition? rangeEnd)
    {
        if (anchors.Count == 0) return;
        var slides = level.Notes.Select(n => SlideHandShift.Of(n)).Concat(level.Chords.Select(c => SlideHandShift.Of(c)))
            .OfType<SlideHandShift.Slide>().OrderBy(s => s.Start).ToList();
        foreach (var slide in slides)
        {
            if ((rangeStart is { } from && slide.Start < from) || (rangeEnd is { } to && slide.End > to)) continue;
            foreach (var anchor in SlideHandShift.Plan(level, anchors, slide, capo) ?? []) Put(anchors, anchor);
        }
    }

    // Puts `anchor` in place of any at its position, keeping the list in position order.
    private static void Put(List<FretAnchor> anchors, FretAnchor anchor)
    {
        anchors.RemoveAll(a => a.Position == anchor.Position);
        var index = anchors.FindIndex(a => a.Position > anchor.Position);
        anchors.Insert(index < 0 ? anchors.Count : index, anchor);
    }
}
