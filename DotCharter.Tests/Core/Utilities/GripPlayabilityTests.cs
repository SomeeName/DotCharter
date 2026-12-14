namespace DotCharter.Tests.Core.Utilities;

/// <summary>
///     #1372: the four ways a grip cannot be played, and the grips that must stay clean (a barre chord, an ordinary
///     four-fret grip, a wide but playable grip high up the neck). Strings count from the lowest (0).
/// </summary>
public sealed class GripPlayabilityTests
{
    /// <summary>A grip from "string:fret/finger" pairs (finger -1 = none).</summary>
    internal static ChordTemplate Grip(params (int String, int Fret, int Finger)[] strings)
    {
        var t = new ChordTemplate { Id = 0 };
        foreach (var (s, fret, finger) in strings)
        {
            t.Frets[s] = fret;
            if (finger >= 0) t.Fingers[s] = finger;
        }

        return t;
    }

    private static List<GripFaultKind> Kinds(ChordTemplate t, int capo = 0) =>
        [.. GripPlayability.Faults(t, capo).Select(f => f.Kind).Distinct()];

    [Fact]
    public void ABarreOverAStringAnotherFingerFretsLowerIsFound()
    {
        // Ring-finger barre on fret 7 over strings 2 to 4, while string 3 is fretted on fret 6.
        var t = Grip((1, 5, 1), (2, 7, 3), (3, 6, 2), (4, 7, 3));

        var fault = Assert.Single(GripPlayability.Faults(t));
        Assert.Equal(new GripFault(GripFaultKind.BarreOverLowerFret, 3, 7, 2, 6), fault);
    }

    [Fact]
    public void CrossedFingersOnNeighbouringStringsAreFound()
    {
        // Ring finger on fret 7, pinky on the next string on fret 6.
        var t = Grip((1, 5, 1), (2, 7, 3), (3, 6, 4));

        var fault = Assert.Single(GripPlayability.Faults(t));
        Assert.Equal(new GripFault(GripFaultKind.CrossedFingers, 3, 7, 4, 6), fault);
    }

    [Fact]
    public void OneFingerOnTwoFretsIsFound()
    {
        var fault = Assert.Single(GripPlayability.Faults(Grip((1, 5, 1), (2, 7, 1))));
        Assert.Equal(new GripFault(GripFaultKind.FingerOnTwoFrets, 1, 5, 1, 7), fault);
    }

    [Fact]
    public void AStretchWiderThanAHandIsFound()
    {
        Assert.Equal([GripFaultKind.StretchTooWide], Kinds(Grip((1, 3, 1), (4, 9, 4))));
        Assert.Equal([GripFaultKind.StretchTooWide], Kinds(Grip((1, 12, 1), (4, 19, 4))));
    }

    [Theory]
    [InlineData(1, 6)] // the widest grip at the nut
    [InlineData(10, 16)] // the widest held grip in the owner's charts
    [InlineData(12, 18)]
    public void AWideButPlayableGripIsFine(int low, int high) => Assert.False(GripPlayability.TooWide(low, high));

    [Fact]
    public void PlayableGripsHaveNoFault()
    {
        // F barre chord (E shape), A-shape barre with a ring-finger barre, open C, a power chord.
        Assert.Empty(GripPlayability.Faults(Grip((0, 1, 1), (1, 3, 3), (2, 3, 4), (3, 2, 2), (4, 1, 1), (5, 1, 1))));
        Assert.Empty(GripPlayability.Faults(Grip((1, 5, 1), (2, 7, 3), (3, 7, 3), (4, 7, 3), (5, 5, 1))));
        Assert.Empty(GripPlayability.Faults(Grip((1, 3, 3), (2, 2, 2), (3, 0, -1), (4, 1, 1), (5, 0, -1))));
        Assert.Empty(GripPlayability.Faults(Grip((0, 5, 1), (1, 7, 3), (2, 7, 4))));
    }

