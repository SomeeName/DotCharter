using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.UI.Views.Dialogs;

/// <summary>
///     The crop step's gestures: a drag pans the picture, the wheel zooms it. The placement is bound
///     from the part; the math stays there. The crop step is never inside a scrolling pane, so the
///     wheel has nothing else to do here.
/// </summary>
public partial class CoverCropView : UserControl
{
    private Point? _dragFrom;

    public CoverCropView()
    {
        InitializeComponent();
        CropFrame.PointerPressed += OnPressed;
        CropFrame.PointerMoved += OnMoved;
        CropFrame.PointerReleased += (_, _) => _dragFrom = null;
        CropFrame.PointerCaptureLost += (_, _) => _dragFrom = null;
        CropFrame.PointerWheelChanged += OnWheel;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(CropFrame).Properties.IsLeftButtonPressed) return;
        _dragFrom = e.GetPosition(CropFrame);
        e.Pointer.Capture(CropFrame);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_dragFrom is not { } from || DataContext is not ICoverCropPart part) return;
        var now = e.GetPosition(CropFrame);
        part.PanBy(now.X - from.X, now.Y - from.Y);
        _dragFrom = now;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is ICoverCropPart part) part.ZoomBy(e.Delta.Y);
        e.Handled = true;
    }
}
