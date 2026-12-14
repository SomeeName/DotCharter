using System.Runtime.InteropServices;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using DotCharter.Services.Editing.ExternalPaste;

namespace DotCharter.UI.Platform;

/// <summary>
///     <see cref="IClipboardFileSource" /> over the main window's clipboard: the file
///     drop another program (Guitar Pro) put there. The change stamp is Windows'
///     clipboard sequence number, which every clipboard write bumps; other
///     platforms report none, so a chart copy keeps priority there.
/// </summary>
public sealed class AvaloniaClipboardFileSource : IClipboardFileSource
{
    public long? ChangeStamp => OperatingSystem.IsWindows() ? GetClipboardSequenceNumber() : null;

    public async Task<IReadOnlyList<string>> GetFilePathsAsync()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime
            {
                MainWindow.Clipboard: { } clipboard
            })
        {
            return [];
        }

        var files = await clipboard.TryGetFilesAsync();
        return files == null
            ? []
            : [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}
