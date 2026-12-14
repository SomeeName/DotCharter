using System.Reflection;
using Avalonia.Input;
using DotCharter.Services.Editing;

namespace DotCharter.Services.Infrastructure.Configuration;

/// <summary>The key layout a charter starts from in Settings ▸ Keybinds.</summary>
public enum KeybindPreset
{
    DotCharter,
    Charter,
    EditorOnFire
}

/// <summary>What picking a preset gives: every chord, and the actions left without a key.</summary>
public sealed record KeybindPresetTable(IReadOnlyDictionary<string, KeyChord> Chords, IReadOnlyList<string> Unbound);

/// <summary>
///     The keybind presets as plain data: for each preset, the DotCharter actions
///     the other editor has a key for, and that key.
///     <para>
///         Only actions that mean the same thing in both editors are listed. Every
///         other action keeps DotCharter's own key, unless the preset already uses
///         that key for something else; then the action is left without a key and
///         <see cref="KeybindPresetTable.Unbound" /> names it, so the settings page
///         can say so.
///     </para>
///     <para>
///         The keys are facts read from each editor's own default key table:
///         Charter's <c>DefaultShortcuts.java</c> (BSD 3-Clause) and Editor on
///         Fire's menu accelerators in <c>src/menu/*.c</c> and <c>src/editor.c</c>
///         (BSD 3-Clause). No code is taken from either.
///     </para>
/// </summary>
public static class KeybindPresets
{
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers Shift = KeyModifiers.Shift;
    private const KeyModifiers Alt = KeyModifiers.Alt;

    /// <summary>
    ///     Rows whose chord is a template: only the modifiers count, and the key is
    ///     every digit from the first one on (Shift+0..9, Alt+0..9, Ctrl+1..9, 1..9).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (Key First, int Count)> DigitFamilies =
        new Dictionary<string, (Key First, int Count)>(StringComparer.Ordinal)
        {
            [nameof(KeybindConfig.BookmarkBase)] = (Key.D0, 10),
            [nameof(KeybindConfig.SetFretBase)] = (Key.D0, 10),
            [nameof(KeybindConfig.StringMaskBase)] = (Key.D1, StringEditMask.MaxStrings),
            [nameof(KeybindConfig.PenToggleStringBase)] = (Key.D1, StringEditMask.MaxStrings)
        };

    private static readonly PropertyInfo[] ChordProperties = [.. typeof(KeybindConfig).GetProperties()
        .Where(p => p.PropertyType == typeof(KeyChord) && p.CanRead && p.CanWrite)];

