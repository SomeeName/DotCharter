using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>The three chord flags the Notes menu toggles.</summary>
public enum ChordFlag
{
    /// <summary>Split: the chord is played as its single notes (<see cref="Chord.SplitIntoNotes" />).</summary>
    SplitIntoNotes,

    /// <summary>Only box: the chord shows its box and no notes (<see cref="Chord.ForceNoNotes" />).</summary>
    OnlyBox,

    /// <summary>Pass other notes (<see cref="Chord.PassOtherNotes" />).</summary>
    PassOtherNotes
}

/// <summary>
///     The planning half of the chord-flag verbs: the editor's toggles (<c>ChordConversionCommands.ToggleChordFlag</c>)
///     and the chord-flag step both call <see cref="Plan" />, so both write the same edit.
/// </summary>
public static class ChordFlags
{
    /// <summary>Whether <paramref name="chord" /> has <paramref name="flag" /> set.</summary>
    public static bool Get(Chord chord, ChordFlag flag) => flag switch
    {
        ChordFlag.SplitIntoNotes => chord.SplitIntoNotes,
        ChordFlag.OnlyBox => chord.ForceNoNotes,
        _ => chord.PassOtherNotes
    };

    /// <summary>
    ///     One action over <paramref name="chords" /> of <paramref name="level" />: with <paramref name="on" /> null each
    ///     chord's flag flips, as the verb does; otherwise the chords that differ are set to it. Null when no chord changes.
    /// </summary>
    public static MutateChordsAction? Plan(ChartLevel level, IReadOnlyList<Chord> chords, ChordFlag flag, bool? on)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(chords);
        var targets = on is { } value ? chords.Where(c => Get(c, flag) != value).ToList() : [.. chords];
        if (targets.Count == 0) return null;

        var oldStates = targets.Select(c => c.Clone()).ToList();
        var newStates = targets.Select(c =>
        {
            var clone = c.Clone();
            Set(clone, flag, on ?? !Get(c, flag));
            return clone;
        }).ToList();
        return new MutateChordsAction(level.Chords, targets, oldStates, newStates);
    }

    private static void Set(Chord chord, ChordFlag flag, bool value)
    {
        switch (flag)
        {
            case ChordFlag.SplitIntoNotes:
                chord.SplitIntoNotes = value;
                break;
            case ChordFlag.OnlyBox:
                chord.ForceNoNotes = value;
                break;
            default:
                chord.PassOtherNotes = value;
                break;
        }
    }
}
