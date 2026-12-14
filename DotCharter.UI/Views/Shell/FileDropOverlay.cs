using Avalonia.Controls;
using Avalonia.Input;

namespace DotCharter.UI.Views.Shell;

/// <summary>The window's file-drop hint: whether a drag carries files, and the overlay that says it can be dropped.</summary>
internal static class FileDropOverlay
{
    public static bool CarriesFiles(DragEventArgs e)
    {
        try { return e.DataTransfer.TryGetFiles()?.Any() == true; }
        catch { return false; }
    }

    public static void Show(Window window, bool visible)
    {
        if (window.FindControl<Border>("DropOverlay") is { } overlay)
            overlay.IsVisible = visible;
    }
}