    // Charter (rscharter), DefaultShortcuts.java.
    private static readonly (string Action, KeyChord Chord)[] CharterMap =
    [
        // Playback
        (nameof(KeybindConfig.PlayPause), new(Key.Space)),
        (nameof(KeybindConfig.ToggleChartSynth), new(Key.F2)),
        (nameof(KeybindConfig.ToggleClaps), new(Key.F3)),
        (nameof(KeybindConfig.ToggleMetronome), new(Key.F4)),
        (nameof(KeybindConfig.ToggleWaveform), new(Key.F5)),
        (nameof(KeybindConfig.ToggleLoop), new(Key.F6)),
        (nameof(KeybindConfig.SetLoopStart), new(Key.OemOpenBrackets, Alt)),
        (nameof(KeybindConfig.SetLoopEnd), new(Key.OemCloseBrackets, Alt)),
        (nameof(KeybindConfig.SpeedUp), new(Key.OemPlus)),
        (nameof(KeybindConfig.SpeedUpFast), new(Key.OemPlus, Shift)),
        (nameof(KeybindConfig.SpeedUpFine), new(Key.OemPlus, Ctrl)),
        (nameof(KeybindConfig.SpeedDown), new(Key.OemMinus)),
        (nameof(KeybindConfig.SpeedDownFast), new(Key.OemMinus, Shift)),
        (nameof(KeybindConfig.SpeedDownFine), new(Key.OemMinus, Ctrl)),

        // Moving around
        (nameof(KeybindConfig.SeekStart), new(Key.Home)),
        (nameof(KeybindConfig.SeekEnd), new(Key.End)),
        (nameof(KeybindConfig.MoveToFirstItem), new(Key.Home, Ctrl)),
        (nameof(KeybindConfig.MoveToLastItem), new(Key.End, Ctrl)),
        (nameof(KeybindConfig.SeekLeft), new(Key.Left)),
        (nameof(KeybindConfig.SeekRight), new(Key.Right)),
        (nameof(KeybindConfig.SeekLeftFast), new(Key.Left, Shift)),
        (nameof(KeybindConfig.SeekRightFast), new(Key.Right, Shift)),
        (nameof(KeybindConfig.SeekLeftFine), new(Key.Left, Ctrl)),
        (nameof(KeybindConfig.SeekRightFine), new(Key.Right, Ctrl)),
        (nameof(KeybindConfig.SeekPrevBeat), new(Key.Left, Shift | Alt)),
        (nameof(KeybindConfig.SeekNextBeat), new(Key.Right, Shift | Alt)),
        (nameof(KeybindConfig.SeekPrevGridLine), new(Key.Left, Ctrl | Alt)),
        (nameof(KeybindConfig.SeekNextGridLine), new(Key.Right, Ctrl | Alt)),
        (nameof(KeybindConfig.SeekPrev), new(Key.Left, Alt)),
        (nameof(KeybindConfig.SeekNext), new(Key.Right, Alt)),
        (nameof(KeybindConfig.BookmarkBase), new(Key.D0, Shift)),

        // Editing
        (nameof(KeybindConfig.Undo), new(Key.Z, Ctrl)),
        (nameof(KeybindConfig.Redo), new(Key.R, Ctrl)),
        (nameof(KeybindConfig.Copy), new(Key.C, Ctrl)),
        (nameof(KeybindConfig.Cut), new(Key.X, Ctrl)),
        (nameof(KeybindConfig.Paste), new(Key.V, Ctrl)),
        (nameof(KeybindConfig.PasteSpecial), new(Key.V, Ctrl | Shift)),
        (nameof(KeybindConfig.SelectAll), new(Key.A, Ctrl)),
        (nameof(KeybindConfig.SelectLike), new(Key.F)),
        (nameof(KeybindConfig.Delete), new(Key.Delete)),
        (nameof(KeybindConfig.DeleteRelated), new(Key.Delete, Ctrl)),
        (nameof(KeybindConfig.SnapSelected), new(Key.G, Ctrl)),
        (nameof(KeybindConfig.SnapAll), new(Key.G, Ctrl | Shift)),
        (nameof(KeybindConfig.DoubleGrid), new(Key.OemPeriod)),
        (nameof(KeybindConfig.HalveGrid), new(Key.OemComma)),
        (nameof(KeybindConfig.ZoomIn), new(Key.OemCloseBrackets, Ctrl)),
        (nameof(KeybindConfig.ZoomOut), new(Key.OemOpenBrackets, Ctrl)),
        (nameof(KeybindConfig.IncreaseLength), new(Key.OemCloseBrackets)),
        (nameof(KeybindConfig.DecreaseLength), new(Key.OemOpenBrackets)),

        // Notes: Charter's plain arrows move a note to the next string at the same
        // pitch, Ctrl+arrows keep the fret, and Alt+arrows change the fret.
        (nameof(KeybindConfig.StringUpSamePitch), new(Key.Up)),
        (nameof(KeybindConfig.StringDownSamePitch), new(Key.Down)),
        (nameof(KeybindConfig.StringUp), new(Key.Up, Ctrl)),
        (nameof(KeybindConfig.StringDown), new(Key.Down, Ctrl)),
        (nameof(KeybindConfig.FretUp), new(Key.Up, Alt)),
        (nameof(KeybindConfig.FretDown), new(Key.Down, Alt)),
        (nameof(KeybindConfig.FretUpOctave), new(Key.Up, Shift | Alt)),
        (nameof(KeybindConfig.FretDownOctave), new(Key.Down, Shift | Alt)),
        (nameof(KeybindConfig.SetFretBase), new(Key.D0)),
        (nameof(KeybindConfig.StringMaskBase), new(Key.D1, Ctrl)),
        (nameof(KeybindConfig.SetFinger1), new(Key.D1, Alt)),
        (nameof(KeybindConfig.SetFinger2), new(Key.D2, Alt)),
        (nameof(KeybindConfig.SetFinger3), new(Key.D3, Alt)),
        (nameof(KeybindConfig.SetFinger4), new(Key.D4, Alt)),
        (nameof(KeybindConfig.SetFingerThumb), new(Key.D5, Alt)),
        (nameof(KeybindConfig.ToggleHopo), new(Key.H)),
        (nameof(KeybindConfig.ToggleHarmonic), new(Key.O)),
        (nameof(KeybindConfig.ToggleIgnore), new(Key.I)),
        (nameof(KeybindConfig.ToggleLinkNext), new(Key.L)),
        (nameof(KeybindConfig.ToggleVibrato), new(Key.V)),
        (nameof(KeybindConfig.ToggleTremolo), new(Key.T)),
        (nameof(KeybindConfig.ToggleAccent), new(Key.A)),
        (nameof(KeybindConfig.ToggleChordPassOtherNotes), new(Key.C)),
        (nameof(KeybindConfig.ToggleChordSplit), new(Key.S)),
        (nameof(KeybindConfig.ToggleChordOnlyBox), new(Key.B)),
        (nameof(KeybindConfig.ConvertToPowerChordSmall), new(Key.P, Ctrl)),
        (nameof(KeybindConfig.ApplyHandShapeTemplateToChords), new(Key.H, Shift)),

        // Lyrics
        (nameof(KeybindConfig.TapLyric), new(Key.Space, Ctrl)),
        (nameof(KeybindConfig.ToggleLyricWordPart), new(Key.W)),
        (nameof(KeybindConfig.ToggleLyricPhraseEnd), new(Key.E)),

        // Files
        (nameof(KeybindConfig.NewProject), new(Key.N, Ctrl)),
        (nameof(KeybindConfig.OpenProject), new(Key.O, Ctrl)),
        (nameof(KeybindConfig.SaveProject), new(Key.S, Ctrl)),
        (nameof(KeybindConfig.SaveProjectAs), new(Key.S, Ctrl | Shift))
    ];

