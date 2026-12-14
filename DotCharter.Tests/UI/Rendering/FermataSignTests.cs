using DotCharter.UI.Controls.Layers.Helpers;

namespace DotCharter.Tests.UI.Rendering;

/// <summary>The beat strip's fermata sign is an arc over a dot, right of the beat line and under the anchor marker.</summary>
public sealed class FermataSignTests
{
    [Fact]
    public void The_arc_bows_up_over_the_dot_and_ends_level_with_it()
    {
        var centre = FermataSign.Centre(100, 20);
        var left = FermataSign.ArcPoint(centre, 0);
        var top = FermataSign.ArcPoint(centre, FermataSign.Segments / 2);
        var right = FermataSign.ArcPoint(centre, FermataSign.Segments);

        Assert.Equal(centre.X - FermataSign.Radius, left.X, 3);
        Assert.Equal(centre.X + FermataSign.Radius, right.X, 3);
        Assert.Equal(centre.Y, left.Y, 3);
        Assert.Equal(centre.Y, right.Y, 3);
        Assert.Equal(centre.Y - FermataSign.Radius, top.Y, 3);
        Assert.Equal(centre.X, top.X, 3);
    }

    [Fact]
    public void The_sign_sits_right_of_the_beat_line_and_below_the_anchor_marker()
    {
        var centre = FermataSign.Centre(100, 20);

        Assert.True(centre.X - FermataSign.Radius > 100);
        Assert.True(centre.Y - FermataSign.Radius > 20 + 6); // the anchor triangle is 6 px tall
    }
}
