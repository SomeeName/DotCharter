namespace DotCharter.Presentation.Shared;

/// <summary>The taskbar and alt-tab caption: the song, then the app, with the desktop's unsaved-changes asterisk.</summary>
public static class WindowTitleComposer
{
    /// <summary>Trailing asterisk = unsaved changes (the standard desktop marker).</summary>
    public static string Compose(string projectName, bool dirty)
    {
        var mark = dirty ? "*" : string.Empty;
        return projectName.Length > 0 ? $"{projectName}{mark} — DotCharter" : $"DotCharter{mark}";
    }
}
