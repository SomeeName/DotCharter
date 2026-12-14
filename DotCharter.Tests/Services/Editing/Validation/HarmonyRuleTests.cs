using DotCharter.Services.Editing.Validation.Harmony;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1582 (D132, a bass note against the guitar's chord) and #1583 (D133, a note outside the key). Bars of four beats,
///     500 ms each; the guitar strums one chord per bar and the bass plays quarter or eighth notes under it.
/// </summary>
public sealed class HarmonyRuleTests
{
    private static readonly List<BeatMarker> Beats =
    [
        .. Enumerable.Range(0, 80).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })
    ];

    private static FractionalPosition At(int beat, int half = 0) => new(beat, new Fraction(half, 2));

    private static (ChartProject Project, ChartLevel Guitar, Arrangement Bass, ChartLevel BassLevel) Song()
    {
        var project = new ChartProject();
        foreach (var beat in Beats) project.Beats.Add(beat);
        var guitar = new Arrangement { Name = "Rhythm", ArrangementType = ArrangementType.Rhythm };
        var guitarLevel = new ChartLevel();
        guitar.Levels.Add(guitarLevel);
        var bass = new Arrangement { Name = "Bass", ArrangementType = ArrangementType.Bass, StringCount = 4, Tuning = ["E", "A", "D", "G"] };
        var bassLevel = new ChartLevel();
        bass.Levels.Add(bassLevel);
        project.Arrangements.Add(guitar);
        project.Arrangements.Add(bass);
        return (project, guitarLevel, bass, bassLevel);
    }

    // Guitar strings E A D G B e; a chord sustains its bar.
    private static void Strum(ChartLevel level, int bar, params (int String, int Fret)[] frets)
    {
        var chord = new Chord { Position = At(bar * 4) };
        foreach (var (s, f) in frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f, Sustain = At(4) });
        level.Chords.Add(chord);
    }

    private static readonly (int, int)[] EMinor = [(0, 0), (1, 2), (2, 2), (3, 0), (4, 0), (5, 0)];
    private static readonly (int, int)[] AMinor = [(1, 0), (2, 2), (3, 2), (4, 1), (5, 0)];
    private static readonly (int, int)[] GMajor = [(0, 3), (1, 2), (2, 0), (3, 0), (4, 0), (5, 3)];
    private static readonly (int, int)[] DMajor = [(2, 0), (3, 2), (4, 3), (5, 2)];

    private static GuitarNote Bass(ChartLevel level, FractionalPosition at, int stringIndex, int fret, int sustainBeats = 1)
    {
        var note = new GuitarNote { Position = at, StringIndex = stringIndex, Fret = fret, Sustain = At(sustainBeats) };
        level.Notes.Add(note);
        return note;
    }

    // D133 is a charting rule that is off until the charter switches it on; these tests switch it on unless they say otherwise.
    private static List<ArrangementIssue> Findings(ChartProject project, Arrangement arrangement, string code, bool keyCheckOn = true)
    {
        var config = new FakeConfigurationService();
        config.AppConfig.ChartingRules.NoteOutsideKey = keyCheckOn;
        return [.. new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(config), config)
            .Validate(arrangement, project.Beats, null, project).Where(i => i.Code == code)];
    }

    /// <summary>Four bars of E minor: Em, Am, G, D, each with the bass on its root for four beats.</summary>
    private static (ChartProject Project, Arrangement Bass, ChartLevel BassLevel) EMinorProgression(int repeats = 4)
    {
        var (project, guitar, bass, bassLevel) = Song();
        (int, int)[][] chords = [EMinor, AMinor, GMajor, DMajor];
        (int String, int Fret)[] roots = [(0, 0), (1, 0), (0, 3), (2, 0)];
        for (var bar = 0; bar < 4 * repeats; bar++)
        {
            Strum(guitar, bar, chords[bar % 4]);
            for (var beat = 0; beat < 4; beat++) Bass(bassLevel, At(bar * 4 + beat), roots[bar % 4].String, roots[bar % 4].Fret);
        }

        return (project, bass, bassLevel);
    }

    [Fact]
    public void ARootedBassLine_UnderItsChords_IsClean()
    {
        var (project, bass, _) = EMinorProgression();

        Assert.Empty(Findings(project, bass, "D132"));
        Assert.Empty(Findings(project, bass, "D133"));
        Assert.Empty(Findings(project, project.Arrangements[0], "D133"));
    }

    // #1582 done-when: a bass note a semitone off the chord root is flagged.
    [Fact]
    public void ABassNoteASemitoneOffTheRoot_OnTheBeat_IsFlagged()
    {
        var (project, bass, level) = EMinorProgression();
        var slip = level.Notes.Single(n => n.Position == At(16 + 4)); // bar 5, Am: A on string 1 fret 0
        slip.Fret = 1; // A#

        var finding = Assert.Single(Findings(project, bass, "D132"));
        Assert.Same(slip, finding.Note);
        Assert.Equal(ArrangementIssueSeverity.Warning, finding.Severity);
        Assert.Contains("A#", finding.Message);
        Assert.Contains("(C E A)", finding.Message);
    }

    // #1582 done-when: a passing tone on an off-beat is not flagged; the same note on the beat is.
    [Fact]
    public void APassingNoteOffTheBeat_IsNotFlagged_ButTheSameLeapOnTheBeatIs()
    {
        var (project, bass, level) = EMinorProgression();
        // Bar 1 (Em): E on beat 2, F off the beat, F# on beat 3. The F moves by a semitone each way.
        level.Notes.Remove(level.Notes.Single(n => n.Position == At(3)));
        var passing = Bass(level, At(2, 1), 0, 1, 0); // F at 2.5, between E (beat 2) and F# (beat 3)
        Bass(level, At(3), 0, 2);

        Assert.DoesNotContain(Findings(project, bass, "D132"), f => ReferenceEquals(f.Note, passing));
        Assert.DoesNotContain(Findings(project, bass, "D133"), f => ReferenceEquals(f.Note, passing));

        // The same F reached by a leap is no passing note.
        level.Notes.Single(n => n.Position == At(2)).Fret = 7; // B
        Assert.Contains(Findings(project, bass, "D132"), f => ReferenceEquals(f.Note, passing));
    }

    [Fact]
    public void WithoutTheProject_NothingIsJudged()
    {
        var (_, bass, level) = EMinorProgression();
        level.Notes[0].Fret = 1;

        Assert.DoesNotContain(new ArrangementValidationService(new FakeAppLogger()).Validate(bass, Beats),
            i => i.Code is "D132" or "D133");
    }

    [Fact]
    public void TheKeyEstimate_OfTheProgression_IsEMinor()
    {
        var (project, bass, _) = EMinorProgression();

        var key = SongHarmony.Build(project, bass, project.Beats).SongKey;

        Assert.NotNull(key);
        Assert.Equal(4, key.Value.Tonic);
        Assert.True(key.Value.Minor);
    }

    // #1583 done-when: in E minor a stray F natural is flagged and the scale notes are not.
    [Fact]
    public void InEMinor_AStrayFNatural_IsFlagged_AndTheScaleNotesAreNot()
    {
        var (project, _, _) = EMinorProgression();
        var lead = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        var level = new ChartLevel();
        lead.Levels.Add(level);
        project.Arrangements.Add(lead);
        // On the high e string, every scale note E F# G A B C D on the beat, half a bar apart, in bars 1-4.
        int[] scale = [0, 2, 3, 5, 7, 8, 10];
        for (var i = 0; i < scale.Length; i++) Bass(level, At(i * 2), 5, scale[i]);
        var stray = Bass(level, At(40), 5, 1); // F natural on the first beat of bar 11 (over G)

        var finding = Assert.Single(Findings(project, lead, "D133"));
        Assert.Same(stray, finding.Note);
        Assert.Contains("F", finding.Message);
        Assert.Contains("E minor", finding.Message);
    }

    private static (ChartProject Project, Arrangement Lead) LeadWithStrayNote()
    {
        var (project, _, _) = EMinorProgression();
        var lead = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        var level = new ChartLevel();
        lead.Levels.Add(level);
        project.Arrangements.Add(lead);
        int[] scale = [0, 2, 3, 5, 7, 8, 10];
        for (var i = 0; i < scale.Length; i++) Bass(level, At(i * 2), 5, scale[i]);
        Bass(level, At(40), 5, 1);
        return (project, lead);
    }

    [Fact]
    public void TheKeyCheck_IsOffByDefault_ForANewConfigAndAnOldConfigFileWithoutTheSetting()
    {
        var (project, lead) = LeadWithStrayNote();
        Assert.Single(Findings(project, lead, "D133"));

        // A new install, and an appconfig.json written before the switch existed: both read it as off.
        Assert.False(new ChartingRulesConfig().NoteOutsideKey);
        var old = System.Text.Json.JsonSerializer.Deserialize<ChartingRulesConfig>("{\"PhraseHasSection\":true}")!;
        Assert.False(old.NoteOutsideKey);

        var config = new FakeConfigurationService();
        config.AppConfig.ChartingRules = old;
        var service = new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(config), config);
        Assert.DoesNotContain(service.Validate(lead, project.Beats, null, project), i => i.Code == "D133");
        Assert.Empty(Findings(project, lead, "D133", keyCheckOn: false));

        // Without a configuration service nothing of the charting rules is judged, D133 included.
        Assert.DoesNotContain(new ArrangementValidationService(new FakeAppLogger()).Validate(lead, project.Beats, null, project),
            i => i.Code == "D133");

        old.NoteOutsideKey = true;
        Assert.Single(service.Validate(lead, project.Beats, null, project), i => i.Code == "D133");
    }

    [Fact]
    public void AnOutOfKeyNote_ThatTheBarsChordHolds_IsNotFlagged()
    {
        var project = EMinorProgression().Project;
        var rhythm = project.Arrangements[0].Levels[0];
        // Bar 11 turns into F major (the flat second chord): F A C.
        rhythm.Chords.Remove(rhythm.Chords.Single(c => c.Position == At(40)));
        Strum(rhythm, 10, (0, 1), (1, 3), (2, 3), (3, 2), (4, 1), (5, 1));
        var lead = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        var level = new ChartLevel();
        lead.Levels.Add(level);
        project.Arrangements.Add(lead);
        Bass(level, At(40), 5, 1);

        Assert.Empty(Findings(project, lead, "D133"));
    }

    // #1877: a passing note after a bend or a slide steps from the pitch that sounds then, not from where the note started.
    private static (ChartProject Project, Arrangement Lead, ChartLevel Level) LeadOverProgression(bool sixEight = false)
    {
        var project = EMinorProgression().Project;
        if (sixEight)
        {
            project.Beats.Clear();
            for (var i = 0; i < 80; i++)
                project.Beats.Add(new BeatMarker { Time = i * 250.0, Bpm = 240, IsMeasure = i % 6 == 0, BeatsInMeasure = 6, NoteDenominator = 8 });
        }

        var lead = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        var level = new ChartLevel();
        lead.Levels.Add(level);
        project.Arrangements.Add(lead);
        return (project, lead, level);
    }

    private static GuitarNote Sounding(ChartLevel level, int beat, int fret, int sustainBeats, Action<GuitarNote>? shape = null)
    {
        var note = Bass(level, At(beat), 5, fret, sustainBeats);
        shape?.Invoke(note);
        return note;
    }

    private static void Bend(GuitarNote note) => note.BendValues.Add(new BendValue(note.Position, 2));

    private static void Slide(GuitarNote note) => note.SlideTo = 7;

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void APassingNote_AfterABendOrASlide_IsNotFlagged(bool sixEight, bool bend)
    {
        var (project, lead, level) = LeadOverProgression(sixEight);
        // Out of E minor are only F (fret 1) and G# (fret 4). A bend G -> A is followed by G# then G; a slide B -> G by F then E.
        var from = sixEight ? 39 : 41;
        var held = sixEight ? 1 : 2;
        int[] frets = bend ? [3, 4, 3] : [7, 1, 0];
        Sounding(level, from, frets[0], held, bend ? Bend : n => n.SlideTo = 3);
        var passing = Sounding(level, from + held, frets[1], 1);
        Sounding(level, from + held + 1, frets[2], 1);

        Assert.DoesNotContain(Findings(project, lead, "D133"), f => ReferenceEquals(f.Note, passing));
    }

    [Fact]
    public void AnOffKeyNote_AfterABend_ThatIsNoStepFromWhereTheBendEnds_IsStillFlagged()
    {
        var (project, lead, level) = LeadOverProgression();
        Sounding(level, 41, 3, 2, Bend);
        var stray = Sounding(level, 43, 1, 1); // F, four semitones under the bent A
        Sounding(level, 44, 0, 1);

        Assert.Contains(Findings(project, lead, "D133"), f => ReferenceEquals(f.Note, stray));
    }

    // #1877: an ignored note, a trill's neighbor tone and an arpeggiated chord are no off-key slips; a held chromatic note is.
    [Fact]
    public void AnIgnoredNote_NeverRaisesD133()
    {
        var (project, lead, level) = LeadOverProgression();
        var note = Sounding(level, 42, 1, 1);
        Assert.Contains(Findings(project, lead, "D133"), f => ReferenceEquals(f.Note, note));

        note.Ignore = true;

        Assert.Empty(Findings(project, lead, "D133"));
    }

    [Fact]
    public void ATrillsNeighborTone_OnAStrongBeat_IsNotFlagged()
    {
        var (project, lead, level) = LeadOverProgression();
        foreach (var (position, fret) in new[] { (At(41, 1), 0), (At(42), 1), (At(42, 1), 0), (At(43), 0) })
            Bass(level, position, 5, fret, 0);

        Assert.Empty(Findings(project, lead, "D133"));
    }

    [Fact]
    public void ANoteSpellingAChordAsAnArpeggio_IsNotFlagged_ButTheSameNoteHeldAloneIs()
    {
        var (project, lead, level) = LeadOverProgression();
        Sounding(level, 41, 0, 1);
        Sounding(level, 42, 4, 1); // G# between E and B: E major
        Sounding(level, 43, 7, 1);
        Assert.Empty(Findings(project, lead, "D133"));

        var (project2, lead2, level2) = LeadOverProgression();
        var held = Sounding(level2, 42, 4, 2);
        Assert.Contains(Findings(project2, lead2, "D133"), f => ReferenceEquals(f.Note, held));
    }

    [Fact]
    public void AKeyNeedsEnoughNotes()
    {
        var (project, _, bass, level) = Song();
        Bass(level, At(0), 0, 1);

        Assert.Null(SongHarmony.Build(project, bass, project.Beats).SongKey);
        Assert.Empty(Findings(project, bass, "D133"));
    }

    [Theory]
    [InlineData("F#m7", 6)]
    [InlineData("Bb", 10)]
    [InlineData("C/G", 0)]
    [InlineData("N.C.", null)]
    public void AChordNamesRoot_IsReadFromItsLetter(string name, int? root) => Assert.Equal(root, PitchClasses.RootOfName(name));
}
