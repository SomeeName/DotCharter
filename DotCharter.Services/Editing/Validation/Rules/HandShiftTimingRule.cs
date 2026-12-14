using DotCharter.Services.Editing.Anchors;

namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     When an FHP moves the hand, against the sounds around it:
///     <list type="bullet">
///         <item>D128 late shift, a warning: the sounds just before the FHP already lie outside the FHP before it and
///         fit this one, so the hand has to be there one sound earlier. Exact: those sounds are L05 under the old FHP.
///         A shift on a hammer-on or a pull-off is D53 or I42 and is left to them.</item>
///         <item>D129 one-note microshift, a hint: the hand moves for one sound that already fits the FHP before or the
///         FHP after it. A judgement call (a slide into the note may want it), so it is a plain warning the charter
///         can ignore. A pitched slide, its start or its landing (D123), and a one-fret bounce (D127) are judged
///         elsewhere. A move the hand needs is no microshift either: a grip whose fingering only fits the new FHP,
///         or a bend or vibrato the move takes off the little finger.</item>
///     </list>
///     Open strings and taps hold no fret, so they fit any FHP.
/// </summary>
public sealed class HandShiftTimingRule : IArrangementRule
{
    private const int DefaultWidth = 4;

    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var phrases = context.PlayablePhrases.Select(p => p.Position).ToList();
        foreach (var level in context.Arrangement.Levels)
        {
            if (level.Anchors.Count < 2) continue;
            var anchors = level.Anchors.OrderBy(a => a.Position).ToList();
            var sounds = Sounds(level);
            var bounces = FhpRedundancy.Find(level, level.Anchors, phrases).Where(f => f.Kind == FhpRedundancy.Kind.Bounce)
                .Select(f => f.Anchor).ToHashSet();
            for (var i = 1; i < anchors.Count; i++)
            {
                var old = anchors[i - 1];
                var anchor = anchors[i];
                if (old.Fret == anchor.Fret || old.Position == anchor.Position) continue;
                var ms = anchor.Position.GetPositionMs(context.Beats);
                if (LateFrom(sounds, old, anchor) is { } first)
                {
                    issues.Add(ArrangementIssues.Make(ArrangementIssueType.FhpShiftLate, "Validation_FhpShiftLate", ms,
                        anchor: anchor, args: [anchor.Fret, old.Fret, first.Position.GetPositionMs(context.Beats) / 1000.0]));
                }

                var next = i + 1 < anchors.Count ? anchors[i + 1] : null;
                if (next != null && !bounces.Contains(anchor) && IsMicroshift(context, level, sounds, old, anchor, next) is { } fits)
                {
                    issues.Add(ArrangementIssues.Make(ArrangementIssueType.FhpOneNoteMicroshift, "Validation_FhpOneNoteMicroshift",
                        ms, anchor: anchor, args: [anchor.Fret, fits.Fret]));
                }
            }
        }
    }

    /// <summary>One sound start: its position, the frets it holds (slide targets included), the frets it is struck on (no
    ///     slide targets), whether it is legato, whether a pitched slide lands on it and whether it starts one.</summary>
    private sealed record Sound(FractionalPosition Position, List<int> Frets, List<int> Struck, bool Legato, bool SlideLanding, bool Slides);

    private static List<Sound> Sounds(ChartLevel level)
    {
        var landings = level.Notes.Where(n => n.SlideTo.HasValue && !n.UnpitchedSlide).Select(n => n.EndPosition)
            .Concat(level.Chords.Where(c => c.ChordNotes.Any(cn => cn.SlideTo.HasValue && !cn.UnpitchedSlide)).Select(c => c.EndPosition))
            .ToHashSet();
        var parts = new List<(FractionalPosition At, List<int> Frets, List<int> Struck, bool Legato, bool Slides)>();
        foreach (var n in level.Notes)
        {
            parts.Add((n.Position, Frets(n.Fret, n.SlideTo, n.UnpitchedSlide, n.Hopo), Frets(n.Fret, null, false, n.Hopo),
                IsLegato(n.Hopo), IsPitchedSlide(n.SlideTo, n.UnpitchedSlide)));
        }

        foreach (var c in level.Chords)
        {
            parts.Add((c.Position, [.. c.ChordNotes.SelectMany(cn => Frets(cn.Fret, cn.SlideTo, cn.UnpitchedSlide, cn.Hopo))],
                [.. c.ChordNotes.SelectMany(cn => Frets(cn.Fret, null, false, cn.Hopo))], c.ChordNotes.Count > 0 && c.ChordNotes.All(cn => IsLegato(cn.Hopo)),
                c.ChordNotes.Any(cn => IsPitchedSlide(cn.SlideTo, cn.UnpitchedSlide))));
        }

        return
        [
            .. parts.GroupBy(p => p.At).OrderBy(g => g.Key)
                .Select(g => new Sound(g.Key, [.. g.SelectMany(p => p.Frets)], [.. g.SelectMany(p => p.Struck)], g.All(p => p.Legato), landings.Contains(g.Key),
                    g.Any(p => p.Slides)))
        ];
    }

    private static List<int> Frets(int fret, int? slideTo, bool unpitched, HopoType hopo)
    {
        if (fret <= 0 || hopo == HopoType.Tap) return [];
        return slideTo is { } to && to > 0 && !unpitched ? [fret, to] : [fret];
    }

    private static bool IsLegato(HopoType hopo) => hopo is HopoType.HammerOn or HopoType.PullOff;

    private static bool IsPitchedSlide(int? slideTo, bool unpitched) => slideTo is > 0 && !unpitched;

    private static bool Holds(FretAnchor anchor, Sound sound) => Holds(anchor, sound.Frets);

    private static bool Holds(FretAnchor anchor, List<int> frets)
    {
        var top = anchor.Fret + Math.Max(DefaultWidth, anchor.Width) - 1;
        return frets.All(f => f >= anchor.Fret && f <= top);
    }

    // D128: walking back from the FHP over the sounds that fit it, the earliest one the FHP before it cannot hold. A
    // slide's end fret belongs to the note it lands on: the FHP before only has to hold where the slide starts.
    /// <summary>
    ///     Where a late <paramref name="anchor" /> (D128) belongs: the first of the sounds before it that the FHP before it
    ///     does not hold and it does. Null when the shift is not late. The Issues tab's fix moves it there.
    /// </summary>
    public static FractionalPosition? LateShiftTarget(ChartLevel level, FretAnchor anchor)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(anchor);
        var old = level.Anchors.Where(a => a.Position < anchor.Position).MaxBy(a => a.Position);
        if (old == null || old.Fret == anchor.Fret) return null;
        return LateFrom(Sounds(level), old, anchor)?.Position;
    }

    private static Sound? LateFrom(List<Sound> sounds, FretAnchor old, FretAnchor anchor)
    {
        if (sounds.FirstOrDefault(s => s.Position == anchor.Position) is { Legato: true }) return null;
        Sound? first = null;
        for (var i = sounds.Count - 1; i >= 0; i--)
        {
            var sound = sounds[i];
            if (sound.Position >= anchor.Position) continue;
            if (sound.Position <= old.Position || !Holds(anchor, sound)) break;
            if (!Holds(old, sound.Struck)) first = sound;
        }

        return first;
    }

    // D129: the FHP governs exactly one sound, which the FHP before or after it already holds. Returns that FHP.
    private static FretAnchor? IsMicroshift(ArrangementValidationContext context, ChartLevel level, List<Sound> sounds, FretAnchor old, FretAnchor anchor, FretAnchor next)
    {
        var governed = sounds.Where(s => s.Position >= anchor.Position && s.Position < next.Position).ToList();
        if (governed.Count != 1) return null;
        var sound = governed[0];
        // A pitched slide moves the hand by itself, so an FHP for it picks the finger that slides (D123's fix), not a
        // needless move, even when both of its frets fit the FHP around it.
        if (sound.SlideLanding || sound.Slides || sound.Frets.Count == 0 || sound.Position != anchor.Position) return null;
        if (context.AnchorAt(level, anchor.Position) != anchor) return null;
        var fits = Holds(old, sound) ? old : Holds(next, sound) && next.Fret != anchor.Fret ? next : null;
        if (fits == null || NeedsTheMove(context, level, anchor, fits)) return null;
        return fits;
    }

    // A move the hand needs though the other FHP holds the frets. A grip whose fingering only fits the new FHP
    // (a chord shape sliding a fret at a time, finger 1 on the same fret each time), or a bend or vibrato that the move
    // takes off the little finger and puts on finger 3 or 2.
    private static bool NeedsTheMove(ArrangementValidationContext context, ChartLevel level, FretAnchor anchor, FretAnchor fits)
    {
        var at = anchor.Position;
        var capo = context.Arrangement.Capo;
        foreach (var template in GripsAt(context, level, at))
        {
            if (IndexFingerPosition.Find(template, capo) is { } index && index.Allows(anchor) && !index.Allows(fits)) return true;
        }

        var bent = level.Notes.Where(n => n.Position == at).Cast<IGuitarSound>()
            .Concat(level.Chords.Where(c => c.Position == at).SelectMany(c => c.ChordNotes));
        return bent.Any(s => s.Fret > 0 && (s.Vibrato || s.BendValues.Any(b => Math.Abs(b.Step) > 0.0001))
            && Finger(fits, s.Fret) == 4 && Finger(anchor, s.Fret) is 2 or 3);
    }

    // The fingerings stated for the sound at the FHP: each chord's own template, and the hand shape over it.
    private static IEnumerable<ChordTemplate> GripsAt(ArrangementValidationContext context, ChartLevel level, FractionalPosition at)
    {
        foreach (var chord in level.Chords.Where(c => c.Position == at))
        {
            if (context.ChordTemplateFor(chord) is { } template) yield return template;
        }

        foreach (var shape in level.HandShapes.Where(h => h.Covers(at)))
        {
            if (context.HandShapeTemplate(shape) is { } template) yield return template;
        }
    }

    // Rocksmith's finger for a fret under an FHP: 1 + (fret - FHP) - (width - 4), clamped to 1..4.
    private static int Finger(FretAnchor anchor, int fret) =>
        Math.Clamp(1 + (fret - anchor.Fret) - IndexFingerPosition.Stretch(anchor), 1, 4);
}
