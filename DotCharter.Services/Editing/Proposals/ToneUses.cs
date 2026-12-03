using DotCharter.Services.Editing.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>One place that names a tone. <see cref="Place" /> is base, starting, slotA to slotD, toneChange or declared.</summary>
public sealed record ToneUse(int ArrangementIndex, string ArrangementName, string Place, string Reference, FractionalPosition? Position = null);

/// <summary>
///     Where the project uses a tone. A reference means a tone when it is the tone's key, or its display name while no
///     tone has that key: the way playback resolves it.
/// </summary>
public static class ToneUses
{
    /// <summary>Every use of <paramref name="tone" />, arrangement by arrangement.</summary>
    public static IReadOnlyList<ToneUse> Of(ChartProject project, ToneDefinition tone)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(tone);
        var uses = new List<ToneUse>();
        for (var i = 0; i < project.Arrangements.Count; i++)
        {
            var arrangement = project.Arrangements[i];
            var here = Places(arrangement)
                .Where(p => Means(project, tone, p.Reference))
                .Select(p => new ToneUse(i, arrangement.Name, p.Place, p.Reference, p.Position))
                .ToList();
            // The starting tone mirrors the base, and the declared names mirror the slots: shown only when they stand alone.
            if (here.Any(u => u.Place == "base")) here.RemoveAll(u => u.Place == "starting");
            if (here.Any(u => u.Place != "declared")) here.RemoveAll(u => u.Place == "declared");
            uses.AddRange(here);
        }

        return uses;
    }

    /// <summary>True when something names the tone by its display name, so a new name would cut it off.</summary>
    public static bool ByName(ChartProject project, ToneDefinition tone)
    {
        ArgumentNullException.ThrowIfNull(tone);
        return Of(project, tone).Any(u => !ToneKeyEdits.Same(u.Reference, tone.Key));
    }

    /// <summary>The uses in plain English: "the base tone of "Lead", 3 tone change(s) in "Lead"".</summary>
    public static string Describe(IReadOnlyList<ToneUse> uses)
    {
        ArgumentNullException.ThrowIfNull(uses);
        var parts = uses.Where(u => u.Place != "toneChange").Select(u => $"the {Spoken(u.Place)} of \"{u.ArrangementName}\"").ToList();
        parts.AddRange(uses.Where(u => u.Place == "toneChange").GroupBy(u => (u.ArrangementIndex, u.ArrangementName))
            .Select(g => $"{g.Count()} tone change(s) in \"{g.Key.ArrangementName}\""));
        return parts.Count <= 10 ? string.Join(", ", parts) : string.Join(", ", parts.Take(10)) + $" and {parts.Count - 10} more";
    }

    private static string Spoken(string place) => place switch
    {
        "base" => "base tone",
        "starting" => "starting tone",
        "declared" => "declared tone names",
        _ => "slot " + place[^1]
    };

    private static bool Means(ChartProject project, ToneDefinition tone, string reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return false;
        if (ToneKeyEdits.Same(reference, tone.Key)) return true;
        return ToneKeyEdits.Same(reference, tone.Name) && !project.ToneDefinitions.Any(d => ToneKeyEdits.Same(d.Key, reference));
    }

    private static IEnumerable<(string Place, string Reference, FractionalPosition? Position)> Places(Arrangement a)
    {
        yield return ("base", a.ToneBase, null);
        yield return ("slotA", a.ToneA, null);
        yield return ("slotB", a.ToneB, null);
        yield return ("slotC", a.ToneC, null);
        yield return ("slotD", a.ToneD, null);
        yield return ("starting", a.StartingTone, null);
        foreach (var change in a.ToneChanges) yield return ("toneChange", change.ToneName, change.Position);
        foreach (var name in a.ToneNames) yield return ("declared", name, null);
    }
}
