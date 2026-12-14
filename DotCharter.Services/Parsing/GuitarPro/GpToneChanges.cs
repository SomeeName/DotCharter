using System.Globalization;
using System.Xml.Linq;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>One sound switch read from a gpif track: the written bar, the offset into it in QUARTER notes, and
///     the sound's name.</summary>
public readonly record struct GpSoundSwitch(int Bar, Fraction Offset, string Sound);

/// <summary>
///     Guitar Pro tone changes: a GP7/8 track lists its sounds under <c>Track/Sounds</c> and switches between
///     them with track automations of type <c>Sound</c>.
///     <para>
///         <b>Reading.</b> An automation's <c>Bar</c> is the written bar index and its <c>Position</c> counts
///         QUARTER NOTES from the bar's start (2.5 in a 4/4 bar is the second half of beat 3). The master track's
///         tempo automations use the same element as a fraction of the bar; sound automations do not. The value is
///         <c>path;name;User|Factory</c> and the name becomes the tone key, made valid
///         (<see cref="RsToneAuthoring.SanitizeKey" />: "Clean 1" becomes "Clean_1"), so the tone can be defined later.
///         A switch in a repeated bar fires on every pass. With no switch at the very start, the track's first listed sound is the one playing.
///     </para>
///     <para>
///         <b>Placing</b> follows the tone rules the editor checks (<c>ToneConventionRule</c>, I30 and
///         <see cref="ToneChangeNudge" />): the sound playing at the first note is the base tone, and every later
///         switch to a different sound becomes one change one 32nd note before the first note at or after it,
///         measured on the beat grid with <see cref="ToneChangeNudge.ThirtySecondEarlier" />. Switches that land on
///         the same note keep only the last; a switch with no note after it is dropped. When the 32nd spot is taken
///         by another note or the 32nd would cross a phrase or section start, the change goes halfway between that
///         spot and the note instead, still before the note and never across the start. Only the first
///         <see cref="MaxTones" /> tones in order of use are kept; changes to the rest are dropped and reported.
///     </para>
/// </summary>
public static class GpToneChanges
{
    /// <summary>The most tones an arrangement switches between without the Extended Range mod.</summary>
    public const int MaxTones = ToneSlotPlan.TonesWithoutMod;

    /// <summary>The track's sound switches in file order, plus the first listed sound when no switch sits at the
    ///     very start. Empty when the track lists no sounds and has no sound automations.</summary>
    public static List<GpSoundSwitch> ReadSwitches(XElement trackNode)
    {
        ArgumentNullException.ThrowIfNull(trackNode);
        var switches = new List<GpSoundSwitch>();
        foreach (var automation in trackNode.Element("Automations")?.Elements("Automation") ?? [])
        {
            if (TryReadSwitch(automation) is { } found) switches.Add(found);
        }

        switches.Sort((a, b) => a.Bar != b.Bar ? a.Bar.CompareTo(b.Bar) : a.Offset.CompareTo(b.Offset));
        var first = trackNode.Element("Sounds")?.Elements("Sound").Select(s => s.Element("Name")?.Value.Trim())
            .FirstOrDefault(n => !string.IsNullOrEmpty(n));
        var startsCovered = switches.Count > 0 && switches[0].Bar <= 0 && switches[0].Offset <= Fraction.Zero;
        if (first != null && !startsCovered) switches.Insert(0, new GpSoundSwitch(0, Fraction.Zero, first));
        return ToKeys(switches);
    }

    /// <summary>
    ///     Adds the switches to <paramref name="arrangement" /> as RAW tone changes at their written spots (in the
    ///     parser's quarter-note grid), once per pass through each bar. <see cref="Place" /> turns them into the
    ///     final changes once the notes are final.
    /// </summary>
    /// <param name="arrangement">The track's arrangement.</param>
    /// <param name="switches">The track's switches, from <see cref="ReadSwitches" />.</param>
    /// <param name="barStarts">Each unfolded bar's written index and start, in play order.</param>
    public static void AddRaw(Arrangement arrangement, IReadOnlyList<GpSoundSwitch> switches,
        IReadOnlyList<(int Bar, FractionalPosition Start)> barStarts)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var raw = new List<ToneChange>();
        foreach (var (bar, start) in barStarts)
        {
            foreach (var sw in switches.Where(s => s.Bar == bar))
                raw.Add(new ToneChange { Position = start + sw.Offset, ToneName = sw.Sound });
        }