    // Editor on Fire: the menu accelerators in src/menu/{edit,song,note,beat,file}.c
    // and the keys src/editor.c handles directly (space, brackets, Alt+comma/period).
    private static readonly (string Action, KeyChord Chord)[] EditorOnFireMap =
    [
        // Playback (edit.c, editor.c)
        (nameof(KeybindConfig.PlayPause), new(Key.Space)),
        (nameof(KeybindConfig.ToggleMetronome), new(Key.M)),
        (nameof(KeybindConfig.ToggleClaps), new(Key.C)),
        (nameof(KeybindConfig.ToggleChartSynth), new(Key.T, Shift)),
        (nameof(KeybindConfig.ToggleWaveform), new(Key.F5)),
        (nameof(KeybindConfig.SetLoopStart), new(Key.Home, Alt)),
        (nameof(KeybindConfig.SetLoopEnd), new(Key.End, Alt)),

        // Song ▸ Seek (song.c)
        (nameof(KeybindConfig.SeekStart), new(Key.Home)),
        (nameof(KeybindConfig.SeekEnd), new(Key.End)),
        (nameof(KeybindConfig.MoveToFirstItem), new(Key.Home, Ctrl)),
        (nameof(KeybindConfig.MoveToLastItem), new(Key.End, Ctrl)),
        (nameof(KeybindConfig.SeekFirstBeat), new(Key.Home, Ctrl | Shift)),
        (nameof(KeybindConfig.SeekChartEnd), new(Key.End, Ctrl | Shift)),
        (nameof(KeybindConfig.SeekPrevBeat), new(Key.PageUp)),
        (nameof(KeybindConfig.SeekNextBeat), new(Key.PageDown)),
        (nameof(KeybindConfig.SeekPrev), new(Key.PageUp, Shift)),
        (nameof(KeybindConfig.SeekNext), new(Key.PageDown, Shift)),
        (nameof(KeybindConfig.SeekPrevScreen), new(Key.PageUp, Ctrl)),
        (nameof(KeybindConfig.SeekNextScreen), new(Key.PageDown, Ctrl)),
        (nameof(KeybindConfig.SeekPrevGridLine), new(Key.PageUp, Ctrl | Shift)),
        (nameof(KeybindConfig.SeekNextGridLine), new(Key.PageDown, Ctrl | Shift)),
        (nameof(KeybindConfig.SeekPrevAnchor), new(Key.PageUp, Alt)),
        (nameof(KeybindConfig.SeekNextAnchor), new(Key.PageDown, Alt)),
        (nameof(KeybindConfig.QueuePrevMatch), new(Key.Y, Ctrl | Shift)),
        (nameof(KeybindConfig.QueueNextMatch), new(Key.Y, Shift)),
        (nameof(KeybindConfig.Rewind), new(Key.R)),

        // Edit menu (edit.c, note.c)
        (nameof(KeybindConfig.Undo), new(Key.Z, Ctrl)),
        (nameof(KeybindConfig.Redo), new(Key.R, Ctrl)),
        (nameof(KeybindConfig.Copy), new(Key.C, Ctrl)),
        (nameof(KeybindConfig.Paste), new(Key.V, Ctrl)),
        (nameof(KeybindConfig.PasteAtMouse), new(Key.Insert, Shift)),
        (nameof(KeybindConfig.SelectAll), new(Key.A, Ctrl)),
        (nameof(KeybindConfig.ClearSelection), new(Key.D, Ctrl)),
        (nameof(KeybindConfig.SelectLike), new(Key.L, Shift)),
        (nameof(KeybindConfig.Delete), new(Key.Delete)),
        (nameof(KeybindConfig.DeleteRelated), new(Key.Delete, Shift)),
        (nameof(KeybindConfig.SnapSelected), new(Key.R, Shift)),
        (nameof(KeybindConfig.SnapAll), new(Key.R, Alt)),
        (nameof(KeybindConfig.DoubleGrid), new(Key.OemPeriod)),
        (nameof(KeybindConfig.HalveGrid), new(Key.OemComma)),
        (nameof(KeybindConfig.ZoomIn), new(Key.OemPeriod, Alt)),
        (nameof(KeybindConfig.ZoomOut), new(Key.OemComma, Alt)),
        (nameof(KeybindConfig.IncreaseLength), new(Key.OemCloseBrackets)),
        (nameof(KeybindConfig.DecreaseLength), new(Key.OemOpenBrackets)),

        // Note menu (note.c)
        (nameof(KeybindConfig.StringUp), new(Key.Up)),
        (nameof(KeybindConfig.StringDown), new(Key.Down)),
        (nameof(KeybindConfig.FretUp), new(Key.Up, Shift)),
        (nameof(KeybindConfig.FretDown), new(Key.Down, Shift)),
        (nameof(KeybindConfig.ToggleHopo), new(Key.H)),
        (nameof(KeybindConfig.ToggleHarmonic), new(Key.H, Shift)),
        (nameof(KeybindConfig.ToggleVibrato), new(Key.V, Shift)),
        (nameof(KeybindConfig.ToggleMute), new(Key.X, Shift)),
        (nameof(KeybindConfig.ToggleLinkNext), new(Key.N, Shift)),
        (nameof(KeybindConfig.ToggleAccent), new(Key.A, Ctrl | Shift)),
        (nameof(KeybindConfig.ToggleIgnore), new(Key.I, Ctrl | Shift)),
        (nameof(KeybindConfig.ToggleGhostGems), new(Key.G, Ctrl)),
        (nameof(KeybindConfig.EditFhp), new(Key.F, Shift)),

        // Beat menu (beat.c)
        (nameof(KeybindConfig.InsertBeatAtPlayhead), new(Key.Insert, Ctrl)),
        (nameof(KeybindConfig.RemoveBeatAtPlayhead), new(Key.Delete, Ctrl)),
        (nameof(KeybindConfig.DoubleTime), new(Key.D, Ctrl | Shift)),
        (nameof(KeybindConfig.HalfTime), new(Key.X, Ctrl | Shift)),
        (nameof(KeybindConfig.PlaceSection), new(Key.S, Shift)),
        (nameof(KeybindConfig.PlacePhrase), new(Key.P, Shift)),

        // Fret catalog (song.c, edit.c)
        (nameof(KeybindConfig.TogglePhraseCatalog), new(Key.Q)),
        (nameof(KeybindConfig.PhraseCatalogAdd), new(Key.W, Shift)),
        (nameof(KeybindConfig.PhraseCatalogPaste), new(Key.C, Shift)),
        (nameof(KeybindConfig.PhraseCatalogPasteByName), new(Key.OemTilde, Shift)),

        // Views and files (song.c, file.c)
        (nameof(KeybindConfig.Toggle3DFingering), new(Key.F8)),
        (nameof(KeybindConfig.ToggleInspector), new(Key.F9)),
        (nameof(KeybindConfig.SaveProject), new(Key.S, Ctrl))
    ];

