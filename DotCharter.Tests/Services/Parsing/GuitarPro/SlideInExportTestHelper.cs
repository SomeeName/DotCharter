using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     What a Guitar Pro slide-in becomes on the way to Rocksmith, in one call for the tests that pin the start note:
///     the import marks the note (<see cref="GpPostProcessor.MarkSlideIns" />), the export builds the start
///     (<see cref="RocksmithSlideIns" />).
/// </summary>
internal static class SlideInExportTestHelper
{
    public static int MarkAndTranslate(ChartLevel level, int fretDistance = RocksmithSlideIns.DefaultFretDistance, int capo = 0)
    {
        var marked = GpPostProcessor.MarkSlideIns(level);
        RocksmithSlideIns.ApplyInPlace(new Arrangement { Capo = capo }, level, fretDistance);
        return marked;
    }
}
