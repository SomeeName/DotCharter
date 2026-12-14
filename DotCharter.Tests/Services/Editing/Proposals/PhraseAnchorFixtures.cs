namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>Charts for the phrase anchor suggestion and the fingering summary, built on <see cref="ChartProposalFixture" />.</summary>
internal static class PhraseAnchorFixtures
{
    /// <summary>
    ///     Five notes on the A string on beats 1 to 5, frets 5 6 5 7 6, each with an anchor of its own (the shape an import can
    ///     leave); nothing else in the chart plays. Phrases "intro" on beat 0 and "verse" on 16 stay.
    /// </summary>
    public static void FiveNotesOnOneString(ChartProposalFixture f)
    {
        Clear(f);
        var frets = new[] { 5, 6, 5, 7, 6 };
        for (var i = 0; i < frets.Length; i++)
        {
            f.Level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(i + 1), StringIndex = 1, Fret = frets[i] });
            f.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(i + 1), frets[i], 4));
        }
    }

    /// <summary>
    ///     An easy intro (notes on frets 5 and 6 under one anchor) and a verse whose notes open the hand from fret 3 to fret 10,
    ///     under one anchor: the verse is the wide-stretch phrase.
    /// </summary>
    public static void OneWidePhrase(ChartProposalFixture f)
    {
        Clear(f);
        f.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(0), 5, 4));
        for (var beat = 0; beat < 4; beat++)
            f.Level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(beat), StringIndex = 1, Fret = 5 + (beat % 2) });
        f.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(16), 3, 4));
        var verse = new[] { 3, 10, 4, 9 };
        for (var i = 0; i < verse.Length; i++)
            f.Level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(16 + i), StringIndex = 1, Fret = verse[i] });
    }

    private static void Clear(ChartProposalFixture f)
    {
        f.Level.Notes.Clear();
        f.Level.Chords.Clear();
        f.Level.HandShapes.Clear();
        f.Level.Anchors.Clear();
    }
}
