using Avalonia.Input;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.Views.Editor.InspectorV2;

namespace DotCharter.Tests.UI;

/// <summary>
///     The pure halves of Inspector v2's views: the layout list, the Flow layout's columns, the board's fret
///     window and the key map.
/// </summary>
public sealed class InspectorV2LayoutRulesTests
{
    [Fact]
    public void EveryDock_HasLayoutA_AndNoLayoutIsListedTwice()
    {
        var options = InspectorLayoutViews.Options;
        Assert.Contains(options, o => o is { Dock: InspectorDock.Bottom, Key: "A" });
        Assert.Contains(options, o => o is { Dock: InspectorDock.Side, Key: "A" });
        Assert.Equal(options.Count, options.Select(o => (o.Dock, o.Key)).Distinct().Count());
        Assert.DoesNotContain(options, o => o.Key == InspectorLayoutKeys.Classic);
    }

    [Fact]
    public void TheLayoutCatalog_ListsExactlyTheLayoutsTheRegistryBuilds()
    {
        Assert.Equal(InspectorLayoutViews.Options, InspectorLayoutCatalog.Built);
        Assert.Contains(InspectorLayoutCatalog.Built, o => o is { Dock: InspectorDock.Bottom, Key: "D" });
    }

    [Fact]
    public void EveryTechniqueIcon_TheDenseTableAsksFor_HasItsPath()
    {
        var vm = new InspectorSoundViewModel(FakeInspectorSoundSourceBass(), FakeLocalization.English(), TimeProvider.System);
        var glyphs = vm.Strings.SelectMany(r => r.Cells).SelectMany(g => g.Cells).Where(c => c.HasGlyph).Select(c => c.Glyph)
            .Concat(vm.DenseColumns.Where(c => c.HasGlyph).Select(c => c.Glyph)).Distinct().ToList();
        Assert.Equal(16, glyphs.Count);
        Assert.All(glyphs, g => Assert.True(InspectorTechniqueGlyphs.Paths.ContainsKey(g), $"no icon for {g}"));
    }

    [Fact]
    public void TheDenseTable_HasThePrototypesColumns_SlideToThenTwoFlagRuns()
    {
        var vm = new InspectorSoundViewModel(FakeInspectorSoundSourceBass(), FakeLocalization.English(), TimeProvider.System);
        Assert.Equal([PendingFields.Finger, PendingFields.Mute, PendingFields.Legato, PendingFields.Harmonic, PendingFields.PopSlap, PendingFields.SlideTo,
            PendingFields.Accent, PendingFields.Tremolo, PendingFields.Vibrato, PendingFields.Slide, PendingFields.LinkNext, PendingFields.PassOther,
            PendingFields.Ignore], vm.DenseColumns.Select(c => c.Field));
        var line = (IReadOnlyList<object>)InspectorDenseRules.LineOf.Convert(vm.Strings[0], typeof(object), null, System.Globalization.CultureInfo.InvariantCulture)!;
        Assert.Equal([typeof(DenseCore), typeof(SoundCellGroup), typeof(SoundCellGroup), typeof(SoundCellGroup), typeof(SoundCellGroup), typeof(SoundCellGroup),
            typeof(DenseFlags), typeof(DenseFlags)], line.Select(o => o.GetType()));
        Assert.Equal([3, 4], line.OfType<DenseFlags>().Select(f => f.Flags.Count));
    }

    [Theory]
    [InlineData(false, 2000, 0, 660)]
    [InlineData(false, 521, 1, 492)]
    [InlineData(true, 521, 1, 462)]
    [InlineData(true, 340, 2, 293)]
    public void PackDense_BreaksRowsBetweenColumnGroups_AsThePrototypeDoes(bool hybrid, double room, int breaks, double widest)
    {
        var packed = InspectorDenseRules.Pack(InspectorDenseRules.CoreWidth(hybrid), InspectorDenseRules.Groups(false, hybrid), room);
        Assert.Equal((breaks, widest), packed);
    }

    private static DotCharter.Presentation.Fakes.Editor.InspectorV2.FakeInspectorSoundSource FakeInspectorSoundSourceBass() =>
        DotCharter.Presentation.Fakes.Editor.InspectorV2.FakeInspectorSoundSource.Variants.Single(v => v.Name == "Bass4").Create();

    [Fact]
    public void TheBoardWindow_FollowsTheSound_AndAlwaysShowsTheHighestFret()
    {
        var dot = new InspectorBoardDot(0, 15, "", 0, false, false);
        var state = new InspectorBoardState(["E", "A", "D", "G", "B", "E"], StringColorLayout.Standard(6))
        {
            Dots = [dot],
            FirstFret = 12
        };
        var count = InspectorBoardWindow.Count(400, InspectorV3Board.PerFret);
        var first = InspectorBoardWindow.First(state, count, 0);
        Assert.InRange(15, first, first + count - 1);
        Assert.True(count >= 4);
    }

    [Fact]
    public void TheKeyMap_HasTheShortcutsOfThePrototype()
    {
        Assert.Equal((SoundKey.Digit, 7), InspectorV2Keys.Map(Key.D7, KeyModifiers.None));
        Assert.Equal((SoundKey.Digit, 3), InspectorV2Keys.Map(Key.NumPad3, KeyModifiers.None));
        Assert.Equal((SoundKey.Escape, 0), InspectorV2Keys.Map(Key.Escape, KeyModifiers.None));
        Assert.Equal((SoundKey.M, 0), InspectorV2Keys.Map(Key.M, KeyModifiers.None));
        Assert.Null(InspectorV2Keys.Map(Key.Q, KeyModifiers.None));
    }
}
