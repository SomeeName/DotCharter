using DotCharter.Localization;
using DotCharter.Services.Editing;
using DotCharter.Services.State;

namespace DotCharter.Presentation;

/// <summary>Turns a <see cref="CommandResult" /> into the status-bar line, from the same keys and arguments.</summary>
public static class CommandResultText
{
    public static string Format(CommandResult result, ILocalizationService loc)
    {
        var line = FormatLine(result, loc);
        return result.Also is { IsSilent: false } also ? line + " " + Format(also, loc) : line;
    }

    private static string FormatLine(CommandResult result, ILocalizationService loc)
    {
        if (result.IsSilent) return string.Empty;
        if (result.OneKey != null && result.FormCount is { } formCount)
            return loc.PluralWith(result.OneKey, result.Key, formCount, [.. result.Args]);
        if (result.OneKey != null && result.Args.Count > 0 && result.Args[0] is int count)
            return loc.Plural(result.OneKey, result.Key, count, [.. result.Args.Skip(1)]);
        return result.Args.Count == 0 ? loc[result.Key] : loc.Format(result.Key, [.. result.Args]);
    }

    /// <summary>The app's state: results reported to it are said in <paramref name="loc" />, and the rail opens on the "drop a file" hint.</summary>
    public static ProjectState NewState(ILocalizationService loc)
    {
        var state = new ProjectState();
        state.ResultPresenter = result => state.Show(result, loc);
        state.Show(CommandResult.NothingToDo("Status_DragDrop"), loc);
        return state;
    }

    public static CommandResult Show(this ProjectState state, CommandResult result, ILocalizationService loc)
    {
        if (!result.IsSilent) state.SetMessage(Format(result, loc), result.Severity);
        return result;
    }
}
