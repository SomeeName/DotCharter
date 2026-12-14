namespace DotCharter.Analysis.Features;

/// <summary>
///     Technique hints from each note's attack (<see cref="StemAttackEnvelope" />). Accents and ghost notes: an attack
///     <see cref="StemTechniqueOptions.AccentDb" /> louder or <see cref="StemTechniqueOptions.GhostDb" /> softer than the
///     median of up to eight attacks either side in its phrase (at least three). Slap and pop (bass): an attack at least
///     <see cref="StemTechniqueOptions.SlapBrightnessHz" /> bright and <see cref="StemTechniqueOptions.SlapSharpnessDb" />
///     sharp, a slap on the low strings and a pop on the two highest. Only attacked notes count (a rise of at least
///     <see cref="StemTechniqueOptions.MinRiseDb" />); notes struck together share one attack. Pure and deterministic.
/// </summary>
public static class StemAttackTechniques
{
    /// <summary>How many attacks either side in the phrase an attack is compared with.</summary>
    public const int Neighbours = 8;

    /// <summary>Accent and ghost hints for <paramref name="notes" /> (in time order).</summary>
    public static List<StemTechniqueHint> Dynamics(StemAnalysis stem, IReadOnlyList<StemTechniqueNote> notes, StemTechniqueOptions? options = null)
    {
        options ??= StemTechniqueOptions.Default;
        var attacks = Attacks(stem, notes, options);
        var hints = new List<StemTechniqueHint>();
        for (var k = 0; k < attacks.Count; k++)
        {
            var (phrase, level, members) = attacks[k];
            var around = new List<double>();
            for (var n = Math.Max(0, k - Neighbours); n <= Math.Min(attacks.Count - 1, k + Neighbours); n++)
            {
                if (n != k && attacks[n].Phrase == phrase) around.Add(attacks[n].Attack.LevelDb);
            }

            if (around.Count < 3) continue;
            around.Sort();
            var median = around.Count % 2 == 1 ? around[around.Count / 2] : (around[around.Count / 2 - 1] + around[around.Count / 2]) / 2;
            var delta = level.LevelDb - median;
            if (delta < options.AccentDb && delta > -options.GhostDb) continue;
            var (found, threshold) = delta > 0 ? (StemTechniqueKind.Accent, options.AccentDb) : (StemTechniqueKind.Ghost, options.GhostDb);
            var evidence = new Dictionary<string, double> { ["levelDb"] = Math.Round(level.LevelDb, 1), ["phraseMedianDb"] = Math.Round(median, 1), ["deltaDb"] = Math.Round(delta, 1) };
            hints.AddRange(members.Select(i => new StemTechniqueHint(i, found, "", Math.Round(Math.Min(1, 0.5 * Math.Abs(delta) / threshold), 2), evidence)));
        }

        return hints;
    }

    /// <summary>Slap and pop hints for the notes of a bass with <paramref name="strings" /> strings (in time order).</summary>
    public static List<StemTechniqueHint> SlapPop(StemAnalysis stem, IReadOnlyList<StemTechniqueNote> notes, int strings, StemTechniqueOptions? options = null)
    {
        options ??= StemTechniqueOptions.Default;
        var hints = new List<StemTechniqueHint>();
        foreach (var (_, attack, members) in Attacks(stem, notes, options))
        {
            if (attack.BrightnessHz < options.SlapBrightnessHz || attack.SharpnessDb < options.SlapSharpnessDb) continue;
            var evidence = new Dictionary<string, double> { ["brightnessHz"] = Math.Round(attack.BrightnessHz), ["sharpnessDb"] = Math.Round(attack.SharpnessDb, 1) };
            var confidence = Math.Min(1, 0.5 * Math.Min(attack.BrightnessHz / options.SlapBrightnessHz, attack.SharpnessDb / options.SlapSharpnessDb));
            hints.AddRange(members.Select(i =>
                new StemTechniqueHint(i, notes[i].String >= strings - 2 ? StemTechniqueKind.Pop : StemTechniqueKind.Slap, "", Math.Round(confidence, 2), evidence)));
        }

        return hints;
    }

    // One entry per attacked time: its phrase, its attack and the notes struck there.
    private static List<(int Phrase, StemAttack Attack, List<int> Members)> Attacks(StemAnalysis stem, IReadOnlyList<StemTechniqueNote> notes, StemTechniqueOptions options)
    {
        var attacks = new List<(int Phrase, StemAttack Attack, List<int> Members)>();
        for (var i = 0; i < notes.Count; i++)
        {
            if (i > 0 && notes[i].Ms == notes[i - 1].Ms)
            {
                if (attacks.Count > 0 && attacks[^1].Members[^1] == i - 1) attacks[^1].Members.Add(i);
                continue;
            }

            if (stem.Attacks.Read(notes[i].Ms) is { } attack && attack.RiseDb >= options.MinRiseDb) attacks.Add((notes[i].Phrase, attack, [i]));
        }

        return attacks;
    }
}
