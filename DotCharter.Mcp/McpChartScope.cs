using System.Globalization;

namespace DotCharter.Mcp;

/// <summary>
///     One tool call's view of the open chart: the arrangement picked by index AND name, its level,
///     its revision and the grid that spells positions. Built on the UI thread.
/// </summary>
internal sealed class McpChartScope
{
    private McpChartScope(ChartProject project, int index, Arrangement arrangement, int levelIndex)
    {
        Project = project;
        ArrangementIndex = index;
        Arrangement = arrangement;
        LevelIndex = levelIndex;
        Level = arrangement.Levels.Count > 0 ? arrangement.Levels[levelIndex] : new ChartLevel();
        Grid = new McpGrid(project.Beats);
        Revision = arrangement.GetRevision();
    }

    public ChartProject Project { get; }
    public int ArrangementIndex { get; }
    public Arrangement Arrangement { get; }
    public int LevelIndex { get; }
    public ChartLevel Level { get; }
    public McpGrid Grid { get; }
    public long Revision { get; }

    /// <summary>The open project, or the tool error every tool gives when no chart is open.</summary>
    public static ChartProject RequireProject(IMcpOpenChart chart) =>
        chart.Project ?? throw new McpToolException("no chart is open in DotCharter; open one and try again");

    /// <summary>
    ///     Why a quoted chart revision (project or arrangement) cannot be from this app run, or null when it can be. A
    ///     revision read before DotCharter restarted is below every revision of this run (<see cref="ChartRevisionClock" />).
    /// </summary>
    public static string? EarlierRunReason(long quoted) => ChartRevisionClock.IsFromEarlierRun(quoted)
        ? $"revision {quoted} is from before DotCharter restarted (revisions of this run are above {ChartRevisionClock.RunStart}); read the chart again"
        : null;

    /// <summary>Resolves the arrangement (index and name must match) and the level (the shown one when null).</summary>
    public static McpChartScope Open(IMcpOpenChart chart, int index, string name, int? level)
    {
        var project = RequireProject(chart);
        if (index < 0 || index >= project.Arrangements.Count || !string.Equals(project.Arrangements[index].Name, name, StringComparison.Ordinal))
            throw new McpToolException($"there is no arrangement {index} named \"{name}\"; call get_project for the list");
        var arrangement = project.Arrangements[index];
        var levelIndex = level ?? Math.Clamp(chart.ShownLevel(arrangement), 0, Math.Max(0, arrangement.Levels.Count - 1));
        if (levelIndex < 0 || (levelIndex >= arrangement.Levels.Count && arrangement.Levels.Count > 0) || (arrangement.Levels.Count == 0 && levelIndex != 0))
            throw new McpToolException($"arrangement {index} has no level {levelIndex}; it has {arrangement.Levels.Count}");
        return new McpChartScope(project, index, arrangement, levelIndex);
    }

    /// <summary>A position as the tools show it.</summary>
    public McpPosition Pos(FractionalPosition position) => new(Grid.Spell(position), Grid.Ms(position));

    /// <summary>
    ///     The range: measures (1-based, inclusive) or milliseconds (end exclusive), never both;
    ///     no bounds is the whole chart.
    /// </summary>
    public McpRange Range(int? fromMeasure, int? toMeasure, double? fromMs, double? toMs)
    {
        var byMeasure = fromMeasure is not null || toMeasure is not null;
        if (byMeasure && (fromMs is not null || toMs is not null))
            throw new McpToolException("give the range in measures or in milliseconds, not both");
        if (byMeasure)
        {
            var (first, last) = Measures(fromMeasure, toMeasure);
            if (Grid.MeasureCount == 0) return new McpRange(Grid, double.NegativeInfinity, double.PositiveInfinity);
            var start = first == 1 ? double.NegativeInfinity : Grid.Ms(new FractionalPosition(Grid.MeasureStartBeat(first)));
            var end = last == Grid.MeasureCount ? double.PositiveInfinity : Grid.Ms(new FractionalPosition(Grid.MeasureEndBeat(last)));
            return new McpRange(Grid, start, end);
        }

        if (fromMs is { } a && toMs is { } b && b < a) throw new McpToolException("toMs is before fromMs");
        return new McpRange(Grid, fromMs ?? double.NegativeInfinity, toMs ?? double.PositiveInfinity);
    }

    /// <summary>A checked measure range (1-based, inclusive), defaulting to the whole chart.</summary>
    public (int First, int Last) Measures(int? fromMeasure, int? toMeasure)
    {
        var count = Grid.MeasureCount;
        var first = fromMeasure ?? 1;
        var last = toMeasure ?? Math.Max(count, 1);
        if (first < 1 || last < first || (count > 0 && last > count))
        {
            throw new McpToolException(string.Create(CultureInfo.InvariantCulture,
                $"measures {first} to {last} are not in the chart; it has measures 1 to {count}"));
        }

        return (first, last);
    }
}

/// <summary>A time range <c>[From, To)</c> in milliseconds.</summary>
internal sealed record McpRange(McpGrid Grid, double From, double To)
{
    public bool Contains(double ms) => ms >= From && ms < To;

    public bool Contains(FractionalPosition position) => Contains(Grid.Ms(position));
}

/// <summary>A position: the exact grid spelling to quote back, and the time in milliseconds.</summary>
internal sealed record McpPosition(string At, double Ms);
