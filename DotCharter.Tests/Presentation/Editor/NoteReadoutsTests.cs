using DotCharter.Presentation.Screens.Editor.Inspector;

namespace DotCharter.Tests.Presentation.Editor;

/// <summary>The single-note card's read-only provenance badges (§6.4).</summary>
public sealed class NoteReadoutsTests
{
    private static NoteReadouts For(GuitarNote? note) => new(FakeLocalization.English()) { Note = note };

    [Fact]
    public void AnOrdinaryNote_HasNoBadges()
    {
        var readouts = For(new GuitarNote());

        Assert.False(readouts.HasProvenanceBadges);
        Assert.False(readouts.HasImportedVibratoDepth);
        Assert.False(readouts.HasGraceFret);
        Assert.False(readouts.HasNotationDuration);
        Assert.False(readouts.NoteIgnoreIsDerived);
        Assert.Equal(string.Empty, readouts.GraceFretBadge);
        Assert.Equal(string.Empty, readouts.NotationDurationBadge);
    }

    [Fact]
    public void NoNote_ShowsNothing()
    {
        var readouts = For(null);

        Assert.False(readouts.HasProvenanceBadges);
        Assert.Equal(string.Empty, readouts.VibratoDepthBadge);
    }

    /// <summary>RS writes max(v, 80), so 80 is the app's own value and anything else was imported.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(80, false)]
    [InlineData(120, true)]
    public void OnlyAnImportedDepth_IsABadge(int strength, bool expected)
    {
        var readouts = For(new GuitarNote { VibratoStrength = strength });

        Assert.Equal(expected, readouts.HasImportedVibratoDepth);
        Assert.Equal(expected, readouts.HasProvenanceBadges);
    }

    [Fact]
    public void AnOpenStringGrace_IsAHintNotAnAbsence()
    {
        var readouts = For(new GuitarNote { GraceFret = 0 });

        Assert.True(readouts.HasGraceFret);
        Assert.True(readouts.HasProvenanceBadges);
        Assert.Equal(FakeLocalization.English().Format("Inspector_More_Grace", 0), readouts.GraceFretBadge);
    }

    [Fact]
    public void ADerivedIgnore_IsABadge()
    {
        var readouts = For(new GuitarNote { IgnoreDerived = true });

        Assert.True(readouts.NoteIgnoreIsDerived);
        Assert.True(readouts.HasProvenanceBadges);
    }

    [Fact]
    public void EveryRaisedName_IsAPropertyOfTheReadouts() =>
        Assert.All(NoteReadouts.PropertyNames, name => Assert.NotNull(typeof(NoteReadouts).GetProperty(name)));
}
