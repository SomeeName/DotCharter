using DotCharter.Core.Domain.Project;
using DotCharter.Core.Chords;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>What the Shapes panel reaches beside the chart editor: placing a shape, the grid, and the dialogs it opens.</summary>
public sealed record ShapesPanelParts(IChordShapePlacementService Placement, IEditorTransport Transport, IDialogs Dialogs)
{
    public Func<Arrangement, ChordNamingOptions> Naming { get; init; } = static _ => ChordNamingOptions.Default;

    /// <summary>The policy a restored shape name follows; the fixed default unless the app sets its own.</summary>
    public IChordNamingPolicy Policy { get; init; } = FixedChordNamingPolicy.Default;
}