    /// <summary>The lowest finger above another string is I44's finding, not a crossed pair.</summary>
    [Fact]
    public void TheLowestFingerAboveAnotherStringIsLeftToI44() =>
        Assert.Empty(GripPlayability.Faults(Grip((1, 6, 1), (2, 5, 2))));

    /// <summary>Strings at or below the capo are open: no finger frets them, whatever the grip says.</summary>
    [Fact]
    public void OpenStringsAtTheCapoAreNotFretted() =>
        Assert.Empty(GripPlayability.Faults(Grip((1, 7, 3), (2, 2, 1), (3, 7, 3)), capo: 2));

    /// <summary>
    ///     The fingering generator never writes a grip with a fingering fault: every shape whose strings are muted,
    ///     open or within four frets, at four places on the neck, fingered by <see cref="ChordTemplateFingerSetter" />.
    ///     Five fretted strings over four frets used to come back with the pinky on two frets.
    /// </summary>
    [Fact]
    public void TheFingeringGeneratorWritesNoUnplayableFingering()
    {
        var offenders = new List<string>();
        var checkedShapes = 0;
        foreach (var t in ShapesWithinReach())
        {
            ChordTemplateFingerSetter.SetSuggestedFingers(t, 6);
            checkedShapes++;
            var faults = GripPlayability.Faults(t).Where(f => f.Kind != GripFaultKind.StretchTooWide).ToList();
            if (faults.Count > 0 && offenders.Count < 20)
                offenders.Add($"{t.GetTemplateFrets()} fingered {t.GetTemplateFingers()}: {faults[0].Kind}");
        }

        Assert.True(checkedShapes > 10_000, $"only {checkedShapes} shapes");
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    /// <summary>Each string muted, open or on one of the four frets from the root, for roots 1, 3, 5 and 10.</summary>
    private static IEnumerable<ChordTemplate> ShapesWithinReach()
    {
        foreach (var root in new[] { 1, 3, 5, 10 })
        {
            // 6 choices per string: muted (-1), open (0), root .. root + 3.
            for (var code = 0; code < 6 * 6 * 6 * 6 * 6 * 6; code++)
            {
                var t = new ChordTemplate();
                var fretted = 0;
                var c = code;
                for (var s = 0; s < 6; s++, c /= 6)
                {
                    var choice = c % 6;
                    if (choice == 0) continue;
                    var fret = choice == 1 ? 0 : root + choice - 2;
                    t.Frets[s] = fret;
                    if (fret > 0) fretted++;
                }

                if (fretted >= 1 && t.Frets.Count >= 2) yield return t;
            }
        }
    }

    /// <summary>
    ///     The suggester's stack-only check answers what <see cref="GripPlayability.Faults" /> answers for every
    ///     fingering fault, over many random grips (capo 0 and 2, unfingered and open strings among them).
    /// </summary>
    [Fact]
    public void TheStackOnlyCheckAgreesWithTheFaultList()
    {
        var random = new Random(1373);
        var faulty = 0;
        for (var n = 0; n < 20000; n++)
        {
            var t = new ChordTemplate { Id = 0 };
            var strings = random.Next(1, 7);
            for (var s = 0; s < 6 && t.Frets.Count < strings; s++)
            {
                if (random.Next(3) == 0) continue;
                t.Frets[s] = random.Next(0, 9);
                var finger = random.Next(-1, 5);
                if (finger >= 0) t.Fingers[s] = finger;
            }

            var capo = n % 5 == 0 ? 2 : 0;
            var expected = GripPlayability.Faults(t, capo).Any(f => f.Kind != GripFaultKind.StretchTooWide);
            Assert.True(expected == GripPlayability.HasFingerFault(t, capo), $"frets {string.Join(",", t.Frets)} fingers {string.Join(",", t.Fingers)} capo {capo}");
            if (expected) faulty++;
        }

        Assert.True(faulty > 1000, $"only {faulty} random grips had a fault; the comparison tests little");
    }
}
