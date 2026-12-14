namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>
///     The tab-import switches for the note marks (Settings ▸ Files ▸ Tab import, <see cref="GpImportSettings" />). Each
///     mark imports as itself by default; a switch turned off imports it the way the import did before the mark existed:
///     <list type="bullet">
///         <item>staccato and accent: nothing;</item>
///         <item>left-hand tap: a hammer-on;</item>
///         <item>pick scrape: tap, tremolo, unpitched slide and ignore (<see cref="RocksmithMarks.SpellScrape" />);</item>
///         <item>
///             slide-in, start note: a 16th-note start note sliding into the note, its fret from the hand position
///             before it (<see cref="RocksmithSlideIns.ApplyInPlace" />). A slide-in the charter ignores never gets its
///             mark (<see cref="GpPostProcessor.MarkSlideIns" />).
///         </item>
///     </list>
///     Runs once the import's FHP pass placed the anchors, which the start fret and the scrape's frets both read.
/// </summary>
public static class GpImportMarks
{
    /// <summary>Applies the switches to every arrangement the import built.</summary>
    internal static void ApplyAll(IEnumerable<GpPickScrape.ImportFhpJob> jobs, GpImportSettings settings)
    {
        foreach (var job in jobs) Apply(job.Arrangement, job.Level, settings);
    }

    /// <summary>Applies the switches to one imported level. Nothing changes at the defaults.</summary>
    public static void Apply(Arrangement arrangement, ChartLevel level, GpImportSettings settings)
    {
        foreach (var chord in level.Chords)
        {
            // A chord whose every string scrapes is ignored as a whole, read before the strings lose the mark.
            if (!settings.PickScrapeMark && RocksmithMarks.Ignore(chord)) chord.Ignore = true;
            if (!settings.AccentMark) chord.Accent = false;
            if (!settings.StaccatoMark) chord.Staccato = false;
        }

        foreach (var sound in level.Notes.Cast<IGuitarSound>().Concat(level.Chords.SelectMany(c => c.ChordNotes)))
        {
            if (!settings.AccentMark) sound.Accent = false;
            if (!settings.StaccatoMark) sound.Staccato = false;
            if (!settings.LeftHandTapMark && sound.LeftHandTap)
            {
                sound.LeftHandTap = false;
                if (sound.Hopo == HopoType.None) sound.Hopo = HopoType.HammerOn;
            }

            if (!settings.PickScrapeMark) RocksmithMarks.SpellScrape(sound);
        }

        if (settings.SlideIns == GpSlideInImport.StartNote && RocksmithSlideIns.HasAny(level))
            RocksmithSlideIns.ApplyInPlace(arrangement, level, settings.SlideInFretDistance);
    }
}
