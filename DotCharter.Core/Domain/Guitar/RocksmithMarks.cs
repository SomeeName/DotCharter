namespace DotCharter.Core.Domain.Guitar;

/// <summary>
///     How the chart's musical marks read in Rocksmith's terms. The chart keeps what was meant (a staccato is a
///     staccato); Rocksmith has no mark for some of them, so its export and the 3D preview, which shows what the game
///     will show, read the sound through here instead of the raw fields.
///     <para>
///         One method per Rocksmith field a mark changes, and every Rocksmith writer (XML, SNG, the repeated-chord
///         density, the EOF companion) and the 3D preview call it. A new mark adds its rule here and nowhere else, with
///         an export test that pins it. Everything else (save, undo, linking, the Guitar Pro and sheet exports) keeps
///         the mark itself.
///     </para>
/// </summary>
public static class RocksmithMarks
{
    /// <summary>The accent Rocksmith gets: an accent, or a staccato, which charts spell as an accent. Both at once is one accent.</summary>
    public static bool Accent(IGuitarSound sound) => sound.Accent || sound.Staccato;

    /// <summary>The whole chord's accent Rocksmith gets: see <see cref="Accent(IGuitarSound)" />.</summary>
    public static bool Accent(Chord chord) => chord.Accent || chord.Staccato;

    /// <summary>
    ///     The hammer-on, pull-off or tap Rocksmith gets. A left-hand tap goes over as a hammer-on, the way the reference
    ///     charts write it (a hammer-on with no note before it on its string). A sound that already has a hammer-on,
    ///     pull-off or tap keeps it. A pick scrape is charted as a tap.
    /// </summary>
    public static HopoType Hopo(IGuitarSound sound) => sound.PickScrape ? HopoType.Tap
        : sound.LeftHandTap && sound.Hopo == HopoType.None ? HopoType.HammerOn : sound.Hopo;

    /// <summary>The frets a pick scrape with no landing travels: an octave, toward the nut from fret 13 up.</summary>
    public const int ScrapeTravel = 12;

    /// <summary>The tremolo Rocksmith gets: a pick scrape is charted tremolo-picked.</summary>
    public static bool Tremolo(IGuitarSound sound) => sound.Tremolo || sound.PickScrape;

    /// <summary>The mute Rocksmith gets: a pick scrape has none, whatever the tab's dead note said.</summary>
    public static MuteType Mute(IGuitarSound sound) => sound.PickScrape ? MuteType.None : sound.Mute;

    /// <summary>The ignore Rocksmith gets: a pick scrape is never scored.</summary>
    public static bool Ignore(GuitarNote note) => note.Ignore || note.PickScrape;

    /// <summary>The ignore Rocksmith gets for one string of a chord: see <see cref="Ignore(GuitarNote)" />.</summary>
    public static bool Ignore(ChordNote chordNote) => chordNote.Ignore || chordNote.PickScrape;

    /// <summary>The whole chord's ignore Rocksmith gets: a chord whose every string is a pick scrape is ignored.</summary>
    public static bool Ignore(Chord chord)
        => chord.Ignore || (chord.ChordNotes.Count > 0 && chord.ChordNotes.All(cn => cn.PickScrape));

    /// <summary>
    ///     Where a pick scrape's unpitched slide lands in Rocksmith: the chart's own landing, or, for a scrape marked
    ///     by hand without one, an octave (<see cref="ScrapeTravel" />) toward the nut from fret 13 up and toward the
    ///     bridge below it. Null for a sound that is no scrape.
    /// </summary>
    public static int? ScrapeLanding(IGuitarSound sound)
    {
        if (!sound.PickScrape) return null;
        if (sound.SlideTo is { } landing && landing != sound.Fret) return landing;
        return sound.Fret > ScrapeTravel ? sound.Fret - ScrapeTravel : sound.Fret + ScrapeTravel;
    }

    /// <summary>
    ///     The note as Rocksmith gets it: the same instance when it carries no mark that changes a field, else a copy
    ///     with the pick-scrape convention applied (tap, tremolo, unpitched slide, ignore, no mute). The XML and SNG
    ///     writers read every note through here (<c>LinkLandingBreakup.Project</c>).
    /// </summary>
    public static GuitarNote ForRocksmith(GuitarNote note)
    {
        if (!note.PickScrape) return note;
        var copy = note.Clone();
        ApplyScrape(copy);
        copy.Ignore = true;
        return copy;
    }

    /// <summary>
    ///     The chord as Rocksmith gets it: the same instance when no string carries a mark that changes a field, else a
    ///     copy whose scrape strings follow <see cref="ForRocksmith(GuitarNote)" /> and whose ignore is
    ///     <see cref="Ignore(Chord)" />.
    /// </summary>
    public static Chord ForRocksmith(Chord chord)
    {
        if (!chord.ChordNotes.Any(cn => cn.PickScrape)) return chord;
        var copy = chord.Clone();
        foreach (var chordNote in copy.ChordNotes.Where(cn => cn.PickScrape))
        {
            ApplyScrape(chordNote);
            chordNote.Ignore = true;
        }

        copy.Ignore = Ignore(chord);
        return copy;
    }

    /// <summary>
    ///     Writes a pick scrape onto the sound itself the way Rocksmith gets it (tap, tremolo, unpitched slide, ignore, no
    ///     mute) and drops the mark: what the tab import wrote before the mark existed. A chord's own ignore is the
    ///     caller's (<see cref="Ignore(Chord)" />, read before its strings lose the mark).
    /// </summary>
    public static void SpellScrape(IGuitarSound sound)
    {
        if (!sound.PickScrape) return;
        ApplyScrape(sound);
        sound.PickScrape = false;
        if (sound is GuitarNote note) note.Ignore = true;
        else if (sound is ChordNote chordNote) chordNote.Ignore = true;
    }

    private static void ApplyScrape(IGuitarSound sound)
    {
        sound.SlideTo = ScrapeLanding(sound);
        sound.UnpitchedSlide = true;
        sound.Hopo = HopoType.Tap;
        sound.Tremolo = true;
        sound.Mute = MuteType.None;
    }
}
