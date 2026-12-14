using DotCharter.Core.Domain.Project;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.State;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>What <see cref="ToneDesignerCommits.PlanEdit" /> decided: the history action, the key the tone ends up under and its body.</summary>
internal sealed record ToneEditPlan(IChartAction Action, string Key, string Json, bool Renamed);

/// <summary>The history actions behind the Tone designer's edits, and the arrangement rows it shows.</summary>
internal static class ToneDesignerCommits
{
    /// <summary>Ticks of a drag or of typing fold into one undo step by this verb.</summary>
    public const string EditVerb = "tone-edit";

    /// <summary>The action for an edited tone: one upsert (mergeable within a gesture), or for a KEY edit one rename of the
    /// tone everywhere it is stored, body included; a refused rename leaves the edit under the old key.</summary>
    public static ToneEditPlan PlanEdit(ChartProject project, string oldKey, string key, ToneDefinition definition,
        bool tick, ToneEditorViewModel editor, IAppLogger logger)
    {
        if (string.Equals(key, oldKey, StringComparison.Ordinal))
            return new ToneEditPlan(new UpsertToneDefinitionAction(project, oldKey, definition, tick ? EditVerb : ""), key, definition.Json, false);

        var plan = ToneKeyEdits.PlanRename(project, oldKey, key, definition);
        if (plan.IsReady) return new ToneEditPlan(plan.Action!, key, definition.Json, true);

        logger.Warning(AppLogCategory.Project, $"Tone designer: renaming '{oldKey}' to '{key}' refused ({plan.Outcome}); the edit stays under the old key.");
        editor.ShowKey(oldKey);
        var kept = new ToneDefinition { Key = oldKey, Name = definition.Name, Json = RsToneJsonWriter.Write(editor.BuildTone(oldKey)) };
        return new ToneEditPlan(new UpsertToneDefinitionAction(project, oldKey, kept), oldKey, kept.Json, false);
    }

    /// <summary>True when the tone list shows exactly the project's definitions (key, name, body), in order.</summary>
    public static bool Matches(IReadOnlyList<ToneDefinition> definitions, IReadOnlyList<ProjectToneItem> items) =>
        definitions.Count == items.Count && definitions.Select((d, i) => (d, i)).All(x =>
            x.d.Key == items[x.i].Key && x.d.Name == items[x.i].Name && x.d.Json == items[x.i].Json);

    public static bool SameKeys(IReadOnlyList<ToneDefinition> definitions, IReadOnlyList<ProjectToneItem> items) =>
        definitions.Count == items.Count && definitions.Select((d, i) => d.Key == items[i].Key).All(x => x);

    /// <summary>Copies name and body of same-keyed definitions into the listed items; false (nothing touched) when the keys differ.</summary>
    public static bool UpdateInPlace(IReadOnlyList<ToneDefinition> definitions, IReadOnlyList<ProjectToneItem> items)
    {
        if (!SameKeys(definitions, items)) return false;
        for (var i = 0; i < items.Count; i++) (items[i].Name, items[i].Json) = (definitions[i].Name, definitions[i].Json);
        return true;
    }

    /// <summary>True when the rows and the project's instrumental arrangements differ (one was added, removed or replaced).</summary>
    public static bool RowsStale(ChartProject project, IReadOnlyList<ToneDesignerArrangementItem> rows) =>
        !Slotted(project).SequenceEqual(rows.Select(r => r.Arrangement));

    /// <summary>A row per instrumental arrangement; <see cref="ToneDesignerArrangementItem.Refresh" /> fills its marks.</summary>
    public static IEnumerable<ToneDesignerArrangementItem> BuildRows(ChartProject project, IToneMarkEditor editor) =>
        Slotted(project).Select(arrangement => new ToneDesignerArrangementItem(editor)
        {
            Name = arrangement.Name,
            TypeLabel = ArrangementTypeLabel.For(arrangement.Name, arrangement.ArrangementType.ToString()),
            Arrangement = arrangement
        });

    /// <summary>A new tone with the default rig, keyed "tone", "tone2" and so on past <paramref name="taken" />: the Add tone flow.</summary>
    public static ToneDefinition NewTone(IEnumerable<string> taken)
    {
        var key = RsToneAuthoring.MakeUniqueKey("tone", taken);
        return new ToneDefinition { Key = key, Name = key, Json = RsToneJsonWriter.Write(RsToneAuthoring.CreateDefaultTone(key, key, RsGearCatalog.Shared)) };
    }

    /// <summary>A copy of <paramref name="source" /> under a fresh key past <paramref name="taken" />: the Duplicate flow. A body that cannot be read gives the default rig.</summary>
    public static ToneDefinition Duplicate(ProjectToneItem source, IEnumerable<string> taken)
    {
        var key = RsToneAuthoring.MakeUniqueKey(source.Key, taken);
        var tone = RsToneJsonParser.TryParse(source.Json, out var parsed) && parsed is not null
            ? parsed with { Key = key, Name = source.Name }
            : RsToneAuthoring.CreateDefaultTone(key, source.Name, RsGearCatalog.Shared);
        return new ToneDefinition { Key = key, Name = source.Name, Json = RsToneJsonWriter.Write(tone) };
    }

    private static IEnumerable<Arrangement> Slotted(ChartProject project) => project.Arrangements.Where(a => a.ArrangementType != ArrangementType.Vocal);
}
