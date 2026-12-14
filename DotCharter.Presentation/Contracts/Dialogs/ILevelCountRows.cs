namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>One phrase of the level-generation dialog's count table: its name and one cell per level, lowest level first.</summary>
public interface ILevelCountRow
{
    string Phrase { get; }

    IReadOnlyList<ILevelCountCell> Cells { get; }
}

/// <summary>One level of one phrase, as "notes / chords".</summary>
public interface ILevelCountCell
{
    string Text { get; }

    /// <summary>True when this level steps up unevenly from the one below; the cell is highlighted.</summary>
    bool IsMarked { get; }

    /// <summary>Why the cell is marked; null when it is not.</summary>
    string? Reason { get; }
}
