using System.Windows.Input;
using DotCharter.Presentation.Dialogs;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>
///     Arrangement ▸ Sync sounds: copies the sounds a SOURCE arrangement shares
///     with a TARGET onto the target, and says what it would change BEFORE doing
///     it — the operation overwrites, so the preview is the point. Which kinds of
///     edit travel and over which measures can be picked; everything over the whole
///     song by default.
///     <see cref="IDialogScreen{TResult}.Result" /> is true once applied.
/// </summary>
public interface IArrangementSyncScreen : IDialogScreen<bool>
{
    /// <summary>The open project's arrangement names, in project order.</summary>
    IReadOnlyList<string> Arrangements { get; }

    /// <summary>Index into <see cref="Arrangements" />; −1 for none.</summary>
    int SourceIndex { get; set; }

    /// <summary>Index into <see cref="Arrangements" />; −1 for none.</summary>
    int TargetIndex { get; set; }

    /// <summary>Copy techniques (everything a note or chord carries but its fingering). On by default.</summary>
    bool CopyTechniques { get; set; }

    /// <summary>Copy chord fingerings and single-note fingers. On by default.</summary>
    bool CopyFingerings { get; set; }

    /// <summary>Copy hand shapes. On by default.</summary>
    bool CopyHandShapes { get; set; }

    /// <summary>Copy fret-hand positions (FHP anchors). On by default.</summary>
    bool CopyAnchors { get; set; }

    /// <summary>The number of measures in the song: the range below runs from 1 to this.</summary>
    int MeasureCount { get; }

    /// <summary>The first measure to copy (1-based); 1 by default.</summary>
    double FromMeasure { get; set; }

    /// <summary>The last measure to copy (included); <see cref="MeasureCount" /> by default, so the whole song.</summary>
    double ToMeasure { get; set; }

    /// <summary>What Apply would do for this pair, or why it cannot.</summary>
    string Preview { get; }

    /// <summary>False while the pair is incomplete, the same arrangement twice, or would change nothing.</summary>
    bool CanApply { get; }

    ICommand ApplyCommand { get; }

    ICommand CancelCommand { get; }

    /// <summary>Swaps source and target — the one thing anybody does twice here.</summary>
    ICommand SwapCommand { get; }
}
