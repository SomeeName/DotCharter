using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.UI.Views.Dialogs;

/// <summary>The cover tile's drop target: an image file lights the cue and opens the crop step on drop;
///     anything else shows no cue and is ignored. The drop is handled here so the main window's
///     open-a-file drop never sees it.</summary>
public partial class CoverArtTile : UserControl
{
    public CoverArtTile()
    {
        InitializeComponent();
        CoverTileButton.AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        CoverTileButton.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        CoverTileButton.AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropCue.IsVisible = false);
        CoverTileButton.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var takes = DataContext is ICoverArtPart part && part.CanTake(FirstPath(e));
        e.DragEffects = takes ? DragDropEffects.Copy : DragDropEffects.None;
        DropCue.IsVisible = takes;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DropCue.IsVisible = false;
        e.Handled = true;
        if (DataContext is ICoverArtPart part && FirstPath(e) is { } path) _ = part.TakeFileAsync(path);
    }

    private static string? FirstPath(DragEventArgs e)
    {
        try
        {
            return e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
