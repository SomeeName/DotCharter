namespace DotCharter.Services.Editing.ExternalPaste;

/// <summary>
///     The files another program put on the system clipboard. Guitar Pro's copy
///     is one: a temporary <c>.mid</c> of the selected bars. Kept behind this
///     interface so the paste logic is testable without the operating system's
///     clipboard; the app implements it over the main window's clipboard.
/// </summary>
public interface IClipboardFileSource
{
    /// <summary>A number that changes whenever any program writes the system
    /// clipboard, or null where the platform cannot tell.</summary>
    long? ChangeStamp { get; }

    /// <summary>Local paths of the files on the clipboard; empty when it holds none.</summary>
    Task<IReadOnlyList<string>> GetFilePathsAsync();
}
