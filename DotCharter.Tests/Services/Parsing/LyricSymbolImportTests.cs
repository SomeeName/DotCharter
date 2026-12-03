using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.Export.Validation;
using DotCharter.Services.Parsing.Lrc;
using DotCharter.Services.Parsing.UltraStar;
using DotCharter.Services.Parsing.Xml.Vocals;
using DotCharter.Tests.Services.Parsing.Eof;

namespace DotCharter.Tests.Services.Parsing;

/// <summary>
///     The special syllable symbols lyric formats use must be read, not kept as lyric text.
///     <list type="bullet">
///         <item>
///             EOF (Rock Band style): <c>=</c> joins the next syllable like <c>-</c> (no hyphen is kept), a lone
///             <c>+</c> is a pitch slide held from the previous syllable, <c>#</c> and <c>^</c>
///             mark a spoken syllable and <c>$</c> a hidden one.
///         </item>
///         <item>UltraStar: a lone <c>~</c> keeps singing the previous syllable.</item>
///         <item>
///             Rocksmith XML (<c>-</c> joins, <c>+</c> ends the line) and LRC (<c>-</c> splits a
///             word) have no other symbols, so there they are plain lyric text and stay.
///         </item>
///     </list>
///     A held syllable becomes part of the syllable it holds: that syllable now lasts until the
///     hold ends and takes the hold's word join.
/// </summary>
public sealed class LyricSymbolImportTests
{
    private const string Symbols = "=~+#^$";

