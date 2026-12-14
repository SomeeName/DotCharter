using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     A chord template a step names by id (<c>templateId</c>) or by frets instead (<c>templateFrets</c>, spelled
///     <c>x-2-4-4-x-x</c>, lowest string first); the same for <c>onlyFromTemplateId</c>, <c>fromTemplateId</c> and
///     <c>intoTemplateId</c>. Frets travel on the step (<see cref="IChordTemplateStep.TemplateFrets" />) and are looked
///     up when the step is planned, on the chart as the steps before it leave it.
/// </summary>
internal static class McpTemplateRefs
{
    // A placeholder id for a template named by frets; the planner puts the real one in.
    private const int ByFrets = -1;

    /// <summary>The id given, or the placeholder when frets are given instead; refused when both or neither are.</summary>
    public static int Id(int? id, string? frets, string field) =>
        Optional(id, frets, field) ?? throw new McpToolException($"the step needs {field} or {FretsField(field)}");

    /// <summary>The id given, the placeholder for frets, or null when neither is; refused when both are.</summary>
    public static int? Optional(int? id, string? frets, string field) => (id, frets) switch
    {
        ({ }, { }) => throw new McpToolException($"give {field} or {FretsField(field)}, not both"),
        ({ } given, null) => given,
        (null, { }) => ByFrets,
        _ => null
    };

    /// <summary><paramref name="step" /> with the frets <paramref name="given" /> gave in place of ids, by the id fields they stand for.</summary>
    public static ChartOperationStep WithFrets(ChartOperationStep step, ChartStepArg given)
    {
        if (step is not IChordTemplateStep named || given is not ITemplateFretsArg arg) return step;
        var frets = new Dictionary<string, string>(StringComparer.Ordinal);
        Add(frets, ChordTemplateRefs.TemplateId, arg.TemplateFrets);
        Add(frets, ChordTemplateRefs.OnlyFromTemplateId, arg.OnlyFromTemplateFrets);
        Add(frets, ChordTemplateRefs.FromTemplateId, arg.FromTemplateFrets);
        Add(frets, ChordTemplateRefs.IntoTemplateId, arg.IntoTemplateFrets);
        return frets.Count == 0 ? step : named.WithTemplateFrets(frets);
    }

    private static void Add(Dictionary<string, string> frets, string field, string? given)
    {
        if (given is not null) frets[field] = given;
    }

    private static string FretsField(string idField) => idField.Replace("Id", "Frets", StringComparison.Ordinal);
}
