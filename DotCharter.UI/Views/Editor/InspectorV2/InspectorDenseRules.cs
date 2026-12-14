using Avalonia.Data.Converters;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.UI.Views.Editor.InspectorV2;

/// <summary>
///     The sizes of the dense table (layouts C and D) and when the bottom layouts show their board. The
///     column widths are the prototype's; a header and its cells share one width, so a narrow panel wraps
///     the header and every row at the same column.
/// </summary>
public static class InspectorDenseRules
{
    /// <summary>The string name and fret columns at the start of each row.</summary>
    public const double NameWidth = 40;

    public const double FretWidth = 58;

    /// <summary>The gap between two columns.</summary>
    public const double Gap = 4;

    /// <summary>The pitch column C shows when a whole row fits on one line with the board beside it.</summary>
    public const double PitchWidth = 32;

    /// <summary>The ghost column at the end of a row's core.</summary>
    public const double GhostWidth = 20;

    /// <summary>Where B puts its lead beside the tabs instead of making it the first tab.</summary>
    public const double SplitMinWidth = 840;

    /// <summary>Below this width B leaves the findings strip out: the Findings tab carries it.</summary>
    public const double StripMinWidth = 560;

    /// <summary>The width of one column of the table: C's widths, or D's narrower ones (<paramref name="hybrid" />).</summary>
    public static double WidthOf(string field, bool hybrid = false) => field switch
    {
        PendingFields.Finger => hybrid ? 90 : 108,
        PendingFields.Mute => hybrid ? 48 : 54,
        PendingFields.Legato => hybrid ? 66 : 72,
        PendingFields.Harmonic or PendingFields.PopSlap => 54,
        PendingFields.SlideTo => 58,
        _ => hybrid ? 17 : 20
    };

    /// <summary>The table's column groups after the core, as a row breaks between them: each option column, then the two flag runs.</summary>
    public static IReadOnlyList<(string Name, double Width)> Groups(bool isBass, bool hybrid)
    {
        double Flags(int n) => n * WidthOf(PendingFields.Accent, hybrid) + (n - 1) * Gap;
        return
        [
            .. ((string[])[PendingFields.Mute, PendingFields.Legato, PendingFields.Harmonic, PendingFields.PopSlap, PendingFields.SlideTo])
                .Where(f => f != PendingFields.PopSlap || isBass).Select(f => (f, WidthOf(f, hybrid))),
            ("flags1", Flags(SoundDenseTable.FirstFlags.Length)), ("flags2", Flags(SoundDenseTable.SecondFlags.Length))
        ];
    }

    /// <summary>A row's core: the string name, the fret, the finger and the ghost cell with the gaps between them.</summary>
    public static double CoreWidth(bool hybrid) => NameWidth + FretWidth + WidthOf(PendingFields.Finger, hybrid) + GhostWidth + 3 * Gap;

    /// <summary>
    ///     Packs the column groups into lines no wider than <paramref name="room" />, as the prototype does: a group that
    ///     does not fit starts a new line under the fret column. Returns how many breaks and the widest line.
    /// </summary>
    public static (int Breaks, double Widest) Pack(double core, IEnumerable<(string Name, double Width)> groups, double room)
    {
        var breaks = 0;
        var line = core;
        var widest = core;
        foreach (var (_, width) in groups)
        {
            if (line > NameWidth && line + Gap + width > room)
            {
                breaks++;
                line = NameWidth + Gap + width;
            }
            else
            {
                line += Gap + width;
            }
            widest = Math.Max(widest, line);
        }
        return (breaks, widest);
    }

    /// <summary>B's lead width when it sits beside the tabs: 60 % of the width, at least 540, leaving the tabs 300.</summary>
    public static double LeadWidth(double width) => Math.Clamp(Math.Round(width * 0.6), 540, Math.Max(540, width - 300));

    /// <summary>A header's or a cell's width from its field and whether the table is D's (<see cref="WidthOf" />).</summary>
    public static IMultiValueConverter ColumnWidth { get; } = new FuncMultiValueConverter<object?, double>(v =>
    {
        var values = v.ToList();
        return WidthOf(values.ElementAtOrDefault(0) as string ?? "", values.ElementAtOrDefault(1) is true);
    });

    /// <summary>A row's finger cells.</summary>
    public static IValueConverter FingerOf { get; } = new FuncValueConverter<IReadOnlyList<SoundCellGroup>?, IReadOnlyList<SoundCell>>(g =>
        g?.FirstOrDefault(c => c.Field == PendingFields.Finger)?.Cells ?? []);

    /// <summary>
    ///     One row's line items in order: its core, each option column and the slide target, then the two flag runs. The
    ///     row's wrap panel breaks only between them, so a narrow table continues each row under the fret column.
    /// </summary>
    public static IValueConverter LineOf { get; } = new FuncValueConverter<SoundStringRow?, IReadOnlyList<object>>(row => row is null ? [] :
    [
        new DenseCore(row), .. row.Cells.Where(c => !c.IsFlag && c.Field != PendingFields.Finger),
        new DenseFlags([.. row.Cells.Where(c => SoundDenseTable.FirstFlags.Contains(c.Field))]),
        new DenseFlags([.. row.Cells.Where(c => SoundDenseTable.SecondFlags.Contains(c.Field))])
    ]);

    /// <summary>The header's line items, matching <see cref="LineOf" /> column for column.</summary>
    public static IValueConverter HeadOf { get; } = new FuncValueConverter<IReadOnlyList<SoundColumn>?, IReadOnlyList<object>>(c => c is null ? [] :
    [
        new DenseHeadCore(), .. c.Where(x => x.HasText && x.Field != PendingFields.Finger),
        new DenseHeadFlags([.. c.Where(x => SoundDenseTable.FirstFlags.Contains(x.Field))]),
        new DenseHeadFlags([.. c.Where(x => SoundDenseTable.SecondFlags.Contains(x.Field))])
    ]);

    /// <summary>A note's technique row in layouts C and D: <see cref="LineOf" /> without the core (the note's form has it).</summary>
    public static IValueConverter NoteLineOf { get; } =
        new FuncValueConverter<SoundStringRow?, IReadOnlyList<object>>(row => row is null ? [] : [.. ((IReadOnlyList<object>)LineOf.Convert(row, typeof(object), null,
            System.Globalization.CultureInfo.InvariantCulture)!).Skip(1)]);

    /// <summary>The headers over <see cref="NoteLineOf" />.</summary>
    public static IValueConverter NoteHeadOf { get; } =
        new FuncValueConverter<IReadOnlyList<SoundColumn>?, IReadOnlyList<object>>(c => c is null ? [] : [.. ((IReadOnlyList<object>)HeadOf.Convert(c, typeof(object), null,
            System.Globalization.CultureInfo.InvariantCulture)!).Skip(1)]);

    /// <summary>A column's width in layout C's table, from its field.</summary>
    public static IValueConverter TableWidth { get; } = new FuncValueConverter<string?, double>(field => WidthOf(field ?? ""));
}

/// <summary>A row's core in the dense table: its pitch, fret, finger and ghost cells.</summary>
public sealed record DenseCore(SoundStringRow Row);

/// <summary>One run of a row's flag cells.</summary>
public sealed record DenseFlags(IReadOnlyList<SoundCellGroup> Flags);

/// <summary>The header over the rows' cores.</summary>
public sealed record DenseHeadCore;

/// <summary>The header icons over one run of flags.</summary>
public sealed record DenseHeadFlags(IReadOnlyList<SoundColumn> Columns);
