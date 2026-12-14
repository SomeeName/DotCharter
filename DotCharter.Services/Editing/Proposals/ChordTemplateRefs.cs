using System.Globalization;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     A step that names chord templates of one arrangement: by id, as <c>get_chord_templates</c> lists them, or by
///     their frets instead (<see cref="TemplateFrets" />). An id names the template as it was before the proposal's
///     first step, so a step that renumbers templates (Remove unused, a merge, a delete) never makes a later step hit
///     another shape (<see cref="ChordTemplateRefs" />).
/// </summary>
public interface IChordTemplateStep
{
    /// <summary>The arrangement whose templates the step names.</summary>
    ChartArrangementTarget TemplateArrangement { get; }

    /// <summary>The ids the step names, by the field that names them (<see cref="ChordTemplateRefs.TemplateId" /> and the others).</summary>
    IReadOnlyDictionary<string, int> TemplateIds { get; }

    /// <summary>
    ///     Frets given instead of an id, by the same field names, spelled as <c>x-2-4-4-x-x</c>: lowest string first,
    ///     <c>x</c> for a string not played. Null when every template is named by id.
    /// </summary>
    IReadOnlyDictionary<string, string>? TemplateFrets { get; }

    /// <summary>The step with <paramref name="ids" /> in place of the ids it names.</summary>
    ChartOperationStep WithTemplateIds(IReadOnlyDictionary<string, int> ids);

    /// <summary>The step with <paramref name="frets" /> as its <see cref="TemplateFrets" />.</summary>
    ChartOperationStep WithTemplateFrets(IReadOnlyDictionary<string, string> frets);
}

/// <summary>
///     Keeps the template ids of one proposal pointing at the same shapes. Before the first step runs,
///     <see cref="Capture" /> notes which template each id names; before each step <see cref="Resolve" /> swaps in that
///     template's id as it is now, or refuses the step when an earlier step removed the template. A template named by
///     frets is looked up on the chart as that step finds it. An id no template had at the start (one an earlier step
///     made) is used as it is.
/// </summary>
public static class ChordTemplateRefs
{
    /// <summary>The field of the template a step works on.</summary>
    public const string TemplateId = "templateId";

    /// <summary>The field of the only template whose chords an apply moves.</summary>
    public const string OnlyFromTemplateId = "onlyFromTemplateId";

    /// <summary>The field of the template a merge empties.</summary>
    public const string FromTemplateId = "fromTemplateId";

    /// <summary>The field of the template a merge or a containing shape moves chords onto.</summary>
    public const string IntoTemplateId = "intoTemplateId";

    private static readonly Dictionary<string, ChordTemplate> NoneCaptured = [];

    /// <summary>The ids a step names; an optional field left out is not listed.</summary>
    public static IReadOnlyDictionary<string, int> Ids(params (string Field, int? Id)[] fields)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (field, id) in fields)
        {
            if (id is { } value) ids[field] = value;
        }

        return ids;
    }

    /// <summary>The id of an optional field, or null when the step left it out.</summary>
    public static int? Optional(IReadOnlyDictionary<string, int> ids, string field) => ids.TryGetValue(field, out var id) ? id : null;

    /// <summary>For each step (by its index) that names templates by id, the templates those ids name on <paramref name="project" /> now.</summary>
    public static Dictionary<int, Dictionary<string, ChordTemplate>> Capture(ChartProject project, IReadOnlyList<ChartOperationStep> steps)
    {
        var captured = new Dictionary<int, Dictionary<string, ChordTemplate>>();
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i] is not IChordTemplateStep named || named.TemplateArrangement.Resolve(project) is not { } arrangement) continue;
            var found = new Dictionary<string, ChordTemplate>(StringComparer.Ordinal);
            foreach (var (field, id) in named.TemplateIds)
            {
                if (named.TemplateFrets?.ContainsKey(field) != true && arrangement.FindChordTemplate(id) is { } template) found[field] = template;
            }

            captured[i] = found;
        }

        return captured;
    }

    /// <summary>
    ///     <paramref name="step" /> with the ids of the templates it names as they are on <paramref name="project" /> now,
    ///     or null with <paramref name="refused" /> when one is gone, no template has the frets given, or more than one has.
    /// </summary>
    public static ChartOperationStep? Resolve(ChartProject project, ChartOperationStep step, IReadOnlyDictionary<string, ChordTemplate>? captured,
        out ChartOperationStepPlan? refused)
    {
        refused = null;
        // An arrangement that is not there is the step's own planner's refusal.
        if (step is not IChordTemplateStep named || named.TemplateArrangement.Resolve(project) is not { } arrangement) return step;
        var ids = new Dictionary<string, int>(named.TemplateIds, StringComparer.Ordinal);
        foreach (var (field, template) in captured ?? NoneCaptured)
        {
            if (!arrangement.ChordTemplates.Any(t => ReferenceEquals(t, template)))
            {
                refused = ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.UnknownTemplate,
                    $"chord template {ids[field]} ({field}) was removed or merged away by an earlier step of this proposal");
                return null;
            }

            ids[field] = template.Id;
        }

        foreach (var (field, frets) in named.TemplateFrets ?? new Dictionary<string, string>())
        {
            if (ByFrets(arrangement, frets, out refused) is not { } id) return null;
            ids[field] = id;
        }

        return ids.Count == named.TemplateIds.Count && ids.All(kv => named.TemplateIds.TryGetValue(kv.Key, out var id) && id == kv.Value)
            ? step
            : named.WithTemplateIds(ids);
    }

    // The one template of the arrangement with exactly these frets.
    private static int? ByFrets(Arrangement arrangement, string spelled, out ChartOperationStepPlan? refused)
    {
        refused = null;
        var strings = ChartSoundFacts.StringCount(arrangement);
        if (Parse(spelled, strings) is not { } frets)
        {
            refused = ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.Malformed,
                $"\"{spelled}\" is not {strings} frets joined by '-', lowest string first, x for a string not played");
            return null;
        }

        var matches = arrangement.ChordTemplates.Where(t => ChartSoundFacts.FretArray(t, strings).SequenceEqual(frets)).ToList();
        if (matches.Count == 1) return matches[0].Id;
        refused = matches.Count == 0
            ? ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.UnknownTemplate,
                $"\"{arrangement.Name}\" has no chord template with the frets {spelled}")
            : ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.TemplateAmbiguous,
                $"{matches.Count} chord templates of \"{arrangement.Name}\" have the frets {spelled} (ids " +
                string.Join(", ", matches.Select(t => t.Id.ToString(CultureInfo.InvariantCulture))) + "); name one by its id");
        return null;
    }

    /// <summary>The frets of <c>x-2-4-4-x-x</c>, -1 for <c>x</c>; null when it is not one fret from 0 to 24 per string.</summary>
    public static int[]? Parse(string spelled, int strings)
    {
        var parts = spelled.Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length != strings) return null;
        var frets = new int[strings];
        for (var s = 0; s < strings; s++)
        {
            if (string.Equals(parts[s], "x", StringComparison.OrdinalIgnoreCase)) frets[s] = -1;
            else if (int.TryParse(parts[s], NumberStyles.None, CultureInfo.InvariantCulture, out var fret) && fret <= 24) frets[s] = fret;
            else return null;
        }

        return frets;
    }
}
