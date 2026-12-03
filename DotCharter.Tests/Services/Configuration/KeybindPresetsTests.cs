using Avalonia.Input;
using DotCharter.Tests.UI;

namespace DotCharter.Tests.Services.Configuration;

/// <summary>
///     The keybind presets (DotCharter, Charter, Editor on Fire) as data: each one
///     names only real actions, never gives two actions the same key press, and
///     switching between them and back to DotCharter gives the defaults exactly.
/// </summary>
public sealed class KeybindPresetsTests
{
    public static TheoryData<KeybindPreset> Presets() => [.. KeybindPresets.All];

    [Theory]
    [MemberData(nameof(Presets))]
    public void APresetMapsOnlyRealActions_EachOnce(KeybindPreset preset)
    {
        var actions = KeybindPresets.Map(preset).Select(m => m.Action).ToList();

        Assert.Empty(actions.Except(KeybindPresets.Actions, StringComparer.Ordinal));
        Assert.Equal(actions.Count, actions.Distinct(StringComparer.Ordinal).Count());
        Assert.All(KeybindPresets.Map(preset), m => Assert.True(m.Chord.IsBound, $"{preset} maps {m.Action} to no key"));
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void APresetNeverGivesTwoActionsTheSameKeyPress(KeybindPreset preset)
    {
        var owners = new Dictionary<KeyChord, string>();
        var collisions = new List<string>();

        void Claim(KeyChord press, string owner)
        {
            if (owners.TryGetValue(press, out var first)) collisions.Add($"{press}: {first} vs {owner}");
            else owners[press] = owner;
        }

        foreach (var (key, modifiers) in KeybindDefaultsTests.FixedRegistrations) Claim(new KeyChord(key, modifiers), "<fixed registration>");
        foreach (var (key, modifiers) in KeybindDefaultsTests.ReservedByTheTunnel) Claim(new KeyChord(key, modifiers), "<window tunnel>");
        foreach (var (action, chord) in KeybindPresets.Table(preset).Chords)
        {
            foreach (var press in KeybindPresets.Presses(action, chord)) Claim(press, action);
        }

        Assert.True(collisions.Count == 0, $"{preset} gives one key press to two actions:\n" + string.Join("\n", collisions));
    }

    [Fact]
    public void TheDotCharterPresetIsTheDefaults_AndLeavesNothingWithoutAKey()
    {
        var table = KeybindPresets.Table(KeybindPreset.DotCharter);

        Assert.Empty(table.Unbound);
        Assert.True(KeybindPresets.Matches(new KeybindConfig(), KeybindPreset.DotCharter));
    }

    [Fact]
    public void SwitchingPresets_AndBackToDotCharter_RestoresEveryDefaultExactly()
    {
        var config = new KeybindConfig();
        KeybindPresets.Apply(config, KeybindPreset.Charter);
        KeybindPresets.Apply(config, KeybindPreset.EditorOnFire);
        KeybindPresets.Apply(config, KeybindPreset.DotCharter);

        var defaults = new KeybindConfig();
        foreach (var action in KeybindPresets.Actions)
        {
            var property = typeof(KeybindConfig).GetProperty(action)!;
            Assert.Equal(property.GetValue(defaults), property.GetValue(config));
        }

        Assert.Equal(KeybindPreset.DotCharter, config.Preset);
    }

    [Fact]
    public void Charter_SetsItsOwnKeys_AndUnbindsTheDefaultsItsKeysTake()
    {
        var config = new KeybindConfig();
        KeybindPresets.Apply(config, KeybindPreset.Charter);

        Assert.Equal(KeybindPreset.Charter, config.Preset);
        Assert.Equal(new KeyChord(Key.R, KeyModifiers.Control), config.Redo);
        Assert.Equal(new KeyChord(Key.F4), config.ToggleMetronome);
        Assert.Equal(new KeyChord(Key.Up), config.StringUpSamePitch);
        // Charter's Ctrl+P is the small power chord, so DotCharter's 3D preview (Ctrl+P) loses its key.
        Assert.Equal(new KeyChord(Key.P, KeyModifiers.Control), config.ConvertToPowerChordSmall);
        Assert.False(config.TogglePreview3D.IsBound);
        Assert.Contains(nameof(KeybindConfig.TogglePreview3D), KeybindPresets.Table(KeybindPreset.Charter).Unbound);
        // An action Charter has no key for, whose key Charter leaves free, keeps DotCharter's.
        Assert.Equal(new KeybindConfig().SaveAndNextFingering, config.SaveAndNextFingering);
    }

    [Fact]
    public void EditorOnFire_SetsItsOwnKeys()
    {
        var config = new KeybindConfig();
        KeybindPresets.Apply(config, KeybindPreset.EditorOnFire);

        Assert.Equal(new KeyChord(Key.R, KeyModifiers.Control), config.Redo);
        Assert.Equal(new KeyChord(Key.D, KeyModifiers.Control), config.ClearSelection);
        Assert.False(config.DuplicateSelection.IsBound);
    }

    [Fact]
    public void EditingAKeyAfterAPreset_NoLongerMatchesIt_UntilItIsAppliedAgain()
    {
        var config = new KeybindConfig();
        KeybindPresets.Apply(config, KeybindPreset.Charter);
        Assert.True(KeybindPresets.Matches(config, KeybindPreset.Charter));

        config.PlayPause = new KeyChord(Key.F12, KeyModifiers.Shift);
        Assert.False(KeybindPresets.Matches(config, KeybindPreset.Charter));

        KeybindPresets.Apply(config, config.Preset);
        Assert.True(KeybindPresets.Matches(config, KeybindPreset.Charter));
    }
}
