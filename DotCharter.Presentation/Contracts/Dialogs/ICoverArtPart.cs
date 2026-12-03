using System.ComponentModel;
using System.Windows.Input;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>
///     A dialog's cover tile: shows the cover, opens the picker on a click, takes a dropped image file and
///     can remove the cover. A picked or dropped picture goes through the square crop step first
///     (<see cref="Crop" />); only its 512 × 512 result becomes <see cref="Png" />.
/// </summary>
public interface ICoverArtPart : INotifyPropertyChanged
{
    /// <summary>The cover as PNG bytes; null without one.</summary>
    byte[]? Png { get; }

    bool HasCover { get; }

    /// <summary>The crop step is open: the dialog shows it in place of its form.</summary>
    bool IsCropping { get; }

    ICoverCropPart Crop { get; }

    /// <summary>Opens the OS picker for an image, then the crop step. A cancelled picker changes nothing.</summary>
    ICommand PickCommand { get; }

    /// <summary>Back to no cover.</summary>
    ICommand RemoveCommand { get; }

    /// <summary>True for a file the crop step can open (PNG, JPEG, WebP, BMP, GIF); a drag of anything
    ///     else shows no drop cue.</summary>
    bool CanTake(string? path);

    /// <summary>A dropped file: an image opens the crop step, anything else is ignored without a message.</summary>
    Task TakeFileAsync(string path);
}

/// <summary>
///     The square crop step: the picture is dragged and zoomed under a fixed square frame
///     <see cref="FrameSize" /> wide. The view places the picture at <see cref="ImageLeft" />,
///     <see cref="ImageTop" /> with <see cref="ImageWidth" /> × <see cref="ImageHeight" /> (frame pixels),
///     so the frame shows exactly the square that is saved; the preview is the same frame scaled down.
/// </summary>
public interface ICoverCropPart : INotifyPropertyChanged
{
    /// <summary>The picture's file bytes; null while the step is closed.</summary>
    byte[]? SourceBytes { get; }

    /// <summary>The frame's side in view pixels.</summary>
    double FrameSize { get; }

    double ImageLeft { get; }

    double ImageTop { get; }

    double ImageWidth { get; }

    double ImageHeight { get; }

    /// <summary>1 shows the whole short side; larger zooms in.</summary>
    double Zoom { get; set; }

    double MinZoom { get; }

    double MaxZoom { get; }

    /// <summary>The square is smaller than 512 px, so the saved cover is upscaled and may look soft.</summary>
    bool IsUpscaled { get; }

    /// <summary>Writing the cover; Use is greyed meanwhile.</summary>
    bool IsBusy { get; }

    /// <summary>A drag on screen, in the frame's own pixels.</summary>
    void PanBy(double dragX, double dragY);

    /// <summary>One mouse-wheel notch in (positive) or out (negative).</summary>
    void ZoomBy(double notches);

    /// <summary>Crops, scales to 512 × 512 and hands the PNG to the cover tile.</summary>
    ICommand ApplyCommand { get; }

    /// <summary>Closes the step and keeps the cover it opened over.</summary>
    ICommand CancelCommand { get; }
}
