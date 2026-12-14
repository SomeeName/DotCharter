using DotCharter.Services.Export.Sheet;
using DotCharter.UI.Controls.Sheet;

namespace DotCharter.Tests.UI.Controls;

/// <summary>The tab-lattice lookups the sheet view uses for hover and insert, now pure helpers.</summary>
public sealed class SheetHitIndexLatticeTests
{
    private static readonly SheetMusicRenderer.StringLine[] Lines = [new(0, 100), new(1, 110), new(2, 120)];

    [Fact]
    public void String_cell_is_centred_on_the_line_with_the_average_spacing()
    {
        Assert.True(SheetHitIndex.TryStringCell(Lines, 1, out var top, out var height));
        Assert.Equal(105, top);
        Assert.Equal(10, height);
    }

    [Fact]
    public void String_cell_is_refused_for_an_unknown_string_or_empty_lattice()
    {
        Assert.False(SheetHitIndex.TryStringCell(Lines, 5, out _, out _));
        Assert.False(SheetHitIndex.TryStringCell([], 0, out _, out _));
    }

    [Fact]
    public void System_lines_come_from_the_band_nearest_to_the_click()
    {
        var upper = new SheetMusicRenderer.SystemStringLattice(0, 100, Lines);
        var lower = new SheetMusicRenderer.SystemStringLattice(200, 300, [new(0, 250)]);
        Assert.Same(Lines, SheetHitIndex.ResolveSystemLines([upper, lower], 40));
        Assert.Equal(250, SheetHitIndex.ResolveSystemLines([upper, lower], 190)![0].Y);
        Assert.Null(SheetHitIndex.ResolveSystemLines([], 10));
    }
}