    private static readonly Dictionary<KeybindPreset, KeybindPresetTable> Tables = [];
    private static readonly Lock TablesLock = new();

    public static IReadOnlyList<KeybindPreset> All { get; } = [KeybindPreset.DotCharter, KeybindPreset.Charter, KeybindPreset.EditorOnFire];

    /// <summary>The names of every rebindable action (the <see cref="KeyChord" /> properties of <see cref="KeybindConfig" />).</summary>
    public static IReadOnlyList<string> Actions { get; } = [.. ChordProperties.Select(p => p.Name)];

    /// <summary>The preset's own keys: only the actions the other editor has a key for. Empty for DotCharter.</summary>
    public static IReadOnlyList<(string Action, KeyChord Chord)> Map(KeybindPreset preset) => preset switch
    {
        KeybindPreset.Charter => CharterMap,
        KeybindPreset.EditorOnFire => EditorOnFireMap,
        _ => []
    };

    /// <summary>The full table the preset gives, built once per preset.</summary>
    public static KeybindPresetTable Table(KeybindPreset preset)
    {
        lock (TablesLock)
        {
            if (!Tables.TryGetValue(preset, out var table)) Tables[preset] = table = Build(preset);
            return table;
        }
    }

    /// <summary>Sets every chord to the preset's table and remembers the preset.</summary>
    public static void Apply(KeybindConfig target, KeybindPreset preset)
    {
        var table = Table(preset).Chords;
        foreach (var property in ChordProperties) property.SetValue(target, table[property.Name]);
        target.Preset = preset;
    }