        foreach (var change in raw.OrderBy(c => c.Position)) arrangement.ToneChanges.Add(change);
    }

    /// <summary>
    ///     Replaces the raw switches in <paramref name="arrangement" />'s tone changes with the placed ones and sets
    ///     its base tone and tone names. Returns the tones dropped over <see cref="MaxTones" />, in order of use.
    /// </summary>
    public static IReadOnlyList<string> Place(Arrangement arrangement, IList<BeatMarker> beats)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(beats);
        var raw = arrangement.ToneChanges.OrderBy(c => c.Position).ToList();
        arrangement.ToneChanges.Clear();
        var onsets = Onsets(arrangement);
        if (raw.Count == 0 || onsets.Count == 0 || beats.Count == 0) return [];

        // Each switch belongs to the first note at or after it; the last switch before a note wins.
        var byNote = new SortedDictionary<int, string>();
        foreach (var change in raw)
        {
            var index = onsets.FindIndex(o => o >= change.Position);
            if (index < 0) continue;
            byNote[index] = change.ToneName;
        }

        if (!byNote.TryGetValue(0, out var baseTone)) baseTone = raw[0].ToneName;
        var kept = new List<string> { baseTone };
        var dropped = new List<string>();
        var active = baseTone;
        foreach (var (index, tone) in byNote.Where(p => p.Key > 0))
        {
            if (!Allowed(tone, kept, dropped) || Same(tone, active)) continue;
            var change = new ToneChange { Position = Spot(arrangement, beats, onsets[index]), ToneName = tone };
            arrangement.ToneChanges.Add(change);
            active = tone;
        }

        arrangement.ToneBase = baseTone;
        arrangement.ToneNames.Clear();
        foreach (var tone in kept) arrangement.ToneNames.Add(tone);
        return dropped;
    }

    /// <summary>Places every arrangement's raw switches on the beat map the import's own metadata gives.</summary>
    internal static void PlaceAll(GpImportResult result, bool importTimeSignatures)
    {
        if (result.Arrangements.All(a => a.ToneChanges.Count == 0)) return;
        var meta = result.Metadata;
        var beats = GpBeatMapBuilder.Build(meta, GpBeatMapBuilder.InitialBpm(meta, 120), 0, importTimeSignatures);
        foreach (var arrangement in result.Arrangements)
        {
            var dropped = Place(arrangement, beats);
            if (dropped.Count > 0) result.DroppedTones[arrangement] = dropped;
        }
    }

    // Turns the written sound names into tone keys. The same name always gets the same key; a different name whose
    // sanitized key is taken ("Clean 1" and "Clean-1") gets _2, _3 ... in order of first appearance.
    private static List<GpSoundSwitch> ToKeys(List<GpSoundSwitch> switches)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < switches.Count; i++)
        {
            var name = switches[i].Sound;
            if (!keys.TryGetValue(name, out var key))
            {
                var baseKey = RsToneAuthoring.SanitizeKey(name);
                key = baseKey;
                for (var n = 2; !used.Add(key); n++) key = $"{baseKey}_{n}";
                keys[name] = key;
            }

            switches[i] = switches[i] with { Sound = key };
        }

        return switches;
    }

    private static GpSoundSwitch? TryReadSwitch(XElement automation)
    {
        if (!string.Equals(automation.Element("Type")?.Value, "Sound", StringComparison.OrdinalIgnoreCase)) return null;
        if (!int.TryParse(automation.Element("Bar")?.Value, CultureInfo.InvariantCulture, out var bar) || bar < 0)
            return null;
        var parts = (automation.Element("Value")?.Value ?? "").Split(';');
        var name = parts.Length >= 2 ? parts[1].Trim() : "";
        if (name.Length == 0) return null;
        return new GpSoundSwitch(bar, ReadOffset(automation.Element("Position")?.Value), name);
    }

    // Quarter notes as written; GP writes halves and quarters ("2.5"), so 1/960 of a quarter is exact enough.
    private static Fraction ReadOffset(string? text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value) || value <= 0)
        {
            return Fraction.Zero;
        }

        const int ticks = 960;
        return new Fraction((int)Math.Round(Math.Min(value, GpFormatBounds.MaxBeatsInMeasure * 4.0) * ticks), ticks);
    }

    private static List<FractionalPosition> Onsets(Arrangement arrangement) =>
        [.. arrangement.Levels.SelectMany(l => l.Notes.Select(n => n.Position).Concat(l.Chords.Select(c => c.Position)))
            .Distinct().Order()];

    private static bool Allowed(string tone, List<string> kept, List<string> dropped)
    {
        if (kept.Any(k => Same(k, tone))) return true;
        if (kept.Count < MaxTones)
        {
            kept.Add(tone);
            return true;
        }

        if (!dropped.Any(d => Same(d, tone))) dropped.Add(tone);
        return false;
    }

    /// <summary>One 32nd before <paramref name="note" />, or halfway there when a note or a phrase start is in the way.</summary>
    private static FractionalPosition Spot(Arrangement arrangement, IList<BeatMarker> beats, FractionalPosition note)
    {
        var to = ToneChangeNudge.ThirtySecondEarlier(note, beats);
        var floor = to;
        foreach (var phrase in PhraseMarkers.All(arrangement))
        {
            if (phrase.Position > floor && phrase.Position < note) floor = phrase.Position;
        }

        foreach (var point in arrangement.EventPoints)
        {
            if (!string.IsNullOrWhiteSpace(point.Section) && point.Position > floor && point.Position < note)
                floor = point.Position;
        }

        if (floor == to && !OnNote(arrangement, beats, to)) return to;
        var spot = (floor + note) * new Fraction(1, 2);
        return OnNote(arrangement, beats, spot) ? note : spot;
    }

    private static bool OnNote(Arrangement arrangement, IList<BeatMarker> beats, FractionalPosition position)
    {
        var ms = position.GetPositionMs(beats);
        return arrangement.Levels.Any(l =>
            l.Notes.Any(n => ValidationTimeMatch.Coincide(n.Position.GetPositionMs(beats), ms))
            || l.Chords.Any(c => ValidationTimeMatch.Coincide(c.Position.GetPositionMs(beats), ms)));
    }

    private static bool Same(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
