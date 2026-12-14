using DotCharter.Services.State;

namespace DotCharter.Services.Editing;

/// <summary>How an editing command ended.</summary>
public enum CommandOutcome
{
    /// <summary>The command changed the project (or the setting it owns).</summary>
    Done,

    /// <summary>The command had nothing to do, or was refused before it changed anything.</summary>
    NothingToDo,

    /// <summary>The command threw part way and changed nothing.</summary>
    Failed
}

/// <summary>
///     What an editing command reports back instead of writing the status bar itself: how it ended, the
///     resource key of the line to show and that line's arguments. The UI turns it into text with
///     <c>DotCharter.Presentation.CommandResultText</c>, and an MCP tool can read the same record, so both say the
///     same thing. When <see cref="OneKey" /> is set the line is a plural pair: <see cref="Key" /> is the "many"
///     form, <see cref="OneKey" /> the "one" form, and the first argument is the count that picks between them
///     (<c>ILocalizationService.Plural</c>).
/// </summary>
public sealed record CommandResult(CommandOutcome Outcome, string Key, IReadOnlyList<object> Args)
{
    /// <summary>The "one" form of a plural pair, or null for a single line.</summary>
    public string? OneKey { get; init; }

    /// <summary>
    ///     Set when the count that picks the plural form is NOT the first argument (the arguments are then passed
    ///     through verbatim, <c>ILocalizationService.PluralWith</c>).
    /// </summary>
    public int? FormCount { get; init; }

    /// <summary>A second sentence appended to this line (one space between), for a command that reports two things.</summary>
    public CommandResult? Also { get; init; }

    /// <summary>True for a result that has no line to show: the command ended without telling the user anything.</summary>
    public bool IsSilent => Key.Length == 0;

    /// <summary>How the status bar should read the line.</summary>
    public StatusSeverity Severity { get; init; } = Outcome == CommandOutcome.Failed ? StatusSeverity.Error : StatusSeverity.Info;

    /// <summary>True when the command changed something.</summary>
    public bool Succeeded => Outcome == CommandOutcome.Done;

    /// <summary>The key the line is read from: <see cref="OneKey" /> for a count of exactly 1, else <see cref="Key" />.</summary>
    public string ResolvedKey => OneKey != null && (FormCount ?? (Args.Count > 0 && Args[0] is int count ? count : null)) is 1 ? OneKey : Key;

    /// <summary>This result, read as a warning: it still happened (or was refused) but the user should notice.</summary>
    public CommandResult AsWarning() => this with { Severity = StatusSeverity.Warning };

    public static CommandResult Done(string key, params object[] args) => new(CommandOutcome.Done, key, args);

    public static CommandResult NothingToDo(string key, params object[] args) => new(CommandOutcome.NothingToDo, key, args);

    public static CommandResult Failed(string key, params object[] args) => new(CommandOutcome.Failed, key, args);

    /// <summary>A plural line: <paramref name="count" /> picks the form and is passed as <c>{0}</c>, then <paramref name="extra" />.</summary>
    public static CommandResult Counted(CommandOutcome outcome, string oneKey, string manyKey, int count, params object[] extra) =>
        new(outcome, manyKey, [count, .. extra]) { OneKey = oneKey };

    /// <summary>
    ///     A plural line whose count only CHOOSES the form: <paramref name="args" /> are the line's arguments as they
    ///     stand (<c>ILocalizationService.PluralWith</c>).
    /// </summary>
    public static CommandResult CountedWith(CommandOutcome outcome, string oneKey, string manyKey, int count, params object[] args) =>
        new(outcome, manyKey, args) { OneKey = oneKey, FormCount = count };

    /// <summary>The command ended and has nothing to say (it changed nothing the user needs told about, or said it elsewhere).</summary>
    public static CommandResult Silent => new(CommandOutcome.NothingToDo, string.Empty, []);

    /// <summary>The common refusal: no chart is open.</summary>
    public static CommandResult NoChartLoaded() => NothingToDo("Status_NoChartLoaded");

    /// <summary>The common refusal: the beat map is locked.</summary>
    public static CommandResult BeatMapLocked() => NothingToDo("Status_BeatMapLocked");
}
