using DotCharter.Rendering.Text;
using DotCharter.Services.Editing.Showlights;

namespace DotCharter.UI.Editing.Showlights;

/// <summary>
///     The SHOWLIGHTS row's shared state, one per editor: the block layout the main timeline drew
///     last (the pointer hit-tests the same rectangles), the labels in the UI language, and the drag in
///     progress, which the row draws at its new place before the drop writes it.
///     Only the main timeline draws the row: showlights are song-wide, so a stacked track never has it.
/// </summary>
public sealed class ShowlightRow
{
    private ShowlightRowLabels? _labels;

    /// <summary>The block layout the row was last drawn with.</summary>
    public ShowlightRowLayout Layout { get; } = new();

    /// <summary>The cues being dragged, or null.</summary>
    public ShowlightDrag? Drag { get; set; }

    /// <summary>The labels for <paramref name="loc" />'s current language, rebuilt only after it changes.</summary>
    public ShowlightRowLabels Labels(ILocalizationService loc)
    {
        if (_labels == null || !_labels.Matches(loc)) _labels = ShowlightRowLabels.Build(loc);
        return _labels;
    }

    /// <summary>
    ///     Puts the labels' characters into <paramref name="atlas" /> before the frame starts (the row
    ///     draws after the atlas is built). Every frame on purpose: a project switch resets the atlas to
    ///     its seed characters, and a few dozen set lookups cost nothing and allocate nothing.
    /// </summary>
    public void RegisterGlyphs(ChartFontAtlas atlas, ILocalizationService loc) => atlas.RegisterCharacters(Labels(loc).AllText);
}
