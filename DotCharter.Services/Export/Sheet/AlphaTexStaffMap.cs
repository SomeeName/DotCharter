namespace DotCharter.Services.Export.Sheet;

/// <summary>
/// The staff's string/fret coordinate map — everything that converts a
/// domain (string, fret) pair into the alphaTex one.
/// <para><b>Capo.</b> AlphaTab ADDS <c>\capo</c> to every fret when it derives
/// pitch (probe-verified against the bundled 1.8.3 importer: fret 5 under
/// <c>\capo 3</c> reports <c>RealValue</c> 48, i.e. fret 8). DotCharter frets
/// are ABSOLUTE on the un-capoed neck, with fret 0 meaning "open" — which a
/// capo stops AT the capo fret. The sounding offset is therefore
/// <c>max(fret, capo)</c>, the same derivation
/// <see cref="ChordNameSuggester"/>, <c>RefretPlanner.SoundingMidi</c> and
/// <c>LivePitchAcceptance.SoundingMidi</c> use. So every emitted fret is
/// CAPO-RELATIVE: <c>max(fret − capo, 0)</c>. That makes AlphaTab's
/// <c>+capo</c> land back on the absolute fret (correct notation pitch) and
/// is also how tab under a capo is written everywhere — 0 is the capo.
/// Emitting the absolute fret engraved every fretted note <i>capo</i>
/// semitones sharp while open strings stayed right.</para>
/// <para>Clamping at 0 also keeps a malformed negative fret from emitting
/// <c>-1.6</c>, which alphaTex would read as the <c>-</c> tie marker.</para>
/// </summary>
internal readonly record struct AlphaTexStaffMap(int StringCount, int Capo)
{
    /// <summary>
    ///     Whether this staff HAS the given domain string. <see cref="String" />
    ///     clamps, which is right for the emitted token and wrong as a filter:
    ///     an out-of-range index clamps onto a string that already has a note,
    ///     and the beat then carries two notes on one line.
    /// </summary>
    public bool IsOnTheNeck(int domainStringIndex) =>
        domainStringIndex >= 0 && domainStringIndex < StringCount;

    /// <summary>Domain: 0 = lowest pitch (low E). AlphaTex: 1 = highest pitch (high E).</summary>
    public int String(int domainStringIndex)
    {
        var s = StringCount - domainStringIndex;
        if (s < 1) s = 1;
        if (s > StringCount) s = StringCount;
        return s;
    }

    /// <summary>Absolute domain fret → the capo-relative fret alphaTex expects.</summary>
    public int Fret(int absoluteFret) => Math.Max(absoluteFret - Math.Max(0, Capo), 0);
}
