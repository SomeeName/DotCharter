using System.Windows.Input;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Fakes.Dialogs;

/// <summary>A services-free <see cref="ILevelGenerationScreen" />; Generate answers true, Cancel false.</summary>
public sealed class FakeLevelGenerationScreen : FakeDialog<bool>, ILevelGenerationScreen
{
    private const string Lead = "Lead — 1 level now; every generated level replaces it.";

    private static readonly string[] Headers = ["L1", "L2", "L3", "L4", "L5"];

    private FakeLevelGenerationScreen(string subtitle, double count, bool busy, double progress, string progressLabel,
        bool counts = true, bool full = false)
    {
        LevelHeaders = !counts ? [] : full ? FullHeaders() : Headers;
        CountRows = !counts ? [] : full ? FullRows() : Rows();
        Subtitle = subtitle;
        LevelCount = count;
        IsBusy = busy;
        Progress = progress;
        ProgressLabel = progressLabel;
        ApplyCommand = busy ? Disabled() : Answer(true);
        CancelCommand = busy ? Disabled() : Answer(false);
    }

    public static IReadOnlyList<FakeVariant<ILevelGenerationScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText),
        new(FakeVariantNames.Full, Full),
        new(FakeVariantNames.Busy, Busy)
    ];

    public static FakeLevelGenerationScreen Default() => new(Lead, 5, false, 0, "");

    public static FakeLevelGenerationScreen Empty() => new("", 2, false, 0, "", counts: false);

    public static FakeLevelGenerationScreen LongText() =>
        new("Rhythmusgitarre (alternative Stimmung, zweites Arrangement) — derzeit 17 Stufen; 生成すると既存の" +
            "難易度レベルはすべて置き換えられます。", 20, false, 0, "");

    /// <summary>The realistic maximum: 80 phrases at the 20-level maximum, so the table scrolls down and sideways, with a few uneven jumps marked.</summary>
    public static FakeLevelGenerationScreen Full() => new(Lead, 20, false, 0, "", full: true);

    /// <summary>Mid-run: the progress shows and both actions are disabled.</summary>
    public static FakeLevelGenerationScreen Busy() => new(Lead, 8, true, 0.375, "Level 3 of 8");

    private static IReadOnlyList<ILevelCountRow> Rows() =>
    [
        Row("Intro", ("2 / 0", null), ("3 / 0", null), ("5 / 1", null), ("7 / 1", null), ("9 / 2", null)),
        Row("Verse 1", ("1 / 0", null), ("1 / 0", "Adds nothing over the level below, though a later level still adds sounds."),
            ("2 / 0", null), ("12 / 3", "Adds 13 sounds over the level below, more than half of the top level's."), ("14 / 4", null)),
        Row("Solo with a long phrase name that has to be cut", ("4 / 0", null), ("6 / 1", null), ("8 / 2", null), ("11 / 3", null), ("15 / 5", null))
    ];

    private static IReadOnlyList<string> FullHeaders() => [.. Enumerable.Range(1, 20).Select(l => $"L{l}")];

    private static IReadOnlyList<ILevelCountRow> FullRows() =>
    [
        .. Enumerable.Range(1, 80).Select(p => Row($"Phrase {p}",
            [.. Enumerable.Range(1, 20).Select(l => ($"{l * (1 + p % 4)} / {l * (1 + p % 4) / 4}",
                (l == 4 && p % 9 == 0 ? "Adds more sounds over the level below than most levels do." : null)))]))
    ];

    private static FakeRow Row(string phrase, params (string Text, string? Reason)[] cells) =>
        new(phrase, [.. cells.Select(c => (ILevelCountCell)new FakeCell(c.Text, c.Reason is not null, c.Reason))]);

    private sealed record FakeRow(string Phrase, IReadOnlyList<ILevelCountCell> Cells) : ILevelCountRow;

    private sealed record FakeCell(string Text, bool IsMarked, string? Reason) : ILevelCountCell;

    public string Subtitle { get; }

    public string CancelLabel => "Cancel";

    public IReadOnlyList<string> LevelHeaders { get; }

    public IReadOnlyList<ILevelCountRow> CountRows { get; }

    public bool HasCounts => CountRows.Count > 0;

    public double LevelCount { get; set; }

    public double Minimum => 2;

    public double Maximum => 20;

    public bool IsBusy { get; }

    public double Progress { get; }

    public string ProgressLabel { get; }

    public ICommand ApplyCommand { get; }

    public ICommand CancelCommand { get; }
}
