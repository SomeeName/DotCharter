using DotCharter.Core.Domain.Project;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>One cell of the count table.</summary>
public sealed record LevelCountCell(string Text, bool IsMarked, string? Reason) : ILevelCountCell;

/// <summary>One phrase row of the count table.</summary>
public sealed record LevelCountRow(string Phrase, IReadOnlyList<ILevelCountCell> Cells) : ILevelCountRow;

/// <summary>
///     The level-generation dialog's table, worded from <see cref="ChartLevelNoteCounts" /> (the read behind the MCP
///     <c>get_level_counts</c>).
/// </summary>
public static class LevelCountTable
{
    /// <summary>Level headers (1-based) and one row per phrase; both empty without phrases.</summary>
    public static (IReadOnlyList<string> Headers, IReadOnlyList<ILevelCountRow> Rows) Build(Arrangement? arrangement, ILocalizationService localization)
    {
        if (arrangement is null) return ([], []);
        var phrases = ChartLevelNoteCounts.Read(arrangement);
        if (phrases.Count == 0) return ([], []);
        var headers = Enumerable.Range(1, arrangement.Levels.Count).Select(n => localization.Format("Dialog_GenerateLevels_LevelColumn", n)).ToList();
        var rows = phrases.Select(p => (ILevelCountRow)new LevelCountRow(p.Name, [.. p.Levels.Select(l => Cell(l, localization))])).ToList();
        return (headers, rows);
    }

    private static LevelCountCell Cell(LevelNoteCount level, ILocalizationService localization)
    {
        var reason = level.Jump switch
        {
            LevelJumpKind.BigJump => localization.Format("Dialog_GenerateLevels_JumpBig", level.Added),
            LevelJumpKind.AddsNothing => localization["Dialog_GenerateLevels_JumpNothing"],
            _ => null
        };
        return new LevelCountCell($"{level.Notes} / {level.Chords}", reason is not null, reason);
    }
}