    private static readonly List<BeatMarker> Beats =
        [.. Enumerable.Range(0, 64).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 })];

    // ── EOF ──

    [Fact]
    public void Eof_equals_joins_the_next_syllable_without_a_hyphen()
    {
        var phrase = EofLine(("ba=", 1000, 400), ("zo", 1500, 400));

        Assert.Equal(["ba", "zo"], phrase.Lyrics.Select(l => l.Text));
        Assert.Equal([true, false], phrase.Lyrics.Select(l => l.IsWordPart));
    }

    [Theory]
    [InlineData("ba-", false)]
    [InlineData("ba", true)]
    public void Eof_lone_plus_holds_the_previous_syllable_and_takes_its_word_join(string before, bool plusJoins)
    {
        var phrase = EofLine((before, 1000, 400), (plusJoins ? "+-" : "+", 1400, 400), ("zo", 2000, 400));

        Assert.Equal(["ba", "zo"], phrase.Lyrics.Select(l => l.Text));
        Assert.Equal(1800, phrase.Lyrics[0].EndPosition.GetPositionMs(Beats), 1);
        Assert.Equal(plusJoins, phrase.Lyrics[0].IsWordPart);
    }

    [Fact]
    public void Eof_lone_plus_with_nothing_before_it_in_its_set_is_dropped()
    {
        var phrase = EofLine(("+", 1000, 400), ("zo", 1500, 400));

        Assert.Equal(["zo"], phrase.Lyrics.Select(l => l.Text));
    }

    [Theory]
    [InlineData("ba#", "ba", false)]
    [InlineData("ba^", "ba", false)]
    [InlineData("$ba", "ba", false)]
    [InlineData("ba-#", "ba", true)]
    [InlineData("ba#-", "ba", true)]
    [InlineData("$ba^-", "ba", true)]
    [InlineData("ba#=", "ba", true)]
    public void Eof_spoken_and_hidden_marks_are_stripped(string raw, string text, bool joins)
    {
        var lyric = EofLine((raw, 1000, 400), ("zo", 1500, 400)).Lyrics[0];

        Assert.Equal(text, lyric.Text);
        Assert.Equal(joins, lyric.IsWordPart);
    }

    [Fact]
    public void Eof_without_lines_reads_the_same_symbols_and_a_lone_plus_is_no_line_break()
    {
        var track = Assert.Single(EofVocalImportTests.Parse(
            [("ba=", 0, 60, 1000, 400), ("zo", 0, 62, 1500, 400), ("+", 0, 64, 1900, 300), ("ki#", 0, 0, 2500, 400)],
            []));

        var phrase = Assert.Single(track.Phrases);
        Assert.Equal(["ba", "zo", "ki"], phrase.Lyrics.Select(l => l.Text));
        Assert.Equal([true, false, false], phrase.Lyrics.Select(l => l.IsWordPart));
        Assert.Equal(2200, phrase.Lyrics[1].EndPosition.GetPositionMs(Beats), 1);
    }

    [Fact]
    public void Eof_lone_symbols_that_are_no_syntax_stay_text()
    {
        var phrase = EofLine(("~", 1000, 400), ("#", 1500, 400));

        Assert.Equal(["~", "#"], phrase.Lyrics.Select(l => l.Text));
    }

    // ── UltraStar ──

    [Theory]
    [InlineData("~", true)]
    [InlineData("~ ", false)]
    public void UltraStar_lone_tilde_holds_the_previous_syllable_and_takes_its_word_end(string tilde, bool joins)
    {
        var phrase = Assert.Single(UltraStarTrack($"""
            #BPM:120
            #GAP:0
            : 0 4 0 ba
            : 4 4 2 {tilde}
            : 8 4 4 zo
            E
            """).Phrases);

        Assert.Equal(["ba", "zo"], phrase.Lyrics.Select(l => l.Text));
        Assert.Equal(1000, phrase.Lyrics[0].EndPosition.GetPositionMs(Beats), 1);
        Assert.Equal(joins, phrase.Lyrics[0].IsWordPart);
    }

    [Fact]
    public void UltraStar_tilde_on_the_last_note_ends_the_line_on_the_held_syllable()
    {
        var phrase = Assert.Single(UltraStarTrack("""
            #BPM:120
            #GAP:0
            : 0 4 0 ba
            : 4 4 2 ~
            E
            """).Phrases);

        var lyric = Assert.Single(phrase.Lyrics);
        Assert.Equal("ba", lyric.Text);
        Assert.True(lyric.IsPhraseEnd);
        Assert.False(lyric.IsWordPart);
        Assert.Equal(1000, phrase.EndPosition.GetPositionMs(Beats), 1);
    }

    [Fact]
    public void UltraStar_tilde_with_nothing_before_it_in_the_line_is_dropped()
    {
        var track = UltraStarTrack("""
            #BPM:120
            #GAP:0
            : 0 4 0 ~
            : 4 4 2 zo
            E
            """);

        Assert.Equal(["zo"], Assert.Single(track.Phrases).Lyrics.Select(l => l.Text));
    }

    [Theory]
    [InlineData("=")]
    [InlineData("+")]
    [InlineData("#")]
    [InlineData("^")]
    [InlineData("$")]
    public void UltraStar_keeps_symbols_that_are_no_syntax_there(string symbol)
    {
        var phrase = Assert.Single(UltraStarTrack($"""
            #BPM:120
            #GAP:0
            : 0 4 0 ba{symbol}
            E
            """).Phrases);

        Assert.Equal("ba" + symbol, Assert.Single(phrase.Lyrics).Text);
    }

    // ── Rocksmith XML and LRC: only their own markers are syntax ──

    [Theory]
    [InlineData("=")]
    [InlineData("~")]
    [InlineData("#")]
    [InlineData("^")]
    [InlineData("$")]
    public void Rocksmith_xml_keeps_symbols_that_are_no_syntax_there(string symbol)
    {
        var decoded = RsVocalLyricEncoding.Decode("ba" + symbol);

        Assert.Equal("ba" + symbol, decoded.Text);
        Assert.False(decoded.IsWordPart);
        Assert.False(decoded.IsPhraseEnd);
    }

    [Theory]
    [InlineData("=")]
    [InlineData("~")]
    [InlineData("+")]
    [InlineData("#")]
    [InlineData("^")]
    [InlineData("$")]
    public void Lrc_keeps_symbols_that_are_no_syntax_there(string symbol)
    {
        var phrase = Assert.Single(new LrcLyricsParser().Parse($"[00:01.00]ba{symbol} zo", Beats));

        Assert.Equal(["ba" + symbol, "zo"], phrase.Lyrics.Select(l => l.Text));
    }

    // ── round trip: import → Rocksmith XML → import ──

    [Fact]
    public void Eof_symbols_never_reach_a_rocksmith_xml_round_trip_as_text()
    {
        var track = Assert.Single(EofVocalImportTests.Parse(
            [("$ba=", 0, 60, 1000, 400), ("zo-", 0, 62, 1500, 400), ("+", 0, 64, 1900, 300),
             ("ki#", 0, 0, 2500, 400), ("mu^", 0, 0, 3000, 400)],
            [(1000, 3500)]));

        var back = RoundTripThroughRocksmithXml(track);

        var lyrics = back.Phrases.SelectMany(p => p.Lyrics).ToList();
        Assert.Equal(["ba", "zo", "ki", "mu"], lyrics.Select(l => l.Text));
        Assert.Equal([true, false, false, false], lyrics.Select(l => l.IsWordPart));
        Assert.DoesNotContain(lyrics, l => l.Text.IndexOfAny(Symbols.ToCharArray()) >= 0);
    }

    [Fact]
    public void UltraStar_tilde_never_reaches_a_rocksmith_xml_round_trip_as_text()
    {
        var track = UltraStarTrack("""
            #BPM:120
            #GAP:0
            : 0 4 0 ba
            : 4 4 2 ~
            : 8 4 4 zo
            : 12 4 2 ~
            - 20
            : 20 4 0 ki
            : 24 4 0 ~
            E
            """);

        var back = RoundTripThroughRocksmithXml(track);

        Assert.Equal(["ba zo", "ki"], back.Phrases.Select(p => string.Join(" ", p.Lyrics.Select(l => l.Text))));
        Assert.DoesNotContain(back.Phrases.SelectMany(p => p.Lyrics), l => l.Text.Contains('~'));
    }

    [Fact]
    public void Eof_equals_syllable_exports_to_rocksmith_xml_without_an_export_finding()
    {
        var track = EofLineTrack(("ba=", 1000, 400), ("zo", 1500, 400));
        var project = new ChartProject();
        foreach (var beat in Beats) project.Beats.Add(beat);
        project.VocalTracks.Add(track);

        var findings = new ChartExportValidator().Validate(project);

        Assert.DoesNotContain(findings, f => f.MessageKey == ChartExportValidator.KeyLyricMarkerText);
        Assert.DoesNotContain(findings, f => f.ArrangementName == track.Name);
    }

    private static VocalTrack EofLineTrack(params (string Text, uint Pos, uint Len)[] lyrics)
        => Assert.Single(EofVocalImportTests.Parse(
            lyrics.Select(l => (l.Text, (byte)0, (byte)60, l.Pos, l.Len)), [(1000, 3000)]));

    private static LyricPhrase EofLine(params (string Text, uint Pos, uint Len)[] lyrics)
        => Assert.Single(Assert.Single(EofVocalImportTests.Parse(
            lyrics.Select(l => (l.Text, (byte)0, (byte)60, l.Pos, l.Len)), [(1000, 3000)])).Phrases);

    private static VocalTrack UltraStarTrack(string content)
        => UltraStarVocalConverter.ToVocalTrack(new UltraStarLyricsParser().Parse(content), Beats);

    private static VocalTrack RoundTripThroughRocksmithXml(VocalTrack track)
    {
        var project = new ChartProject();
        foreach (var beat in Beats) project.Beats.Add(beat);
        project.VocalTracks.Add(track);
        return new RsXmlVocalsReader().ReadDocument(new RsXmlVocalsWriter().Write(project), "vocals.xml", project.Beats)
            .VocalTracks.Single();
    }
}
