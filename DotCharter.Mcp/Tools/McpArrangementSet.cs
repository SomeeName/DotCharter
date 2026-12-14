namespace DotCharter.Mcp.Tools;

/// <summary>
///     The arrangements an analysis tool compares, picked on the UI thread: each named by index AND
///     name, or, when the client names none, every arrangement that is not vocals. Positions are
///     spelled on the project's grid, and a paging cursor is tied to the project's revision.
/// </summary>
internal sealed class McpArrangementSet
{
    private McpArrangementSet(ChartProject project, IReadOnlyList<McpPick> picked)
    {
        Project = project;
        Picked = picked;
        Grid = new McpGrid(project.Beats);
        Revision = project.GetRevision();
    }

    public ChartProject Project { get; }
    public IReadOnlyList<McpPick> Picked { get; }
    public McpGrid Grid { get; }
    public long Revision { get; }

    /// <summary>The picked arrangements by index and name, the order every per-arrangement list follows.</summary>
    public List<object> Names => [.. Picked.Select(p => new { index = p.Index, name = p.Arrangement.Name })];

    /// <summary>Resolves the picks; fewer than <paramref name="minimum" /> different arrangements is a tool error.</summary>
    public static McpArrangementSet Open(IMcpOpenChart chart, IReadOnlyList<ArrangementRef>? picks, int minimum)
    {
        var project = McpChartScope.RequireProject(chart);
        var picked = new List<McpPick>();
        if (picks is null)
        {
            picked.AddRange(project.Arrangements.Select((a, i) => new McpPick(i, a)).Where(p => p.Arrangement.ArrangementType != ArrangementType.Vocal));
        }
        else
        {
            foreach (var pick in picks)
            {
                if (pick.Arrangement < 0 || pick.Arrangement >= project.Arrangements.Count
                    || !string.Equals(project.Arrangements[pick.Arrangement].Name, pick.ArrangementName, StringComparison.Ordinal))
                {
                    throw new McpToolException($"there is no arrangement {pick.Arrangement} named \"{pick.ArrangementName}\"; call get_project for the list");
                }

                if (picked.All(p => p.Index != pick.Arrangement)) picked.Add(new McpPick(pick.Arrangement, project.Arrangements[pick.Arrangement]));
            }
        }

        if (picked.Count < minimum)
            throw new McpToolException($"this tool needs at least {minimum} different arrangements; the chart or the request has {picked.Count}");
        return new McpArrangementSet(project, picked);
    }

    /// <summary>The same picks on a copy of the project (<see cref="ChartProjectCloner" />), for work off the UI thread.</summary>
    public McpArrangementSet On(ChartProject copy) =>
        new(copy, [.. Picked.Select(p => new McpPick(p.Index, copy.Arrangements[p.Index]))]);

    /// <summary>A position as the tools show it.</summary>
    public McpPosition Pos(FractionalPosition position) => new(Grid.Spell(position), Grid.Ms(position));

    /// <summary>One page of <paramref name="rows" /> with the project's identity and <paramref name="extra" /> around it.</summary>
    public Dictionary<string, object?> Page<T>(string name, IReadOnlyList<T> rows, string? cursor, int max,
        Dictionary<string, object?> extra)
    {
        var head = new Dictionary<string, object?>
        {
            ["projectId"] = Project.ProjectId,
            ["projectRevision"] = Revision,
            ["arrangements"] = Names
        };
        foreach (var (key, value) in extra) head[key] = value;
        return McpPaging.Page(head, name, rows, cursor, max);
    }

    /// <summary>A lower-camel name for an enum value.</summary>
    public static string Camel<T>(T value) where T : struct, Enum
    {
        var text = value.ToString();
        return char.ToLowerInvariant(text[0]) + text[1..];
    }
}

/// <summary>One picked arrangement and its index in the project.</summary>
internal sealed record McpPick(int Index, Arrangement Arrangement);