    /// <summary>True while every chord is still the one the preset gives.</summary>
    public static bool Matches(KeybindConfig config, KeybindPreset preset)
    {
        var table = Table(preset).Chords;
        return ChordProperties.All(p => (KeyChord)p.GetValue(config)! == table[p.Name]);
    }

    /// <summary>Every key press a chord stands for: one, or ten for a digit family.</summary>
    public static IEnumerable<KeyChord> Presses(string action, KeyChord chord)
    {
        if (!chord.IsBound) yield break;
        if (!DigitFamilies.TryGetValue(action, out var family))
        {
            yield return chord;
            yield break;
        }

        for (var i = 0; i < family.Count; i++) yield return new KeyChord((Key)((int)family.First + i), chord.Modifiers);
    }

    private static KeybindPresetTable Build(KeybindPreset preset)
    {
        var defaults = new KeybindConfig();
        var chords = new Dictionary<string, KeyChord>(StringComparer.Ordinal);
        var taken = new HashSet<KeyChord>();
        foreach (var (action, chord) in Map(preset))
        {
            chords[action] = chord;
            taken.UnionWith(Presses(action, chord));
        }

        var unbound = new List<string>();
        foreach (var property in ChordProperties)
        {
            if (chords.ContainsKey(property.Name)) continue;
            var fallback = (KeyChord)property.GetValue(defaults)!;
            var presses = Presses(property.Name, fallback).ToList();
            if (presses.Any(taken.Contains))
            {
                chords[property.Name] = KeyChord.None;
                unbound.Add(property.Name);
                continue;
            }

            chords[property.Name] = fallback;
            taken.UnionWith(presses);
        }

        return new KeybindPresetTable(chords, unbound);
    }
}
